// Quiet start: closes the startup programs you picked, in the Box desktop only.
// Windows keeps one startup list per account, so they still start there; "Box.exe quiet auto" closes them as they appear.
// Your main desktop and Windows' own startup settings are not changed.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using Microsoft.Win32;

static class Quiet
{
    const string Mine = @"Software\Box", Run = @"Software\Microsoft\Windows\CurrentVersion\Run";

    // Name -> what to look for: "folder|name" for a program, "store:Package|publisher" for a Store app.
    public static SortedDictionary<string, string> Picked
    {
        get
        {
            var picked = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using (var k = Registry.CurrentUser.OpenSubKey(Mine))
                foreach (string line in ((k == null ? null : k.GetValue("Quiet") as string) ?? "").Split('\n'))
                {
                    var part = line.Split('\t');
                    if (part.Length == 2) picked[part[0]] = part[1];
                }
            return picked;
        }
    }

    public static void Save(IDictionary<string, string> picked)
    {
        var lines = new List<string>();
        foreach (var p in picked) lines.Add(p.Key + "\t" + p.Value);
        using (var k = Registry.CurrentUser.CreateSubKey(Mine))
            if (lines.Count == 0) k.DeleteValue("Quiet", false); else k.SetValue("Quiet", string.Join("\n", lines.ToArray()));
        using (var k = Registry.CurrentUser.CreateSubKey(Run))
            if (lines.Count == 0) k.DeleteValue("BoxQuiet", false);
            else k.SetValue("BoxQuiet", "\"" + Process.GetCurrentProcess().MainModule.FileName + "\" quiet auto");
    }

    // "C:\x\app.exe" --flags   ->   folder|app. Discord style launchers name the real program after --processStart.
    public static string Match(string command)
    {
        command = Environment.ExpandEnvironmentVariables(command.Trim());
        var m = Regex.Match(command, "^(?:\"([^\"]+)\"|(.+?\\.exe))(.*)$", RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        string exe = m.Groups[1].Value + m.Groups[2].Value;
        var started = Regex.Match(m.Groups[3].Value, @"--processStart[= ]+""?([^"" ]+)", RegexOptions.IgnoreCase);
        if (exe.IndexOf('\\') < 0) return null;
        return Path.GetDirectoryName(exe) + "|" + Path.GetFileNameWithoutExtension(started.Success ? started.Groups[1].Value : exe);
    }

    // Whether a running program (its file's full path) is the one a match describes.
    public static bool Is(string match, string path)
    {
        var part = match.Split('|');
        if (part.Length != 2) return false;
        Func<string, bool> has = delegate(string text) { return path.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0; };
        if (part[0].StartsWith("store:")) return has("\\WindowsApps\\" + part[0].Substring(6) + "_") && has("__" + part[1] + "\\");
        if (!Path.GetFileNameWithoutExtension(path).Equals(part[1], StringComparison.OrdinalIgnoreCase)) return false;
        // Inside Windows' own folder only the exact file counts; elsewhere updates may move it into a subfolder.
        if (part[0].StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase))
            return Path.GetDirectoryName(path).Equals(part[0], StringComparison.OrdinalIgnoreCase);
        return path.StartsWith(part[0].TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
    }

    // Everything set to start when you sign in, apart from Box itself.
    public static SortedDictionary<string, string> Found()
    {
        var found = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Action<string, string> add = delegate(string name, string match)
        {
            if (match != null && !name.StartsWith("Box", StringComparison.Ordinal) && !found.ContainsKey(name)) found[name] = match;
        };
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
            foreach (string key in new[] { Run, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run" })
                using (var k = root.OpenSubKey(key))
                    if (k != null)
                        foreach (string name in k.GetValueNames()) add(name, Match("" + k.GetValue(name)));
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        foreach (var folder in new[] { Environment.SpecialFolder.Startup, Environment.SpecialFolder.CommonStartup })
            foreach (string file in Directory.GetFiles(Environment.GetFolderPath(folder), "*.lnk"))
                add(Path.GetFileNameWithoutExtension(file), Match("\"" + (string)shell.CreateShortcut(file).TargetPath + "\""));
        // Store apps register a startup task instead; State 2 means it is on.
        const string apps = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData";
        using (var all = Registry.CurrentUser.OpenSubKey(apps))
            if (all != null)
                foreach (string family in all.GetSubKeyNames())
                    using (var app = all.OpenSubKey(family))
                        foreach (string task in app.GetSubKeyNames())
                            using (var t = app.OpenSubKey(task))
                            {
                                int split = family.LastIndexOf('_');
                                if (split < 0 || !2.Equals(t.GetValue("State"))) continue;
                                string package = family.Substring(0, split);
                                add(package.Substring(package.LastIndexOf('.') + 1), "store:" + package + "|" + family.Substring(split + 1));
                            }
        return found;
    }

    // Inside the Box desktop at sign in. Each program is closed when it shows up and for 20 seconds after,
    // so opening it yourself later is left alone. Gives up after three minutes.
    public static void Start()
    {
        if (Native.GetSystemMetrics(0x1000) == 0) return;
        Watch(Picked, Extras.Opens, TimeSpan.FromMinutes(3));
    }

    public const string Done = "Local\\Box.quiet.done";   // exists once the startup programs have been dealt with
    static EventWaitHandle done;

    static readonly List<EventWaitHandle> wanted = new List<EventWaitHandle>();
    static string Mark(string path) { return "Local\\Box.wanted." + Path.GetFileNameWithoutExtension(path).ToLowerInvariant(); }

    // Called by the agent helper when it opens a program, so that Quiet start leaves that one alone.
    public static void Want(string target)
    {
        if (target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) wanted.Add(new EventWaitHandle(false, EventResetMode.ManualReset, Mark(target)));
    }

    static bool Wanted(string path)
    {
        EventWaitHandle mark;
        if (!EventWaitHandle.TryOpenExisting(Mark(path), out mark)) return false;
        mark.Dispose();
        return true;
    }

    public static void Watch(IDictionary<string, string> picked, string keep, TimeSpan howLong)
    {
        var first = new Dictionary<string, DateTime>();
        var started = DateTime.Now;
        int session = Process.GetCurrentProcess().SessionId;
        while (DateTime.Now - started < howLong && picked.Count > 0)
        {
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.SessionId != session || p.Id == Process.GetCurrentProcess().Id) continue;
                    string path = p.MainModule.FileName;
                    if (path.Equals(keep, StringComparison.OrdinalIgnoreCase)) continue;   // "Open at start" wins
                    if (Wanted(path)) continue;   // an agent opened it on purpose
                    foreach (var pick in picked)
                    {
                        if (!Is(pick.Value, path)) continue;
                        DateTime seen;
                        if (!first.TryGetValue(pick.Key, out seen)) { first[pick.Key] = seen = DateTime.Now; Desktop.Log("quiet start: closing " + pick.Key); }
                        if (DateTime.Now - seen < TimeSpan.FromSeconds(20)) p.Kill();
                        break;
                    }
                }
                catch (System.ComponentModel.Win32Exception) { }   // runs as administrator, or just ended
                catch (InvalidOperationException) { }
                finally { p.Dispose(); }
            }
            // Settled: startup has had half a minute, and nothing seen is still inside its closing time.
            if (done == null && DateTime.Now - started > TimeSpan.FromSeconds(30))
            {
                bool busy = false;
                foreach (var seen in first.Values) if (DateTime.Now - seen < TimeSpan.FromSeconds(20)) busy = true;
                if (!busy) done = new EventWaitHandle(true, EventResetMode.ManualReset, Done);
            }
            Thread.Sleep(500);
        }
    }

    // The list with tick boxes. True when something was saved.
    public static bool Choose(Window owner)
    {
        var ask = (Window)XamlReader.Parse(Theme.Paint(@"
<Window xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
        Title='Quiet start' Width='460' SizeToContent='Height' WindowStyle='None' ResizeMode='NoResize' WindowStartupLocation='CenterOwner'
        ShowInTaskbar='False' Background='#000000' Foreground='#FFFFFF' FontFamily='Segoe UI Variable Text, Segoe UI' FontSize='14'>
  <Border x:Name='Frame' BorderBrush='#333333' BorderThickness='1' Padding='24'>
    <StackPanel>
      <TextBlock Text='Quiet start' FontSize='18' FontWeight='SemiBold'/>
      <TextBlock TextWrapping='Wrap' Foreground='#9A9A9A' Margin='0,6,0,14'
        Text='Ticked programs are closed when Box signs in. They may show for a moment. Your main desktop keeps them.'/>
      <ScrollViewer MaxHeight='360' VerticalScrollBarVisibility='Auto'><StackPanel x:Name='List'/></ScrollViewer>
      <DockPanel Margin='0,16,0,0' LastChildFill='False'>
        <Button x:Name='Add' Content='Add a program...' DockPanel.Dock='Left'/>
        <Button x:Name='Save' Content='Save' IsDefault='True' DockPanel.Dock='Right' Background='#FFFFFF' Foreground='#000000' BorderBrush='#FFFFFF' Padding='28,8'/>
        <Button x:Name='Cancel' Content='Cancel' IsCancel='True' DockPanel.Dock='Right' Margin='0,0,10,0'/>
      </DockPanel>
    </StackPanel>
  </Border>
</Window>"));
        ask.Owner = owner;
        ask.Resources.Add(typeof(Button), owner.Resources[typeof(Button)]);
        var list = (StackPanel)ask.FindName("List");
        var boxes = new List<CheckBox>();
        var picked = Picked;
        Action<string, string, bool> row = delegate(string name, string match, bool ticked)
        {
            var box = new CheckBox { Content = name, Tag = match, IsChecked = ticked, Margin = new Thickness(0, 6, 0, 6),
                Foreground = Theme.Brush(Theme.Now.Fore), VerticalContentAlignment = VerticalAlignment.Center, ToolTip = match.Replace('|', '\\') };
            boxes.Add(box); list.Children.Add(box);
        };
        var shown = Found();
        foreach (var p in picked) if (!shown.ContainsKey(p.Key)) shown[p.Key] = p.Value;   // ones added by hand
        foreach (var p in shown) row(p.Key, p.Value, picked.ContainsKey(p.Key));
        ((Button)ask.FindName("Add")).Click += delegate
        {
            var file = new OpenFileDialog { Filter = "Programs|*.exe" };
            if (file.ShowDialog(ask) == true) row(Path.GetFileNameWithoutExtension(file.FileName), Match("\"" + file.FileName + "\""), true);
        };
        ((Border)ask.FindName("Frame")).MouseLeftButtonDown += delegate(object s, System.Windows.Input.MouseButtonEventArgs e) { if (e.OriginalSource is Border) ask.DragMove(); };
        ((Button)ask.FindName("Save")).Click += delegate
        {
            var chosen = new Dictionary<string, string>();
            foreach (var box in boxes) if (box.IsChecked == true) chosen[(string)box.Content] = (string)box.Tag;
            Save(chosen);
            ask.DialogResult = true;
        };
        return ask.ShowDialog() == true;
    }
}
