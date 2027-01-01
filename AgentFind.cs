// Clicking by name, saying what new text appeared, and knowing when sign in has settled.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;

static partial class Desk
{
    // ------------------------------------------------------------ click by name
    // The ref of the one control with this name. An exact name wins over one that only contains it. Waits a few
    // seconds, so a page that is still loading needs no wait of its own.
    public static string Named(string name, string window, double scale)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            var exact = new List<string[]>(); var partly = new List<string[]>();
            var read = Read(window, name, scale)["text"].ToString();
            foreach (Match line in Regex.Matches(read, "^(e\\d+) (\\w+) \"(.*?)\"(?: \\[.*?\\])?(?: \\((?:on|off|mixed|selected|disabled|focused|expanded|collapsed|-?\\d+ of -?\\d+)\\))* @ (\\d+),(\\d+)", RegexOptions.Multiline))
            {
                var found = new[] { line.Groups[1].Value, line.Groups[2].Value, line.Groups[3].Value, line.Groups[4].Value, line.Groups[5].Value };
                if (found[2].Equals(name, StringComparison.OrdinalIgnoreCase)) exact.Add(found);
                else if (found[2].IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0) partly.Add(found);
            }
            var matches = exact.Count > 0 ? exact : partly;
            // Things you can act on come before plain labels.
            var usable = matches.FindAll(m => " text group image pane window document titlebar ".IndexOf(" " + m[1] + " ") < 0);
            if (usable.Count > 0) matches = usable;
            // A list's scrollbar carries the list's name; the list is what was meant.
            var content = matches.FindAll(m => m[1] != "scrollbar");
            if (content.Count > 0) matches = content;
            // The same spot listed twice (a list item and the link inside it) is one thing.
            var one = new List<string[]>();
            foreach (var m in matches)
                if (!one.Exists(o => Math.Abs(int.Parse(o[3]) - int.Parse(m[3])) < 8 && Math.Abs(int.Parse(o[4]) - int.Parse(m[4])) < 8)) one.Add(m);
            if (one.Count == 1) return one[0][0];
            if (one.Count > 1)
            {
                // None is called exactly that: a button drawn as a picture may say it, and that is what was meant.
                if (exact.Count == 0) { var drawn = Seen(name, Target(window), scale); if (drawn != "") return drawn; }
                var said = new StringBuilder(one.Count + " controls match \"" + name + "\"; click one by ref:");
                for (int i = 0; i < one.Count && i < 8; i++) said.Append('\n').Append(one[i][0]).Append(' ').Append(one[i][1]).Append(" \"").Append(one[i][2]).Append("\" @ ").Append(one[i][3]).Append(',').Append(one[i][4]);
                throw new ArgumentException(said.ToString());
            }
            // Not a control: it may be words in a picture. Looked for after a second, so a page can finish loading first.
            if (one.Count == 0 && clock.Elapsed.TotalSeconds > 1)
            {
                var pixels = Seen(name, Target(window), scale);
                if (pixels != "") return pixels;
            }
            if (clock.Elapsed.TotalSeconds > 5) throw new ArgumentException("nothing on screen is called \"" + name + "\", as a control or as visible text");
            Thread.Sleep(300);
        }
    }

    // Some boxes (file names, address bars with suggestions) take typed text in slowly. Waits until the field in
    // focus stops changing, so the next step does not act on half of it. Password fields are not read.
    public static void Landed(string typed)
    {
        try
        {
            Apart(delegate
            {
                var field = AutomationElement.FocusedElement;
                object pattern;
                if (field == null || field.Current.IsPassword || !field.TryGetCurrentPattern(ValuePattern.Pattern, out pattern)) return false;
                var clock = Stopwatch.StartNew();
                string last = ((ValuePattern)pattern).Current.Value;
                int same = 0;
                while (same < 2 && clock.ElapsedMilliseconds < 2500)
                {
                    Thread.Sleep(60);
                    string now = ((ValuePattern)pattern).Current.Value;
                    same = now == last ? same + 1 : 0;
                    last = now;
                }
                // Autocomplete can swallow characters. A plain one-line box that came out wrong is written directly.
                var value = (ValuePattern)pattern;
                if (typed.Length >= 8 && typed.IndexOfAny(new[] { '\n', '\t' }) < 0 && field.Current.ControlType == ControlType.Edit && !value.Current.IsReadOnly
                    && last.StartsWith(typed.Substring(0, 3), StringComparison.Ordinal) && last.IndexOf(typed, StringComparison.Ordinal) < 0)
                    value.SetValue(typed);
                return true;
            });
        }
        catch (Exception) { }   // the field went away, as after Enter
    }

    // ------------------------------------------------------------ what new text appeared
    // The names shown in the front window. Password fields are left out.
    public static List<string> Words()
    {
        var handle = Working();
        if (handle == IntPtr.Zero || Frozen(handle)) return new List<string>();
        try
        {
            return Apart(delegate
            {
                var keep = new CacheRequest();
                keep.Add(AutomationElement.NameProperty); keep.Add(AutomationElement.IsPasswordProperty);
                keep.Add(AutomationElement.NativeWindowHandleProperty); keep.Add(AutomationElement.ClassNameProperty);
                var words = new List<string>();
                AutomationElementCollection all;
                using (keep.Activate())
                    all = AutomationElement.FromHandle(handle).FindAll(TreeScope.Descendants,
                        new AndCondition(Automation.ControlViewCondition, new PropertyCondition(AutomationElement.IsOffscreenProperty, false)));
                foreach (AutomationElement e in all)
                {
                    if (IsSecret(e)) continue;
                    var name = (e.Cached.Name ?? "").Trim();
                    if (name.Length > 1) words.Add(name);
                }
                return words;
            });
        }
        catch (Exception) { return new List<string>(); }   // the window went away while it was read
    }

    public static string NewWords(List<string> before, List<string> after)
    {
        var had = new Dictionary<string, int>();
        foreach (var w in before) { int n; had.TryGetValue(w, out n); had[w] = n + 1; }
        var fresh = new List<string>();
        foreach (var w in after)
        {
            int n;
            if (had.TryGetValue(w, out n) && n > 0) had[w] = n - 1;
            else if (!fresh.Contains(w)) fresh.Add(w);
        }
        if (fresh.Count == 0) return "";
        // A new page or channel: listing it all would cost more than it tells.
        if (fresh.Count > 15) return "\nMuch of the window changed (" + fresh.Count + " new items); read_text or read_screen shows it.";
        var longest = new List<string>(fresh);
        longest.Sort((a, b) => b.Length - a.Length);
        if (longest.Count > 6) longest.RemoveRange(6, longest.Count - 6);
        var said = new StringBuilder("\nNew on screen:");
        foreach (var w in fresh) if (longest.Contains(w)) said.Append("\n  ").Append(Short(w));
        if (fresh.Count > 6) said.Append("\n  (and ").Append(fresh.Count - 6).Append(" more)");
        return said.ToString();
    }

    // ------------------------------------------------------------ ready after sign in
    // False while Quiet start is still closing startup programs.
    public static bool Ready()
    {
        if (Quiet.Picked.Count == 0) return true;
        EventWaitHandle done;
        if (EventWaitHandle.TryOpenExisting(Quiet.Done, out done)) { done.Dispose(); return true; }
        int session = Process.GetCurrentProcess().SessionId;
        foreach (var p in Process.GetProcessesByName("explorer"))
            using (p)
                try { if (p.SessionId == session) return (DateTime.Now - p.StartTime).TotalSeconds > 90; }
                catch (Exception) { }
        return true;
    }
}
