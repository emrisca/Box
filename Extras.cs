// Optional extras. None of them needs administrator permission.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

static class Extras
{
    const string Mine = @"Software\Box", Run = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "BoxStart";
    public const string Releases = "https://github.com/emrisca/Box/releases/latest";

    static string Get(string name) { using (var k = Registry.CurrentUser.OpenSubKey(Mine)) return (k == null ? null : k.GetValue(name) as string) ?? ""; }
    static void Set(string name, string value)
    {
        using (var k = Registry.CurrentUser.CreateSubKey(Mine))
            if (value == "") k.DeleteValue(name, false); else k.SetValue(name, value);
    }

    // Scripts Box saved or you allowed, by their content.
    public static string TrustedScripts { get { return Get("TrustedScripts"); } set { Set("TrustedScripts", value); } }
    // The phone viewer: the hash of its key, empty when off.
    public static string Remote { get { return Get("Remote"); } set { Set("Remote", value); } }
    // Whether the phone viewer may also answer Allow or Deny. Off until turned on.
    public static bool RemoteApprove { get { return Get("RemoteApprove") == "1"; } set { Set("RemoteApprove", value ? "1" : ""); } }
    public static bool AgentNotices { get { return Get("AgentNotices") == "1"; } set { Set("AgentNotices", value ? "1" : ""); } }
    // The first-run guide: "" not decided yet, "off", or "on" with what has been done ("on copied shown").
    public static string Guide { get { return Get("Guide"); } set { Set("Guide", value); } }
    public static bool OnTop { get { return Get("OnTop") == "1"; } set { Set("OnTop", value ? "1" : ""); } }
    public static string ThemeId { get { return Get("Theme"); } set { Set("Theme", value); } }
    // The most pixels the second desktop may have: "" to match the window, or "1440", "1080", "720". A lower
    // limit is stretched to the window and is less work for the PC.
    public static string Picture { get { return Get("Picture"); } set { Set("Picture", value); } }
    public static bool Updates { get { return Get("Updates") != "0"; } set { Set("Updates", value ? "" : "0"); } }   // on unless turned off

    // The session size for a picture of this size: same shape, no more than the limit, even width.
    public static Size Fit(int width, int height, string limit)
    {
        int most = limit == "1440" ? 1440 : limit == "1080" ? 1080 : limit == "720" ? 720 : 0;
        double scale = most == 0 ? 1 : Math.Min(1, Math.Min(most * 16.0 / 9 / width, (double)most / height));
        return new Size((int)Math.Round(width * scale) & ~1, (int)Math.Round(height * scale));
    }

    public static bool AgentMode
    {
        get { return Get("Agent") == "1"; }
        set
        {
            Set("Agent", value ? "1" : "");
            using (var k = Registry.CurrentUser.CreateSubKey(Run))
                if (value) k.SetValue("BoxAgent", "\"" + Process.GetCurrentProcess().MainModule.FileName + "\" agent auto");
                else { k.DeleteValue("BoxAgent", false); ArmFastStart(false); }
        }
    }

    // Commands and files for an agent: "" off, "account" only while Box signs in as another account, "own" yours too.
    public static string AgentShell { get { return Get("AgentShell"); } set { Set("AgentShell", value); } }
    public static bool ShellAllowed { get { return AgentShell == "own" || (AgentShell == "account" && Account.InUse); } }
    public static bool AgentStart { get { return Get("AgentStart") == "1"; } set { Set("AgentStart", value ? "1" : ""); } }
    public static bool AgentReplay { get { return Get("AgentReplay") != "0"; } set { Set("AgentReplay", value ? "" : "0"); } }   // on unless turned off

    public static bool AgentCursor { get { return Get("AgentCursor") != "0"; } set { Set("AgentCursor", value ? "" : "0"); } }   // on unless turned off
    public static bool AgentResize { get { return Get("AgentResize") == "1"; } set { Set("AgentResize", value ? "1" : ""); } }
    public static bool DoneSound { get { return Get("DoneSound") != "0"; } set { Set("DoneSound", value ? "" : "0"); } }   // on unless turned off
    public static string MiniPlace { get { return Get("MiniPlace") ?? ""; } set { Set("MiniPlace", value); } }   // width, right, bottom
    public static bool AskSend { get { return Get("AskSend") != "0"; } set { Set("AskSend", value ? "" : "0"); } }      // on unless turned off
    public static bool AskFirst { get { return Get("AskFirst") != "0"; } set { Set("AskFirst", value ? "" : "0"); } }      // on unless turned off
    public static bool MiniView { get { return Get("MiniView") != "0"; } set { Set("MiniView", value ? "" : "0"); } }      // on unless turned off

    // Before Box signs in: Windows runs RunOnce well before startup programs, so the agent helper connects sooner.
    // The entry is used up by that sign in and changes no Windows setting.
    public static void ArmFastStart(bool on)
    {
        using (var k = Registry.CurrentUser.CreateSubKey(Run + "Once"))
            if (on) k.SetValue("BoxAgentNow", "\"" + Process.GetCurrentProcess().MainModule.FileName + "\" agent launch");
            else k.DeleteValue("BoxAgentNow", false);
    }

    // What to open when the second desktop signs in: "" for nothing, "roblox", or the path of a program or shortcut.
    public static string Opens
    {
        get { return Get("Opens"); }
        set
        {
            Set("Opens", value);
            using (var k = Registry.CurrentUser.CreateSubKey(Run))
                if (value == "") k.DeleteValue(RunName, false);
                else k.SetValue(RunName, "\"" + Process.GetCurrentProcess().MainModule.FileName + "\" autostart");
        }
    }

    // "Box.exe autostart", run by Windows at every sign in. It does nothing on the main desktop.
    public static void Autostart()
    {
        string what = Opens;
        if (what == "" || Native.GetSystemMetrics(0x1000) == 0) return;
        try
        {
            var start = new ProcessStartInfo(what == "roblox" ? "roblox:" : what) { UseShellExecute = true };
            if (what != "roblox") start.WorkingDirectory = Path.GetDirectoryName(what);
            Process.Start(start);
        }
        catch (Exception e) { Desktop.Log("could not open " + what + " at sign in: " + e.Message); }
    }

    // The newer version's number, or null. Reads only the release's tag; nothing about this PC is sent.
    public static string Newer(string reply, Version current)
    {
        var tag = Regex.Match(reply, "\"tag_name\"\\s*:\\s*\"v(\\d+\\.\\d+\\.\\d+)\"");
        if (!tag.Success) return null;
        var latest = new Version(tag.Groups[1].Value);
        var own = new Version(current.Major, current.Minor, current.Build);
        return latest > own ? tag.Groups[1].Value : null;
    }

    public static void CheckForUpdate(Action<string> found)
    {
        ThreadPool.QueueUserWorkItem(delegate
        {
            try
            {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2
                using (var web = new WebClient())
                {
                    web.Headers["User-Agent"] = "Box";   // GitHub refuses requests without one
                    string newer = Newer(web.DownloadString("https://api.github.com/repos/emrisca/Box/releases/latest"),
                        System.Reflection.Assembly.GetExecutingAssembly().GetName().Version);
                    if (newer != null) found(newer);
                }
            }
            catch (WebException) { }   // offline, or GitHub is busy: stay quiet
        });
    }
}
