// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Worker
{
    /// <summary>Worker process entry point; all logic lives in <see cref="WorkerProcessMain"/> so tests can reach it.</summary>
    public static class Program
    {
        public static int Main(string[] args)
        {
            return WorkerProcessMain.Run(args);
        }
    }
}
