// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Windows.Threading;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.UI
{
    /// <summary>
    /// <see cref="IMcpLog"/> that writes every event to the file log (when enabled) and forwards it to the
    /// UI activity feed. Feed updates are posted with <see cref="Dispatcher.BeginInvoke(Delegate, DispatcherPriority, object[])"/>
    /// because events arrive on HTTP worker and Openness STA threads; a synchronous Invoke could deadlock shutdown.
    /// </summary>
    internal sealed class ActivityLogSink : IMcpLog
    {
        private readonly IMcpLog _file;
        private readonly Dispatcher _dispatcher;
        private readonly McpActivityFeed _feed;

        public ActivityLogSink(IMcpLog file, Dispatcher dispatcher, McpActivityFeed feed)
        {
            _file = file ?? NullMcpLog.Instance;
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            _feed = feed ?? throw new ArgumentNullException(nameof(feed));
        }

        public void Write(string level, string eventName, params (string Key, object Value)[] fields)
        {
            _file.Write(level, eventName, fields);
            if (_dispatcher.HasShutdownStarted)
            {
                return;
            }

            var timestamp = DateTimeOffset.Now;
            _ = _dispatcher.BeginInvoke(
                new Action(() => _feed.Apply(timestamp, level, eventName, fields)),
                DispatcherPriority.Normal);
        }
    }
}
