// Ends a program that has stopped answering, and runs commands that take longer than one call.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Message = System.Collections.Generic.Dictionary<string, object>;

static partial class Desk
{
    [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr window);
    // Windows puts a stand-in over a frozen window once you click it; this gives the window behind the stand-in.
    [DllImport("user32.dll")] static extern IntPtr HungWindowFromGhostWindow(IntPtr ghost);
    [DllImport("user32.dll")] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string kind, string title);

    // Never ended: Windows itself, the desktop and taskbar, and Box's own helpers.
    static readonly string[] Keep = { "explorer", "csrss", "wininit", "winlogon", "services", "lsass", "smss", "svchost", "dwm", "fontdrvhost", "sihost", "ctfmon", "system", "idle", "box", "boxdev", "boxdevhost" };

    public static bool MayEnd(string program) { return Array.IndexOf(Keep, program.ToLowerInvariant()) < 0; }

    // The process behind a window. A Store app's frame belongs to Windows; the app is the window inside it.
    static Process Owner(IntPtr window)
    {
        int id; GetWindowThreadProcessId(window, out id);
        var owner = Process.GetProcessById(id);
        if (owner.ProcessName != "ApplicationFrameHost") return owner;
        var inside = FindWindowEx(window, IntPtr.Zero, "Windows.UI.Core.CoreWindow", null);
        int app = 0;
        if (inside != IntPtr.Zero) GetWindowThreadProcessId(inside, out app);
        if (app == 0) throw new Exception("could not tell which program is in that window; close it instead");
        return Process.GetProcessById(app);
    }

    public static bool Frozen(IntPtr window) { return IsHungAppWindow(window) || HungWindowFromGhostWindow(window) != IntPtr.Zero; }

    static void NotFrozen(IntPtr window)
    {
        if (Frozen(window)) throw new Exception("that program is not responding, so it cannot be read. Take a screenshot, wait, or end it with window do: end (id " + (long)window + ").");
    }

    public static string End(IntPtr window)
    {
        string title = Title(window);
        var behind = HungWindowFromGhostWindow(window);
        var program = Owner(behind != IntPtr.Zero ? behind : window);
        string name = program.ProcessName;
        if (!MayEnd(name) || program.Id == Process.GetCurrentProcess().Id) throw new Exception(name + " is part of Windows or Box and is not ended");
        if (program.SessionId != Process.GetCurrentProcess().SessionId) throw new Exception("that program is not running in Box");
        program.Kill();
        if (!program.WaitForExit(5000)) throw new Exception("Windows would not end " + name);
        return "Ended " + name + " (" + title + "). Anything it had not saved is lost.";
    }

    // Windows' "Pick an app" dialog, which appears when nothing is set to open that kind of thing. It is closed, and
    // the agent is told what to do instead: left open it hides what is behind it.
    public static string PickAnApp()
    {
        int here = Process.GetCurrentProcess().SessionId;
        bool showing = false;
        for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < 1500 && !showing; System.Threading.Thread.Sleep(200))
            foreach (var w in Windows()) { int id; GetWindowThreadProcessId(w, out id); try { using (var p = Process.GetProcessById(id)) if (p.ProcessName == "OpenWith") showing = true; } catch (ArgumentException) { } }
        if (!showing) return null;
        foreach (var p in Process.GetProcessesByName("OpenWith")) using (p) if (p.SessionId == here) try { p.Kill(); } catch (Exception) { }
        var browsers = new List<string>();
        foreach (var root in new[] { Microsoft.Win32.Registry.CurrentUser, Microsoft.Win32.Registry.LocalMachine })
            using (var list = root.OpenSubKey(@"SOFTWARE\Clients\StartMenuInternet"))
                if (list != null) foreach (var name in list.GetSubKeyNames())
                    using (var command = list.OpenSubKey(name + @"\shell\open\command"))
                    {
                        var exe = command == null ? null : command.GetValue("") as string;
                        if (exe != null && !name.StartsWith("IEXPLORE") && !browsers.Contains(exe.Trim('"'))) browsers.Add(exe.Trim('"'));
                    }
        return "Windows has no default app for that in Box, so it asked which to use; the question was closed and nothing opened. Name the program as target and pass the address or file as arguments."
            + (browsers.Count > 0 ? " Browsers here: " + string.Join(", ", browsers) : "");
    }

    // ------------------------------------------------------------ long commands
    class Job
    {
        public Process Process;
        public readonly StringBuilder Said = new StringBuilder();
        public int Told;
        public DateTime Started = DateTime.Now;
    }
    static readonly Dictionary<int, Job> jobs = new Dictionary<int, Job>();
    static int lastJob;

    static string Start(ProcessStartInfo start)
    {
        int running = 0;
        foreach (var j in jobs.Values) if (!j.Process.HasExited) running++;
        if (running >= 5) throw new Exception("five background commands are already running; stop one first");
        var job = new Job { Process = new Process { StartInfo = start } };
        DataReceivedEventHandler take = delegate(object s, DataReceivedEventArgs e)
        {
            if (e.Data == null) return;
            lock (job.Said)
            {
                job.Said.AppendLine(e.Data);
                if (job.Said.Length > 200000) { int cut = job.Said.Length - 100000; job.Said.Remove(0, cut); job.Told = Math.Max(0, job.Told - cut); }
            }
        };
        job.Process.OutputDataReceived += take; job.Process.ErrorDataReceived += take;
        job.Process.Start(); job.Process.StandardInput.Close(); job.Process.BeginOutputReadLine(); job.Process.BeginErrorReadLine();
        jobs[++lastJob] = job;
        return "Started as job " + lastJob + ". Call run with job: " + lastJob + " for new output, and stop: true to end it.";
    }

    static string Check(int number, bool stop)
    {
        Job job;
        if (!jobs.TryGetValue(number, out job)) throw new ArgumentException("there is no job " + number + "; they are forgotten when Box signs out");
        if (stop && !job.Process.HasExited)
        {
            using (var kill = Process.Start(new ProcessStartInfo("taskkill.exe", "/t /f /pid " + job.Process.Id) { UseShellExecute = false, CreateNoWindow = true })) kill.WaitForExit(5000);
            job.Process.WaitForExit(3000);
        }
        bool over = job.Process.HasExited;
        if (over) System.Threading.Thread.Sleep(200);   // the last lines
        string fresh;
        lock (job.Said) { fresh = job.Said.ToString(job.Told, job.Said.Length - job.Told); job.Told = job.Said.Length; }
        if (fresh.Length > 20000) fresh = "...\n" + fresh.Substring(fresh.Length - 18000);
        return "job " + number + ": " + (over ? "ended, exit code " + job.Process.ExitCode : "running for " + (int)(DateTime.Now - job.Started).TotalSeconds + " seconds")
            + "\n" + (fresh == "" ? "(no new output)" : fresh);
    }
}
