// Optional extras. None of them needs administrator permission.
using System;
using System.Diagnostics;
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

    public static bool OnTop { get { return Get("OnTop") == "1"; } set { Set("OnTop", value ? "1" : ""); } }
    // The second desktop stays at 1280x720 and is stretched to the window, which is less work for the PC.
    public static bool Light { get { return Get("Light") == "1"; } set { Set("Light", value ? "1" : ""); } }
    public static bool Updates { get { return Get("Updates") == "1"; } set { Set("Updates", value ? "1" : ""); } }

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
