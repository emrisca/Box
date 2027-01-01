// The Box window's half of agent mode without a window, for tests/bench.py --dev.
using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;

static class DevHost
{
    static void Main()
    {
        new AgentHost(Path.Combine(Application.StartupPath, "agent.log"), null);
        Thread.Sleep(TimeSpan.FromMinutes(30));
    }
}
