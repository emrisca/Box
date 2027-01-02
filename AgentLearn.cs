// The learning loop around saved scripts: keep what was just done, offer it again where it applies, prove it
// worked, mend the step that broke, and count whether it is getting faster.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Automation;
using Message = System.Collections.Generic.Dictionary<string, object>;

// What a saved script has done so far. Kept beside the scripts, apart from them, so that counting a run does not
// change a script the user has allowed.
static class Learned
{
    static JavaScriptSerializer Json() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; }

    public static Dictionary<string, Message> All(string folder)
    {
        try { return Json().Deserialize<Dictionary<string, Message>>(File.ReadAllText(Path.Combine(folder, "stats.log"))) ?? new Dictionary<string, Message>(); }
        catch (Exception) { return new Dictionary<string, Message>(); }
    }

    static int Int(Message m, string key) { object v; return m.TryGetValue(key, out v) ? Convert.ToInt32(v) : 0; }

    public static void Ran(string folder, string name, bool worked, double seconds)
    {
        try
        {
            var all = All(folder);
            Message m;
            if (!all.TryGetValue(name, out m)) all[name] = m = new Message();
            m["runs"] = Int(m, "runs") + 1;
            m["worked"] = Int(m, "worked") + (worked ? 1 : 0);
            m["failing"] = worked ? 0 : Int(m, "failing") + 1;
            if (worked)
            {
                int tenths = Math.Max(1, (int)Math.Round(seconds * 10));
                if (Int(m, "first") == 0) m["first"] = tenths;
                m["last"] = tenths;
            }
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "stats.log"), Json().Serialize(all));
        }
        catch (Exception) { }   // counting must never stop a script
    }

    public static void Forget(string folder, string name)
    {
        var all = All(folder);
        if (all.Remove(name)) File.WriteAllText(Path.Combine(folder, "stats.log"), Json().Serialize(all));
    }

    // "worked 7 of 8, 12.0s (first 20.0s)"
    public static string Said(Message m)
    {
        if (m == null || Int(m, "runs") == 0) return "not run yet";
        string said = "worked " + Int(m, "worked") + " of " + Int(m, "runs");
        if (Int(m, "last") > 0) said += ", " + (Int(m, "last") / 10.0).ToString("0.0") + "s" + (Int(m, "first") != Int(m, "last") ? " (first " + (Int(m, "first") / 10.0).ToString("0.0") + "s)" : "");
        if (Int(m, "failing") >= 2) said += ", FAILED the last " + Int(m, "failing") + " times: mend it";
        return said;
    }

    // The saved scripts written for this program or site.
    public static string For(string folder, string app)
    {
        var said = new StringBuilder();
        if (app == "" || !Directory.Exists(folder)) return "";
        var stats = All(folder);
        foreach (var file in Directory.GetFiles(folder, "*.json"))
            try
            {
                var script = Json().Deserialize<Message>(File.ReadAllText(file));
                object about, forApp, needs;
                if (!script.TryGetValue("app", out forApp) || "" + forApp != app) continue;
                var name = Path.GetFileNameWithoutExtension(file);
                script.TryGetValue("about", out about);
                var with = script.TryGetValue("params", out needs) && needs is IList && ((IList)needs).Count > 0 ? " (with: " + string.Join(", ", ((IList)needs).Cast<object>()) + ")" : "";
                Message m; stats.TryGetValue(name, out m);
                said.Append("\n  ").Append(name).Append(with).Append(": ").Append(about).Append(" [").Append(Said(m)).Append(']');
            }
            catch (Exception) { }
        return said.Length == 0 ? "" : "Saved scripts for " + app + " (script do: run):" + said;
    }
}

static partial class Agent
{
    // What this agent did, step by step, so that it can be saved without being typed out again.
    static readonly List<Message> done = new List<Message>();
    [ThreadStatic] static int playing;   // inside a script or watch, whose steps are not new

    static void Note(Message request, Message answer)
    {
        string action = Text(request, "action");
        if (playing > 0 || answer.ContainsKey("error") || " click drag scroll type key open window arrange wait_for settings set_wallpaper download ".IndexOf(" " + action + " ") < 0) return;
        if (action == "window" && Text(request, "do") == "end") return;
        var step = new Message(request);
        foreach (var extra in new[] { "note", "screenshot", "brief", "cursor" }) step.Remove(extra);
        // A ref is only good until the window redraws: keep the control's name instead.
        if (step.ContainsKey("ref"))
        {
            if (Text(answer, "named") == "") step["fragile"] = true; else { step["name"] = Text(answer, "named"); step.Remove("ref"); }
        }
        // Ids of windows change from one time to the next.
        long id;
        if (long.TryParse(Text(step, "window"), out id)) step.Remove("window");
        if (action == "type" && Text(answer, "secret") == "True") step = new Message { { "action", "stop" }, { "message", "Have the user type the password (ask_user), then carry on." } };
        done.Add(step);
        if (done.Count > 60) done.RemoveAt(0);
    }

    // The program or site a script is about: the first thing it opens.
    public static string AppOf(IList steps)
    {
        if (steps == null) return "";
        foreach (var step in steps.OfType<Message>())
        {
            if (Text(step, "action") != "open") continue;
            string arguments = Text(step, "arguments");
            return Notes.Key(arguments.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? arguments : Text(step, "target"));
        }
        return "";
    }
}

static partial class Desk
{
    // False when what has the keyboard is a bare window or nothing at all, so typed text probably goes nowhere.
    public static bool FieldFocused()
    {
        try { return Apart(delegate { var e = AutomationElement.FocusedElement; return e != null && e.Current.ControlType != ControlType.Window; }); }
        catch (Exception) { return true; }   // cannot tell: say nothing
    }

    public static bool SecretFocus()
    {
        try { return Apart(delegate
            {
                var keep = new CacheRequest();
                keep.Add(AutomationElement.IsPasswordProperty); keep.Add(AutomationElement.NativeWindowHandleProperty); keep.Add(AutomationElement.ClassNameProperty);
                var e = AutomationElement.FocusedElement;
                return e != null && IsSecret(e.GetUpdatedCache(keep));
            }); }
        catch (Exception) { return false; }
    }
}
