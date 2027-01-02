// Saved scripts: steps an agent keeps and runs again in one call, with if, repeat and checks, so that doing a
// task a second time costs no thinking. Every step goes through the same door as a single action, so Stop, Take
// over, the permission switches and the questions to the user all still apply.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Message = System.Collections.Generic.Dictionary<string, object>;

static partial class Agent
{
    const int MostActions = 300, MostSeconds = 110, MostRounds = 100;
    static readonly string Plain = " click drag scroll type key open window arrange wait_for read_picture read_screen read_text list_windows settings set_wallpaper download apps write_result notes ";

    static string Scripts { get { return Path.Combine(System.Windows.Forms.Application.StartupPath, "scripts"); } }
    static string Pictures { get { return Path.Combine(Scripts, "pictures"); } }

    // Ready made: nothing here sends, buys or deletes.
    public static readonly Dictionary<string, string> BuiltIn = new Dictionary<string, string>
    {
        { "close-popups", "{\"about\":\"Dismisses cookie and newsletter boxes in the window in front, turning cookies down where it can.\",\"steps\":[" + string.Join(",",
            new[] { "Reject all", "No thanks", "Not now", "Got it", "Accept all" }.Select(words =>
                "{\"action\":\"if\",\"test\":{\"control\":\"" + words + "\"},\"then\":[{\"action\":\"click\",\"name\":\"" + words + "\",\"optional\":true},{\"action\":\"wait_for\",\"loaded\":true,\"seconds\":5,\"optional\":true}]}")) + "]}" },
        { "open-page", "{\"about\":\"Opens a web page in a browser and returns the lines containing find.\",\"params\":[\"browser\",\"url\",\"find\"],\"steps\":[{\"action\":\"open\",\"target\":\"{browser}\",\"arguments\":\"{url}\",\"read\":true,\"find\":\"{find}\",\"tell\":true}]}" },
    };

    class Playing
    {
        public int Done, Depth;
        public readonly Stopwatch Clock = Stopwatch.StartNew();
        public readonly StringBuilder Told = new StringBuilder();
        public bool Finished;   // a stop step
    }

    static IList List(Message m, string key)
    {
        object v;
        return m.TryGetValue(key, out v) && v is IList ? (IList)v : null;
    }

    // "{url}" in any text of a step becomes what was given for it.
    public static object Fill(object value, Message with)
    {
        var text = value as string;
        if (text != null)
            return Regex.Replace(text, @"\{([A-Za-z_][\w-]*)\}", m =>
            {
                if (with == null || !with.ContainsKey(m.Groups[1].Value)) throw new ArgumentException("the script needs with: {\"" + m.Groups[1].Value + "\": ...}");
                return "" + with[m.Groups[1].Value];
            });
        var map = value as Message;
        if (map != null) return map.ToDictionary(p => p.Key, p => Fill(p.Value, with));
        var list = value as IList;
        return list != null ? list.Cast<object>().Select(v => Fill(v, with)).ToList() : value;
    }

    // Whether what a test asks for is so, right now (or within its seconds).
    static bool Holds(Message test, Playing play)
    {
        if (test == null) throw new ArgumentException("if, repeat and check need a test: {seen|control|window|color|picture|number}");
        bool not = Text(test, "not") == "True", yes;
        object number;
        if (test.TryGetValue("number", out number) && number is Message)
        {
            var ask = new Message((Message)number) { { "action", "read_picture" } };
            var read = Perform(ask);
            if (read.ContainsKey("error")) throw new InvalidOperationException(Text(read, "error"));
            var found = Regex.Match(Text(read, "text"), @"^\D*?(-?\d[\d,]*)[^\n]* @ \d+,\d+$", RegexOptions.Multiline);
            if (!found.Success) yes = false;
            else
            {
                long n = long.Parse(found.Groups[1].Value.Replace(",", ""));
                yes = (Text(test, "at_least") == "" || n >= Number(test, "at_least")) && (Text(test, "at_most") == "" || n <= Number(test, "at_most")) && (Text(test, "is") == "" || n == Number(test, "is"));
            }
            return yes != not;
        }
        var wait = new Message { { "action", "wait_for" }, { "read", false }, { "now", Text(test, "seconds") == "" } };
        foreach (var pair in test)
            if (pair.Key == "control") wait["text"] = pair.Value;
            else if (pair.Key != "not") wait[pair.Key] = pair.Value;
        if (Text(wait, "seen") + Text(wait, "text") + Text(wait, "window") + Text(wait, "color") + Text(wait, "picture") == "") throw new ArgumentException("a test needs seen, control, window, color, picture or number");
        var answer = Perform(wait);
        string error = Text(answer, "error");
        if (error != "" && !error.Contains("did not happen") && !error.Contains("did not appear")) throw new InvalidOperationException(error);
        return (error == "") != not;
    }

    // Returns null when all went well, otherwise where it stopped and why.
    static string Play(IList steps, Message with, Playing play, string where)
    {
        for (int i = 0; i < steps.Count && !play.Finished; i++)
        {
            string at = where + (i + 1);
            var raw = steps[i] as Message;
            if (raw == null) return "step " + at + " is not an object with an action";
            string action = Text(raw, "action");
            if (play.Clock.Elapsed.TotalSeconds > MostSeconds) return "stopped at step " + at + ": a run may take " + MostSeconds + " seconds";
            try
            {
                if (action == "if")
                {
                    var then = Holds((Message)Fill(raw.ContainsKey("test") ? raw["test"] : null, with), play) ? List(raw, "then") : List(raw, "else");
                    var failed = then == null ? null : Play(then, with, play, at + ".");
                    if (failed != null) return failed;
                    continue;
                }
                if (action == "repeat")
                {
                    var inner = List(raw, "steps");
                    if (inner == null) return "step " + at + ": repeat needs steps";
                    int times = Text(raw, "times") == "" ? 20 : Math.Min(Convert.ToInt32(Fill(raw["times"], with)), MostRounds);
                    bool until = raw.ContainsKey("until"), whilst = raw.ContainsKey("while"), met = false;
                    for (int round = 0; round < times && !play.Finished && !met; round++)
                    {
                        if (play.Clock.Elapsed.TotalSeconds > MostSeconds) return "stopped at step " + at + ": a run may take " + MostSeconds + " seconds";
                        if (whilst && !Holds((Message)Fill(raw["while"], with), play)) break;
                        var failed = Play(inner, with, play, at + "." + (round + 1) + ".");
                        if (failed != null) return failed;
                        if (until) met = Holds((Message)Fill(raw["until"], with), play);
                    }
                    if (until && !met && !play.Finished) return "stopped at step " + at + ": what until asks for was still not so after " + times + " rounds";
                    continue;
                }
                var step = (Message)Fill(raw, with);
                if (action == "check")
                {
                    if (!Holds(step.ContainsKey("test") ? step["test"] as Message : null, play)) return "check at step " + at + " failed" + (Text(step, "message") == "" ? "" : ": " + Text(step, "message"));
                    continue;
                }
                if (action == "stop") { play.Finished = true; if (Text(step, "message") != "") play.Told.AppendLine(Text(step, "message")); continue; }
                if (action == "run_script")
                {
                    if (play.Depth >= 3) return "step " + at + ": scripts inside scripts go three deep at most";
                    var other = Load(Text(step, "name"));
                    play.Depth++;
                    var failed = Play(List(other, "steps"), step.ContainsKey("with") ? step["with"] as Message : with, play, at + ">");
                    play.Depth--; play.Finished = false;
                    if (failed != null) return failed;
                    continue;
                }
                if (action != "fill" && Plain.IndexOf(" " + action + " ") < 0) return "step " + at + ": unknown action \"" + action + "\"";
                var parts = action == "fill" || action == "type" ? Expand(step) : null;
                if (action == "fill" && parts == null) return "step " + at + ": fields must be a list of objects with name and text";
                foreach (Message part in parts != null ? parts.Cast<Message>().ToList() : new List<Message> { step })
                {
                    if (++play.Done > MostActions) return "stopped at step " + at + ": a run may take " + MostActions + " actions";
                    var one = new Message(part);
                    one.Remove("screenshot"); one.Remove("optional"); one.Remove("tell");
                    if (Text(one, "action") != "wait_for") one["brief"] = true;
                    else if (Text(step, "tell") != "True") one["read"] = false;
                    var answer = Perform(one);
                    if (answer.ContainsKey("error"))
                    {
                        if (Text(step, "optional") == "True") break;
                        return "stopped at step " + at + " (" + Text(one, "action") + " " + (Text(step, "name") + Text(step, "seen") + Text(step, "text")) + "): " + answer["error"];
                    }
                    if (Text(step, "tell") == "True" || Text(one, "action").StartsWith("read_") || Text(one, "action") == "list_windows")
                        play.Told.AppendLine(Text(answer, "text").TrimEnd());
                }
            }
            catch (Exception e) { return "stopped at step " + at + " (" + action + "): " + e.Message; }
        }
        return null;
    }

    static Message Ran(string name, IList steps, Message with, Message success = null, bool saved = false)
    {
        var play = new Playing();
        string failed;
        playing++;
        try
        {
            failed = Play(steps, with, play, "");
            // A script that ran to the end has only done so if what it was for is so.
            if (failed == null && success != null)
                try
                {
                    var test = new Message((Message)Fill(success, with));
                    if (Text(test, "seconds") == "" && !test.ContainsKey("number")) test["seconds"] = 5;
                    if (!Holds(test, play)) failed = "every step ran, but the success check did not pass";
                }
                catch (Exception e) { failed = "the success check could not be made: " + e.Message; }
        }
        finally { playing--; }
        if (saved) Learned.Ran(Scripts, name, failed == null, play.Clock.Elapsed.TotalSeconds);
        string told = play.Told.Length > 8000 ? "...\n" + play.Told.ToString(play.Told.Length - 8000, 8000) : play.Told.ToString();
        string took = play.Done + " actions in " + play.Clock.Elapsed.TotalSeconds.ToString("0.0") + "s";
        if (failed == null) return new Message { { "text", "Ran " + name + ": " + took + ".\n" + told } };
        // a picture of where it went wrong, so the agent can carry on from there
        var seen = Perform(new Message { { "action", "screenshot" }, { "small", true } });
        var answer = new Message { { "error", failed }, { "text", "After " + took + ".\n" + told
            + (saved ? "Finish by hand, then mend it: script do: fix, name: " + name + ", step: the number that failed, steps: [what should be there]; or do it again and save with from: \"done\"." : "") } };
        if (seen.ContainsKey("png")) foreach (var key in new[] { "png", "width", "height" }) answer[key] = seen[key];
        return answer;
    }

    // ------------------------------------------------------------ keeping scripts
    static string Hash(string text) { using (var sha = SHA256.Create()) return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(text))); }

    static void Trust(string text) { var had = Extras.TrustedScripts.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Where(h => h != Hash(text)); Extras.TrustedScripts = string.Join(";", had.Reverse().Take(199).Reverse().Concat(new[] { Hash(text) })); }

    static Message Load(string name)
    {
        string key = Notes.Key(name), path = Path.Combine(Scripts, key + ".json"), text;
        if (key != "" && File.Exists(path))
        {
            text = File.ReadAllText(path);
            // One that Box did not save (downloaded, or edited by hand) is shown to the user before its first run.
            if (!Extras.TrustedScripts.Split(';').Contains(Hash(text)))
            {
                var ok = Ask(new Message { { "action", "confirm_script" }, { "name", key }, { "summary", Summary(Json().Deserialize<Message>(text)) } });
                if (ok.ContainsKey("error")) throw new InvalidOperationException(Text(ok, "error"));
                Trust(text);
            }
        }
        else if (!BuiltIn.TryGetValue(key, out text)) throw new ArgumentException("there is no script called \"" + name + "\"; script do: list shows them");
        var script = Json().Deserialize<Message>(text);
        if (List(script, "steps") == null) throw new ArgumentException("the script " + key + " has no steps");
        return script;
    }

    // What a script does, in a few lines a person can check.
    public static string Summary(Message script)
    {
        var said = new StringBuilder(Text(script, "about") + "\n");
        Action<IList> walk = null;
        walk = steps =>
        {
            if (steps == null) return;
            foreach (var step in steps.OfType<Message>())
            {
                string action = Text(step, "action"), what = Text(step, "name") + Text(step, "target") + Text(step, "keys") + Text(step, "command");
                if (action != "if" && action != "repeat" && action != "wait_for") said.Append(action).Append(what == "" ? "" : " " + what).Append(", ");
                walk(List(step, "then")); walk(List(step, "else")); walk(List(step, "steps"));
            }
        };
        walk(List(script, "steps"));
        return said.Length > 600 ? said.ToString(0, 600) + "..." : said.ToString().TrimEnd(' ', ',');
    }

    // Anything that would put a password in a file.
    static bool HoldsPassword(object value)
    {
        var map = value as Message;
        if (map != null)
        {
            if ((Text(map, "action") == "type" || map.ContainsKey("text")) && Regex.IsMatch(Text(map, "name"), "pass(word|code|phrase)|\\bpin\\b|secret", RegexOptions.IgnoreCase)
                && Text(map, "text") != "" && !Regex.IsMatch(Text(map, "text"), @"^\{\w+\}$")) return true;
            return map.Values.Any(HoldsPassword);
        }
        var list = value as IList;
        return list != null && list.Cast<object>().Any(HoldsPassword);
    }

    static Message ScriptTool(Message request)
    {
        string todo = Text(request, "do"), name = Text(request, "name"), key = Notes.Key(name);
        try
        {
            if (todo == "list")
            {
                var stats = Learned.All(Scripts);
                var said = new StringBuilder();
                foreach (var pair in BuiltIn) said.Append(pair.Key).Append(" (built in): ").Append(Text(Json().Deserialize<Message>(pair.Value), "about")).Append('\n');
                if (Directory.Exists(Scripts))
                    foreach (var file in Directory.GetFiles(Scripts, "*.json"))
                        try
                        {
                            var script = Json().Deserialize<Message>(File.ReadAllText(file));
                            var needs = List(script, "params");
                            said.Append(Path.GetFileNameWithoutExtension(file)).Append(": ").Append(Text(script, "about"))
                                .Append(needs == null || needs.Count == 0 ? "" : " (with: " + string.Join(", ", needs.Cast<object>()) + ")")
                                .Append(" [").Append(Learned.Said(stats.ContainsKey(Path.GetFileNameWithoutExtension(file)) ? stats[Path.GetFileNameWithoutExtension(file)] : null)).Append("]\n");
                        }
                        catch (Exception) { said.Append(Path.GetFileName(file)).Append(": cannot be read\n"); }
                return new Message { { "text", said.ToString() } };
            }
            if (key == "") return Error("give name");
            var path = Path.Combine(Scripts, key + ".json");
            if (todo == "show") return new Message { { "text", File.Exists(path) ? File.ReadAllText(path) : BuiltIn.ContainsKey(key) ? BuiltIn[key] : "no such script" } };
            if (todo == "delete")
            {
                if (!File.Exists(path)) return Error("there is no saved script called " + key);
                File.Delete(path); Learned.Forget(Scripts, key);
                return new Message { { "text", "Deleted " + key + "." } };
            }
            if (todo == "save")
            {
                var steps = List(request, "steps");
                bool recorded = steps == null && Text(request, "from") != "";
                if (recorded)
                {
                    // "done": everything since the last save. A number: only that many of the last steps.
                    int last;
                    var kept = int.TryParse(Text(request, "from"), out last) ? done.Skip(Math.Max(0, done.Count - last)).ToList() : done.ToList();
                    if (kept.Any(s => s.ContainsKey("fragile"))) return Error("one of those steps clicked a control that has no name, so it cannot be repeated; give steps yourself");
                    steps = kept.Cast<object>().ToList();
                }
                if (steps == null || steps.Count == 0) return Error("save needs steps, or from: \"done\" after doing the task");
                if (HoldsPassword(steps)) return Error("scripts never hold passwords; leave that step out and use ask_user so the user signs in");
                var needs = Regex.Matches(Json().Serialize(steps), @"\{([A-Za-z_][\w-]*)\}").Cast<Match>().Select(m => m.Groups[1].Value).Distinct().ToList();
                var script = new Message { { "about", Text(request, "about") }, { "params", needs }, { "app", AppOf(steps) }, { "steps", steps } };
                if (request.ContainsKey("success") && request["success"] is Message) script["success"] = request["success"];
                var text = Json().Serialize(script);
                Directory.CreateDirectory(Scripts);
                File.WriteAllText(path, text);
                Trust(text);
                Learned.Forget(Scripts, key);
                done.Clear();
                var warn = new StringBuilder();
                if (recorded && steps.OfType<Message>().Any(s => s.ContainsKey("x"))) warn.Append(" Some steps click a position, which breaks if the window moves or changes size: a name or picture is sturdier.");
                if (!script.ContainsKey("success")) warn.Append(" Give success: {test} so that a run can tell whether it worked.");
                return new Message { { "text", "Saved " + key + (needs.Count == 0 ? "" : " (with: " + string.Join(", ", needs) + ")") + ", " + steps.Count + " steps. Run it with do: run." + warn } };
            }
            if (todo == "run")
            {
                var script = Load(key);
                return Ran(key, List(script, "steps"), request.ContainsKey("with") ? request["with"] as Message : null,
                    script.ContainsKey("success") ? script["success"] as Message : null, File.Exists(path));
            }
            if (todo == "fix")
            {
                if (!File.Exists(path)) return Error("only a saved script can be mended; " + key + " is not one");
                var script = Load(key);
                var steps = List(script, "steps").Cast<object>().ToList();
                var with = List(request, "steps");
                if (with == null) return Error("give steps: what should be at that place (an empty list removes it)");
                int at = Number(request, "step");
                if (at < 1 || at > steps.Count + 1) return Error("step must be 1 to " + (steps.Count + 1));
                if (at <= steps.Count) steps.RemoveAt(at - 1);
                steps.InsertRange(at - 1, with.Cast<object>());
                if (HoldsPassword(steps)) return Error("scripts never hold passwords");
                script["steps"] = steps; script["app"] = AppOf(steps);
                if (request.ContainsKey("success") && request["success"] is Message) script["success"] = request["success"];
                var text = Json().Serialize(script);
                File.WriteAllText(path, text);
                Trust(text);
                return new Message { { "text", "Mended " + key + ": it has " + steps.Count + " steps now. Run it to check." } };
            }
            return Error("do must be list, show, save, run, fix or delete");
        }
        catch (Exception e) { return Error(e.Message); }
    }

    // ------------------------------------------------------------ pictures to look for
    static Message PictureTool(Message request)
    {
        string todo = Text(request, "do"), key = Notes.Key(Text(request, "name"));
        try
        {
            if (todo == "list") return new Message { { "text", Directory.Exists(Pictures) ? string.Join(", ", Directory.GetFiles(Pictures, "*.png").Select(Path.GetFileNameWithoutExtension)) : "No pictures saved yet." } };
            if (key == "") return Error("give name");
            var path = Path.Combine(Pictures, key + ".png");
            if (todo == "delete") { File.Delete(path); return new Message { { "text", "Deleted." } }; }
            if (todo == "learn") return LearnFont(request);
            if (todo != "save") return Error("do must be save, learn, list or delete");
            var grab = new Message(request); grab["action"] = "grab";
            grab.Remove("do"); grab.Remove("name");
            var got = Ask(grab);
            if (got.ContainsKey("error")) return got;
            Directory.CreateDirectory(Pictures);
            File.WriteAllBytes(path, Convert.FromBase64String(Text(got, "crop")));
            return new Message { { "text", "Saved the picture " + key + ". Use picture: \"" + key + "\" in click, wait_for and tests, or pictures in read_picture." } };
        }
        catch (Exception e) { return Error(e.Message); }
    }

    static string Png(string name)
    {
        var path = Path.Combine(Pictures, Notes.Key(name) + ".png");
        if (!File.Exists(path)) throw new ArgumentException("no picture called \"" + name + "\" is saved; use the picture tool to save one");
        return Convert.ToBase64String(File.ReadAllBytes(path));
    }

    // One action, with saved pictures looked up on the way.
    // Every action an agent takes goes through here, and is remembered for saving.
    static Message Perform(Message request)
    {
        var answer = Performed(request);
        Note(request, answer);
        return answer;
    }

    static Message Performed(Message request)
    {
        if (reacting) { request = new Message(request); request["fast"] = true; }
        if (Text(request, "action") == "click" && request.ContainsKey("word")) return ClickWord(request);
        if (Text(request, "action") == "read_picture" && Text(request, "font") != "")
        {
            try { request = new Message(request); request["samples"] = Samples(Text(request, "font")); }
            catch (Exception e) { return Error(e.Message); }
        }
        try
        {
            string action = Text(request, "action"), picture = Text(request, "picture");
            var names = List(request, "pictures");
            if (action == "read_picture" && (names != null || picture != ""))
            {
                var ask = new Message(request); ask["action"] = "find_pictures"; ask.Remove("picture");
                ask["pictures"] = (names != null ? names.Cast<object>() : new object[] { picture }).Select(n => new Message { { "name", "" + n }, { "png", Png("" + n) } }).ToList();
                return Ask(ask);
            }
            if (picture == "") return Ask(request);
            if (action == "wait_for") { var wait = new Message(request); wait["png"] = Png(picture); return Ask(wait); }
            if (action != "click") return Error("picture works with click, wait_for and read_picture");
            var find = new Message(request); find["action"] = "find_pictures";
            find["pictures"] = new List<object> { new Message { { "name", picture }, { "png", Png(picture) } } };
            Message found = null;
            for (var clock = Stopwatch.StartNew(); ; System.Threading.Thread.Sleep(300))
            {
                found = Ask(find);
                if (found.ContainsKey("error") || Text(found, "count") != "0" || clock.Elapsed.TotalSeconds > 5) break;
            }
            if (found.ContainsKey("error")) return found;
            if (Text(found, "count") != "1") return Error(Text(found, "count") == "0" ? "the picture " + picture + " is not on screen" : "the picture " + picture + " is on screen " + Text(found, "count") + " times; click by x and y:\n" + Text(found, "text"));
            var spot = Regex.Match(Text(found, "text"), @"@ (\d+),(\d+)");
            var click = new Message(request); click.Remove("picture"); click.Remove("window");
            click["x"] = int.Parse(spot.Groups[1].Value); click["y"] = int.Parse(spot.Groups[2].Value);
            return Ask(click);
        }
        catch (Exception e) { return Error(e.Message); }
    }
}
