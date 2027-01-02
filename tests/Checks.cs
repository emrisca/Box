// Run by check.py. Each line says what was checked; the exit code is the number of failures.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Media;
using Microsoft.Win32;
using System.Windows.Forms;

static class Checks
{
    static int bad, done;
    static void Check(bool ok, string what) { done++; if (!ok) { bad++; Console.WriteLine("FAIL " + what); } }

    [STAThread]
    static int Main(string[] args)
    {
        Rules();
        Files();
        Layout();
        Pictures();
        Commands();
        FreshAgent();
        ScriptsAndPictures();
        Learning();
        Watches();
        Viewer();
        Sounds();
        NewThings();
        Switches();
        if (Array.IndexOf(args, "--ui") >= 0)
        {
            Native.SetProcessDPIAware();
            Popup();
            Player();
            Heard();
            Questions();
            Decided();
            StartScreen();
        }
        Console.WriteLine(bad == 0 ? "ok   " + done + " checks" : bad + " of " + done + " checks failed");
        return bad;
    }

    static void Rules()
    {
        string[,] refused = { { "cmd", "" }, { "CMD.EXE", "" }, { @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe", "" }, { "python.exe", "-c print(1)" },
            { "py", "" }, { "node", "-e 1" }, { "msiexec.exe", "/i x.msi" }, { "x.bat", "" }, { "a/b/run.ps1", "" }, { "explorer.exe", "cmd.exe" },
            { "explorer.exe", "C:\\Users\\a\\Downloads\\tool.exe" }, { "explorer.exe", "\"C:\\Users\\a\\Downloads\\my tool.exe\"" },
            { @"C:\Users\a\Downloads\setup.exe", "" }, { @"%TEMP%\x.exe", "" }, { @"C:\Users\Public\Documents\Box Drop\in\x.exe", "" },
            { "file:///C:/Users/a/Desktop/x.exe", "" }, { @"\\server\share\x.exe", "" }, { @"C:\Users\a\Downloads\game.lnk", "" },
            { "brave.exe", "--gpu-launcher=cmd.exe" } };
        for (int i = 0; i < refused.GetLength(0); i++)
            Check(Risk.Opens(refused[i, 0], refused[i, 1], null), "should refuse " + refused[i, 0] + " " + refused[i, 1]);
        string[,] allowed = { { "notepad.exe", "" }, { "brave", "https://fmhy.net" }, { "brave.exe", "--app=https://example.com/app.js" }, { "https://example.com/x.exe", "" },
            { "ms-settings:privacy", "" }, { "notepad.exe", @"C:\Users\a\Downloads\notes.txt" }, { @"C:\Users\a\Downloads", "" }, { @"C:\Users\a\Documents\report.docx", "" },
            { @"C:\Program Files\VideoLAN\VLC\vlc.exe", "" }, { @"C:\Users\a\AppData\Local\Discord\app-1\Discord.exe", "" }, { @"C:\Users\a\Desktop\Steam.lnk", "" },
            { "steam://open/games", "" }, { "cmder-notes.txt", "" } };
        for (int i = 0; i < allowed.GetLength(0); i++)
            Check(!Risk.Opens(allowed[i, 0], allowed[i, 1], null), "should allow " + allowed[i, 0] + " " + allowed[i, 1]);
        Check(!Risk.Opens(@"C:\Users\Public\Documents\Box Drop\dev1\target.exe", "", @"C:\Users\Public\Documents\Box Drop\dev1"), "the test folder is trusted");
        Check(Risk.Opens(@"C:\Users\Public\Documents\Box Drop\dev1\..\x.exe", "", @"C:\Users\Public\Documents\Box Drop\dev1"), "no climbing out of it");

        Check(Risk.Guarded("windowsdefender", "") && Risk.Guarded("network-proxy", "") && Risk.Guarded("privacy", "Real-time protection"), "security switches ask");
        Check(!Risk.Guarded("notifications", "Do not disturb") && !Risk.Guarded("taskbar", "Task view"), "ordinary switches do not ask");
        Check(Risk.Control("button \"Delete\"") && Risk.Control("button \"Buy now\"") && !Risk.Control("button \"Open\""), "risky button names");
        Check(Risk.MessageBox("edit \"Message #general\"") && !Risk.MessageBox("edit \"Search\""), "message boxes");
        Check(Risk.Command("del x") && !Risk.Command("dir"), "risky commands");
        var none = new Dictionary<string, object>();
        var host = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(AgentHost));
        AgentHost.Locked = true;
        var held = (Dictionary<string, object>)typeof(AgentHost).GetMethod("ToHands", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(host, new object[] { none, "screenshot" });
        AgentHost.Locked = false;
        Check(held.ContainsKey("error") && ((string)held["error"]).Contains("locked"), "a locked PC is said in so many words");
        Check(AgentHost.Patience("apps", none) > 110000 && AgentHost.Patience("download", none) > 130000, "installs and downloads are waited for");
        Check(Risk.Runnable("a.EXE") && Risk.Runnable("a.msi") && !Risk.Runnable("a.zip") && !Risk.Runnable("a.jpg"), "what runs");
    }

    static void Files()
    {
        Check(Risk.FileName("https://x.com/a/b%20c.zip?d=1", "") == "b c.zip", "download name from the address");
        Check(Risk.FileName("https://x.com/", @"..\..\evil.txt") == "evil.txt", "no folders in a download name");
        Check(Risk.FileName("https://x.com/", "") == "download", "a name when there is none");
        var folder = Path.Combine(Path.GetTempPath(), "boxcheck" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var source = Path.Combine(folder, "new"); var target = Path.Combine(folder, "Box.exe");
        File.WriteAllText(source, "new"); File.WriteAllText(target, "old");
        using (new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
        {
            Account.Replace(source, target);
            Check(File.ReadAllText(target) == "new", "a program in use is replaced");
        }
        var replay = Path.Combine(folder, "replay"); Directory.CreateDirectory(replay);
        for (int i = 0; i < 205; i++) File.WriteAllText(Path.Combine(replay, "20270101-" + i.ToString("000000") + ".png"), "x");
        var old = Path.Combine(replay, "20260101-000000.png"); File.WriteAllText(old, "x"); File.SetLastWriteTime(old, DateTime.Now.AddDays(-30));
        var gone = AgentHost.Old(replay);
        Check(gone.Count == 6 && gone.Contains(old) && !gone.Contains(Path.Combine(replay, "20270101-000204.png")), "replay pictures are trimmed: " + gone.Count);
        Directory.Delete(folder, true);
    }

    static void Layout()
    {
        var area = new Rectangle(0, 0, 2560, 1390);
        var grid = Desk.Cells(area, 4, "grid");
        Check(grid.Count == 4 && grid[0].Width == 1280 && grid[3].Right == 2560 && grid[3].Bottom == 1390, "2x2 fills the screen");
        Check(Desk.Cells(area, 3, "columns")[2].Right == 2560 && Desk.Cells(area, 2, "rows")[1].Bottom == 1390, "columns and rows");
        Check(Agent.Parse("ctrl+-").Count == 2 && Agent.Parse("win+r").Count == 2 && Agent.Parse("alt+f4").Count == 2, "key chords");
    }

    // Every tab of the start screen in every theme, drawn off screen. Puts your theme back.
    static void StartScreen()
    {
        var before = Extras.ThemeId;
        try
        {
            foreach (var theme in Theme.All)
            {
                Extras.ThemeId = theme.Id;
                var home = Activator.CreateInstance(typeof(Home), true);
                var window = (System.Windows.Window)typeof(Home).GetField("window", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(home);
                window.Left = -3000; window.WindowStartupLocation = System.Windows.WindowStartupLocation.Manual; window.ShowActivated = false; window.Show();
                foreach (var tab in new[] { "SetupTab", "AgentTab", "OptionsTab" })
                {
                    ((System.Windows.Controls.Button)window.FindName(tab)).RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    window.Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(delegate { }));
                    var rows = (System.Windows.Controls.Panel)typeof(Home).GetField("rows", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(home);
                    Check(rows.Children.Count >= 3 && window.ActualWidth > 300 && window.ActualHeight > 300, theme.Name + " " + tab + " draws");
                }
                window.Close();
            }
            // A 720 pixel screen less the taskbar: everything still fits, with Start Box on it.
            Home.ShortScreen = 672;
            var small = Activator.CreateInstance(typeof(Home), true);
            var view = (System.Windows.Window)typeof(Home).GetField("window", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(small);
            view.Left = -3000; view.WindowStartupLocation = System.Windows.WindowStartupLocation.Manual; view.ShowActivated = false; view.Show();
            foreach (var tab in new[] { "SetupTab", "AgentTab", "OptionsTab" })
            {
                ((System.Windows.Controls.Button)view.FindName(tab)).RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                view.Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(delegate { }));
                Check(view.ActualHeight <= 673, tab + " fits a short screen: " + view.ActualHeight);
            }
            view.Close();
            Home.ShortScreen = 0;
        }
        finally { Extras.ThemeId = before; }
    }

    static void Pictures()
    {
        using (var picture = new Bitmap(520, 140))
        {
            using (var g = Graphics.FromImage(picture))
            using (var font = new Font("Segoe UI", 20))
            {
                g.Clear(Color.Black);
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                g.DrawString("Start new game", font, Brushes.White, 40, 20);
                g.DrawString("Quit to desktop", font, Brushes.White, 40, 80);
            }
            try
            {
                var lines = Desk.Lines(picture);
                Check(lines.Count == 2 && lines[0].Text == "Start new game" && lines[1].Text == "Quit to desktop", "text is read from a picture: " + string.Join(" / ", lines.ConvertAll(l => l.Text)));
                Check(lines.Count == 2 && lines[0].Box.Contains(100, 40) && lines[1].Box.Y > lines[0].Box.Bottom - 5, "with where each line is");
            }
            catch (Exception e)
            {
                if (!e.Message.Contains("no text recognition")) throw;
                Console.WriteLine("skip reading pictures: " + e.Message);   // a build server without a language pack
            }
        }
    }

    static void Commands()
    {
        Check(!Desk.MayEnd("explorer") && !Desk.MayEnd("Box") && !Desk.MayEnd("csrss") && Desk.MayEnd("notepad"), "what may be ended");
        var said = (string)Desk.Run(new Dictionary<string, object> { { "command", "echo one; Start-Sleep 2; echo two" }, { "background", true } }, 10)["text"];
        Check(said.StartsWith("Started as job 1"), "a background command starts at once: " + said);
        var ask = new Dictionary<string, object> { { "job", 1 } };
        var all = "";
        for (int i = 0; i < 60 && !all.Contains("ended"); i++) { System.Threading.Thread.Sleep(250); all += (string)Desk.Run(ask, 10)["text"]; }
        Check(all.Contains("one") && all.Contains("two") && all.Contains("ended, exit code 0"), "its output and end are reported: " + all.Replace('\n', ' '));
        Desk.Run(new Dictionary<string, object> { { "command", "Start-Sleep 60" }, { "background", true } }, 10);
        var stopped = (string)Desk.Run(new Dictionary<string, object> { { "job", 2 }, { "stop", true } }, 10)["text"];
        Check(stopped.Contains("ended"), "it can be stopped: " + stopped);
    }

    static void Learning()
    {
        var steps = new object[] { new Dictionary<string, object> { { "action", "open" }, { "target", "librewolf" }, { "arguments", "https://www.example.org/form" } } };
        Check(Agent.AppOf(steps) == "example.org", "a script belongs to the site it opens: " + Agent.AppOf(steps));
        var folder = Path.Combine(Path.GetTempPath(), "boxlearn" + Guid.NewGuid().ToString("N"));
        Learned.Ran(folder, "a", true, 20); Learned.Ran(folder, "a", true, 12); Learned.Ran(folder, "a", false, 3);
        var said = Learned.Said(Learned.All(folder)["a"]);
        Check(said == "worked 2 of 3, 12.0s (first 20.0s)", "runs are counted: " + said);
        File.WriteAllText(Path.Combine(folder, "a.json"), "{\"about\":\"does it\",\"app\":\"example.org\",\"params\":[\"who\"],\"steps\":[]}");
        var offered = Learned.For(folder, "example.org");
        Check(offered.Contains("a (with: who): does it [worked 2 of 3") && Learned.For(folder, "other") == "", "and offered for that site: " + offered);
        Directory.Delete(folder, true);
        using (var one = new Bitmap(48, 48))
        using (var two = new Bitmap(48, 48))
        {
            using (var g = Graphics.FromImage(one)) g.Clear(Color.SeaGreen);
            using (var g = Graphics.FromImage(two)) g.Clear(Color.SeaGreen);
            Check(Desk.Differing(one, two) == 0, "the same spot looks the same");
            using (var g = Graphics.FromImage(two)) g.FillRectangle(Brushes.Firebrick, 0, 0, 48, 30);
            Check(Desk.Differing(one, two) > 0.5, "a changed one does not: " + Desk.Differing(one, two));
        }
    }

    static void Watches()
    {
        var fresh = new Agent.Fresh();
        var start = DateTime.Now;
        Check(string.Join(",", fresh.Of(new[] { "4", "17" }, start, 30)) == "4,17", "all is new at first");
        Check(string.Join(",", fresh.Of(new[] { "17", "23" }, start.AddSeconds(5), 30)) == "23", "then only what turns up");
        Check(string.Join(",", fresh.Of(new[] { "4" }, start.AddSeconds(60), 30)) == "4", "and again after staying away");
        // shapes: two bars side by side spell what they were taught, whatever their size
        Func<int, bool[,]> draw = size =>
        {
            var ink = new bool[size * 2, size * 2];
            for (int y = size / 3; y < size * 3 / 2; y++) { ink[size / 2, y] = true; ink[size / 2 + 1, y] = true; }
            for (int x = size; x < size * 3 / 2; x++) for (int y = size / 3; y < size / 3 + 3; y++) ink[x, y] = true;
            for (int y = size / 3; y < size * 3 / 2; y++) ink[size * 3 / 2, y] = true;
            return ink;
        };
        var shapes = Desk.Glyphs(draw(20));
        Check(shapes.Count == 2, "two shapes are two characters: " + shapes.Count);
        var samples = new List<Tuple<char, float[]>> { Tuple.Create('1', shapes[0]), Tuple.Create('7', shapes[1]) };
        Check(Desk.Spell(Desk.Glyphs(draw(20)), samples) == "17", "and are read back");
        Check(Desk.Spell(new List<float[]> { new float[217] }, samples) == "", "what is like nothing is not guessed");
    }

    static void Sounds()
    {
        var audio = new byte[48000 * 8];
        Check(Desk.Peak(audio) == 0, "silence has no peak");
        BitConverter.GetBytes(-0.5f).CopyTo(audio, 800);
        var wav = Desk.Wav(audio);
        Check(Desk.Peak(audio) == 0.5f && wav.Length == 44 + 48000 * 4 && BitConverter.ToInt16(wav, 44 + 400) == -16383, "sound is measured and written as a WAV: " + wav.Length);
    }

    // The phone viewer over this PC's own loopback, with pretend Box behind it.
    static void Viewer()
    {
        var done = new List<string>();
        var key = RemoteView.NewKey();
        Check(key.Length == 32 && key != RemoteView.NewKey() && RemoteView.Hash(key) != key, "a long random key, kept as a hash");
        using (var view = new RemoteView(System.Net.IPAddress.Loopback, 0, RemoteView.Hash(key), () => new byte[] { 1, 2, 3 },
            () => new Dictionary<string, object> { { "doing", "Agent ready" } }, (what, text) => done.Add(what + " " + text)))
        {
            Func<string, string, string, string, Tuple<int, string>> ask = (method, path, used, body) =>
            {
                var request = (System.Net.HttpWebRequest)System.Net.WebRequest.Create("http://127.0.0.1:" + view.Listening + path);
                request.Method = method; request.Proxy = null; request.KeepAlive = false;
                request.ServicePoint.Expect100Continue = false;
                if (used != null) request.Headers["X-Box-Key"] = used;
                if (body != null) using (var to = request.GetRequestStream()) { var bytes = System.Text.Encoding.UTF8.GetBytes(body); to.Write(bytes, 0, bytes.Length); }
                try { using (var reply = (System.Net.HttpWebResponse)request.GetResponse()) return Tuple.Create((int)reply.StatusCode, new StreamReader(reply.GetResponseStream()).ReadToEnd()); }
                catch (System.Net.WebException e) { return Tuple.Create((int)((System.Net.HttpWebResponse)e.Response).StatusCode, ""); }
            };
            var page = ask("GET", "/", null, null);
            Check(page.Item1 == 200 && page.Item2.Contains("Take over") && !page.Item2.Contains(key), "the page needs no key and holds none");
            Check(ask("GET", "/state", null, null).Item1 == 403 && ask("GET", "/picture", "nope", null).Item1 == 403 && ask("POST", "/act", null, "{\"do\":\"stop\"}").Item1 == 403 && done.Count == 0, "nothing else without the key");
            Check(ask("GET", "/state", key, null).Item2.Contains("Agent ready") && ask("GET", "/picture", key, null).Item1 == 200, "state and picture with it");
            Check(ask("POST", "/act", key, "{\"do\":\"stop\"}").Item1 == 200 && ask("POST", "/act", key, "{\"do\":\"answer\",\"text\":\"Blue\"}").Item1 == 200 && string.Join("|", done) == "stop |answer Blue", "buttons and answers arrive: " + string.Join("|", done));
            Check(ask("POST", "/act", key, "{\"do\":\"click\"}").Item1 == 400 && ask("GET", "/nothing", key, null).Item1 == 404, "nothing else can be asked for");
            Check(ask("POST", "/act", key, "{\"do\":\"approve\",\"text\":\"x\"}").Item1 == 200 && done[done.Count - 1] == "approve x", "an approval is passed on with the question it answers");
            for (int i = 0; i < 12; i++) ask("GET", "/state", "wrong", null);
            Check(ask("GET", "/state", key, null).Item1 == 429, "many wrong keys lock it for a minute");
        }
    }

    static void ScriptsAndPictures()
    {
        var with = new Dictionary<string, object> { { "url", "https://example.com" }, { "n", 3 } };
        var filled = (Dictionary<string, object>)Agent.Fill(new Dictionary<string, object> { { "target", "{url}" }, { "deep", new object[] { "{n} times" } } }, with);
        Check((string)filled["target"] == "https://example.com" && (string)((List<object>)filled["deep"])[0] == "3 times", "a script's blanks are filled, however deep");
        try { Agent.Fill("{missing}", with); Check(false, "a missing blank is an error"); } catch (ArgumentException e) { Check(e.Message.Contains("missing"), "a missing blank is named"); }
        var secret = typeof(Agent).GetMethod("HoldsPassword", BindingFlags.NonPublic | BindingFlags.Static);
        Func<string, string, bool> holds = (name, text) => (bool)secret.Invoke(null, new object[] { new object[] { new Dictionary<string, object> { { "action", "type" }, { "name", name }, { "text", text } } } });
        Check(holds("Password", "abc123") && holds("PIN", "1234") && !holds("Password", "{password}") && !holds("Search", "abc") && !holds("Shipping", "abc"), "passwords are never saved in a script");
        foreach (var pair in Agent.BuiltIn)
        {
            var script = new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Dictionary<string, object>>(pair.Value);
            Check(script.ContainsKey("steps") && Agent.Summary(script).Length > 10, "built-in script " + pair.Key);
        }
        // pictures: one shape among others, twice
        using (var screen = new Bitmap(640, 400))
        using (var part = new Bitmap(48, 48))
        {
            Action<Graphics, int, int> draw = (g, x, y) => { g.FillEllipse(Brushes.SeaGreen, x + 6, y + 6, 30, 30); g.FillRectangle(Brushes.Firebrick, x + 24, y + 24, 20, 20); };
            using (var g = Graphics.FromImage(screen)) { g.Clear(Color.White); draw(g, 101, 53); draw(g, 407, 251); g.FillRectangle(Brushes.SeaGreen, 250, 150, 30, 30); }
            using (var g = Graphics.FromImage(part)) { g.Clear(Color.White); draw(g, 0, 0); }
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var found = Desk.Match(screen, part);
            Check(found.Count == 2 && found.Exists(r => r.X == 101 && r.Y == 53) && found.Exists(r => r.X == 407 && r.Y == 251), "a picture is found each place it is: " + string.Join(" ", found));
            Check(clock.ElapsedMilliseconds < 1500, "quickly: " + clock.ElapsedMilliseconds + " ms");
            using (var g = Graphics.FromImage(part)) { g.Clear(Color.White); g.FillPolygon(Brushes.Navy, new[] { new Point(2, 46), new Point(24, 2), new Point(46, 46) }); }
            Check(Desk.Match(screen, part).Count == 0, "and not where it is not");
        }
    }

    // What a newcomer to the tools tripped on.
    static void FreshAgent()
    {
        Check(Agent.Parse("escape").Count == 1 && Agent.Parse("return").Count == 1 && Agent.Parse("control+pgdn").Count == 2, "the other names of keys");
        var paragraph = new string('a', 900) + " the tower is 330 m tall " + new string('b', 900);
        var cut = Desk.Snippet(paragraph, new[] { "330 m" });
        Check(cut.Contains("330 m") && cut.Length < 300 && cut.StartsWith("..."), "a long paragraph is cut around what was looked for: " + cut.Length);
        Check(Desk.Snippet("short line 330 m", new[] { "330" }) == "short line 330 m", "short lines are left alone");
        foreach (string word in new[] { "read_picture", "seen", "status", "steps" }) Check(Guide.ForAgents.Contains(word), "agents are told about " + word);
    }

    static void NewThings()
    {
        Check(Guide.Next(false, false, false, "on") == Guide.Step.Desktop && Guide.Next(true, true, true, "on") == Guide.Step.Password
            && Guide.Next(true, false, false, "on") == Guide.Step.AgentMode && Guide.Next(true, false, true, "on") == Guide.Step.Connect
            && Guide.Next(true, false, true, "on copied") == Guide.Step.Show && Guide.Next(true, false, true, "on copied shown") == Guide.Step.Done, "the guide's steps come in order");
        Check(Notes.Key(@"C:\Program Files\Steam\Steam.exe") == "steam" && Notes.Key("https://www.fmhy.net/x?y=1") == "fmhy.net" && Notes.Key(@"..\..\evil") == "evil" && Notes.Key("..") == "", "note names are safe");
        var folder = Path.Combine(Path.GetTempPath(), "boxnotes" + Guid.NewGuid().ToString("N"));
        Notes.Handle(folder, "Steam", "library is top left");
        Check(Notes.Handle(folder, "steam.exe", "").Contains("top left") && Notes.Handle(folder, "", "").Contains("steam"), "a note comes back");
        for (int i = 0; i < 100; i++) Notes.Handle(folder, "Steam", new string('x', 90) + " " + i);
        var kept = Notes.Read(folder, "Steam");
        Check(kept.Length <= 4000 && kept.Contains(" 99") && !kept.Contains("top left"), "old notes make room: " + kept.Length);
        Directory.Delete(folder, true);
        Check(Notices.Words("<toast><visual><binding><text>Anna</text><text>Lunch &amp; coffee?</text></binding></visual></toast>") == "Anna | Lunch & coffee?", "a notification's words");
        Check(Notices.Read("zzz-nothing-says-this").Contains("o "), "the notification list can be read");
        Check(Desk.Near(Color.FromArgb(10, 250, 10), Color.Lime) && !Desk.Near(Color.Green, Color.Lime), "colours that are close enough");
        var line = new Desk.Word { Text = "Press Start game now", Box = new Rectangle(0, 0, 200, 20), Parts = new List<Desk.Word> {
            new Desk.Word { Text = "Press", Box = new Rectangle(0, 0, 40, 20) }, new Desk.Word { Text = "Start", Box = new Rectangle(50, 0, 40, 20) },
            new Desk.Word { Text = "game!", Box = new Rectangle(100, 0, 40, 20) }, new Desk.Word { Text = "now", Box = new Rectangle(150, 0, 30, 20) } } };
        var lines = new List<Desk.Word> { line };
        var spots = Desk.Spots(lines, "start game");
        Check(spots.Count == 1 && spots[0].Box == new Rectangle(50, 0, 90, 20), "words inside a line are located");
        Check(Desk.Spots(lines, "tart").Count == 0 && Desk.Spots(lines, "").Count == 0, "parts of words do not count");
    }

    // The Allow or Deny window answered from elsewhere, as the phone does.
    static void Decided()
    {
        foreach (bool allow in new[] { true, false })
        {
            var timer = new System.Threading.Timer(delegate { Risk.Decide(allow); }, null, 700, System.Threading.Timeout.Infinite);
            Check(Risk.Ask("press \"Delete\"", 10) == allow && Risk.Waiting == "", "answered from the phone: " + allow);
            timer.Dispose();
        }
    }

    // The question window for real, answered by pressing its own button.
    static void Questions()
    {
        var window = Question.Open("Which colour?", new List<string> { "Red", "Blue" });
        Check(window != null && !window.Settled.WaitOne(300), "the question waits for an answer");
        window.Invoke(new Action(delegate
        {
            foreach (Control stack in window.Controls) foreach (Control c in stack.Controls) if (c is Button && c.Text == "Blue") ((Button)c).PerformClick();
        }));
        Check(window.Settled.WaitOne(3000) && window.Answer == "Blue", "the answer comes back");
        window = Question.Open("Anything?", new List<string>());
        window.Withdraw();
        Check(window.Settled.WaitOne(3000) && window.Answer == null, "withdrawn means no answer");
    }

    // The Set up switches: your own ones for real, then put back; the machine-wide ones against a scratch key.
    static void Switches()
    {
        const string run = @"Software\Microsoft\Windows\CurrentVersion\Run", mine = @"Software\Box", scratch = @"Software\BoxChecks";
        object sound, account = null, password = null;
        using (var k = Registry.CurrentUser.CreateSubKey(run)) sound = k.GetValue("BoxSound");
        using (var k = Registry.CurrentUser.CreateSubKey(mine)) { account = k.GetValue("Account"); password = k.GetValue("Password"); }
        try
        {
            Settings.SetSound(true); Check(Settings.Sound, "faster sound turns on");
            Settings.SetSound(false); Check(!Settings.Sound, "faster sound turns off");
            // made-up accounts, so a really saved password is never touched
            Settings.Remember("PC\\boxcheck1", "not a real password");
            Settings.Remember("PC\\boxcheck2", "another made up one");
            string who, what;
            Check(Settings.Recall("boxcheck1", out who, out what) && who == "PC\\boxcheck1" && what == "not a real password"
                && Settings.Recall("boxcheck2", out who, out what) && what == "another made up one", "each account keeps its own sign-in");
            var stored = (byte[])Registry.CurrentUser.OpenSubKey(mine + @"\SignIns\boxcheck1").GetValue("Password");
            Check(!System.Text.Encoding.UTF8.GetString(stored).Contains("not a real"), "it is stored encrypted");
            Settings.Forget("boxcheck1");
            Check(!Settings.RememberedFor("boxcheck1") && Settings.RememberedFor("boxcheck2"), "Forget removes only that one");
            Settings.Forget("boxcheck2");
            Check(Settings.Slot("MicrosoftAccount\\someone@example.com") == Environment.UserName, "a Microsoft account is yours");
        }
        finally
        {
            using (var k = Registry.CurrentUser.CreateSubKey(run)) if (sound != null) k.SetValue("BoxSound", sound); else k.DeleteValue("BoxSound", false);
            using (var k = Registry.CurrentUser.CreateSubKey(mine))
            {
                if (account != null) k.SetValue("Account", account); else k.DeleteValue("Account", false);
                if (password != null) k.SetValue("Password", password, RegistryValueKind.Binary); else k.DeleteValue("Password", false);
            }
        }
        var real = Settings.Machine;
        try
        {
            using (var fake = Registry.CurrentUser.CreateSubKey(scratch))
            {
                fake.CreateSubKey(@"SYSTEM\CurrentControlSet\Control\Terminal Server\WinStations").Close();
                fake.CreateSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\PasswordLess\Device").Close();
                Settings.Machine = fake;
                Check(!Settings.Smooth && !Settings.HasHello && Settings.Password, "a clean PC: not smooth, no Hello setting, passwords work");
                Check(Settings.Admin("smooth", true) == 0 && Settings.Smooth, "smooth picture turns on");
                Check(Settings.Admin("smooth", false) == 0 && !Settings.Smooth, "smooth picture turns off");
                Check(Settings.Admin("password", false) == 0 && !Settings.Password && Settings.HasHello, "Hello only blocks passwords");
                Check(Settings.Admin("password", true) == 0 && Settings.Password, "password sign-in turns on");
            }
        }
        finally { Settings.Machine = real; Registry.CurrentUser.DeleteSubKeyTree(scratch, false); }
    }

    // Plays the done chime and listens to the PC the way the sound helper does. Makes the sound once.
    static void Heard()
    {
        var wav = Assembly.GetExecutingAssembly().GetManifestResourceStream("done.wav");
        Check(wav != null, "the chime is built in");
        var heard = new MemoryStream();
        var until = DateTime.Now.AddMilliseconds(1500);
        var player = new SoundPlayer(wav); player.Load(); player.Play();
        try { Sound.Capture(heard, delegate { return DateTime.Now < until; }); }
        catch (Exception e) { Check(false, "sound capture: " + e.Message); return; }
        var bytes = heard.ToArray();
        bool loud = false;
        for (int i = 0; i + 4 <= bytes.Length && !loud; i += 4) loud = Math.Abs(BitConverter.ToSingle(bytes, i)) > 0.001f;
        Check(bytes.Length % 8 == 0 && loud, "the sound helper's capture hears it (is the PC muted?): " + bytes.Length + " bytes");
    }

    // The real Allow/Deny window on your desktop: each way out of it.
    static bool Answer(string press, out string shown)
    {
        var picture = "";
        var timer = new Timer { Interval = 250 };
        timer.Tick += delegate
        {
            foreach (Form f in Application.OpenForms)
            {
                if (f.Text != "Box" || press == "wait") continue;
                timer.Stop();
                foreach (Control c in f.Controls) picture += c.Text + "|";
                if (press == "close") { f.Close(); return; }
                if (press == "enter") { ((Button)f.AcceptButton).PerformClick(); return; }
                if (press == "esc") { ((Button)f.CancelButton).PerformClick(); return; }
                foreach (Control c in f.Controls) if (c is Button && c.Text == press) { ((Button)c).PerformClick(); return; }
            }
        };
        timer.Start();
        bool said = Risk.Ask("Click button \"Delete\"", press == "wait" ? 1 : 60);
        timer.Dispose();
        shown = picture;
        return said;
    }

    static void Popup()
    {
        string shown;
        Check(Answer("Allow", out shown), "Allow allows");
        Check(shown.Contains("Allow it?") && shown.Contains("Delete") && shown.Contains("Deny"), "the popup says what is asked");
        Check(!Answer("Deny", out shown), "Deny denies");
        Check(!Answer("enter", out shown), "Enter denies");
        Check(!Answer("esc", out shown), "Escape denies");
        Check(!Answer("close", out shown), "closing the window denies");
        Check(!Answer("wait", out shown), "no answer denies");
    }

    static void Player()
    {
        var kept = Extras.MiniPlace;
        try
        {
            Extras.MiniPlace = "";
            var mini = new MiniPlayer(new Form(), delegate { return null; });
            var picture = new Bitmap(640, 360); var png = new MemoryStream(); picture.Save(png, ImageFormat.Png);
            mini.Show(); mini.Show(png.ToArray()); Application.DoEvents();
            float scale; using (var g = mini.CreateGraphics()) scale = g.DpiX / 96;
            Check(Math.Abs((mini.Height - 40 * scale) / mini.Width - 9.0 / 16) < 0.01, "the mini player takes the desktop's shape");
            var button = typeof(MiniPlayer).GetMethod("Button", BindingFlags.NonPublic | BindingFlags.Instance);
            var a = (Rectangle)button.Invoke(mini, new object[] { 0 }); var b = (Rectangle)button.Invoke(mini, new object[] { 1 }); var c = (Rectangle)button.Invoke(mini, new object[] { 2 });
            Check(a.Right <= b.Left && b.Right <= c.Left && c.Right <= mini.ClientSize.Width, "its buttons do not overlap");
            mini.Close();
        }
        finally { Extras.MiniPlace = kept; }
    }
}
