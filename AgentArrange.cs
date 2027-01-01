// Arranging windows: the agent's pointer picks each one up by its title bar and drags it into its place.
// Also what to say when "open" shows nothing.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Message = System.Collections.Generic.Dictionary<string, object>;

static partial class Desk
{
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] static extern int DwmFrame(IntPtr window, int which, out RECT rect, int size);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int WindowStyle(IntPtr window, int which);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr window);

    // The cells of a layout, filling area, left to right and top to bottom.
    public static List<Rectangle> Cells(Rectangle area, int count, string layout)
    {
        int columns;
        if (layout == "columns" || layout == "left-right") columns = count;
        else if (layout == "rows" || layout == "top-bottom") columns = 1;
        else if (layout == "" || layout == "grid") columns = (int)Math.Ceiling(Math.Sqrt(count));
        else throw new ArgumentException("layout must be grid, columns or rows");
        int rows = (count + columns - 1) / columns;
        var cells = new List<Rectangle>();
        for (int i = 0; i < count; i++)
        {
            int column = i % columns, row = i / columns;
            int left = area.X + area.Width * column / columns, right = area.X + area.Width * (column + 1) / columns;
            int top = area.Y + area.Height * row / rows, bottom = area.Y + area.Height * (row + 1) / rows;
            cells.Add(Rectangle.FromLTRB(left, top, right, bottom));
        }
        return cells;
    }

    // An id from list_windows, or part of a title.
    static IntPtr Find(string wanted)
    {
        long id;
        if (long.TryParse(wanted, out id) && IsWindow(new IntPtr(id))) return new IntPtr(id);
        foreach (var w in Windows()) if (Title(w).IndexOf(wanted, StringComparison.OrdinalIgnoreCase) >= 0) return w;
        throw new ArgumentException("no window called \"" + wanted + "\"; use list_windows");
    }

    static Rectangle Outer(IntPtr w) { RECT r; GetWindowRect(w, out r); return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom); }

    // What you see of a window: without the invisible resize border around it.
    static Rectangle Seen(IntPtr w)
    {
        RECT r;
        return DwmFrame(w, 9, out r, Marshal.SizeOf(typeof(RECT))) == 0 && r.Right > r.Left ? Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom) : Outer(w);
    }

    public static Message Arrange(Message m, double scale)
    {
        object given;
        var list = m.TryGetValue("windows", out given) ? given as System.Collections.IEnumerable : null;
        if (list == null || given is string) throw new ArgumentException("windows must be a list of ids or titles");
        var found = new List<IntPtr>();
        foreach (object item in list) { var w = Find("" + item); if (!found.Contains(w)) found.Add(w); }
        if (found.Count == 0 || found.Count > 9) throw new ArgumentException("give one to nine windows");
        var cells = Cells(Screen.GetWorkingArea(Agent.Desktop_()), found.Count, Agent.Text(m, "layout"));
        var said = new StringBuilder("Arranged, in screenshot pixels:");
        bool tooBig = false;
        for (int i = 0; i < found.Count; i++)
        {
            var w = found[i];
            if (IsIconic(w) || IsZoomed(w)) ShowWindow(w, 9);
            Front(w);
            Thread.Sleep(200);   // restoring is animated
            var outer = Outer(w); var seen = Seen(w);
            var grab = new Point(seen.X + Math.Min(seen.Width / 2, 240), seen.Y + 14);
            var to = new Rectangle(cells[i].X + (outer.X - seen.X), cells[i].Y + (outer.Y - seen.Y),
                cells[i].Width + (outer.Width - seen.Width), cells[i].Height + (outer.Height - seen.Height));
            var drop = new Point(grab.X + to.X - outer.X, grab.Y + to.Y - outer.Y);
            string caption = Agent.Text(m, "note") != "" ? Agent.Text(m, "note") : "Moving " + Short(Title(w));
            Pointer.Glide(grab, caption, Rectangle.Empty);
            // Carry it: the window follows the pointer, then takes its size where it lands.
            Pointer.Glide(drop, caption, Rectangle.Empty, delegate(Point at)
            {
                SetWindowPos(w, IntPtr.Zero, outer.X + at.X - grab.X, outer.Y + at.Y - grab.Y, 0, 0, 0x15);
            });
            SetWindowPos(w, IntPtr.Zero, to.X, to.Y, to.Width, to.Height, 0x14);
            Pointer.Clicked();
            Thread.Sleep(150);
            var now = Seen(w);
            said.Append('\n').Append(Title(w)).Append(": ").Append(Where(now, scale));
            if (now.Width > cells[i].Width + 8 || now.Height > cells[i].Height + 8)
            {
                tooBig = true;
                said.Append(" (would not shrink to ").Append((int)(cells[i].Width * scale)).Append('x').Append((int)(cells[i].Height * scale)).Append(", so it overlaps)");
            }
        }
        if (tooBig) said.Append("\nFor more room use resize_desktop, if the user allows it, or fewer windows.");
        return new Message { { "ok", true }, { "text", said.ToString() } };
    }

    static string Where(Rectangle r, double scale) { return (int)(r.X * scale) + "," + (int)(r.Y * scale) + "," + (int)(r.Width * scale) + "," + (int)(r.Height * scale); }

    static void Front(IntPtr w)
    {
        keybd_event(0xE8, 0, 0, IntPtr.Zero); keybd_event(0xE8, 0, 2, IntPtr.Zero);   // an unused key: lets a background program move the focus
        SetForegroundWindow(w);
    }

    // A window worth mentioning: not a toast, tool palette or other small helper window.
    static bool Real(IntPtr w)
    {
        var r = Outer(w);
        return IsIconic(w) || ((WindowStyle(w, -20) & (0x80 | 0x08000000)) == 0 && r.Width >= 120 && r.Height >= 90);
    }

    static bool Runs(IntPtr window, string target)
    {
        if (!target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return false;
        int id; GetWindowThreadProcessId(window, out id);
        try { using (var p = Process.GetProcessById(id)) return p.ProcessName.Equals(Path.GetFileNameWithoutExtension(target), StringComparison.OrdinalIgnoreCase); }
        catch (ArgumentException) { return false; }
    }

    // After "open": wait a little for a window, and if none came say why that might be.
    public static string Opened(State before, string target)
    {
        var clock = Stopwatch.StartNew();
        do
        {
            // A helper in the background may not take the focus for granted, so a new window is brought forward.
            foreach (var w in Windows()) if (!before.Windows.ContainsKey((long)w) && Real(w)) { if (GetForegroundWindow() != w) Front(w); return null; }
            var front = GetForegroundWindow();
            string was;
            if (front != IntPtr.Zero && ((long)front != before.Front || (before.Windows.TryGetValue((long)front, out was) && was != Title(front)))) return null;
            // Already open before we asked: starting it again changes nothing, so say which window it is.
            if (clock.Elapsed.TotalSeconds > 2)
                foreach (var w in Windows())
                    if (Real(w) && Runs(w, target)) { Front(w); return "It is already open: " + Title(w) + " (id " + (long)w + ")."; }
            Thread.Sleep(400);
        }
        while (clock.Elapsed.TotalSeconds < 7);
        var said = "No window appeared in 7 seconds.";
        string program = "";
        try { if (target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) program = Path.GetFileNameWithoutExtension(target); }
        catch (ArgumentException) { }
        if (program == "") return said + " It may still be loading; use wait_for.";
        int here = Process.GetCurrentProcess().SessionId;
        bool inside = false, outside = false;
        foreach (var p in Process.GetProcessesByName(program)) using (p) { if (p.SessionId == here) inside = true; else outside = true; }
        if (inside) return said + " " + program + " is running in Box without a window: it may be in the tray, or still loading.";
        if (outside) return said + " " + program + " is already running on the user's own desktop, outside Box, and may run only once per PC. Use its web version, or ask the user to close it there.";
        return said + " " + program + " is not running in Box; it may have closed at once or failed to start.";
    }
}
