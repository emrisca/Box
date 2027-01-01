// Reading a whole page, handing a result back, and saying "done" with a chime on your desktop.
using System;
using System.Collections.Generic;
using System.IO;
using System.Media;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Automation;
using System.Windows.Forms;
using Message = System.Collections.Generic.Dictionary<string, object>;

static partial class Desk
{
    const int Page = 30000;

    // All the text of the page or document in a window, including what is scrolled out of sight.
    public static Message ReadText(string window, string find, int offset, bool links)
    {
        IntPtr handle = Target(window);
        if (handle == IntPtr.Zero) throw new Exception("no window is in front; pass window (an id from list_windows)");
        return Apart(delegate
        {
            var root = AutomationElement.FromHandle(handle);
            var said = new StringBuilder("Window: " + Title(handle) + " (id " + (long)handle + ")\n");
            if (links)
            {
                var keep = new CacheRequest();
                keep.Add(AutomationElement.NameProperty); keep.Add(ValuePattern.ValueProperty);
                AutomationElementCollection all;
                using (keep.Activate())
                    all = root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Hyperlink));
                var seen = new HashSet<string>();
                foreach (AutomationElement e in all)
                {
                    string name = Short(e.Cached.Name ?? ""), url = e.GetCachedPropertyValue(ValuePattern.ValueProperty, true) as string ?? "";
                    if (url == "" || (find != "" && (name + " " + url).IndexOf(find, StringComparison.OrdinalIgnoreCase) < 0) || !seen.Add(name + url)) continue;
                    said.Append(name).Append("  ").Append(url).Append('\n');
                    if (seen.Count == 150) { said.Append("(more links; narrow it with find)\n"); break; }
                }
                if (seen.Count == 0) said.Append("No links found.\n");
                return new Message { { "ok", true }, { "text", said.ToString() } };
            }
            // A browser keeps the pages of its other tabs around too: only what is on screen counts, if anything is.
            string text = "", page = ""; bool showing = false;
            foreach (AutomationElement e in root.FindAll(TreeScope.Subtree, new PropertyCondition(AutomationElement.IsTextPatternAvailableProperty, true)))
            {
                var kind = e.Current.ControlType;
                if (kind != ControlType.Document && kind != ControlType.Edit) continue;
                if (IsPasswordBox(e)) continue;
                bool visible = !e.Current.IsOffscreen && !e.Current.BoundingRectangle.IsEmpty;
                if (showing && !visible) continue;
                var found = ((TextPattern)e.GetCurrentPattern(TextPattern.Pattern)).DocumentRange.GetText(600000);
                if (found.Length == 0) continue;
                if ((visible && !showing) || found.Length > text.Length) { text = found; page = kind == ControlType.Document ? Short(e.Current.Name ?? "") : ""; showing = visible; }
            }
            if (page != "") said.Append("Page: ").Append(page).Append('\n');
            if (text == "") return new Message { { "ok", true }, { "text", said + "No document text here. Use read_screen or screenshot." } };
            // Icons come through as placeholder characters, and rows of them as bare separators.
            text = Regex.Replace(text.Replace("\uFFFC", "").Replace("\u200B", "").Replace("\u2060", "").Replace("\r\n", "\n"), "^[ \t/#\u2022]*(\n|$)", "", RegexOptions.Multiline);
            if (find != "") text = Lines(text, find);
            offset = Math.Max(0, Math.Min(offset, text.Length));
            int take = Math.Min(Page, text.Length - offset);
            said.Append(text, offset, take);
            if (offset + take < text.Length) said.Append("\n(" + (text.Length - offset - take) + " more characters; pass offset " + (offset + take) + ")");
            return new Message { { "ok", true }, { "text", said.ToString() } };
        });
    }

    static bool IsPasswordBox(AutomationElement e)
    {
        var keep = new CacheRequest();
        keep.Add(AutomationElement.IsPasswordProperty); keep.Add(AutomationElement.NativeWindowHandleProperty); keep.Add(AutomationElement.ClassNameProperty);
        return IsSecret(e.GetUpdatedCache(keep));
    }

    // A paragraph is one line however long it is: keep only the parts around what was looked for.
    public static string Snippet(string line, string[] wanted)
    {
        if (line.Length <= 300) return line;
        var kept = new StringBuilder();
        int end = 0, parts = 0;
        while (parts < 4)
        {
            int at = -1;
            foreach (var w in wanted) { int i = line.IndexOf(w.Trim(), end, StringComparison.OrdinalIgnoreCase); if (i >= 0 && (at < 0 || i < at)) at = i; }
            if (at < 0) break;
            int from = Math.Max(end, at - 100);
            end = Math.Min(line.Length, at + 140);
            kept.Append(from > 0 ? "..." : "").Append(line, from, end - from);
            parts++;
        }
        return parts == 0 ? line.Substring(0, 300) + "..." : kept.ToString() + (end < line.Length ? "..." : "");
    }

    // The lines containing find, with two lines either side of each.
    static string Lines(string text, string find)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n', '\r');
        var said = new StringBuilder();
        int shown = -1;
        var wanted = find.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < lines.Length; i++) lines[i] = Snippet(lines[i], wanted);
        for (int i = 0; i < lines.Length; i++)
        {
            if (!Array.Exists(wanted, w => lines[i].IndexOf(w.Trim(), StringComparison.OrdinalIgnoreCase) >= 0)) continue;
            for (int k = Math.Max(shown + 1, i - 2); k <= Math.Min(lines.Length - 1, i + 2); k++)
            {
                if (k > shown + 1 && shown >= 0) said.Append("...\n");
                said.Append(lines[k]).Append('\n');
                shown = k;
            }
            if (said.Length > 6000) { said.Append("(more matches; use more exact words)\n"); break; }
        }
        return said.Length == 0 ? "\"" + find + "\" is not in the text." : said.ToString();
    }
}

static class Deliver
{
    // Only plain text kinds, only into the drop box's "out" folder, whatever name is asked for.
    public static string Write(string name, string text, bool append)
    {
        name = Path.GetFileName((name ?? "").Replace('/', '\\'));
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c.ToString(), "");
        if (name.Trim(' ', '.') == "") name = "result";
        string kind = Path.GetExtension(name).ToLowerInvariant();
        if (kind != ".txt" && kind != ".md" && kind != ".csv" && kind != ".json") name += ".txt";
        DropBox.Make();
        string path = Path.Combine(DropBox.Out, name);
        text = text.Replace("\r\n", "\n").Replace("\n", "\r\n");
        if (append) File.AppendAllText(path, text); else File.WriteAllText(path, text, new UTF8Encoding(true));
        return path;
    }

    // The chime: two soft notes (assets/done.py). Played on your desktop, not inside Box.
    public static void Chime()
    {
        var sound = Assembly.GetExecutingAssembly().GetManifestResourceStream("done.wav");
        if (sound != null) new SoundPlayer(sound).Play();
    }

    [StructLayout(LayoutKind.Sequential)] struct Flash { public int size; public IntPtr window; public int flags, count, rate; }
    [DllImport("user32.dll")] static extern bool FlashWindowEx(ref Flash info);

    // Lights the taskbar button until you come back to the window.
    public static void Attention(Form form)
    {
        var info = new Flash { window = form.Handle, flags = 2 | 12, count = 0 };
        info.size = Marshal.SizeOf(typeof(Flash));
        FlashWindowEx(ref info);
    }
}
