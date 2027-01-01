// What the helper inside Box can do beyond the mouse and keyboard: read the screen as named controls, wait for
// things, manage windows, and (when you allow it) run commands and read or write files.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;
using Message = System.Collections.Generic.Dictionary<string, object>;

static partial class Desk
{
    delegate bool EachWindow(IntPtr window, IntPtr extra);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern bool EnumWindows(EachWindow each, IntPtr extra);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder text, int most);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string kind, string title);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out RECT rect);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int w, int h, int flags);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, int message, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr window, out int process);
    [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, int flags, IntPtr extra);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window, int which, out int value, int size);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder text, int most);

    // SmartScreen and the like: a framed box on top of everything, with no title to list it by.
    static bool Untitled(IntPtr window)
    {
        var kind = new StringBuilder(40); GetClassName(window, kind, kind.Capacity);
        RECT r; GetWindowRect(window, out r);
        return kind.ToString() == "ApplicationFrameWindow" && (WindowStyle(window, -20) & 0x8) != 0 && r.Right - r.Left >= 300 && r.Bottom - r.Top >= 200;
    }

    static string Title(IntPtr window)
    {
        var text = new StringBuilder(300); GetWindowText(window, text, text.Capacity);
        if (text.Length > 0 || window == IntPtr.Zero || !Untitled(window)) return text.ToString();
        return "Windows dialog with no title, such as SmartScreen (take a screenshot)";
    }

    public static string TitleOf(IntPtr window) { return Title(window); }

    public static string FrontTitle() { return Title(GetForegroundWindow()); }

    // ------------------------------------------------------------ windows
    static List<IntPtr> Windows()
    {
        var found = new List<IntPtr>();
        EnumWindows(delegate(IntPtr w, IntPtr extra)
        {
            int hidden;
            if (IsWindowVisible(w) && Title(w) != "" && Title(w) != "Program Manager" && (DwmGetWindowAttribute(w, 14, out hidden, 4) != 0 || hidden == 0)) found.Add(w);
            return true;
        }, IntPtr.Zero);
        return found;
    }

    public static Message List(double scale)
    {
        var lines = new StringBuilder("id | program | title | x,y,width,height in screenshot pixels\n");
        var front = GetForegroundWindow();
        foreach (var w in Windows())
        {
            if (!Real(w)) continue;   // tooltips and other helper windows
            int id; GetWindowThreadProcessId(w, out id);
            string program = "?";
            try { program = Process.GetProcessById(id).ProcessName; } catch (ArgumentException) { }
            RECT r; GetWindowRect(w, out r);
            lines.Append((long)w).Append(" | ").Append(program).Append(" | ").Append(Title(w)).Append(" | ")
                .Append(IsIconic(w) ? "minimized" : (int)(r.Left * scale) + "," + (int)(r.Top * scale) + "," + (int)((r.Right - r.Left) * scale) + "," + (int)((r.Bottom - r.Top) * scale))
                .Append(w == front ? " (in front)" : "").Append(IsHungAppWindow(w) ? " (not responding)" : "").Append('\n');
        }
        return new Message { { "ok", true }, { "text", lines.ToString() } };
    }

    public static void Window(Message m, double scale)
    {
        var w = new IntPtr(long.Parse(Agent.Text(m, "id")));
        if (!IsWindow(w)) throw new ArgumentException("no window has that id; use list_windows");
        string what = Agent.Text(m, "do");
        if (what == "focus")
        {
            if (IsIconic(w)) ShowWindow(w, 9);
            keybd_event(0xE8, 0, 0, IntPtr.Zero); keybd_event(0xE8, 0, 2, IntPtr.Zero);   // an unused key: lets a background program move the focus
            SetForegroundWindow(w);
        }
        else if (what == "close") PostMessage(w, 0x10, IntPtr.Zero, IntPtr.Zero);
        else if (what == "minimize") ShowWindow(w, 6);
        else if (what == "maximize") ShowWindow(w, 3);
        else if (what == "restore") ShowWindow(w, 9);
        else if (what == "move")
            SetWindowPos(w, IntPtr.Zero, (int)(Agent.Number(m, "x") / scale), (int)(Agent.Number(m, "y") / scale),
                (int)(Agent.Number(m, "width") / scale), (int)(Agent.Number(m, "height") / scale), 0x14);
        else throw new ArgumentException("do must be focus, close, minimize, maximize, restore, move or end");
    }

    // ------------------------------------------------------------ the screen as controls
    static readonly Dictionary<string, AutomationElement> refs = new Dictionary<string, AutomationElement>();
    // A control keeps its ref for as long as it exists, and a ref is never given to another control, so an old
    // one can fail but cannot click the wrong thing.
    static readonly Dictionary<string, string> known = new Dictionary<string, string>();
    static int made;
    static readonly Dictionary<string, string> listed = new Dictionary<string, string>();   // what each ref was when it was listed

    static string Ref(AutomationElement e)
    {
        string who = string.Join(".", Array.ConvertAll(e.GetRuntimeId(), n => n.ToString())), id;
        if (!known.TryGetValue(who, out id))
        {
            if (known.Count > 5000) { known.Clear(); refs.Clear(); }
            known[who] = id = "e" + (++made);
        }
        refs[id] = e;
        listed[id] = e.Cached.ControlType.Id + "|" + (IsSecret(e) ? "" : e.Cached.Name);
        return id;
    }

    // Window furniture that every window has and that nobody needs listed: scroll bar parts and the system menu.
    static bool Clutter(ControlType kind, string name)
    {
        return kind == ControlType.Thumb || kind == ControlType.TitleBar || (kind == ControlType.MenuBar && name == "System Menu Bar")
            || (kind == ControlType.MenuItem && name == "System") || name.StartsWith("Back by ") || name.StartsWith("Forward by ");
    }

    // UI Automation wants a thread of its own that does not own windows.
    static T Apart<T>(Func<T> work)
    {
        T result = default(T); Exception failed = null;
        var thread = new Thread(delegate() { try { result = work(); } catch (Exception e) { failed = e; } }) { IsBackground = true };
        thread.Start();
        // A frozen program never answers these questions; do not freeze with it.
        if (!thread.Join(8000)) throw new Exception("that program did not answer; it may be frozen (window with do: end ends it)");
        if (failed != null) throw new Exception(failed.Message);
        return result;
    }

    // The window being worked in: the one in front, unless that is a leftover with nothing to it (no title, or not
    // a real window), and then the topmost real one.
    static IntPtr Working()
    {
        var front = GetForegroundWindow();
        if (front != IntPtr.Zero && Title(front) != "" && Title(front) != "Program Manager" && Real(front)) return front;
        foreach (var w in Windows()) if (Real(w) && !IsIconic(w)) return w;
        return front;
    }

    static IntPtr Target(string window)
    {
        if (window == "taskbar") return FindWindow("Shell_TrayWnd", null);
        if (window == "desktop") return FindWindow("Progman", null);
        if (window == "") return Working();
        return Find(window);   // an id from list_windows, or part of a title
    }

    // keepRefs: false only looks, so that refs from an earlier read_screen stay good.
    public static Message Read(string window, string find, double scale, bool keepRefs = true)
    {
        IntPtr handle = Target(window);
        if (handle == IntPtr.Zero) throw new Exception("no window is in front; pass window (an id from list_windows, taskbar or desktop)");
        NotFrozen(handle);
        return Apart(delegate
        {
            var keep = new CacheRequest { AutomationElementMode = AutomationElementMode.Full };
            keep.Add(AutomationElement.NameProperty); keep.Add(AutomationElement.ControlTypeProperty); keep.Add(AutomationElement.BoundingRectangleProperty);
            keep.Add(AutomationElement.IsPasswordProperty); keep.Add(AutomationElement.NativeWindowHandleProperty); keep.Add(AutomationElement.ClassNameProperty); keep.Add(AutomationElement.IsEnabledProperty); keep.Add(ValuePattern.ValueProperty);
            keep.Add(TogglePattern.ToggleStateProperty); keep.Add(SelectionItemPattern.IsSelectedProperty);
            keep.Add(ExpandCollapsePattern.ExpandCollapseStateProperty); keep.Add(AutomationElement.HasKeyboardFocusProperty);
            keep.Add(RangeValuePattern.ValueProperty); keep.Add(RangeValuePattern.MaximumProperty);
            AutomationElementCollection all;
            using (keep.Activate())
                all = AutomationElement.FromHandle(handle).FindAll(TreeScope.Descendants,
                    new AndCondition(Automation.ControlViewCondition, new PropertyCondition(AutomationElement.IsOffscreenProperty, false)));
            var lines = new StringBuilder("Window: " + Title(handle) + "\nref kind \"name\" [value] @ centre\n");
            int count = 0;
            var spots = new HashSet<string>();
            foreach (AutomationElement e in all)
            {
                var box = e.Cached.BoundingRectangle;
                if (box.IsEmpty || box.Width < 1 || box.Height < 1) continue;
                string name = e.Cached.Name ?? "", value = "";
                bool secret = IsSecret(e);   // never read passwords
                object held = secret ? null : e.GetCachedPropertyValue(ValuePattern.ValueProperty, true);
                if (secret) name = "password field";   // some programs report the typed text as the name
                if (held is string) value = (string)held;
                var kind = e.Cached.ControlType;   // empty fields are listed too, so they can be clicked
                if (name == "" && value == "" && kind != ControlType.Edit && kind != ControlType.ComboBox && kind != ControlType.Document) continue;
                if (find != "" && (name + " " + value).IndexOf(find, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (Clutter(kind, name)) continue;
                // Apps often report a label again at the same spot as its button or link: list it once.
                string spot = name + "@" + (int)((box.X + box.Width / 2) / 6) + "," + (int)((box.Y + box.Height / 2) / 6);
                if (name != "" && value == "" && (kind == ControlType.Text || kind == ControlType.Group || kind == ControlType.Image) && spots.Contains(spot)) continue;
                spots.Add(spot);
                count++;
                string id;
                try { id = keepRefs ? Ref(e) : "-"; }
                catch (ElementNotAvailableException) { continue; }
                lines.Append(id).Append(' ').Append(e.Cached.ControlType.ProgrammaticName.Replace("ControlType.", "").ToLowerInvariant())
                    .Append(" \"").Append(Short(name)).Append('"').Append(value == "" || value == name ? "" : " [" + Short(value) + "]")
                    .Append(Switched(e))
                    .Append(e.Cached.IsEnabled ? "" : " (disabled)")
                    .Append(" @ ").Append((int)((box.X + box.Width / 2) * scale)).Append(',').Append((int)((box.Y + box.Height / 2) * scale)).Append('\n');
                if (count == 250) { lines.Append("(more not shown; pass find to narrow it)\n"); break; }
            }
            if (count == 0) lines.Append("Nothing readable here. Use screenshot.\n");
            return new Message { { "ok", true }, { "text", lines.ToString() } };
        });
    }

    // Whether a switch or checkbox is on, or a choice is selected.
    static string Switched(AutomationElement e)
    {
        var said = "";
        if (e.Cached.HasKeyboardFocus) said += " (focused)";
        object open = e.GetCachedPropertyValue(ExpandCollapsePattern.ExpandCollapseStateProperty, true);
        if (open is ExpandCollapseState && (ExpandCollapseState)open != ExpandCollapseState.LeafNode)
            said += (ExpandCollapseState)open == ExpandCollapseState.Collapsed ? " (collapsed)" : " (expanded)";
        object level = e.GetCachedPropertyValue(RangeValuePattern.ValueProperty, true), most = e.GetCachedPropertyValue(RangeValuePattern.MaximumProperty, true);
        if (level is double && most is double && e.Cached.ControlType != ControlType.ScrollBar) said += " (" + Math.Round((double)level) + " of " + Math.Round((double)most) + ")";
        object on = e.GetCachedPropertyValue(TogglePattern.ToggleStateProperty, true);
        if (on is ToggleState) return said + ((ToggleState)on == ToggleState.On ? " (on)" : (ToggleState)on == ToggleState.Off ? " (off)" : " (mixed)");
        object picked = e.GetCachedPropertyValue(SelectionItemPattern.IsSelectedProperty, true);
        return said + (picked is bool && (bool)picked ? " (selected)" : "");
    }

    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr w, IntPtr l);

    // Older programs do not tell UI Automation that a box holds a password, so the box itself is asked too.
    static bool IsSecret(AutomationElement e)
    {
        if (e.Cached.IsPassword) return true;
        int window = e.Cached.NativeWindowHandle;
        return window != 0 && (e.Cached.ClassName ?? "").IndexOf("edit", StringComparison.OrdinalIgnoreCase) >= 0
            && SendMessage(new IntPtr(window), 0xD2, IntPtr.Zero, IntPtr.Zero) != IntPtr.Zero;
    }

    static string Short(string text) { text = text.Replace('\r', ' ').Replace('\n', ' '); return text.Length > 100 ? text.Substring(0, 100) + "..." : text; }

    public static string Name(string id)
    {
        Word word;
        if (spotted.TryGetValue(id, out word)) return word.Text;
        AutomationElement e;
        try { return refs.TryGetValue(id, out e) ? Apart(delegate { return Short(e.Current.Name ?? ""); }) : ""; }
        catch (Exception) { return ""; }
    }

    public static Rectangle Bounds(string id)
    {
        Word word;
        if (spotted.TryGetValue(id, out word)) return word.Box;
        AutomationElement e;
        try
        {
            return !refs.TryGetValue(id, out e) ? Rectangle.Empty : Apart(delegate
            {
                var box = e.Current.BoundingRectangle;
                return box.IsEmpty ? Rectangle.Empty : new Rectangle((int)box.X, (int)box.Y, (int)box.Width, (int)box.Height);
            });
        }
        catch (Exception) { return Rectangle.Empty; }
    }

    // Where a control from read_screen is now.
    public static Point Centre(string id)
    {
        Word word;
        if (spotted.TryGetValue(id, out word)) return new Point(word.Box.X + word.Box.Width / 2, word.Box.Y + word.Box.Height / 2);
        AutomationElement e;
        if (!refs.TryGetValue(id, out e)) throw new ArgumentException("unknown ref; call read_screen again");
        return Apart(delegate
        {
            var box = e.Current.BoundingRectangle;
            if (box.IsEmpty || e.Current.IsOffscreen) throw new Exception("that control is not on screen any more; call read_screen again");
            // Long lists reuse one control for another row: do not click what has become something else.
            string was;
            var now = e.Current;
            if (listed.TryGetValue(id, out was) && !was.EndsWith("|") && was != now.ControlType.Id + "|" + now.Name)
                throw new Exception("that control has changed to \"" + Short(now.Name) + "\"; call read_screen again");
            return new Point((int)(box.X + box.Width / 2), (int)(box.Y + box.Height / 2));
        });
    }

    // ------------------------------------------------------------ waiting
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc, int mode);
    [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr to, int x, int y, int w, int h, IntPtr from, int fx, int fy, int fw, int fh, int rop);
    static byte[] Glance()
    {
        var screen = Agent.Desktop_();
        using (var small = new Bitmap(96, 54))
        {
            // Shrunk while it is copied, layered windows (0x40000000) included: far cheaper than a full copy.
            using (var g = Graphics.FromImage(small))
            {
                IntPtr to = g.GetHdc(), from = GetDC(IntPtr.Zero);
                SetStretchBltMode(to, 3);
                StretchBlt(to, 0, 0, 96, 54, from, 0, 0, screen.Width, screen.Height, 0x40CC0020);
                ReleaseDC(IntPtr.Zero, from); g.ReleaseHdc(to);
            }
            var seen = new byte[96 * 54];
            for (int y = 0; y < 54; y++) for (int x = 0; x < 96; x++) seen[y * 96 + x] = small.GetPixel(x, y).G;
            return seen;
        }
    }

    // Until the picture stops changing, three seconds at most (videos and games never stop).
    public static void Settle() { Settle(2, 2500); }

    // Until this many looks in a row show no change, or the time is up.
    public static void Settle(int needed, int milliseconds) { Settle(needed, milliseconds, null); }

    // quiet is called the first time the screen holds still, with false again if it moves after that.
    public static void Settle(int needed, int milliseconds, Action<bool> still)
    {
        var clock = Stopwatch.StartNew();
        Thread.Sleep(45);
        var last = Glance();
        int quiet = 0;
        while (clock.ElapsedMilliseconds < milliseconds)
        {
            Thread.Sleep(40);
            var now = Glance(); int changed = 0;
            var screen = Agent.Desktop_(); var ripple = Pointer.Rippling;   // our own animation is not the program's
            for (int i = 0; i < now.Length; i++)
                if (Math.Abs(now[i] - last[i]) > 12 && !ripple.Contains(i % 96 * screen.Width / 96, i / 96 * screen.Height / 54)) changed++;
            quiet = changed < 3 ? quiet + 1 : 0;
            if (still != null) still(changed < 3);
            if (quiet >= needed) return;
            last = now;
        }
    }

    // Is it there now? Null when the screen could not be read, which is not the same as gone.
    static bool? There(string title, string text)
    {
        bool failed = false;
        foreach (var w in Windows())
        {
            if (Title(w).IndexOf(title, StringComparison.OrdinalIgnoreCase) < 0 || (text != "" && title == "" && w != GetForegroundWindow())) continue;
            if (text == "") return true;
            try { if (!((string)Read(((long)w).ToString(), text, 1, false)["text"]).Contains("Nothing readable here")) return true; }
            catch (Exception) { failed = true; }   // the window changed while it was being read
        }
        return failed ? (bool?)null : false;
    }

    public static void WaitFor(string title, string text, int seconds, bool gone = false)
    {
        if (gone)
        {
            if (title == "" && text == "") throw new ArgumentException("gone needs window or text");
            for (var since = Stopwatch.StartNew(); since.Elapsed.TotalSeconds < seconds; Thread.Sleep(300))
                if (There(title, text) == false) return;
            throw new Exception("it is still there after " + seconds + " seconds");
        }
        if (title == "" && text == "") { Thread.Sleep(seconds * 1000); return; }
        var clock = Stopwatch.StartNew();
        do
        {
            if (text == "")
            {
                foreach (var w in Windows()) if (Title(w).IndexOf(title, StringComparison.OrdinalIgnoreCase) >= 0) return;
            }
            else
            {
                foreach (var w in Windows())
                {
                    if (Title(w).IndexOf(title, StringComparison.OrdinalIgnoreCase) < 0 || (title == "" && w != Working())) continue;
                    try { if (((string)Read(((long)w).ToString(), text, 1, false)["text"]).Contains("Nothing readable here") == false) return; }
                    catch (Exception) { }   // the window changed while it was being read
                }
            }
            Thread.Sleep(500);
        }
        while (clock.Elapsed.TotalSeconds < seconds);
        var looked = Working();
        throw new Exception("it did not appear within " + seconds + " seconds" + (title == "" && text != "" ? "; looked for a control in \"" + Title(looked) + "\" (words that are only pixels need seen)" : ""));
    }

    // ------------------------------------------------------------ commands and files
    public static Message Run(Message m, int seconds)
    {
        if (Agent.Text(m, "job") != "") return new Message { { "ok", true }, { "text", Check(Agent.Number(m, "job"), Agent.Text(m, "stop") == "True") } };
        string command = Agent.Text(m, "command");
        bool cmd = Agent.Text(m, "shell") == "cmd";
        var start = new ProcessStartInfo(cmd ? "cmd.exe" : "powershell.exe", cmd ? "/d /s /c \"" + command + "\""
            : "-NoProfile -NonInteractive -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(
                "$ProgressPreference='SilentlyContinue'; [Console]::OutputEncoding=[Text.Encoding]::UTF8; " + command)))
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
          WorkingDirectory = Agent.Text(m, "folder") != "" ? Agent.Text(m, "folder") : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) };
        if (!cmd) { start.StandardOutputEncoding = Encoding.UTF8; start.StandardErrorEncoding = Encoding.UTF8; }
        if (Agent.Text(m, "background") == "True") return new Message { { "ok", true }, { "text", Start(start) } };
        var said = new StringBuilder();
        DataReceivedEventHandler take = delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) lock (said) if (said.Length < 200000) said.AppendLine(e.Data); };
        using (var p = new Process { StartInfo = start })
        {
            p.OutputDataReceived += take; p.ErrorDataReceived += take;
            p.Start(); p.StandardInput.Close(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
            bool ended = p.WaitForExit(seconds * 1000);
            if (!ended)
                using (var kill = Process.Start(new ProcessStartInfo("taskkill.exe", "/t /f /pid " + p.Id) { UseShellExecute = false, CreateNoWindow = true })) kill.WaitForExit(5000);
            Thread.Sleep(200);   // the last lines; a program it left running may hold the pipes open, so do not wait for them to close
            string text;
            lock (said) text = said.ToString();
            if (text.Length > 20000) text = text.Substring(0, 5000) + "\n...\n" + text.Substring(text.Length - 15000);
            return new Message { { "ok", true }, { "text", (ended ? "exit code " + p.ExitCode : "stopped after " + seconds + " seconds") + "\n" + text } };
        }
    }

    public static Message ReadFile(string path, int offset)
    {
        string text = File.ReadAllText(Environment.ExpandEnvironmentVariables(path));
        offset = Math.Max(0, Math.Min(offset, text.Length));
        int take = Math.Min(30000, text.Length - offset);
        return new Message { { "ok", true }, { "text", text.Substring(offset, take)
            + (offset + take < text.Length ? "\n(" + (text.Length - offset - take) + " more characters; pass offset " + (offset + take) + ")" : "") } };
    }

    public static void WriteFile(string path, string content, bool append)
    {
        path = Environment.ExpandEnvironmentVariables(path);
        if (append) File.AppendAllText(path, content); else File.WriteAllText(path, content);
    }
}
