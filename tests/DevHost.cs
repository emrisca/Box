// The Box window's half of agent mode without a window, for tests/bench.py --dev.
using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;

static class DevHost
{
    static void Main()
    {
        var host = new AgentHost(Path.Combine(Application.StartupPath, "agent.log"), null);
        // Stands in for the question on your desktop: writes down what was asked, and denies anything saying "deny me".
        host.Confirm = delegate(string what)
        {
            File.AppendAllText(Path.Combine(Application.StartupPath, "asked.txt"), what + "\n");
            return !what.Contains("deny me");
        };
        Thread.Sleep(TimeSpan.FromMinutes(30));
    }
}
