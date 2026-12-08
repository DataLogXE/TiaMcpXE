// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>Forwards every event to several logs (file log, call transcripts); null entries are skipped.</summary>
    public sealed class CompositeMcpLog : IMcpLog
    {
        private readonly IMcpLog[] _logs;

        public CompositeMcpLog(params IMcpLog[] logs)
        {
            _logs = (logs ?? new IMcpLog[0]).Where(l => l != null).ToArray();
        }

        public void Write(string level, string eventName, params (string Key, object Value)[] fields)
        {
            foreach (var log in _logs)
            {
                log.Write(level, eventName, fields);
            }
        }
    }
}
