// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Openness <c>TiaPortal.ExclusiveAccess(string)</c> and <c>ExclusiveAccess.Transaction(ITransactionSupport, string)</c>
    /// via reflection. Exclusive access blocks the TIA Portal UI while it is held, so every handle is disposed in
    /// <c>finally</c>; nested calls on the STA thread reuse the active handle and transaction instead of acquiring new ones.
    /// </summary>
    internal static class TiaOpennessExclusiveAccess
    {
        [ThreadStatic]
        private static object _activeExclusiveAccess;

        [ThreadStatic]
        private static object _activeTransaction;

        /// <summary>
        /// Runs <paramref name="work"/> under exclusive access. The callback receives the active <c>ExclusiveAccess</c>,
        /// or null when the Openness version offers none or acquiring it failed (reported as a call notice).
        /// </summary>
        internal static object Run(object tiaPortal, string description, Func<object, object> work)
        {
            if (work == null)
            {
                throw new ArgumentNullException(nameof(work));
            }

            if (_activeExclusiveAccess != null)
            {
                return work(_activeExclusiveAccess);
            }

            var acquire = tiaPortal?.GetType().GetMethod("ExclusiveAccess", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(string) }, null);
            if (acquire == null)
            {
                return work(null);
            }

            object exclusive;
            try
            {
                exclusive = acquire.Invoke(tiaPortal, new object[] { description ?? "TiaMcp" });
            }
            catch (TargetInvocationException ex)
            {
                TiaMcpCallContext.AddNotice("TIA exclusive access was not granted (" + TiaOpennessExceptionClassifier.Unwrap(ex).Message
                    + "); the change ran without exclusive access and undo transaction.");
                return work(null);
            }

            _activeExclusiveAccess = exclusive;
            try
            {
                return work(exclusive);
            }
            finally
            {
                _activeExclusiveAccess = null;
                (exclusive as IDisposable)?.Dispose();
            }
        }

        /// <summary>True while <see cref="RunInProjectTransaction"/> runs its work inside an opened undo transaction.</summary>
        internal static bool IsTransactionActive => _activeTransaction != null;

        /// <summary>
        /// Runs <paramref name="work"/> inside one project transaction (one undo step in TIA Portal) that is committed
        /// only when <paramref name="work"/> returns; an exception rolls the changes back. When TIA cannot honour the
        /// commit (<c>Transaction.CanCommit</c> false or <c>CommitOnDispose</c> refused) the changes are rolled back and a
        /// <see cref="TiaMcpException"/> with code <c>OPENNESS_ERROR</c> says so.
        /// </summary>
        internal static object RunInProjectTransaction(object tiaPortal, object project, string undoDescription, Func<object> work)
        {
            if (work == null)
            {
                throw new ArgumentNullException(nameof(work));
            }

            if (tiaPortal == null || project == null || _activeTransaction != null)
            {
                return work();
            }

            var description = undoDescription ?? "TiaMcp";
            return Run(tiaPortal, description, exclusive =>
            {
                var transactionMethod = exclusive == null ? null : FindTransactionMethod(exclusive.GetType(), project.GetType());
                if (transactionMethod == null)
                {
                    return work();
                }

                object transaction;
                try
                {
                    transaction = transactionMethod.Invoke(exclusive, new[] { project, description });
                }
                catch (TargetInvocationException ex)
                {
                    TiaMcpCallContext.AddNotice("TIA undo transaction could not be opened (" + TiaOpennessExceptionClassifier.Unwrap(ex).Message
                        + "); the change ran without undo transaction.");
                    return work();
                }

                if (transaction == null)
                {
                    return work();
                }

                _activeTransaction = transaction;
                try
                {
                    var result = work();
                    Commit(transaction, description, result);
                    return result;
                }
                finally
                {
                    _activeTransaction = null;
                    (transaction as IDisposable)?.Dispose();
                }
            });
        }

        /// <summary>
        /// Requests the commit of <paramref name="transaction"/>. The V21 manual: once an Openness exception occurred inside
        /// an open transaction (also one the work caught, e.g. a per-item failure), <c>Transaction.CanCommit</c> is false,
        /// <c>CommitOnDispose</c> throws a recoverable exception and dispose rolls back every change of the transaction.
        /// Both cases end in one clear error that names the rollback instead of a misleading partial-success result.
        /// </summary>
        private static void Commit(object transaction, string description, object discardedResult)
        {
            var transactionType = transaction.GetType();
            var canCommit = transactionType.GetProperty("CanCommit", BindingFlags.Public | BindingFlags.Instance);
            if (canCommit != null && canCommit.PropertyType == typeof(bool) && !(bool)canCommit.GetValue(transaction, null))
            {
                throw RolledBack(description, "an Openness call inside the transaction failed (Transaction.CanCommit is false)", null, discardedResult);
            }

            var commit = transactionType.GetMethod("CommitOnDispose", Type.EmptyTypes);
            if (commit == null)
            {
                return;
            }

            try
            {
                commit.Invoke(transaction, null);
            }
            catch (TargetInvocationException ex)
            {
                var inner = TiaOpennessExceptionClassifier.Unwrap(ex);
                throw RolledBack(description, "TIA Portal refused the commit (" + inner.Message + ")", ex, discardedResult);
            }
        }

        private static TiaMcpException RolledBack(string description, string reason, Exception inner, object discardedResult)
        {
            return new TiaMcpException(
                McpErrorCodes.OpennessError,
                "The TIA undo transaction '" + description + "' was rolled back: " + reason
                    + ". TIA Portal Openness discards all changes of a transaction once an Openness call inside it failed, "
                    + "also when the call handled that failure per item; nothing of this call was applied.",
                "See details.discardedResult for the item that failed, correct or leave out that item, then repeat the call.",
                inner,
                new { rolledBack = true, discardedResult = TiaBridgeResultMaterializer.Materialize(discardedResult) });
        }

        /// <summary><c>ExclusiveAccess.Transaction(ITransactionSupport, string)</c> applicable to <paramref name="targetType"/>.</summary>
        internal static MethodInfo FindTransactionMethod(Type exclusiveAccessType, Type targetType)
        {
            foreach (var method in exclusiveAccessType.GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!string.Equals(method.Name, "Transaction", StringComparison.Ordinal))
                {
                    continue;
                }

                var parameters = method.GetParameters();
                if (parameters.Length == 2
                    && parameters[1].ParameterType == typeof(string)
                    && parameters[0].ParameterType.IsAssignableFrom(targetType))
                {
                    return method;
                }
            }

            return null;
        }
    }
}
