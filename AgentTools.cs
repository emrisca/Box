// Direct tools: one call for what would take a walk through windows.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;
using Microsoft.Win32;
using Message = System.Collections.Generic.Dictionary<string, object>;

static partial class Desk
{
    static Message Said(string text) { return new Message { { "ok", true }, { "text", text } }; }

    // ------------------------------------------------------------ download
    // Saves a web file to Downloads. Never runs it.
    public static string Download(string url, string name)
    {
        Uri address;
        if (!Uri.TryCreate(url, UriKind.Absolute, out address) || (address.Scheme != "https" && address.Scheme != "http"))
            throw new ArgumentException("url must be an http or https address");
        name = Risk.FileName(url, name);
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, name);
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        var request = (HttpWebRequest)WebRequest.Create(address);
        request.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) Box";
        request.Timeout = 30000;
        using (var response = request.GetResponse())
        using (var from = response.GetResponseStream())
        using (var to = File.Create(path + ".part"))
        {
            var buffer = new byte[65536]; int n; long total = 0;
            var until = DateTime.Now.AddSeconds(100);
            while ((n = from.Read(buffer, 0, buffer.Length)) > 0)
            {
                to.Write(buffer, 0, n); total += n;
                if (total > 2L << 30 || DateTime.Now > until) throw new Exception("the download is too big or too slow; use the browser for it");
            }
        }
        if (File.Exists(path)) File.Delete(path);
        File.Move(path + ".part", path);
        return path;
    }

    // ------------------------------------------------------------ wallpaper
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SystemParametersInfo(int action, int n, string value, int flags);

    public static Message Wallpaper(string source)
    {
        if (source == "") throw new ArgumentException("give path: a picture file or its web address");
        string path = Regex.IsMatch(source, "^https?://", RegexOptions.IgnoreCase) ? Download(source, "") : Environment.ExpandEnvironmentVariables(source);
        try { using (System.Drawing.Image.FromFile(path)) { } }
        catch (FileNotFoundException) { throw new ArgumentException("no file at " + path); }
        catch (OutOfMemoryException) { throw new ArgumentException(path + " is not a picture Windows can read"); }
        using (var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop", true)) { key.SetValue("WallpaperStyle", "10"); key.SetValue("TileWallpaper", "0"); }   // fill
        if (!SystemParametersInfo(20, 0, path, 3)) throw new Exception("Windows would not set the wallpaper");
        return Said("The wallpaper is now " + path);
    }

    // ------------------------------------------------------------ settings switches
    static List<string> Wanted(Message m, string key)
    {
        var names = new List<string>();
        object given;
        if (!m.TryGetValue(key, out given) || given == null) return names;
        if (given is string) names.Add((string)given);
        else foreach (object item in (IEnumerable)given) names.Add("" + item);
        return names;
    }

    // Opens a Settings page and sets its switches by name, without the pointer. With no names, lists them.
    public static Message Switches(Message m)
    {
        var on = Wanted(m, "on"); var off = Wanted(m, "off");
        string page = Agent.Text(m, "page").Replace("ms-settings:", "");
        if (page != "")
        {
            if (!Regex.IsMatch(page, @"^[\w\-]+$")) throw new ArgumentException("page is a name such as notifications or privacy-general");
            using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:" + page) { UseShellExecute = true })) { }
            Thread.Sleep(900);
            Settle(4, 6000);
        }
        var window = GetForegroundWindow();
        if (on.Count + off.Count > 0)
        {
            int id; GetWindowThreadProcessId(window, out id);
            using (var owner = System.Diagnostics.Process.GetProcessById(id))
                if (owner.ProcessName != "ApplicationFrameHost" && owner.ProcessName != "SystemSettings")
                    throw new Exception("Settings is not in front, so nothing was changed");
        }
        return Apart(delegate
        {
            // Some switches sit in sections that start closed, such as "Additional settings".
            var root = AutomationElement.FromHandle(window);
            bool opened = false;
            foreach (AutomationElement e in root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.IsExpandCollapsePatternAvailableProperty, true)))
            {
                // only sections of the page: dropdowns and menus stay shut
                var kind = e.Current.ControlType; var label = e.Current.Name ?? "";
                if (kind == ControlType.ComboBox || (label.IndexOf("Additional", StringComparison.OrdinalIgnoreCase) < 0 && label.IndexOf("Show more settings", StringComparison.OrdinalIgnoreCase) < 0)) continue;
                var fold = (ExpandCollapsePattern)e.GetCurrentPattern(ExpandCollapsePattern.Pattern);
                if (fold.Current.ExpandCollapseState == ExpandCollapseState.Collapsed) { fold.Expand(); opened = true; }
            }
            if (opened) Thread.Sleep(500);
            var all = root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.IsTogglePatternAvailableProperty, true));
            var said = new StringBuilder(Title(window) + ":\n");
            var missing = new List<string>(on); missing.AddRange(off);
            var seen = new HashSet<string>();
            foreach (AutomationElement e in all)
            {
                string name = e.Current.Name ?? "";
                if (name == "" || !seen.Add(name)) continue;
                var toggle = (TogglePattern)e.GetCurrentPattern(TogglePattern.Pattern);
                Predicate<string> match = w => name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0;
                bool up = on.Exists(match), down = off.Exists(match), changed = false;
                if ((up || down) && e.Current.IsEnabled && (toggle.Current.ToggleState == ToggleState.On) != up)
                {
                    toggle.Toggle(); changed = true; Thread.Sleep(150);
                }
                missing.RemoveAll(w => match(w));
                if (on.Count + off.Count == 0 || up || down)
                    said.Append(Short(name)).Append(": ").Append(toggle.Current.ToggleState == ToggleState.On ? "on" : "off")
                        .Append(changed ? " (changed)" : "").Append(e.Current.IsEnabled ? "" : " (locked)").Append('\n');
            }
            if (seen.Count == 0) said.Append("No switches here. Use read_screen.\n");
            foreach (var w in missing) said.Append("Not found: ").Append(w).Append('\n');
            return Said(said.ToString());
        });
    }

    // ------------------------------------------------------------ apps
    public static Message Apps(Message m)
    {
        string todo = Agent.Text(m, "do"), name = Agent.Text(m, "name").Trim();
        if (name != "" && !Regex.IsMatch(name, @"^[\w .()+\-]+$")) throw new ArgumentException("name may hold letters, digits, spaces and . ( ) + -");
        if (todo == "list")
            return Shell("$a = @(Get-AppxPackage | Where-Object { -not $_.IsFramework -and $_.SignatureKind -ne 'System' } | ForEach-Object Name); " +
                "$a += Get-ItemProperty HKLM:\\Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\*, HKCU:\\Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\*, HKLM:\\Software\\WOW6432Node\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\* -ErrorAction SilentlyContinue | Where-Object DisplayName | ForEach-Object DisplayName; " +
                "$a | Where-Object { $_ -like '*" + name + "*' } | Sort-Object -Unique", 60);
        if (name == "") throw new ArgumentException("give name");
        if (todo == "uninstall")
            // winget knows what it installed. Asked first: a program can also carry a small Store package of the same name.
            return Shell("$id = '" + name + "'; $null = winget list --id $id -e --accept-source-agreements --disable-interactivity; " +
                "if ($LASTEXITCODE -eq 0) { $said = winget uninstall --id $id -e --silent --accept-source-agreements --disable-interactivity; " +
                "if ($LASTEXITCODE -eq 0) { 'Removed ' + $id + '.' } else { 'winget could not remove it:'; $said | Where-Object { $_ -match '[a-z]{3}' } | Select-Object -Last 3 }; return }; " +
                "$p = @(Get-AppxPackage | Where-Object { $_.Name -eq '" + name + "' }); if (-not $p) { $p = @(Get-AppxPackage | Where-Object { $_.Name -like '*" + name + "*' -and -not $_.IsFramework }) }; " +
                "if ($p.Count -eq 0) { 'Nothing by that id or Store name. Programs installed for the whole PC are removed in Settings, by an administrator.' } " +
                "elseif ($p.Count -gt 1) { 'Several match; name one:'; $p.Name } " +
                "else { try { $p[0] | Remove-AppxPackage -ErrorAction Stop; 'Removed ' + $p[0].Name + ' for this account.' } catch { 'Windows would not remove it: ' + $_.Exception.Message.Split([char]10)[0] } }", 110);
        if (todo == "install")
        {
            bool store = Regex.IsMatch(name, "^(9[A-Z0-9]{11}|XP[A-Z0-9]{11,12})$");
            return Shell("winget install --id '" + name + "' -e " + (store ? "--source msstore" : "--source winget --scope user") +
                " --silent --disable-interactivity --accept-source-agreements --accept-package-agreements | Where-Object { $_ -match '[a-z]{3}' } | Select-Object -Last 6", 110);
        }
        throw new ArgumentException("do must be list, install or uninstall");
    }

    // A fixed PowerShell line of Box's own; the only outside text in it has been checked.
    static Message Shell(string command, int seconds)
    {
        var answer = Run(new Message { { "command", command } }, seconds);
        answer["text"] = Regex.Replace(answer["text"].ToString(), "^exit code -?\\d+\r?\n", "");
        return answer;
    }
}
