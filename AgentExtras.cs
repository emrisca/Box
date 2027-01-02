// The agent features on your side of the window: the live mini view, asking before risky steps,
// the replay timeline, the drop box and saved recipes.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Wpf = System.Windows;
using Controls = System.Windows.Controls;

// Words that make a step worth asking about. This catches the obvious cases; it is not a security boundary.
static class Risk
{
    static readonly Regex Words = new Regex(@"\b(delete|remove|erase|format|send|buy|pay|purchase|order|checkout|transfer|submit|post|publish|uninstall|install|sign out|log out|reset|don't save|discard)\b", RegexOptions.IgnoreCase);
    static readonly Regex Commands = new Regex(@"(^|[\s;|&(])(rm|del|erase|rmdir|rd|format|shutdown|diskpart|remove-item|ri|clear-content|stop-computer|restart-computer|remove-\w+|reg\s+delete)(\s|$)", RegexOptions.IgnoreCase);

    static readonly Regex Messaging = new Regex(@"\b(message|reply|comment|compose|chat|tweet|post|what's happening)\b", RegexOptions.IgnoreCase);

    // "open" must not be a way round the Commands switch. With that switch off it refuses shells and script
    // runtimes, the same handed over as arguments, and programs or scripts lying where downloads and other
    // files land. It cannot stop an agent clicking on such a file: Agent mode is not a sandbox.
    const string Runners = @"^(cmd|powershell|powershell_ise|pwsh|wt|wsl|bash|sh|wscript|cscript|mshta|conhost|rundll32|regsvr32|python|pythonw|py|pyw|node|deno|bun|java|javaw|ruby|perl|php|msiexec|msbuild|installutil|forfiles|pcalua|schtasks|reg|regedit|sc|wmic|certutil|bitsadmin|curl|winget|ssh|ftp|mmc)(\.exe|\.com)?$";
    const string Scripts = @"\.(bat|cmd|ps1|vbs|vbe|js|jse|wsf|hta|py|pyw|jar|reg|scr|pif|msi|msc|cpl)$";

    static string Bare(string text) { return (text ?? "").Trim().Trim('"', '\'').TrimEnd('.', ' ').Replace('/', '\\'); }

    public static bool Shell(string target)
    {
        var name = Bare(target);
        name = name.Substring(name.LastIndexOf('\\') + 1);
        return Regex.IsMatch(name, Runners, RegexOptions.IgnoreCase) || Regex.IsMatch(name, Scripts, RegexOptions.IgnoreCase);
    }

    // A program in a folder that files land in. trusted: a folder the caller vouches for.
    static bool Landed(string target, string trusted)
    {
        var path = Environment.ExpandEnvironmentVariables(Bare(target));
        bool web = Regex.IsMatch(path, @"^(https?|ms-[\w-]+|mailto):", RegexOptions.IgnoreCase);
        if (web || path.IndexOf('\\') < 0) return false;
        if (path.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) path = Uri.UnescapeDataString(path.Substring(5)).TrimStart('\\');
        if (!string.IsNullOrEmpty(trusted) && path.StartsWith(trusted, StringComparison.OrdinalIgnoreCase) && !path.Contains("..")) return false;
        string name = path.Substring(path.LastIndexOf('\\') + 1);
        bool runs = Runnable(name) || (name != "" && name.IndexOf('.') < 0 && System.IO.File.Exists(path + ".exe"));
        if (!runs) return false;
        // shortcuts on a desktop are how people start programs; anywhere else they count
        if (name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(path, @"\\Desktop\\[^\\]+$", RegexOptions.IgnoreCase)) return false;
        return path.StartsWith(@"\\") || Regex.IsMatch(path, @"(^|\\)(Downloads|Desktop|Documents|Temp|Public|Box Drop|DOWNLO~\d|DOCUME~\d)\\", RegexOptions.IgnoreCase);
    }

    // True when opening this needs Commands and files.
    public static bool Opens(string target, string arguments, string trusted)
    {
        if (Shell(target) || Landed(target, trusted)) return true;
        arguments = arguments ?? "";
        var parts = new System.Collections.Generic.List<string> { arguments };
        foreach (Match quoted in Regex.Matches(arguments, "\"([^\"]*)\"")) parts.Add(quoted.Groups[1].Value);
        parts.AddRange(arguments.Split(new[] { ' ', '\t', '=', ',', '"' }, StringSplitOptions.RemoveEmptyEntries));
        foreach (string part in parts)
        {
            if (Regex.IsMatch(Bare(part), @"^(https?):", RegexOptions.IgnoreCase)) continue;   // a web page ending in .js is not a script to run
            if (Landed(part, trusted)) return true;
            var word = Bare(part);
            // only whole words: "--app=https://..." and file names for an editor stay allowed
            if (word.IndexOf(' ') < 0 && Regex.IsMatch(word.Substring(word.LastIndexOf('\\') + 1), @"^(cmd|powershell|pwsh|wscript|cscript|mshta|rundll32|regsvr32)(\.exe)?$", RegexOptions.IgnoreCase)) return true;
        }
        return false;
    }

    // Changing these asks first.
    public static bool Guarded(string page, string switches)
    {
        return Regex.IsMatch(page ?? "", "defender|security|firewall|developer|signin|remotedesktop|backup|recovery|network|proxy|vpn|accounts|yourinfo|encryption|findmydevice|optionalfeatures", RegexOptions.IgnoreCase)
            || Regex.IsMatch(switches ?? "", "protection|firewall|remote|developer|encrypt|sideload|password|sign.?in|defender|smartscreen|tamper|find my device", RegexOptions.IgnoreCase);
    }

    // The name a download is saved under: no folders, taken from the address if none is given.
    public static string FileName(string url, string name)
    {
        if (string.IsNullOrEmpty(name)) { Uri u; name = Uri.TryCreate(url, UriKind.Absolute, out u) ? Uri.UnescapeDataString(u.AbsolutePath) : ""; }
        name = name.Replace('/', '\\');
        name = name.Substring(name.LastIndexOf('\\') + 1);
        foreach (char c in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(c.ToString(), "");
        name = name.Trim(' ', '.');
        return name == "" ? "download" : name;
    }

    // Programs, installers and scripts.
    public static bool Runnable(string name)
    {
        return Regex.IsMatch(name, @"\.(exe|msi|msix|msixbundle|appx|appxbundle|com|scr|pif|lnk|reg|dll|cpl|msc|jar|bat|cmd|ps1|vbs|vbe|js|jse|wsf|hta)$", RegexOptions.IgnoreCase);
    }

    // A box whose Enter sends what is in it, going by its name.
    public static bool MessageBox(string described)
    {
        var box = Regex.Match(described ?? "", "^(edit|combobox|document|group) \"(.*?)\"");
        return box.Success && Messaging.IsMatch(box.Groups[2].Value);
    }

    // Only the control's kind and name count, not what is typed in it.
    public static bool Control(string described)
    {
        if (described == null) return false;
        int value = described.IndexOf(" [", StringComparison.Ordinal);
        if (value >= 0) described = described.Substring(0, value);
        if (described.StartsWith("edit ") || described.StartsWith("document ")) return false;
        return Words.IsMatch(described);
    }
    public static bool Command(string command) { return Commands.IsMatch(command ?? ""); }

    // On your own desktop, where the agent cannot reach it. No answer in 60 seconds counts as Deny.
    // The question on screen, so the phone viewer can show and answer it.
    public static volatile string Waiting = "";
    static Form waitingWindow;
    public static void Decide(bool allow)
    {
        var w = waitingWindow;
        try { if (w != null && w.IsHandleCreated) w.BeginInvoke(new Action(delegate { w.DialogResult = allow ? DialogResult.Yes : DialogResult.No; })); }
        catch (InvalidOperationException) { }
    }

    public static bool Ask(string what, int seconds = 60)
    {
        float scale; using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96;
        Func<int, int> px = delegate(int v) { return (int)(v * scale); };
        using (var ask = new Form { Text = "Box", FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, TopMost = true,
            StartPosition = FormStartPosition.CenterScreen, ClientSize = new Size(px(460), px(200)), BackColor = Theme.Gdi(Theme.Now.Back), ForeColor = Theme.Gdi(Theme.Now.Fore), Font = new Font("Segoe UI", 10) })
        {
            ask.Controls.Add(new Label { Text = "The agent wants to do this. Allow it?", Bounds = new Rectangle(px(20), px(16), px(420), px(26)), Font = new Font("Segoe UI", 12, FontStyle.Bold) });
            ask.Controls.Add(new Label { Text = what.Length > 300 ? what.Substring(0, 300) + "..." : what, Bounds = new Rectangle(px(20), px(50), px(420), px(90)), ForeColor = Theme.Gdi(Theme.Now.Dim) });
            var deny = new Button { Text = "Deny", DialogResult = DialogResult.No, Bounds = new Rectangle(px(230), px(150), px(100), px(34)), FlatStyle = FlatStyle.Flat };
            var allow = new Button { Text = "Allow", DialogResult = DialogResult.Yes, Bounds = new Rectangle(px(340), px(150), px(100), px(34)), FlatStyle = FlatStyle.Flat };
            ask.Controls.Add(deny); ask.Controls.Add(allow);
            ask.AcceptButton = deny; ask.CancelButton = deny;
            var late = new Timer { Interval = seconds * 1000 };
            late.Tick += delegate { ask.DialogResult = DialogResult.No; };
            late.Start();
            Waiting = what.Length > 300 ? what.Substring(0, 300) + "..." : what; waitingWindow = ask;
            try { return ask.ShowDialog() == DialogResult.Yes; }
            finally { late.Dispose(); Waiting = ""; waitingWindow = null; }
        }
    }
}

// Files handed to the agent ("in") and results handed back ("out"). In Public Documents so another account can reach them.
static class DropBox
{
    public static string Root { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments), "Box Drop"); } }
    public static string In { get { return Path.Combine(Root, "in"); } }
    public static string Out { get { return Path.Combine(Root, "out"); } }

    public static void Make() { Directory.CreateDirectory(In); Directory.CreateDirectory(Out); }

    public static int Add(IEnumerable<string> files)
    {
        Make();
        int copied = 0;
        foreach (string file in files)
            if (File.Exists(file)) { File.Copy(file, Path.Combine(In, Path.GetFileName(file)), true); copied++; }
        return copied;
    }

    public static string List()
    {
        Make();
        var said = new StringBuilder();
        foreach (var folder in new[] { In, Out })
        {
            said.Append(folder == In ? "Files from the user, in " : "Put results for the user in ").Append(folder).Append('\n');
            foreach (var file in new DirectoryInfo(folder).GetFiles()) said.Append("  ").Append(file.Name).Append("  (").Append(file.Length).Append(" bytes)\n");
        }
        return said.ToString();
    }
}

static class Recipes
{
    public static string Folder { get { return Path.Combine(Application.StartupPath, "recipes"); } }

    public static string Safe(string name)
    {
        var clean = Regex.Replace(name ?? "", @"[^\w \-]", "").Trim();
        return clean.Length > 60 ? clean.Substring(0, 60) : clean;
    }

    public static string Save(string name, string steps)
    {
        Directory.CreateDirectory(Folder);
        name = Safe(name) == "" ? "recipe " + DateTime.Now.ToString("yyyy-MM-dd HHmm") : Safe(name);
        File.WriteAllText(Path.Combine(Folder, name + ".txt"), steps);
        return name;
    }

    public static string List()
    {
        if (!Directory.Exists(Folder) || Directory.GetFiles(Folder, "*.txt").Length == 0) return "No recipes yet. The user records one with Teach in the Box title bar.";
        var names = new StringBuilder();
        foreach (var f in Directory.GetFiles(Folder, "*.txt")) names.Append(Path.GetFileNameWithoutExtension(f)).Append('\n');
        return names.ToString();
    }

    public static string Read(string name)
    {
        string file = Path.Combine(Folder, Safe(name) + ".txt");
        if (!File.Exists(file)) return "No recipe has that name.\n" + List();
        return "The user showed this once. Follow the intent and adapt to what you see; check each step rather than trusting positions.\n" + File.ReadAllText(file);
    }
}

// The replay timeline: every step from agent.log with the picture taken after it.
static class Timeline
{
    public class Step { public string Time, Text, Picture; public override string ToString() { return Time + "  " + Text; } }

    public static List<Step> Read(string folder)
    {
        var steps = new List<Step>();
        string log = Path.Combine(folder, "agent.log");
        if (!File.Exists(log)) return steps;
        var lines = File.ReadAllLines(log);
        for (int i = Math.Max(0, lines.Length - 3000); i < lines.Length; i++)
        {
            int space = lines[i].IndexOf(' ');
            if (space < 0) continue;
            string time = lines[i].Substring(0, space).Replace('T', ' '), text = lines[i].Substring(space + 1).Trim();
            if (text.StartsWith("picture: "))
            {
                if (steps.Count > 0) steps[steps.Count - 1].Picture = Path.Combine(folder, text.Substring(9));
            }
            else steps.Add(new Step { Time = time, Text = text });
        }
        return steps;
    }

    public static void Show(Wpf.Window owner)
    {
        var window = (Wpf.Window)System.Windows.Markup.XamlReader.Parse(Theme.Paint(@"
<Window xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
        Title='Box replay' Width='1100' Height='680' WindowStartupLocation='CenterScreen'
        Background='#000000' Foreground='#FFFFFF' FontFamily='Segoe UI Variable Text, Segoe UI' FontSize='13'>
  <DockPanel Margin='12'>
    <Slider x:Name='Scrub' DockPanel.Dock='Bottom' Margin='0,10,0,0' Minimum='0' IsSnapToTickEnabled='True' TickFrequency='1'/>
    <ListBox x:Name='Steps' DockPanel.Dock='Left' Width='360' Margin='0,0,12,0' Background='#0C0C0C' Foreground='#FFFFFF' BorderBrush='#333333'
             ScrollViewer.HorizontalScrollBarVisibility='Disabled'/>
    <Image x:Name='Picture'/>
  </DockPanel>
</Window>"));
        var list = (Controls.ListBox)window.FindName("Steps"); var slider = (Controls.Slider)window.FindName("Scrub"); var picture = (Controls.Image)window.FindName("Picture");
        var steps = Read(Application.StartupPath);
        foreach (var s in steps) list.Items.Add(s);
        slider.Maximum = Math.Max(0, steps.Count - 1);
        list.SelectionChanged += delegate
        {
            int at = list.SelectedIndex;
            if (at < 0) return;
            slider.Value = at;
            list.ScrollIntoView(list.SelectedItem);
            list.ToolTip = steps[at].Text;
            // The newest picture up to this step.
            picture.Source = null;
            for (int i = at; i >= 0 && picture.Source == null; i--)
                if (steps[i].Picture != null && File.Exists(steps[i].Picture))
                {
                    var image = new System.Windows.Media.Imaging.BitmapImage();
                    image.BeginInit();
                    image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    image.UriSource = new Uri(steps[i].Picture);
                    image.EndInit();
                    picture.Source = image;
                }
        };
        slider.ValueChanged += delegate { list.SelectedIndex = (int)slider.Value; };
        if (steps.Count > 0) list.SelectedIndex = steps.Count - 1;
        window.Owner = owner;
        window.Show();
        list.Focus();
    }
}
