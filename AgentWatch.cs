// Watch and react: rules of the kind "when this shows, do that", run on Box's side without the agent, for things
// that will not wait for it to look and think: a number being called, a popup, a button lighting up. Every step still
// goes through the same door as a single action, so Stop, Take over, the switches and the questions all apply.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Message = System.Collections.Generic.Dictionary<string, object>;

static partial class Agent
{
    const int LongestWatch = 3600, MostRules = 20;

    public class Watching
    {
        public readonly List<string> Log = new List<string>();
        public volatile bool Stop;
        public volatile string Ended;
        public int[] Fired;
        public int Passes;
        public readonly Stopwatch Clock = Stopwatch.StartNew();
        public void Say(string line)
        {
            lock (Log) { Log.Add(DateTime.Now.ToString("HH:mm:ss ") + line); if (Log.Count > 60) Log.RemoveAt(0); }
        }
    }
    static Watching watching;
    [ThreadStatic] static bool reacting;   // on the watch's own thread
    static Thread watcher;

    // What has been seen in an area, so that only what turns up afterwards counts as new. A word that stays away
    // for forget seconds is new again, as in the next round of a game.
    public class Fresh
    {
        readonly Dictionary<string, DateTime> seen = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        public List<string> Of(IEnumerable<string> now, DateTime at, int forget)
        {
            var fresh = new List<string>();
            foreach (var word in now)
            {
                DateTime last;
                if (!seen.TryGetValue(word, out last) || (at - last).TotalSeconds > forget) fresh.Add(word);
                seen[word] = at;
            }
            return fresh;
        }
    }

    // The words in an area and where each is, in screenshot pixels.
    static List<Tuple<string, int, int>> WordsIn(Message area)
    {
        if (area == null || (Text(area, "width") == "" && !area.ContainsKey("cells"))) throw new ArgumentException("give the area as x, y, width and height, or as cells");
        var ask = new Message(area) { { "action", "read_picture" } };
        ask["words"] = true;
        var read = Perform(ask);
        if (read.ContainsKey("error")) throw new InvalidOperationException(Text(read, "error"));
        return Regex.Matches(Text(read, "text"), @"^(.+) @ (\d+),(\d+)\r?$", RegexOptions.Multiline).Cast<Match>()
            .Select(m => Tuple.Create(m.Groups[1].Value.Trim('.', ',', ':', ';', '!', '?', '(', ')'), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value)))
            .Where(w => w.Item1 != "").ToList();
    }

    // click with word and in: every place in that area where the word stands.
    static Message ClickWord(Message request)
    {
        try
        {
            var word = Text(request, "word");
            var area = request.ContainsKey("in") ? request["in"] as Message : null;
            var places = Kept(area).Where(w => w.Item1.Equals(word, StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var place in places.Take(30))
            {
                var answer = Performed(new Message { { "action", "click" }, { "x", place.Item2 }, { "y", place.Item3 }, { "brief", true } });
                if (answer.ContainsKey("error")) return answer;
                Thread.Sleep(70);   // a program can drop a click that follows another too closely
            }
            return new Message { { "text", "Clicked " + word + " in " + places.Count + " places." } };
        }
        catch (Exception e) { return Error(e.Message); }
    }

    // Reading where to click takes longer than clicking. keep: seconds lets one reading serve many clicks.
    static string keptArea; static DateTime keptAt; static List<Tuple<string, int, int>> kept;
    static List<Tuple<string, int, int>> Kept(Message area)
    {
        int keep = area == null || Text(area, "keep") == "" ? 0 : Number(area, "keep");
        var key = keep > 0 ? Json().Serialize(area) : null;
        if (key != null && key == keptArea && (DateTime.Now - keptAt).TotalSeconds < keep) return kept;
        var read = WordsIn(area);
        if (key != null) { keptArea = key; keptAt = DateTime.Now; kept = read; }
        return read;
    }

    // ------------------------------------------------------------ teaching a font
    static string Fonts { get { return Path.Combine(Scripts, "fonts"); } }

    static string Samples(string font)
    {
        var path = Path.Combine(Fonts, Notes.Key(font) + ".txt");
        if (!File.Exists(path)) throw new ArgumentException("no font called " + font + " has been learned (picture do: learn)");
        return File.ReadAllText(path);
    }

    // picture do: learn, with cells and the text each shows now.
    static Message LearnFont(Message request)
    {
        var cells = List(request, "cells"); var texts = List(request, "text");
        if (cells == null || texts == null || cells.Count != texts.Count) return Error("give name, cells, and text: what each cell shows, in the same order");
        var got = Ask(new Message { { "action", "read_picture" }, { "cells", cells }, { "glyphs", true } });
        if (got.ContainsKey("error")) return got;
        var lines = Text(got, "text").Split('\n');
        var added = new StringBuilder(); var wrong = new List<string>();
        for (int i = 0; i < texts.Count && i < lines.Length; i++)
        {
            var shapes = lines[i].Substring(lines[i].IndexOf(':') + 1).Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            var text = "" + texts[i];
            if (shapes.Length != text.Length) { wrong.Add(text); continue; }
            for (int j = 0; j < shapes.Length; j++) added.Append(text[j]).Append(' ').Append(shapes[j]).Append('\n');
        }
        Directory.CreateDirectory(Fonts);
        File.AppendAllText(Path.Combine(Fonts, Notes.Key(Text(request, "name")) + ".txt"), added.ToString());
        return new Message { { "text", "Learned " + added.ToString().Count(c => c == '\n') + " characters." + (wrong.Count > 0 ? " Skipped, not one shape per character: " + string.Join(", ", wrong) : "") } };
    }

    static void Watch(Watching w, List<Message> rules, Message with, Message until, int seconds)
    {
        var was = new bool[rules.Count];
        var again = new DateTime[rules.Count];
        var fresh = rules.Select(r => new Fresh()).ToArray();
        var first = rules.Select(r => true).ToArray();
        int errors = 0;
        bool waiting = false;
        playing++;   // on this thread only: none of this is the agent's own doing, to be saved as a script
        reacting = true;
        try
        {
            while (!w.Stop && w.Clock.Elapsed.TotalSeconds < seconds)
            {
                try
                {
                    var pass = Stopwatch.StartNew();
                    for (int i = 0; i < rules.Count && !w.Stop; i++)
                    {
                        var when = rules[i].ContainsKey("when") ? Fill(rules[i]["when"], with) as Message : null;
                        var found = new List<string>();   // what to act on: one round of the steps for each
                        if (when != null && when.ContainsKey("new"))
                        {
                            var area = when["new"] as Message;
                            var words = WordsIn(area).Select(x => x.Item1);
                            var match = Text(when, "match");
                            if (match != "") words = words.Where(x => Regex.IsMatch(x, "^(?:" + match + ")$", RegexOptions.IgnoreCase));
                            var news = fresh[i].Of(words.ToList(), DateTime.Now, Text(when, "forget") == "" ? 60 : Number(when, "forget"));
                            // what is there when watching starts is not news, unless asked for
                            if (!first[i] || Text(when, "now") == "True") found.AddRange(news);
                            first[i] = false;
                        }
                        else
                        {
                            bool holds;
                            if (when != null && when.ContainsKey("filled"))
                            {
                                var ask = new Message((Message)when["filled"]) { { "action", "filled" } };
                                var got = Perform(ask);
                                if (got.ContainsKey("error")) throw new InvalidOperationException(Text(got, "error"));
                                holds = Text(got, "count") != "0";
                            }
                            else holds = when == null || Holds(when, new Playing());
                            int repeat = Text(rules[i], "again") == "" ? 0 : Number(rules[i], "again");
                            if (holds && (!was[i] || (repeat > 0 && DateTime.Now >= again[i]))) { found.Add(""); again[i] = DateTime.Now.AddSeconds(repeat); }
                            was[i] = holds;
                        }
                        foreach (var word in found)
                        {
                            var given = with == null ? new Message() : new Message(with);
                            if (word != "") given["word"] = word;
                            var play = new Playing();
                            var failed = Play(List(rules[i], "steps"), given, play, "");
                            w.Fired[i]++;
                            w.Say("rule " + (i + 1) + (word == "" ? "" : " (" + word + ")") + (failed == null ? "" : ": " + failed));
                            if (play.Finished) { w.Ended = "a stop step"; return; }
                            if (failed != null) throw new InvalidOperationException(failed);
                        }
                    }
                    if (until != null && Holds((Message)Fill(until, with), new Playing())) { w.Ended = "until is so"; return; }
                    w.Passes++;
                    errors = 0;
                    if (waiting) { waiting = false; w.Say("carrying on"); }
                    if (pass.ElapsedMilliseconds < 80) Thread.Sleep(80 - (int)pass.ElapsedMilliseconds);
                }
                catch (Exception e)
                {
                    if (e.Message.Contains("user stopped")) { w.Ended = "the user stopped the agent"; return; }
                    if (e.Message.Contains("took over")) { if (!waiting) { waiting = true; w.Say("you have control: waiting"); } Thread.Sleep(1000); continue; }
                    w.Say(e.Message);
                    if (++errors >= 8) { w.Ended = "it kept failing: " + e.Message; return; }
                    Thread.Sleep(500);
                }
            }
            if (w.Ended == null) w.Ended = w.Stop ? "stopped" : "the time was up";
        }
        finally { playing--; if (w.Ended == null) w.Ended = "it ended unexpectedly"; w.Say("ended: " + w.Ended); }
    }

    static string Watched(Watching w)
    {
        var said = new StringBuilder(w.Ended == null ? "Watching" : "Ended (" + w.Ended + ")");
        said.Append(" after ").Append((int)w.Clock.Elapsed.TotalSeconds).Append("s, ").Append(w.Passes).Append(" looks round; rules fired: ")
            .Append(string.Join(", ", w.Fired.Select((n, i) => (i + 1) + ": " + n))).Append('\n');
        lock (w.Log) foreach (var line in w.Log.Skip(Math.Max(0, w.Log.Count - 12))) said.Append(line).Append('\n');
        return said.ToString();
    }

    public static void StopWatching()
    {
        var w = watching;
        if (w == null) return;
        w.Stop = true;
        if (watcher != null) watcher.Join(5000);
    }

    static Message WatchTool(Message request)
    {
        string todo = Text(request, "do"), name = Notes.Key(Text(request, "name"));
        try
        {
            if (todo == "status") return new Message { { "text", watching == null ? "Nothing has been watched yet." : Watched(watching) } };
            if (todo == "stop") { StopWatching(); return new Message { { "text", watching == null ? "Nothing was being watched." : Watched(watching) } }; }
            var folder = Path.Combine(Scripts, "watch");
            if (todo == "list") return new Message { { "text", Directory.Exists(folder) ? string.Join(", ", Directory.GetFiles(folder, "*.json").Select(Path.GetFileNameWithoutExtension)) : "No saved watches." } };
            if (todo != "start") return Error("do must be start, status, stop or list");
            var path = name == "" ? "" : Path.Combine(folder, name + ".json");
            var given = request;
            var listed = List(request, "rules");
            if (listed == null)
            {
                if (path == "" || !File.Exists(path)) return Error("give rules, or the name of a saved watch");
                var text = File.ReadAllText(path);
                given = Json().Deserialize<Message>(text);
                // one Box did not save is shown to the user first, as scripts are
                if (!Extras.TrustedScripts.Split(';').Contains(Hash(text)))
                {
                    var ok = Ask(new Message { { "action", "confirm_script" }, { "name", name }, { "summary", Summary(new Message { { "steps", List(given, "rules").Cast<Message>().SelectMany(r => List(r, "steps").Cast<object>()).ToList() } }) } });
                    if (ok.ContainsKey("error")) return ok;
                    Trust(text);
                }
                listed = List(given, "rules");
            }
            var rules = listed.OfType<Message>().ToList();
            if (rules.Count == 0 || rules.Count > MostRules || rules.Any(r => List(r, "steps") == null)) return Error("give 1 to " + MostRules + " rules, each {when, steps}");
            var until = given.ContainsKey("until") ? given["until"] as Message : null;
            int seconds = Text(request, "seconds") != "" ? Number(request, "seconds") : Text(given, "seconds") != "" ? Number(given, "seconds") : 300;
            seconds = Math.Max(1, Math.Min(seconds, LongestWatch));
            if (path != "" && List(request, "rules") != null)
            {
                if (HoldsPassword(listed)) return Error("watches never hold passwords");
                var text = Json().Serialize(new Message { { "rules", listed }, { "until", until }, { "seconds", seconds } });
                Directory.CreateDirectory(folder);
                File.WriteAllText(path, text);
                Trust(text);
            }
            StopWatching();
            var w = new Watching { Fired = new int[rules.Count] };
            var with = request.ContainsKey("with") ? request["with"] as Message : null;
            watching = w;
            watcher = new Thread(() => Watch(w, rules, with, until, seconds)) { IsBackground = true, Name = "watch" };
            watcher.Start();
            Thread.Sleep(1200);   // long enough for a mistake in the rules to show
            return new Message { { "text", "Watching for " + seconds + "s in the background; see it with do: status.\n" + Watched(w) } };
        }
        catch (Exception e) { return Error(e.Message); }
    }
}
