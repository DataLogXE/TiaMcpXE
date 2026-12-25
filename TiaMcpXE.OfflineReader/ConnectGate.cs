// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Threading;
using System.Threading.Tasks;

namespace TiaMcpXE.OfflineReader;

/// <summary>
/// Lets one reader process after the other connect to a CPU. Every call is a process of its own, and a small CPU (seen with
/// an S7-1211) needs seconds for the login and lets it time out when several clients log in at the same time. Only the
/// login is guarded; the calls themselves run in parallel. A mutex, so a process that ends does not keep the others out;
/// it belongs to a thread, hence the thread of its own.
/// </summary>
internal sealed class ConnectGate : IDisposable
{
    /// <summary>After this time the login starts anyway: calls to an address that does not answer do not wait for each other.</summary>
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(25);

    private readonly ManualResetEventSlim _done = new ManualResetEventSlim();

    private ConnectGate()
    {
    }

    public static Task<ConnectGate> EnterAsync(string host, int port, CancellationToken cancellationToken)
    {
        var gate = new ConnectGate();
        var entered = new TaskCompletionSource<ConnectGate>(TaskCreationOptions.RunContinuationsAsynchronously);
        var name = "Local\\TiaMcpXE.Connect." + host.Trim().ToLowerInvariant().Replace('\\', '_') + "." + port;
        var thread = new Thread(() => Hold(name, gate, entered, cancellationToken)) { IsBackground = true, Name = "ConnectGate" };
        thread.Start();
        return entered.Task;
    }

    public void Dispose()
    {
        _done.Set();
    }

    private static void Hold(string name, ConnectGate gate, TaskCompletionSource<ConnectGate> entered, CancellationToken cancellationToken)
    {
        try
        {
            using var mutex = new Mutex(false, name);
            bool owned;
            try
            {
                var signaled = WaitHandle.WaitAny(new[] { mutex, cancellationToken.WaitHandle }, MaxWait);
                if (signaled == 1)
                {
                    entered.TrySetCanceled(cancellationToken);
                    return;
                }

                owned = signaled == 0;
            }
            catch (AbandonedMutexException)
            {
                // The process before ended during its login; the mutex is ours.
                owned = true;
            }

            entered.TrySetResult(gate);
            if (owned)
            {
                gate._done.Wait(CancellationToken.None);
                mutex.ReleaseMutex();
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException || ex is WaitHandleCannotBeOpenedException)
        {
            // Without the mutex the calls only lose their order.
            entered.TrySetResult(gate);
        }
    }
}
