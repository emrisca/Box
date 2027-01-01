// The Box window's half of agent mode without a window, for tests/bench.py --dev.
using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;

static class DevHost
{
    static void Main(string[] args)
    {
        var host = new AgentHost(Path.Combine(Application.StartupPath, "agent.log"), args.Length > 0 ? Account.Sid(args[0]) : null);   // the account Box is signed in as
        host.Silent = true;
        host.Notifications = true;
        host.Commands = false;   // the tests check the blocks, whatever your switch says
        host.Trusted = Application.StartupPath;
        // Stands in for the question on your desktop: writes down what was asked, and denies anything saying "deny me".
        host.Confirm = delegate(string what)
        {
            // bench.py --popups: the real Allow/Deny window, on your desktop
            if (Environment.GetEnvironmentVariable("BOX_REAL_ASK") == "1")
            {
                bool said = false;
                var window = new Thread(delegate() { said = Risk.Ask(what); });
                window.SetApartmentState(ApartmentState.STA); window.Start(); window.Join();
                return said;
            }
            File.AppendAllText(Path.Combine(Application.StartupPath, "asked.txt"), what + "\n");
            return !what.Contains("deny me");
        };
        Thread.Sleep(TimeSpan.FromMinutes(30));
    }
}
