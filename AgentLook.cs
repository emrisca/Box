// Efficiency: say what changed instead of sending a picture, and send smaller pictures when one is wanted.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using Message = System.Collections.Generic.Dictionary<string, object>;

static partial class Desk
{
    public class State
    {
        public Dictionary<long, string> Windows = new Dictionary<long, string>();
        public long Front;
        public string Focus = "";
        public Dictionary<long, string> Places = new Dictionary<long, string>();   // "minimized", "maximized" or empty, then the rectangle
        public Dictionary<long, Rectangle> Rects = new Dictionary<long, Rectangle>();
    }

    public static State Look()
    {
        var state = new State { Front = (long)GetForegroundWindow() };
        foreach (var w in Windows())
        {
            state.Windows[(long)w] = Title(w);
            state.Places[(long)w] = IsIconic(w) ? "minimized" : IsZoomed(w) ? "maximized" : "";
            state.Rects[(long)w] = Outer(w);
        }
        try { if (!Frozen(new IntPtr(state.Front))) state.Focus = Apart(delegate { return Describe(AutomationElement.FocusedElement); }); }
        catch (Exception) { }   // nothing has the focus, or it went away while we looked
        return state;
    }

    // "button "Save"" or "edit "Name" [what is in it]". Passwords are never read.
    static string Describe(AutomationElement e)
    {
        var keep = new CacheRequest();
        keep.Add(AutomationElement.NameProperty); keep.Add(AutomationElement.ControlTypeProperty); keep.Add(AutomationElement.IsPasswordProperty);
        keep.Add(AutomationElement.NativeWindowHandleProperty); keep.Add(AutomationElement.ClassNameProperty); keep.Add(ValuePattern.ValueProperty);
        e = e.GetUpdatedCache(keep);
        string kind = e.Cached.ControlType.ProgrammaticName.Replace("ControlType.", "").ToLowerInvariant();
        if (IsSecret(e)) return "password field";
        var value = e.GetCachedPropertyValue(ValuePattern.ValueProperty, true) as string;
        return kind + " \"" + Short(e.Cached.Name ?? "") + "\"" + (string.IsNullOrEmpty(value) ? "" : " [" + Short(value) + "]");
    }

    public static bool WindowsChanged(State before)
    {
        var now = Windows();
        if ((long)GetForegroundWindow() != before.Front || now.Count != before.Windows.Count) return true;
        foreach (var w in now) if (!before.Windows.ContainsKey((long)w)) return true;
        return false;
    }

    // Windows that are open now and were not when the agent was last answered.
    public static string Unseen(HashSet<long> known, State now)
    {
        var said = new StringBuilder();
        if (known != null) foreach (var w in now.Windows) if (!known.Contains(w.Key)) said.Append("\nAppeared since your last step: ").Append(w.Value).Append(" (id ").Append(w.Key).Append(')');
        return said.ToString();
    }

    public static Message Changes(State before, State after, double scale)
    {
        var said = new StringBuilder("Done.");
        var opened = new List<long>();
        foreach (var w in after.Windows) if (!before.Windows.ContainsKey(w.Key)) { opened.Add(w.Key); said.Append("\nOpened: ").Append(w.Value).Append(" (id ").Append(w.Key).Append(')'); }
        foreach (var w in before.Windows) if (!after.Windows.ContainsKey(w.Key)) said.Append("\nClosed: ").Append(w.Value);
        foreach (var w in after.Windows)
        {
            Rectangle was; if (!before.Rects.TryGetValue(w.Key, out was)) continue;
            Rectangle now = after.Rects[w.Key]; string place = after.Places[w.Key];
            bool changed = place != before.Places[w.Key];
            if (place == "minimized") { if (changed) said.Append("\nMinimized: ").Append(w.Value); continue; }
            if (changed || Math.Abs(now.X - was.X) > 4 || Math.Abs(now.Y - was.Y) > 4 || Math.Abs(now.Width - was.Width) > 4 || Math.Abs(now.Height - was.Height) > 4)
                said.Append(place == "maximized" ? "\nMaximized: " : "\nMoved: ").Append(w.Value).Append(" (id ").Append(w.Key).Append(") now at ").Append(Where(now, scale));
        }
        string name;
        if (before.Front != after.Front || (after.Windows.TryGetValue(after.Front, out name) && before.Windows.ContainsKey(after.Front) && before.Windows[after.Front] != name))
        { var front = Title(new IntPtr(after.Front)); if (front != "") said.Append("\nIn front: ").Append(front); }
        if (before.Focus != after.Focus && after.Focus != "" && after.Focus != "window \"\"") said.Append("\nFocus: ").Append(after.Focus);
        if (said.Length == 5) said.Append(" Windows and focus are as before, which is normal inside a page or a game; check with wait_for, read_picture or screenshot.");
        return new Message { { "ok", true }, { "text", said.ToString() } };
    }

    // What a click or key press is about to land on, for "Ask before risky steps".
    public static string At(Point? at, string id)
    {
        try
        {
            return Apart(delegate
            {
                Word word;
                if (spotted.TryGetValue(id, out word)) return "text \"" + word.Text + "\"";
                AutomationElement e;
                if (id != "" && refs.TryGetValue(id, out e)) return Describe(e);
                return Describe(at == null ? AutomationElement.FocusedElement : AutomationElement.FromPoint(new System.Windows.Point(at.Value.X, at.Value.Y)));
            });
        }
        catch (Exception) { return ""; }
    }

    // ------------------------------------------------------------ pictures
    static Bitmap last;   // the previous picture, to send only what changed

    static Message Png(Bitmap picture, string note)
    {
        using (var png = new MemoryStream())
        {
            picture.Save(png, ImageFormat.Png);
            return new Message { { "png", Convert.ToBase64String(png.ToArray()) }, { "width", picture.Width }, { "height", picture.Height }, { "text", note } };
        }
    }

    // Takes ownership of shot, which is the whole screen at screenshot size.
    public static Message Picture(Bitmap shot, Message m)
    {
        // A "quiet" picture is for the replay log: the agent has not seen it, so it is not what "changed" compares with.
        if (Agent.Text(m, "quiet") == "True")
            using (shot)
            {
                if (Agent.Text(m, "small") != "True") return Png(shot, "");
                using (var half = new Bitmap(shot, shot.Width / 2, shot.Height / 2)) return Png(half, "");
            }
        var previous = last;
        last = shot;
        try
        {
            var all = new Rectangle(0, 0, shot.Width, shot.Height);
            if (Agent.Text(m, "width") != "" && Agent.Text(m, "action") == "screenshot")
            {
                var area = Rectangle.Intersect(all, new Rectangle(Agent.Number(m, "x"), Agent.Number(m, "y"), Agent.Number(m, "width"), Agent.Number(m, "height")));
                if (area.Width < 1 || area.Height < 1) throw new ArgumentException("that area is outside the screen");
                using (var part = shot.Clone(area, shot.PixelFormat)) return Png(part, "Part of the screen: add " + area.X + "," + area.Y + " to positions in this picture.");
            }
            if (Agent.Text(m, "changed") == "True" && previous != null && previous.Size == shot.Size)
            {
                var area = Difference(previous, shot);
                if (area.IsEmpty) return new Message { { "ok", true }, { "text", "Nothing on screen has changed since the last picture." } };
                using (var part = shot.Clone(area, shot.PixelFormat)) return Png(part, "Only what changed: add " + area.X + "," + area.Y + " to positions in this picture.");
            }
            if (Agent.Text(m, "small") == "True")
                using (var half = new Bitmap(shot, shot.Width / 2, shot.Height / 2)) return Png(half, "Half size: double positions from this picture before using them.");
            return Png(shot, "");
        }
        finally { if (previous != null) previous.Dispose(); }
    }

    // The smallest rectangle of 16 pixel blocks holding every difference.
    public static Rectangle Difference(Bitmap a, Bitmap b)
    {
        var all = new Rectangle(0, 0, a.Width, a.Height);
        var one = a.LockBits(all, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var two = b.LockBits(all, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var found = Rectangle.Empty;
        var x1 = new int[a.Width]; var x2 = new int[a.Width];
        for (int y = 0; y < a.Height; y++)
        {
            Marshal.Copy(new IntPtr(one.Scan0.ToInt64() + (long)y * one.Stride), x1, 0, a.Width);
            Marshal.Copy(new IntPtr(two.Scan0.ToInt64() + (long)y * two.Stride), x2, 0, a.Width);
            for (int x = 0; x < a.Width; x++)
                if (x1[x] != x2[x])
                {
                    var block = new Rectangle(x / 16 * 16, y / 16 * 16, 16, 16);
                    found = found.IsEmpty ? block : Rectangle.Union(found, block);
                    x = x / 16 * 16 + 15;
                }
        }
        a.UnlockBits(one); b.UnlockBits(two);
        return Rectangle.Intersect(all, found);
    }
}
