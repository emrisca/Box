// A desktop for an agent. Off unless Agent mode is turned on. Three small parts, one JSON object per line:
//   Box.exe agent [auto]   the hands, inside the Box window: screenshots, mouse, keyboard, opening things
//   AgentHost              in the Box window: passes requests to the hands, logs them, and can stop them
//   Box.exe mcp            what an agent (Hermes, Claude Code, ...) starts on your desktop to reach Box
// Both links are named pipes on this PC. Nothing listens on the network.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Message = System.Collections.Generic.Dictionary<string, object>;

static partial class Agent
{
    public const string Hands = "Box.agent.hands", Control = "Box.agent.control";
    const int Widest = 1366;   // screenshots are scaled to this width at most, and positions are in screenshot pixels

    static JavaScriptSerializer Json() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; }
    static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

    public static void Send(Stream to, object message)
    {
        var bytes = Utf8.GetBytes(Json().Serialize(message) + "\n");
        to.Write(bytes, 0, bytes.Length); to.Flush();
    }

    public static Message Receive(StreamReader from)
    {
        string line = from.ReadLine();
        return line == null ? null : Json().Deserialize<Message>(line);
    }

    public static Message Error(string text) { return new Message { { "error", text } }; }
    public static string Text(Message m, string key) { object v; return m.TryGetValue(key, out v) && v != null ? v.ToString() : ""; }
    public static int Number(Message m, string key)
    {
        object v;
        if (!m.TryGetValue(key, out v) || v == null) throw new ArgumentException("\"" + key + "\" is needed");
        return Convert.ToInt32(v);
    }

    // ------------------------------------------------------------ the hands, inside the second desktop
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);

    // From RunOnce, which Windows runs sooner than startup programs: start the helper and get out of the way.
    public static void Launch()
    {
        if (GetSystemMetrics(0x1000) != 0)
            using (Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, "agent auto") { UseShellExecute = false })) { }
    }

    public static void Helper(bool auto)
    {
        if (GetSystemMetrics(0x1000) == 0)
        {
            if (!auto) MessageBox.Show("Run this inside the Box window.", "Box agent");
            return;
        }
        bool first;
        using (new Mutex(true, "Local\\Box.agent", out first))
        {
            if (!first) return;
            Native.SetProcessDPIAware();
            Pointer.RestoreArrow();   // in case a previous helper was ended while the arrow was blank
            AppDomain.CurrentDomain.ProcessExit += delegate { Pointer.RestoreArrow(); };
            var work = new Thread(Serve) { IsBackground = true };
            work.SetApartmentState(ApartmentState.STA);
            work.Start();
            work.Join();
        }
    }

    // Waits for the Box window to offer the pipe, which it only does in Agent mode, then answers requests.
    public static void Serve()
    {
        var lost = Stopwatch.StartNew();
        while (true)
        {
            // A test copy (its pipes are renamed) leaves a minute after its test host has gone.
            if (Hands.StartsWith("Box.dev") && lost.Elapsed.TotalSeconds > 60) return;
            try
            {
                using (var pipe = new NamedPipeClientStream(".", Hands, PipeDirection.InOut, PipeOptions.None, TokenImpersonationLevel.Identification))
                {
                    pipe.Connect(2000);
                    lost.Reset();
                    var from = new StreamReader(pipe, Utf8);
                    Message request;
                    while ((request = Receive(from)) != null)
                    {
                        Message answer;
                        try { answer = Do(request); }
                        catch (Exception e) { answer = Error(e.Message); }
                        Send(pipe, answer);
                    }
                }
            }
            catch (Exception) { Thread.Sleep(1000); }
            Pointer.Release();   // the Box window is gone
            if (!lost.IsRunning) lost.Restart();
        }
    }

    // Asked fresh each time: Screen.PrimaryScreen keeps the old size after the Box window is resized.
    public static Rectangle Desktop_() { return new Rectangle(0, 0, GetSystemMetrics(0), GetSystemMetrics(1)); }

    static double Scale() { return Math.Min(1.0, (double)Widest / Agent.Desktop_().Width); }

    // Seconds an action may take, from the request, within limits. The host waits a little longer than this.
    public static int Seconds(Message m)
    {
        bool run = Text(m, "action") == "run";
        if (Text(m, "now") == "True") return 0;   // a script looking once, without waiting
        int asked = Text(m, "seconds") == "" ? (run ? 60 : 20) : Number(m, "seconds");
        return Math.Max(1, Math.Min(asked, run ? 120 : 60));
    }

    static void Move(Message m, string x, string y)
    {
        if (x == "x" && Text(m, "ref") != "") { var at = Desk.Centre(Text(m, "ref")); Pointer.Glide(at, Caption(m, "Clicking " + Desk.Name(Text(m, "ref"))), Desk.Bounds(Text(m, "ref"))); return; }
        var screen = Agent.Desktop_();
        int px = (int)Math.Round(Number(m, x) / Scale()), py = (int)Math.Round(Number(m, y) / Scale());
        if (px < 0 || py < 0 || px >= screen.Width || py >= screen.Height) throw new ArgumentException("that position is outside the screen");
        // (a step in the middle of a batch or script was planned before the screen changed, so only windows count there)
        if (x == "x") Desk.MustBeAsSeen(new Point(px, py), Text(m, "brief") != "True" && Text(m, "action") == "click");
        string what = Text(m, "action") == "scroll" ? "Scrolling" : Text(m, "action") == "drag" ? "Dragging" : "Clicking";
        Pointer.Glide(new Point(px, py), Caption(m, what), Rectangle.Empty);
    }

    // The agent's own note if it gave one, so you can see why as well as what.
    static string Caption(Message m, string otherwise) { return Text(m, "note") != "" ? Text(m, "note") : otherwise; }

    static System.Collections.Generic.List<string> lastWords;
    static long lastFront;
    internal static string Version { get { return System.Reflection.Assembly.GetExecutingAssembly().GetName().Version.ToString(3); } }
    static System.Collections.Generic.HashSet<long> known;   // the windows the agent has been told about
    static DateTime lastRead;

    // Actions that change something answer with what changed; a picture only if screenshot is true.
    static Message Do(Message m)
    {
        string action = Text(m, "action");
        // Whatever the agent is told next is what it acts on: note where the windows are when that is said.
        bool looked = Text(m, "quiet") != "True" && " screenshot read_screen read_text read_picture find_pictures list_windows click drag scroll type key open window arrange wait_for settings ".IndexOf(" " + action + " ") >= 0;
        bool showed = " screenshot read_screen read_picture find_pictures ".IndexOf(" " + action + " ") >= 0;
        bool acted = " click drag scroll type key open window arrange settings ".IndexOf(" " + action + " ") >= 0;
        // an act that asks for a picture back has shown the agent the screen again
        if (acted && Text(m, "screenshot") == "True") { acted = false; showed = true; }
        try { return DoIt(m, action); }
        finally { if (looked) Desk.Remember(showed, acted); }
    }

    static Message DoIt(Message m, string action)
    {
        Pointer.On = Text(m, "cursor") != "False";
        Pointer.Brisk = Text(m, "brief") == "True";
        if (" click drag scroll type key open window arrange ".IndexOf(" " + action + " ") < 0) return Act(m);
        var before = Desk.Look();
        // A window that turned up after the last answer (a slow Save dialog) would otherwise never be mentioned.
        var late = Desk.Unseen(known, before);
        // What was written on the front window, to report what is new. Not in the middle of a batch, except around Enter.
        bool tell = " click type key ".IndexOf(" " + action + " ") >= 0 && (Text(m, "brief") != "True" || action == "key");
        // The last reading is the "before" of the next action, which saves reading the window twice.
        var wordsBefore = !tell ? null : lastWords != null && lastFront == before.Front && (DateTime.Now - lastRead).TotalSeconds < 20 ? lastWords : Desk.Words();
        lastWords = null;
        var answer = Act(m);
        if (answer.ContainsKey("error")) return answer;
        string nothing = action == "open" ? Desk.Opened(before, Text(m, "target")) : null;
        if (action == "open") { var asked = Desk.PickAnApp(); if (asked != null) return Error(asked); }
        // In the middle of a batch only wait as long as it takes, unless a window came or went.
        // The window's words are read while we wait for the screen to hold still, and read again if it moved after that.
        System.Collections.Generic.List<string> early = null; Thread reader = null; bool moved = false;
        if (Text(m, "brief") != "True") Desk.Settle(2, 2500, !tell ? (Action<bool>)null : delegate(bool still)
        {
            if (!still) moved = reader != null;
            else if (reader == null) { reader = new Thread(delegate() { early = Desk.Words(); }) { IsBackground = true }; reader.Start(); }
        });
        // A window that just opened is still sliding into place and may not take a click yet, even in a batch.
        else { Thread.Sleep(60); if (Desk.WindowsChanged(before)) { Desk.Settle(); if (action == "open") Thread.Sleep(500); } }
        var changes = Desk.Changes(before, Desk.Look(), Scale());
        known = new System.Collections.Generic.HashSet<long>(Desk.Look().Windows.Keys);
        if (late != "") changes["text"] = changes["text"] + late;
        // after opening something in a window already there (a new browser tab), say what is showing now
        if (action == "open" && !changes["text"].ToString().Contains("In front:")) changes["text"] = changes["text"] + "\nIn front: " + Desk.FrontTitle();
        if (nothing != null) changes["text"] = nothing + "\n" + changes["text"];
        foreach (var told in new[] { "named", "secret" }) if (answer.ContainsKey(told)) changes[told] = answer[told];
        if (answer.ContainsKey("unfocused")) changes["text"] = changes["text"] + "\nNothing that takes text seemed to have the keyboard: unless this is a game, click the field and type again.";
        if (action == "arrange") changes["text"] = answer["text"];
        else if (answer.ContainsKey("text")) changes["text"] = answer["text"] + "\n" + changes["text"];
        var after = tell ? Desk.Look() : null;
        if (tell && after.Front == before.Front)
        {
            if (reader != null) reader.Join();
            lastWords = early != null && !moved ? early : Desk.Words(); lastFront = after.Front; lastRead = DateTime.Now;
            string fresh = Desk.NewWords(wordsBefore, lastWords);
            if (fresh != "") changes["text"] = changes["text"].ToString().Replace(" Windows and focus are as before, which is normal inside a page or a game; check with wait_for, read_picture or screenshot.", "") + fresh;
        }
        if (action == "open" && Text(m, "read") == "True" && nothing == null)
        {
            Desk.Settle(15, 12000);   // a page is still filling in when its window appears
            var read = Desk.ReadText("", Text(m, "find"), 0, false);
            // A window can be up, and even titled, a moment before its page can be read.
            for (var since = System.Diagnostics.Stopwatch.StartNew(); since.Elapsed.TotalSeconds < 8; read = Desk.ReadText("", Text(m, "find"), 0, false))
            {
                string so = Agent.Text(read, "text");
                if (so.Length > 300 && !so.Contains("No document text here") && !so.Contains("\" is not in the text")) break;
                Thread.Sleep(700);
            }
            changes["text"] = changes["text"] + "\n" + read["text"];
        }
        if (Text(m, "screenshot") != "True") return changes;
        var picture = Screenshot(m);
        picture["text"] = changes["text"];
        return picture;
    }

    static Message Act(Message m)
    {
        var done = new Message { { "ok", true } };
        string action = Text(m, "action");
        switch (action)
        {
            case "screenshot": return Screenshot(m);
            case "describe":
                if (Text(m, "name") != "") m["ref"] = Desk.Named(Text(m, "name"), Text(m, "window"), Scale());
                Point? at = null;
                if (Text(m, "x") != "") at = new Point((int)(Number(m, "x") / Scale()), (int)(Number(m, "y") / Scale()));
                using (at == null ? null : Pointer.Aside()) return new Message { { "name", Desk.At(at, Text(m, "ref")) }, { "ref", Text(m, "ref") } };
            case "exists": return new Message { { "ok", System.IO.File.Exists(Environment.ExpandEnvironmentVariables(Text(m, "path"))) } };
            case "release": Pointer.Release(); return done;
            case "read_text": return Desk.ReadText(Text(m, "window"), Text(m, "find"), Text(m, "offset") == "" ? 0 : Number(m, "offset"), Text(m, "links") == "True");
            case "download": return new Message { { "ok", true }, { "text", "Saved: " + Desk.Download(Text(m, "url"), Text(m, "name")) } };
            case "set_wallpaper": return Desk.Wallpaper(Text(m, "path"));
            case "settings": return Desk.Switches(m);
            case "apps": return Desk.Apps(m);
            case "ready": return new Message { { "ready", Desk.Ready() } };
            case "size":
                var now = Desktop_();
                return new Message { { "version", Version }, { "width", now.Width }, { "height", now.Height }, { "shot", (int)Math.Round(now.Width * Scale()) + "x" + (int)Math.Round(now.Height * Scale()) } };
            case "record_start": Pointer.Release(); Recorder.Start(Scale()); return done;
            case "record_stop": return new Message { { "ok", true }, { "steps", Recorder.Stop() } };
            case "read_screen": return Desk.Read(Text(m, "window"), Text(m, "find"), Scale());
            case "list_windows":
                var listed = Desk.List(Scale());
                if (!Desk.Ready()) listed["text"] += "Box is still settling after sign in: Quiet start is closing startup programs.\n";
                return listed;
            case "window":
                if (Text(m, "do") == "end") return new Message { { "ok", true }, { "text", Desk.End(new IntPtr(long.Parse(Text(m, "id")))) } };
                Desk.Window(m, Scale()); return done;
            case "title": return new Message { { "name", Desk.TitleOf(new IntPtr(long.Parse(Text(m, "id")))) } };
            case "read_picture": return Desk.ReadPicture(m, Scale());
            case "grab": return Desk.Crop(m, Scale());
            case "filled": return Desk.Filled(m, Scale());
            case "listen": return Desk.Listen(m);
            case "find_pictures": return Desk.FindPictures(m, Scale());
            case "notifications": return new Message { { "ok", true }, { "text", Notices.Read(Text(m, "find")) } };
            case "arrange": return Desk.Arrange(m, Scale());
            case "wait_for":
                if (Text(m, "color") != "" || Text(m, "seen") != "" || Text(m, "png") != "" || Text(m, "changed") == "True" || Text(m, "sound") == "True")
                {
                    string hit = Desk.WaitForPicture(m, Scale(), Seconds(m));
                    string told = Text(m, "sound") == "True" ? (Text(m, "gone") == "True" ? "It is quiet." : "Sound is playing.") : Text(m, "changed") == "True" ? "It changed." : Text(m, "gone") == "True" ? "It is gone." : hit == "" ? "It is there." : "Seen: " + hit;
                    // what the screen says now comes with it, so no second call is needed to look
                    if (Text(m, "read") == "True" || (Text(m, "seen") != "" && Text(m, "read") != "False"))
                    {
                        var area = new Message(m); area.Remove("find");
                        told += "\n" + Desk.ReadPicture(area, Scale())["text"];
                    }
                    if (Text(m, "screenshot") != "True") return new Message { { "ok", true }, { "text", told } };
                    var picture = Screenshot(m); picture["text"] = told; return picture;
                }
                if (Text(m, "loaded") != "True" || Text(m, "window") + Text(m, "text") != "") Desk.WaitFor(Text(m, "window"), Text(m, "text"), Seconds(m), Text(m, "gone") == "True");
                if (Text(m, "gone") == "True") return new Message { { "ok", true }, { "text", "It is gone. In front: " + Desk.FrontTitle() } };
                // loaded: a page counts as loaded when the screen has held still for about a second.
                if (Text(m, "loaded") == "True") Desk.Settle(15, Seconds(m) * 1000);
                else Desk.Settle();   // a window shows up before it is ready to be typed into
                if (Text(m, "screenshot") == "True") return Screenshot(m);
                return new Message { { "ok", true }, { "text", Text(m, "window") + Text(m, "text") == "" ? "Waited." : "It is there. In front: " + Desk.FrontTitle() } };
            case "run": return Desk.Run(m, Seconds(m));
            case "read_file": return Desk.ReadFile(Text(m, "path"), Text(m, "offset") == "" ? 0 : Number(m, "offset"));
            case "write_file": Desk.WriteFile(Text(m, "path"), Text(m, "content"), Text(m, "append") == "True"); return done;
            case "click":
                if (Text(m, "name") != "") m["ref"] = Desk.Named(Text(m, "name"), Text(m, "window"), Scale());
                else if (Text(m, "ref") != "") done["named"] = Desk.Name(Text(m, "ref"));
                Move(m, "x", "y");
                string button = Text(m, "button");
                int down = button == "right" ? 8 : button == "middle" ? 32 : 2;
                Pointer.Clicked();
                var held = Text(m, "keys") == "" ? new System.Collections.Generic.List<Keys>() : Parse(Text(m, "keys"));
                Nudge();
                try
                {
                    foreach (var k in held) Key((int)k, MapVirtualKey((int)k, 0), 0);
                    for (int i = 0; i < (Text(m, "double") == "True" ? 2 : 1); i++)
                    {
                        if (i > 0) Thread.Sleep(40);
                        Mouse(down, 0); Thread.Sleep(12); Mouse(down * 2, 0);   // some programs miss a press with no length
                    }
                }
                finally { foreach (var k in held) Key((int)k, MapVirtualKey((int)k, 0), 2); }
                return done;
            case "drag":
                Move(m, "x", "y"); Nudge(); Mouse(2, 0); Thread.Sleep(80);
                Move(m, "to_x", "to_y"); Mouse(1, 0); Thread.Sleep(80); Mouse(4, 0);
                return done;
            case "scroll":
                if (Text(m, "name") != "") m["ref"] = Desk.Named(Text(m, "name"), Text(m, "window"), Scale());
                Move(m, "x", "y");
                Mouse(Text(m, "sideways") == "True" ? 0x1000 : 0x800, Number(m, "amount") * 120);   // positive is up, or right
                return done;
            case "type": Pointer.Say(Caption(m, "Typing")); var words = Text(m, "text");
                if (Desk.SecretFocus()) done["secret"] = true;
                if (!Desk.FieldFocused()) done["unfocused"] = true;
                var line = words.TrimEnd('\r', '\n');   // check the box before Enter sends it on its way
                Type(line); Desk.Landed(line); Type(words.Substring(line.Length)); return done;
            case "key": Pointer.Say(Caption(m, "Pressing " + Text(m, "keys"))); Chord(Text(m, "keys"), Text(m, "hold") == "" ? 0 : Number(m, "hold")); return done;
            case "open":
                Pointer.Say(Caption(m, "Opening " + Text(m, "target")));
                Quiet.Want(Text(m, "target"));
                Process.Start(new ProcessStartInfo(Text(m, "target"), Text(m, "arguments")) { UseShellExecute = true });
                return done;
            default: return Error("unknown action " + action);
        }
    }

    static Message Screenshot(Message m)
    {
        var screen = Agent.Desktop_();
        double scale = Scale();
        var small = new Bitmap((int)Math.Round(screen.Width * scale), (int)Math.Round(screen.Height * scale));
        using (var full = new Bitmap(screen.Width, screen.Height))
        {
            using (Text(m, "quiet") == "True" ? null : Pointer.Aside())   // your mini view and the replay keep the cursor
            using (var g = Graphics.FromImage(full)) g.CopyFromScreen(0, 0, 0, 0, screen.Size);
            using (var g = Graphics.FromImage(small)) { g.InterpolationMode = InterpolationMode.HighQualityBilinear; g.DrawImage(full, 0, 0, small.Width, small.Height); }
        }
        return Desk.Picture(small, m);
    }

    // ------------------------------------------------------------ mouse and keyboard
    [StructLayout(LayoutKind.Sequential)] struct MouseInput { public int x, y, data, flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct KeyInput { public short key, scan; public int flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Explicit)] struct Union { [FieldOffset(0)] public MouseInput mouse; [FieldOffset(0)] public KeyInput keyboard; }
    [StructLayout(LayoutKind.Sequential)] struct Input { public int type; public Union data; }
    [DllImport("user32.dll", SetLastError = true)] static extern int SendInput(int count, Input[] inputs, int size);
    [DllImport("user32.dll")] static extern int MapVirtualKey(int code, int kind);

    static void Put(Input input)
    {
        if (SendInput(1, new[] { input }, Marshal.SizeOf(typeof(Input))) != 1) throw new Exception("Windows did not accept the input");
    }

    // Games such as Roblox take a pointer that was only placed as not having moved, and ignore the click: give
    // them real movement, one pixel there and back.
    static void Nudge()
    {
        foreach (int by in new[] { 1, -1 })
        {
            var i = new Input(); i.data.mouse.x = by; i.data.mouse.flags = 1; Put(i);
            Thread.Sleep(15);
        }
    }

    static void Mouse(int flags, int data) { var i = new Input(); i.data.mouse.flags = flags; i.data.mouse.data = data; Put(i); }

    static void Key(int key, int scan, int flags)
    {
        var i = new Input { type = 1 };
        i.data.keyboard.key = (short)key; i.data.keyboard.scan = (short)scan; i.data.keyboard.flags = flags;
        Put(i);
    }

    static void Type(string text)
    {
        // Sent in runs: one character per call with a pause costs a timer tick (15 ms) each.
        var run = new List<Input>();
        Action send = delegate
        {
            if (run.Count == 0) return;
            if (SendInput(run.Count, run.ToArray(), Marshal.SizeOf(typeof(Input))) != run.Count) throw new Exception("Windows did not accept the input");
            run.Clear();
            Thread.Sleep(1);
        };
        foreach (char c in text.Replace("\r\n", "\n"))
        {
            if (c == '\n' || c == '\t') { send(); Chord(c == '\n' ? "enter" : "tab"); Thread.Sleep(60); continue; }   // let the new line settle
            foreach (int flags in new[] { 4, 6 })   // the character itself, whatever the keyboard layout
            {
                var i = new Input { type = 1 };
                i.data.keyboard.scan = (short)c; i.data.keyboard.flags = flags;
                run.Add(i);
            }
            if (run.Count >= 2 && !char.IsHighSurrogate(c)) send();   // one at a time: new Notepad scrambles bursts
        }
        send();
    }

    static readonly Dictionary<string, Keys> Named = new Dictionary<string, Keys>(StringComparer.OrdinalIgnoreCase)
    {
        { "ctrl", Keys.ControlKey }, { "alt", Keys.Menu }, { "shift", Keys.ShiftKey }, { "win", Keys.LWin }, { "enter", Keys.Return }, { "tab", Keys.Tab },
        { "esc", Keys.Escape }, { "escape", Keys.Escape }, { "return", Keys.Return }, { "del", Keys.Delete }, { "control", Keys.ControlKey }, { "windows", Keys.LWin }, { "pgup", Keys.PageUp }, { "pgdn", Keys.PageDown }, { "space", Keys.Space }, { "backspace", Keys.Back }, { "delete", Keys.Delete }, { "insert", Keys.Insert },
        { "up", Keys.Up }, { "down", Keys.Down }, { "left", Keys.Left }, { "right", Keys.Right }, { "home", Keys.Home }, { "end", Keys.End },
        { "pageup", Keys.PageUp }, { "pagedown", Keys.PageDown },
        { "-", Keys.OemMinus }, { "minus", Keys.OemMinus }, { "=", Keys.Oemplus }, { "plus", Keys.Oemplus }, { ",", Keys.Oemcomma }, { ".", Keys.OemPeriod }, { "/", Keys.OemQuestion }, { ";", Keys.Oem1 },
    };

    // "ctrl+s", "win+r", "alt+f4", "enter".
    public static List<Keys> Parse(string chord)
    {
        var keys = new List<Keys>();
        foreach (string part in chord.Split('+'))
        {
            string name = part.Trim(); Keys key; int f;
            if (Named.TryGetValue(name, out key)) keys.Add(key);
            else if (name.Length == 1 && char.IsLetterOrDigit(name[0]) && name[0] < 128) keys.Add((Keys)char.ToUpperInvariant(name[0]));
            else if (name.Length > 1 && (name[0] == 'f' || name[0] == 'F') && int.TryParse(name.Substring(1), out f) && f >= 1 && f <= 12) keys.Add(Keys.F1 + f - 1);
            else throw new ArgumentException("unknown key \"" + name + "\". Keys are letters, digits, f1-f12, ctrl, alt, shift, win, enter, tab, esc, space, backspace, delete, insert, up, down, left, right, home, end, pageup, pagedown and - = , . / ;");
        }
        return keys;
    }

    // hold: milliseconds to keep them down, as for walking in a game.
    static void Chord(string chord, int hold = 0)
    {
        var keys = Parse(chord);
        Func<Keys, int> extended = delegate(Keys k) { return (k >= Keys.PageUp && k <= Keys.Down) || k == Keys.Insert || k == Keys.Delete || k == Keys.LWin ? 1 : 0; };
        int pressed = 0;
        try
        {
            foreach (var k in keys) { Key((int)k, MapVirtualKey((int)k, 0), extended(k)); pressed++; }
            if (hold > 0) Thread.Sleep(Math.Min(hold, 10000));
        }
        finally { for (int i = pressed - 1; i >= 0; i--) Key((int)keys[i], MapVirtualKey((int)keys[i], 0), extended(keys[i]) | 2); }
    }

    // ------------------------------------------------------------ the MCP server, on your own desktop
    public static void Mcp(Stream input, Stream output)
    {
        var from = new StreamReader(input, Utf8);
        string line;
        while ((line = from.ReadLine()) != null)
        {
            Message request;
            try { request = Json().Deserialize<Message>(line); }
            catch (ArgumentException) { continue; }
            object id;
            if (request == null || !request.TryGetValue("id", out id)) continue;   // a notification wants no answer
            var reply = new Message { { "jsonrpc", "2.0" }, { "id", id } };
            string method = Text(request, "method");
            var details = request.ContainsKey("params") ? request["params"] as Message : null;
            if (method == "initialize")
                reply["result"] = new Message { { "protocolVersion", details == null || Text(details, "protocolVersion") == "" ? "2025-06-18" : Text(details, "protocolVersion") },
                    { "capabilities", new Message { { "tools", new Message() } } }, { "serverInfo", new Message { { "name", "box" }, { "version", "1" } } },
                    { "instructions", Guide.ForAgents } };
            else if (method == "ping") reply["result"] = new Message();
            else if (method == "tools/list") reply["result"] = new Message { { "tools", Tools() } };
            else if (method == "tools/call" && details != null) reply["result"] = Call(Text(details, "name"), details.ContainsKey("arguments") ? details["arguments"] as Message : null);
            else reply["error"] = new Message { { "code", -32601 }, { "message", "Method not found" } };
            Send(output, reply);
        }
    }

    static object[] Tools()
    {
        const string After = " Answers with what changed; screenshot: true also sends a picture.";
        return new object[]
        {
            Tool("screenshot", "See the Box desktop (about 1200 tokens). small: half size. changed: only what changed since the last picture. x,y,width,height: just that part. Positions for the other tools are pixels of the full picture.", "small?:boolean changed?:boolean x?:integer y?:integer width?:integer height?:integer"),
            Tool("read_screen", "List the controls in the front window by name, each with a ref for click. Cheaper than a screenshot. window: an id from list_windows, taskbar or desktop. find: only controls containing this text.", "window?:string find?:string"),
            Tool("read_text", "The whole text of the page or document in a window, including what is scrolled out of sight: use it to read web pages. find: only lines containing this; separate several with |. links: true lists the links with their addresses instead. offset continues a long page.", "window?:string find?:string links?:boolean offset?:integer"),
            Tool("read_picture", "Read the text shown as pixels (games, images, videos, programs where read_screen finds nothing), each line with where to click it. Without window or a part it reads the window you are working in (in a browser, just the page). window: an id, taskbar or desktop; or x,y,width,height for part of the screen. Large or lone lettering can be missed in a big area: give a smaller one. pictures: saved picture names to locate instead of reading words. find: only lines containing this; separate several with |.", "window?:string x?:integer y?:integer width?:integer height?:integer find?:string pictures?:strings"),
            Tool("status", "Whether Box is running, what the user has allowed, the screen size and whether the helpers are current. Call it first, or when something is refused or missing.", ""),
            Tool("script", "Saved scripts: run a task again in one call, with no looking in between. do: list (with how often each worked and how long it takes), run (name, with: values for its {blanks}), save (name, about, success, and either steps or from: \"done\" to keep what you just did by hand; a number keeps only that many last steps), fix (name, step, steps: replace a step that stopped working), show or delete. success is a test that holds only if the task really got done. Steps are those of the steps tool, plus: {action:\"if\",test:{..},then:[..],else:[..]}, {action:\"repeat\",times:5,until:{..},steps:[..]} (or while), {action:\"check\",test:{..},message:..}, {action:\"stop\"}, {action:\"run_script\",name:..}. A test is one of seen (words on screen), control (a control containing this text), window, color with x,y, picture, or number:{x,y,width,height} with at_least, at_most or is; not: true turns it round; seconds waits for it. A step with optional: true may fail; tell: true returns its text. To hand back what a web page says, end with {action:\"read_text\",find:..}, which is exact; tell on wait_for returns words read from the picture. After doing something that will come up again, save it as a script.", "do:string name?:string about?:string steps?:array with?:object success?:object from?:string step?:integer"),
            Tool("watch", "React faster than you can look: rules run in the background inside Box, such as clicking a popup away, pressing a button when it appears, or clicking each newly called number. do: start (rules, and optionally seconds up to 3600, until: test, name to save it), status, stop or list; start with only a name runs a saved one. A rule is {when: test, steps: [...], again: seconds}. when is a test as in script (seen, control, window, color, picture, number) and fires when it becomes true (again: repeats while it stays true); or {filled: {color: \"#RRGGBB\", tolerance, groups: [[[x,y],...],...]}}, true when every spot of any one group has that colour (a finished line); or {new: {x,y,width,height}, match: \"regex\", forget: seconds} which fires once for each word that turns up in that area, as {word} in the steps. Steps are those of script, plus {action:\"click\", word:\"{word}\", in:{x,y,width,height}} to click it wherever it shows in another area. An area can also be {cells: [[x,y,width,height]], font: name} for small fixed places such as a card's squares; keep: seconds reuses one reading of where to click. Use it for anything that will not wait; check with status, and stop it when the task is over.", "do:string name?:string rules?:array seconds?:integer until?:object with?:object"),
            Tool("picture", "Save a small piece of the screen (an icon, a card corner, a game piece) under a name, to find later: click picture, wait_for picture, read_picture pictures: [names] lists where each shows. do: save (name, x, y, width, height), list, delete, or learn (name, cells: [[x,y,width,height]], text: what each shows) to teach a font whose digits read badly, used as font: name. Matching is by shape and shade at the same size and angle: a black and a red card, or a differently tilted one, each need their own picture, and a change of window or zoom breaks it.", "do:string name?:string x?:integer y?:integer width?:integer height?:integer cells?:array text?:strings"),
            Tool("listen", "Listen to what Box is playing for a few seconds (up to 60): says whether there was sound. save: a name, to keep it as a WAV file in the drop box for the user.", "seconds?:integer save?:string"),
            Tool("ask_user", "Ask the user something and wait: a choice, a code, or for them to sign in inside Box (never ask for a password). choices: buttons to offer; without them they type an answer. If there is no answer yet, call again with wait: true.", "question?:string choices?:strings wait?:boolean"),
            Tool("notes", "Your own short notes about a program or website, kept between tasks. app alone reads them; add appends one. No app lists which exist. Record what would make next time faster; never passwords or personal details. open shows the notes for what it opens.", "app?:string add?:string"),
            Tool("notifications", "Notifications Windows has kept for the Box account, newest first. Windows does not deliver new ones inside the second desktop, so do not wait on this for something that happens in Box; use wait_for. find filters. The user must allow it.", "find?:string"),
            Tool("write_result", "Save a text file for the user (.txt, .md, .csv or .json) in the drop box's out folder. Needs no permission. append: true adds to it.", "name:string text:string append?:boolean"),
            Tool("done", "Call once when the task you were given is finished: the user hears a chime and sees your message. failed: true if you could not finish it.", "message?:string failed?:boolean"),
            Tool("settings", "Read or set the switches on a Windows Settings page in one call. page: such as notifications, privacy-general, taskbar, personalization-start, search-permissions, gaming-gamebar. on and off: parts of switch names. Give neither to list them. Use this instead of clicking through Settings.", "page?:string on?:strings off?:strings"),
            Tool("set_wallpaper", "Set the desktop background of the account Box uses. path: a picture file, or its web address.", "path:string"),
            Tool("download", "Download a web file to Downloads in one call, without a browser. It is not run. Programs and scripts need Commands and files.", "url:string name?:string"),
            Tool("apps", "Installed apps of the Box account. do: list (name filters), uninstall (a Store app or a winget id, for this account only) or install (a winget id or Store product id). Installing and removing asks the user.", "do:string name?:string"),
            Tool("steps", "Do several actions in one call, stopping at the first error. Each step is an object with action and that tool's own arguments, as in [{\"action\":\"click\",\"name\":\"Deal\"},{\"action\":\"wait_for\",\"seen\":\"Hit|Stand\"}]. Actions: click, drag, scroll, type, key, open, window, arrange, wait_for, read_picture, settings, set_wallpaper, download. In a game, one call can click, wait_for seen and return the new text. screenshot: true sends one picture at the end.", "steps:array screenshot?:boolean"),
            Tool("click", "Click a control by name (no read_screen needed; waits up to 5 seconds for it), by ref from read_screen, or a position (x and y). A name that is no control is looked for as visible text, so words in games and images can be clicked by name. button: left (default), right or middle. double: true for a double click. keys: held while clicking, such as ctrl or shift. note: a few words on why, shown to the user beside your cursor (also on type, key, drag, scroll and open)." + After, "note?:string picture?:string name?:string window?:string ref?:string x?:integer y?:integer button?:string double?:boolean keys?:string screenshot?:boolean"),
            Tool("drag", "Drag with the left button from x,y to to_x,to_y." + After, "x:integer y:integer to_x:integer to_y:integer note?:string screenshot?:boolean"),
            Tool("scroll", "Turn the mouse wheel over a control (name or ref) or at x,y. amount in notches, positive is up; with sideways: true, positive is right." + After, "name?:string window?:string ref?:string x?:integer y?:integer amount:integer sideways?:boolean note?:string screenshot?:boolean"),
            Tool("type", "Type text into whatever has focus in Box, or into the field given by name or ref (no click needed). clear: replace what is there. enter: press Enter after." + After, "text:string name?:string window?:string ref?:string clear?:boolean enter?:boolean note?:string screenshot?:boolean"),
            Tool("fill", "Fill in a whole form in one call. fields: objects with name (or ref) and text; each replaces what is in the field. submit: the name of a button to click afterwards.", "fields:array window?:string submit?:string screenshot?:boolean"),
            Tool("key", "Press a key or combination, such as enter, esc, ctrl+s, alt+f4 or win+r. hold: keep it down that many milliseconds (up to 10000), as for walking in a game." + After, "keys:string hold?:integer note?:string screenshot?:boolean"),
            Tool("open", "Open a program, file, folder or web address in Box. read: true also returns the text once it has loaded (find filters it), so a web page takes one call." + After, "target:string arguments?:string read?:boolean find?:string note?:string screenshot?:boolean"),
            Tool("wait_for", "Wait until a window whose title contains window appears, or a control containing text appears (in that window, or the front one). gone: true waits for it to disappear instead. Prefer this to guessing a number of seconds: it returns as soon as the thing is there. loaded: true then waits until the screen stops changing, for pages that are still loading. For games and pictures: seen waits for words visible on screen (several separated by |, whichever comes first) and returns the text there. It matches whole words, ignoring case and punctuation (Bet does not match Bets), and returns at once if they are already showing, so choose words that are new, color (#RRGGBB) for that colour at x,y, changed: true for anything to change in x,y,width,height, sound: true for something to play (with gone: true, for quiet). read: true returns the visible text after color or changed too. window or x,y,width,height limits where it looks. Up to 60 seconds.", "gone?:boolean sound?:boolean loaded?:boolean picture?:string window?:string text?:string seen?:string color?:string changed?:boolean read?:boolean x?:integer y?:integer width?:integer height?:integer seconds?:integer screenshot?:boolean"),
            Tool("list_windows", "List the open windows with their ids and positions.", ""),
            Tool("window", "Act on a window by id. do: focus, close, minimize, maximize, restore, move (with x, y, width, height) or end (force a frozen program to quit, losing unsaved work; asks the user)." + After, "id:string do:string x?:integer y?:integer width?:integer height?:integer screenshot?:boolean"),
            Tool("arrange", "Tile windows: the pointer drags each into place. windows: ids or parts of titles, in order left to right, top to bottom. layout: grid (default; 4 windows make 2x2), columns or rows. note: shown beside the pointer.", "windows:strings layout?:string note?:string screenshot?:boolean"),
            Tool("resize_desktop", "Change the size of the Box desktop, for windows that will not fit. size: full (the user's whole screen) or normal (1280x720), or give width and height. Needs the user's permission.", "size?:string width?:integer height?:integer note?:string"),
            Tool("run", "Run a PowerShell command (or shell: cmd) in Box and get its output. Up to 120 seconds. For longer ones give background: true, then call again with job for new output (stop: true ends it). Needs 'Commands and files' turned on by the user.", "command?:string shell?:string folder?:string seconds?:integer background?:boolean job?:integer stop?:boolean"),
            Tool("read_file", "Read a text file, 30000 characters at a time. Needs 'Commands and files'.", "path:string offset?:integer"),
            Tool("write_file", "Write a text file; append: true adds to it. Needs 'Commands and files'.", "path:string content:string append?:boolean"),
            Tool("files", "The drop box: files the user left for you, and the folder to put results in.", ""),
            Tool("list_recipes", "Tasks the user recorded by doing them once.", ""),
            Tool("read_recipe", "The recorded steps of one task.", "name:string"),
            Tool("start_box", "Start Box and sign in when it is not running. Only if the user allowed it.", ""),
        };
    }

    // fields is "name:type" separated by spaces; a ? marks an optional one.
    static Message Tool(string name, string description, string fields)
    {
        var properties = new Message(); var required = new List<string>();
        foreach (string field in fields.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var part = field.Split(':'); string key = part[0].TrimEnd('?');
            properties[key] = part[1] == "strings" ? new Message { { "type", "array" }, { "items", new Message { { "type", "string" } } } } : part[1] == "array" ? new Message { { "type", "array" }, { "items", new Message { { "type", "object" } } } } : new Message { { "type", part[1] } };
            if (!part[0].EndsWith("?")) required.Add(key);
        }
        return new Message { { "name", name }, { "description", description },
            { "inputSchema", new Message { { "type", "object" }, { "properties", properties }, { "required", required } } } };
    }

    // One request to the Box window.
    static Message Ask(Message request)
    {
        try
        {
            using (var pipe = new NamedPipeClientStream(".", Control, PipeDirection.InOut, PipeOptions.None, TokenImpersonationLevel.Identification))
            {
                pipe.Connect(3000);
                Send(pipe, request);
                return Receive(new StreamReader(pipe, Utf8)) ?? Error("Box closed the connection");
            }
        }
        catch (TimeoutException) { return Error("Box is not available. Call start_box, or ask the user to turn on Agent mode and click Start Box."); }
        catch (Exception e) { return Error(e.Message); }
    }

    // Just after sign in, waits for Quiet start to finish, then shows the screen as it is now.
    static Message Settled(Message look, Message answer)
    {
        bool waited = false;
        for (var clock = Stopwatch.StartNew(); clock.Elapsed.TotalSeconds < 100; Thread.Sleep(2000))
        {
            var state = Ask(new Message { { "action", "ready" } });
            if (state.ContainsKey("error") || Text(state, "ready") != "False") break;
            waited = true;
        }
        return waited ? Ask(look) : answer;
    }

    static Message StartBox()
    {
        if (!Extras.AgentMode) return Error("Agent mode is off. Ask the user to turn it on in Box.");
        var look = new Message { { "action", "screenshot" } };
        var answer = Ask(look);
        if (!answer.ContainsKey("error")) return Settled(look, answer);
        if (!Extras.AgentStart) return Error("The user has not allowed agents to start Box. Ask them to click Start Box.");
        using (Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, "open") { UseShellExecute = true })) { }
        for (var clock = Stopwatch.StartNew(); clock.Elapsed.TotalSeconds < 100; Thread.Sleep(3000))
        {
            answer = Ask(look);
            if (!answer.ContainsKey("error")) return Settled(look, answer);
            if (answer["error"].ToString().StartsWith("The user")) return answer;
        }
        return Error("Box did not become ready. It may be waiting for the user to sign in. " + answer["error"]);
    }

    // "type into this field" and "fill" are ordinary steps underneath, so every question and log applies to each.
    static List<object> Expand(Message m)
    {
        var steps = new List<object>();
        Func<string, Message> step = delegate(string action) { var s = new Message { { "action", action } }; steps.Add(s); return s; };
        Action<Message, string, bool> field = delegate(Message target, string words, bool clear)
        {
            var click = step("click");
            foreach (string k in new[] { "name", "ref" }) if (Text(target, k) != "") click[k] = target[k];
            if (Text(m, "window") != "") click["window"] = m["window"];
            if (clear) step("key")["keys"] = "ctrl+a";
            if (words != "") step("type")["text"] = words;
            else if (clear) step("key")["keys"] = "delete";
        };
        if (Text(m, "action") == "fill")
        {
            object given;
            var fields = m.TryGetValue("fields", out given) ? given as System.Collections.IEnumerable : null;
            if (fields != null)
                foreach (object item in fields)
                {
                    var f = item as Message;
                    if (f == null || Text(f, "name") + Text(f, "ref") == "") return null;
                    field(f, Text(f, "text"), true);
                }
            if (steps.Count == 0) return null;
            if (Text(m, "submit") != "") { var s = step("click"); s["name"] = m["submit"]; if (Text(m, "window") != "") s["window"] = m["window"]; }
        }
        else if (Text(m, "action") == "type" && (Text(m, "name") + Text(m, "ref") != "" || Text(m, "clear") == "True" || Text(m, "enter") == "True"))
        {
            if (Text(m, "name") + Text(m, "ref") != "") field(m, Text(m, "text"), Text(m, "clear") == "True");
            else
            {
                if (Text(m, "clear") == "True") step("key")["keys"] = "ctrl+a";
                step("type")["text"] = Text(m, "text");
            }
            if (Text(m, "enter") == "True") step("key")["keys"] = "enter";
        }
        else steps.Add(m);
        return steps;
    }

    // Each step goes to Box on its own, so Stop, take over and the risky-step question apply between them.
    static Message Steps(Message request)
    {
        object given;
        var steps = request.TryGetValue("steps", out given) ? given as System.Collections.IEnumerable : null;
        if (steps == null) return Error("steps must be a list");
        var said = new StringBuilder(); int n = 0;
        var all = new List<object>();
        foreach (object item in steps)
        {
            var expanded = item is Message ? Expand((Message)item) : null;
            if (expanded == null) all.Add(item); else all.AddRange(expanded);
        }
        int total = all.Count;
        foreach (object item in all)
        {
            var step = item as Message;
            n++;
            if (n > 40) return new Message { { "error", "at most 40 steps" }, { "text", said.ToString() } };
            if (step == null || " click drag scroll type key open window arrange wait_for read_picture settings set_wallpaper download ".IndexOf(" " + Text(step, "action") + " ") < 0)
                return new Message { { "error", "step " + n + " needs an action: click, drag, scroll, type, key, open, window, arrange, wait_for, read_picture, settings, set_wallpaper or download" }, { "text", said.ToString() } };
            var one = new Message(step); one.Remove("screenshot"); one.Remove("brief");
            if (n < total) one["brief"] = true;
            var answer = Perform(one);
            // One line a step where nothing is worth saying: the advice about looking is needed once at most.
            string told = answer.ContainsKey("error") ? "ERROR " + answer["error"] : Text(answer, "text");
            if (n < total) told = told.Replace(" Windows and focus are as before, which is normal inside a page or a game; check with wait_for, read_picture or screenshot.", "");
            said.Append(n).Append(". ").Append(Text(one, "action")).Append(": ").Append(told.TrimEnd()).Append('\n');
            if (answer.ContainsKey("error")) return new Message { { "error", "stopped at step " + n }, { "text", said.ToString() } };
        }
        if (Text(request, "screenshot") == "True")
        {
            var picture = Ask(new Message { { "action", "screenshot" } });
            if (picture.ContainsKey("png")) { picture["text"] = said.ToString(); return picture; }
        }
        return new Message { { "text", said.ToString() } };
    }

    static Message Call(string name, Message arguments)
    {
        var request = arguments == null ? new Message() : new Message(arguments);
        request["action"] = name;
        var parts = name == "fill" || name == "type" ? Expand(request) : null;
        // Steps with if, repeat and the like are run like a script.
        var listed = name == "steps" && request.ContainsKey("steps") ? request["steps"] as System.Collections.IList : null;
        bool branching = listed != null && System.Linq.Enumerable.Any(System.Linq.Enumerable.OfType<Message>(listed), s => " if repeat check stop run_script ".Contains(" " + Text(s, "action") + " "));
        if (name == "done") StopWatching();
        var answer = name == "watch" ? WatchTool(request) : name == "script" ? ScriptTool(request) : name == "picture" ? PictureTool(request) : branching ? Ran("the steps", listed, null)
            : name == "start_box" ? StartBox() : name == "steps" ? Steps(request)
            : name == "fill" && parts == null ? Error("fields must be a list of objects with name (or ref) and text")
            : parts != null && (parts.Count > 1 || name == "fill") ? Steps(new Message { { "steps", parts }, { "screenshot", Text(request, "screenshot") == "True" } })
            : name == "files" ? new Message { { "text", DropBox.List() } }
            : name == "list_recipes" ? new Message { { "text", Recipes.List() } }
            : name == "read_recipe" ? new Message { { "text", Recipes.Read(Text(request, "name")) } }
            : Perform(request);
        // A filled form needs one line and what came of it, not every click and key that went into it.
        if (name == "fill" && !answer.ContainsKey("error") && parts != null)
        {
            string all = Text(answer, "text").TrimEnd();
            int last = System.Text.RegularExpressions.Regex.Matches(all, @"(?m)^\d+\. ").Count;
            int from = all.LastIndexOf("\n" + last + ". ", StringComparison.Ordinal);
            var names = new List<string>();
            var fields = request["fields"] as System.Collections.IEnumerable;
            if (fields != null) foreach (object f in fields) if (f is Message) names.Add(Text((Message)f, "name") != "" ? Text((Message)f, "name") : Text((Message)f, "ref"));
            answer["text"] = "Filled " + string.Join(", ", names) + (Text(request, "submit") != "" ? " and clicked " + Text(request, "submit") : "") + ".\n" + all.Substring(from < 0 ? 0 : from + 1);
        }
        var content = new List<object>();
        Func<string, Message> words = delegate(string text) { return new Message { { "type", "text" }, { "text", text } }; };
        if (answer.ContainsKey("error")) content.Add(words(answer["error"].ToString()));
        if (answer.ContainsKey("text") && answer["text"].ToString() != "") content.Add(words(answer["text"].ToString()));
        if (answer.ContainsKey("png"))
        {
            content.Add(new Message { { "type", "image" }, { "data", answer["png"] }, { "mimeType", "image/png" } });
            content.Add(words("Screen is " + answer["width"] + "x" + answer["height"]));
        }
        if (content.Count == 0) content.Add(words("Done"));
        return new Message { { "content", content }, { "isError", answer.ContainsKey("error") } };
    }
}

// Lives in the Box window while Agent mode is on.
class AgentHost
{
    public volatile bool Stopped;         // the user pressed Stop
    public volatile bool Paused;          // the user is using Box; until they hand it back
    public DateTime LastUsed;
    public volatile string Doing = "";   // what the agent is at, for the mini player; never the text it types
    public event Action Finished;         // the agent said it is done
    public bool? Notifications = null;     // the test host: as above, for reading notifications
    public bool? Commands = null;          // the test host: Commands and files, whatever your own switch says
    bool CommandsOn { get { return Commands ?? Extras.ShellAllowed; } }
    public string Trusted = null;          // the test host: its own folder may hold the program under test
    public bool Silent = false;           // the test host: no chime on your desktop while tests run
    bool worked;                          // something was done since the last "done"
    public DateTime DoneAt;
    public bool DoneFailed;
    public Func<string, bool> Confirm;    // asks the user about a risky step, on their desktop
    public Func<Message, Size> Resize;    // changes the size of the Box window; answers with the desktop size it will have
    public event Action Asked;            // a request arrived
    NamedPipeServerStream hands;
    StreamReader answers;
    readonly object turn = new object();  // one request at a time
    readonly string log;

    public AgentHost(string logFile, SecurityIdentifier account)
    {
        log = logFile;
        new Thread(delegate() { AcceptHands(account); }) { IsBackground = true }.Start();
        new Thread(AcceptAgents) { IsBackground = true }.Start();
    }

    // This account (and the one Box signs in as), never over the network.
    static NamedPipeServerStream Listen(string name, SecurityIdentifier also)
    {
        var only = new PipeSecurity();
        only.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        only.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User, PipeAccessRights.FullControl, AccessControlType.Allow));
        if (also != null) only.AddAccessRule(new PipeAccessRule(also, PipeAccessRights.ReadWrite, AccessControlType.Allow));
        return new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, only);
    }

    public bool HasHands { get { var p = hands; return p != null && p.IsConnected; } }

    void AcceptHands(SecurityIdentifier account)
    {
        while (true)
        {
            try
            {
                var pipe = Listen(Agent.Hands, account);
                pipe.WaitForConnection();
                lock (turn) { hands = pipe; answers = new StreamReader(pipe, new UTF8Encoding(false)); }
                Write("the helper inside Box connected");
                while (hands == pipe && pipe.IsConnected) Thread.Sleep(500);
                lock (turn) { pipe.Dispose(); if (hands == pipe) hands = null; }
            }
            catch (Exception e) { Write("helper pipe: " + e.Message); Thread.Sleep(1000); }
        }
    }

    void AcceptAgents()
    {
        while (true)
        {
            try
            {
                using (var pipe = Listen(Agent.Control, null))
                {
                    pipe.WaitForConnection();
                    var from = new StreamReader(pipe, new UTF8Encoding(false));
                    Message request;
                    while ((request = Agent.Receive(from)) != null) Agent.Send(pipe, Forward(request));
                    pipe.WaitForPipeDrain();
                }
            }
            catch (IOException) { }   // the agent hung up
            catch (Exception e) { Write("agent pipe: " + e.Message); Thread.Sleep(1000); }
        }
    }

    Message Forward(Message request)
    {
        // What was typed is not logged, because it may be a password.
        var words = new StringBuilder();
        string action = Agent.Text(request, "action");
        foreach (var pair in request)
            if (pair.Key != "png" && pair.Key != "pictures") words.Append(pair.Key == "content" || (pair.Key == "text" && (action == "type" || action == "write_result"))
                ? pair.Key + "=(" + ("" + pair.Value).Length + " characters) " : pair.Key + "=" + pair.Value + " ");
        if (action == "done")
        {
            Write(words.ToString());
            DoneAt = DateTime.Now; DoneFailed = Agent.Text(request, "failed") == "True"; LastUsed = DateTime.MinValue;
            // Saying "done" again with nothing new in between is not news.
            bool news = worked; worked = false;
            if (news && Extras.DoneSound)
            {
                Write(Silent ? "chime (silent in tests)" : "chime");
                if (!Silent) try { Deliver.Chime(); } catch (Exception e) { Write("no sound: " + e.Message); }
            }
            if (news && Finished != null) Finished();
            Release();   // the ordinary arrow comes back
            return new Message { { "ok", true }, { "text", "The user has been told." } };
        }
        if (action == "write_result")
        {
            Write(words.ToString()); worked = true;
            try { return new Message { { "ok", true }, { "text", "Saved: " + Deliver.Write(Agent.Text(request, "name"), Agent.Text(request, "text"), Agent.Text(request, "append") == "True") } }; }
            catch (Exception e) { return Agent.Error(e.Message); }
        }
        if (Stopped) { Write("refused while stopped: " + words); return Agent.Error("The user stopped the agent in Box."); }
        if (action == "ask_user") return AskUser(request);
        if (action == "confirm_script")
        {
            string what = "Run the script \"" + Agent.Text(request, "name") + "\", which Box did not save? " + Agent.Text(request, "summary");
            Write("asking you about: " + what);
            if (Confirm == null || !Confirm(what)) { Write("you denied it"); return Agent.Error("The user did not allow that script."); }
            Write("you allowed it");
            return new Message { { "ok", true } };
        }
        if (action == "status") return Status();
        if (action == "notes")
        {
            Write("action=notes app=" + Agent.Text(request, "app")); worked = true;
            try { return new Message { { "ok", true }, { "text", Notes.Handle(NotesFolder, Agent.Text(request, "app"), Agent.Text(request, "add")) } }; }
            catch (Exception e) { return Agent.Error(e.Message); }
        }
        if (Paused) { Write("refused while you have control: " + words); return Agent.Error("The user took over Box. Wait; they will hand it back."); }
        if (action == "open" && !CommandsOn && Risk.Opens(Agent.Text(request, "target"), Agent.Text(request, "arguments"), Trusted))
            return Agent.Error("Opening a command shell, a script, or a program from Downloads, Desktop or a shared folder needs Commands and files, which the user has not turned on.");
        if (action == "settings" && (request.ContainsKey("on") || request.ContainsKey("off")) && Agent.Text(request, "page") == "")
            return Agent.Error("Give page (such as notifications) to change switches. Without page, settings only lists them.");
        if (action == "download" && !CommandsOn && Risk.Runnable(Risk.FileName(Agent.Text(request, "url"), Agent.Text(request, "name"))))
            return Agent.Error("Downloading programs or scripts this way needs Commands and files. The browser can still download it.");
        if ((action == "run" || action == "read_file" || action == "write_file") && !CommandsOn)
        {
            Write("refused, commands and files are off: " + words);
            return Agent.Error("Commands and files are off. Only the user can turn them on, in Box's Agent tab.");
        }
        if (action == "notifications" && !(Notifications ?? Extras.AgentNotices))
            return Agent.Error("The user has not allowed agents to read notifications (Agent tab).");
        if (Recorder.Recording || Teaching) return Agent.Error("The user is recording a task. Wait until they finish.");
        if (action == "type") typed = Agent.Text(request, "text");
        string risk = Confirm != null && Extras.AskFirst ? Risky(action, request) : null;
        if (risk == null && Confirm != null && Extras.AskSend) risk = Sending(action, request);
        if (risk != null)
        {
            Write("asking you about: " + risk);
            if (!Confirm(risk)) { Write("you denied it"); return Agent.Error("The user denied this step. Do not try another way to do it; ask them."); }
            if (Stopped || Paused) return Agent.Error("The user stopped you.");
            Write("you allowed it");
        }
        Write(words.ToString());
        LastUsed = DateTime.Now; worked = true;
        Doing = Describe(action, request);
        if (Asked != null) Asked();
        if (action == "resize_desktop") return Resized(request);
        var result = ToHands(request, action);
        LastUsed = DateTime.Now;
        if (action == "open" && !result.ContainsKey("error"))
        {
            // What was noted last time about this program or site comes with opening it.
            string target = Agent.Text(request, "target"), about = Agent.Text(request, "arguments").StartsWith("http") ? Agent.Text(request, "arguments") : target;
            string had = Notes.Read(NotesFolder, about);
            if (had != "") result["text"] = Agent.Text(result, "text") + "\nYour notes on " + Notes.Key(about) + ":\n" + had;
            string scripts = Learned.For(ScriptsFolder, Notes.Key(about));
            if (scripts != "") result["text"] = Agent.Text(result, "text") + "\n" + scripts;
        }
        if (!Extras.AgentReplay) return result;
        // The replay picture is made after answering, so the agent does not wait for it.
        bool changed = !result.ContainsKey("error") && Agent.Text(request, "brief") != "True" && " click drag scroll type key open window arrange ".IndexOf(" " + action + " ") >= 0;
        if (result.ContainsKey("png") || changed)
            ThreadPool.QueueUserWorkItem(delegate
            {
                if (result.ContainsKey("png")) { Keep(action, result["png"].ToString()); return; }
                var seen = ToHands(new Message { { "action", "screenshot" }, { "quiet", true }, { "small", true } }, "screenshot");
                if (seen.ContainsKey("png")) Keep(action, seen["png"].ToString());
            });
        return result;
    }

    string ScriptsFolder { get { return Path.Combine(Path.GetDirectoryName(log), "scripts"); } }
    string NotesFolder { get { return Path.Combine(Path.GetDirectoryName(log), "notes"); } }

    Question question;

    Message Status()
    {
        var said = new StringBuilder("Box is running, agent version " + AgentHost.Mine + ".\n");
        var size = ToHands(new Message { { "action", "size" } }, "size");
        if (size.ContainsKey("error")) said.Append("The helper inside Box is not answering: ").Append(size["error"]).Append('\n');
        else
        {
            said.Append("Screen " + Agent.Text(size, "shot") + " in screenshot pixels.\n");
            if (Agent.Text(size, "version") != Mine) said.Append("The helper inside Box is an older version, so newer tools will fail. Ask the user to click Update on Box's start screen and sign in to Box again.\n");
        }
        if (Stopped) said.Append("The user has stopped agents.\n"); else if (Paused) said.Append("The user has taken over; wait.\n");
        Func<bool, string> on = b => b ? "on" : "off";
        said.Append("Commands and files: " + on(CommandsOn) + ". Read notifications: " + on(Notifications ?? Extras.AgentNotices) + ". Resize Box: " + on(Extras.AgentResize)
            + ".\nAsks the user before risky steps: " + on(Extras.AskFirst) + ", before sending messages: " + on(Extras.AskSend) + ".\nBox account: "
            + (Account.InUse ? "its own, separate from the user's" : "the user's own, so its files and sign-ins are theirs") + ".");
        return new Message { { "ok", true }, { "text", said.ToString() } };
    }

    static string Mine { get { return System.Reflection.Assembly.GetExecutingAssembly().GetName().Version.ToString(3); } }

    // Waits up to a minute and a half, less than agents wait for a tool, and leaves the window up after that.
    Message AskUser(Message request)
    {
        worked = true;
        if (Agent.Text(request, "wait") != "True")
        {
            string words = Agent.Text(request, "question").Trim();
            if (words == "") return Agent.Error("give question");
            var choices = new System.Collections.Generic.List<string>();
            object given;
            if (request.TryGetValue("choices", out given) && given is System.Collections.IEnumerable && !(given is string))
                foreach (object c in (System.Collections.IEnumerable)given) if (choices.Count < 5) choices.Add("" + c);
            if (question != null) question.Withdraw();
            Write("asking you: " + words);
            question = Question.Open(words, choices);
            if (!Silent) try { Deliver.Chime(); } catch (Exception) { }
        }
        if (question == null) return Agent.Error("there is no question open; give question");
        var open = question;
        Doing = "Waiting for your answer"; LastUsed = DateTime.MinValue;   // your pointer is yours while you answer
        if (Asked != null) Asked();
        for (var clock = System.Diagnostics.Stopwatch.StartNew(); clock.Elapsed.TotalSeconds < 90; )
        {
            if (open.Settled.WaitOne(200)) break;
            if (Stopped) { open.Withdraw(); question = null; return Agent.Error("The user stopped you."); }
        }
        if (!open.Settled.WaitOne(0)) return new Message { { "ok", true }, { "text", "No answer yet; the question is still on their screen. Call ask_user with wait: true to keep waiting, or carry on with something else." } };
        question = null;
        Write(open.Answer == null ? "you closed the question" : "you answered");
        return new Message { { "ok", true }, { "text", open.Answer == null ? "The user closed the question without answering." : "The user answered: " + open.Answer } };
    }

    Message Resized(Message request)
    {
        if (!Extras.AgentResize || Resize == null) return Agent.Error("The user has not allowed agents to resize Box (Agent tab).");
        Size wanted;
        try { wanted = Resize(request); }
        catch (Exception e) { return Agent.Error((e.InnerException ?? e).Message); }
        // The second desktop takes a few seconds to change; look until the picture has the new shape.
        string seen = "";
        for (var clock = Stopwatch.StartNew(); clock.Elapsed.TotalSeconds < 12; Thread.Sleep(700))
        {
            var size = ToHands(new Message { { "action", "size" } }, "size");
            if (size.ContainsKey("error")) return size;
            seen = Agent.Text(size, "width") + "x" + Agent.Text(size, "height");
            if (Math.Abs(Agent.Number(size, "width") - wanted.Width) <= 4 && Math.Abs(Agent.Number(size, "height") - wanted.Height) <= 4)
                return new Message { { "ok", true }, { "text", "The desktop is now " + seen + ". Screenshots and positions are " + Agent.Text(size, "shot") + ". Take a new screenshot before clicking." } };
        }
        return Agent.Error("The window was resized but the desktop is still " + seen + ". The user's Picture size setting may limit it.");
    }

    static string Describe(string action, Message request)
    {
        string note = Agent.Text(request, "note"), name = Agent.Text(request, "name");
        if (note != "") return note;
        switch (action)
        {
            case "click": return name == "" ? "Clicking" : "Clicking " + name;
            case "type": return "Typing";
            case "key": return "Pressing " + Agent.Text(request, "keys");
            case "open": return "Opening " + Path.GetFileName(Agent.Text(request, "target").TrimEnd('/', '\\'));
            case "scroll": return "Scrolling";
            case "drag": return "Dragging";
            case "wait_for": return "Waiting";
            case "notifications": return "Reading notifications";
            case "listen": return "Listening";
            case "screenshot": case "read_screen": case "read_text": case "read_picture": case "list_windows": return "Looking";
            default: return "Working";
        }
    }

    // The switch names a settings step would change.
    static string Switched(Message request)
    {
        var names = new StringBuilder();
        foreach (string key in new[] { "on", "off" })
        {
            object given;
            if (!request.TryGetValue(key, out given) || given == null) continue;
            var list = given as System.Collections.IEnumerable;
            if (given is string || list == null) names.Append(given).Append(' ');
            else foreach (object item in list) names.Append(item).Append(' ');
        }
        return names.ToString();
    }

    string typed = "";

    // Enter in a message, reply or comment box sends it: ask first. Null if this step sends nothing.
    string Sending(string action, Message request)
    {
        bool enter = (action == "key" && Agent.Text(request, "keys").ToLowerInvariant().EndsWith("enter") && !Agent.Text(request, "keys").ToLowerInvariant().StartsWith("shift"))
            || (action == "type" && Agent.Text(request, "text").Contains("\n"));
        if (!enter) return null;
        string box = Agent.Text(ToHands(new Message { { "action", "describe" } }, "describe"), "name");
        if (!Risk.MessageBox(box)) return null;
        string words = typed.Length > 200 ? typed.Substring(0, 200) + "..." : typed;
        return "Send a message from " + Regex.Replace(box, @" \[.*$", "", RegexOptions.Singleline) + (words == "" ? "" : "\n\nLast typed: " + words);
    }

    // Null if the step is harmless, otherwise what to ask the user.
    string Risky(string action, Message request)
    {
        if (action == "apps" && Agent.Text(request, "do") != "list") return Agent.Text(request, "do") + " the app " + Agent.Text(request, "name");
        if (action == "set_wallpaper" && !Account.InUse) return "Change the wallpaper. Box signs in as you, so your own desktop changes too";
        if (action == "settings" && (request.ContainsKey("on") || request.ContainsKey("off")) && Risk.Guarded(Agent.Text(request, "page"), Switched(request)))
            return "Change switches on the " + Agent.Text(request, "page") + " settings page";
        if (action == "window" && Agent.Text(request, "do") == "end")
            return "End the program \"" + Agent.Text(ToHands(new Message { { "action", "title" }, { "id", Agent.Text(request, "id") } }, "title"), "name") + "\". Anything it has not saved is lost";
        if (action == "run") { string command = Agent.Text(request, "command"); return Risk.Command(command) ? "Run: " + command : null; }
        if (action == "write_file")
        {
            var there = ToHands(new Message { { "action", "exists" }, { "path", Agent.Text(request, "path") } }, "exists");
            return Agent.Text(request, "append") != "True" && Agent.Text(there, "ok") == "True" ? "Overwrite the file " + Agent.Text(request, "path") : null;
        }
        string keys = action == "key" ? Agent.Text(request, "keys").ToLowerInvariant() : "";
        if (keys.EndsWith("delete")) return "Press " + keys + " on " + Agent.Text(ToHands(new Message { { "action", "describe" } }, "describe"), "name");
        if (action != "click" && keys != "enter" && keys != "space") return null;
        var ask = new Message { { "action", "describe" } };
        if (action == "click") foreach (string k in new[] { "x", "y", "ref", "name", "window" }) if (request.ContainsKey(k)) ask[k] = request[k];
        var found = ToHands(ask, "describe");
        // The control found by name is the one to click: no second search.
        if (action == "click" && Agent.Text(found, "ref") != "") { request["ref"] = found["ref"]; request.Remove("name"); }
        string name = Agent.Text(found, "name");
        return Risk.Control(name) ? (action == "click" ? "Click " : "Press " + keys + " on ") + name : null;
    }

    public volatile bool Teaching;

    // Hands the mouse back inside Box at once: called when you take over or stop the agent.
    public void Release()
    {
        System.Threading.ThreadPool.QueueUserWorkItem(delegate { if (HasHands) ToHands(new Message { { "action", "release" } }, "release"); });
    }

    // A half size picture for the mini view. It is yours, not the agent's: not logged, and no help to "changed".
    // For the phone viewer: the question waiting for you, if any.
    public string Asking { get { var q = question; return q == null || q.Settled.WaitOne(0) ? "" : q.Words; } }
    public System.Collections.Generic.List<string> Offered { get { var q = question; return q == null ? new System.Collections.Generic.List<string>() : q.Choices; } }
    public void Reply(string words) { var q = question; if (q != null && words.Trim() != "" && (q.Choices.Count == 0 || q.Choices.Contains(words))) q.From(words); }

    public byte[] Peek()
    {
        // The picture is yours, so it never makes the agent queue behind it: skip this one if it is busy.
        if (!HasHands || !Monitor.TryEnter(turn)) return null;
        try
        {
            var seen = ToHands(new Message { { "action", "screenshot" }, { "quiet", true }, { "small", true } }, "screenshot");
            return seen.ContainsKey("png") ? Convert.FromBase64String(seen["png"].ToString()) : null;
        }
        finally { Monitor.Exit(turn); }
    }

    // Show it once. Returns the steps when recording stops.
    public string Record(bool on)
    {
        var answer = ToHands(new Message { { "action", on ? "record_start" : "record_stop" } }, "record");
        if (answer.ContainsKey("error")) throw new IOException(answer["error"].ToString());
        Teaching = on;
        Write(on ? "you started recording" : "you stopped recording");
        return Agent.Text(answer, "steps");
    }

    // How long to wait for the helper: always longer than the slowest thing that action allows itself.
    internal static int Patience(string action, Message request)
    {
        if (action == "run" || action == "wait_for") return (Agent.Seconds(request) + 20) * 1000;
        return action == "apps" || action == "download" || action == "set_wallpaper" ? 180000 : 45000;
    }

    // Set while your PC is locked: the second desktop stops drawing then, so nothing in it can be seen or clicked.
    internal static volatile bool Locked;
    internal const string LockedSays = "The user's PC is locked, so nothing in Box can be seen or controlled until they sign back in. Wait a minute and try again; do not retry in a loop.";

    static AgentHost()
    {
        Microsoft.Win32.SystemEvents.SessionSwitch += delegate(object from, Microsoft.Win32.SessionSwitchEventArgs e)
        {
            if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionLock) Locked = true;
            else if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionUnlock) Locked = false;
        };
    }

    Message ToHands(Message request, string action)
    {
        if (Locked) return Agent.Error(LockedSays);
        lock (turn)
        {
            if (!HasHands) return Agent.Error("The helper inside Box is not connected yet. It can take about a minute after Box signs in, so try again. If it stays like this, ask the user to sign out of Box and start it again.");
            try
            {
                request["cursor"] = Extras.AgentCursor && Agent.Text(request, "fast") != "True";   // a watch does not stop to animate
                Agent.Send(hands, request);
                var wait = answers.ReadLineAsync();
                int patience = Patience(action, request);
                if (!wait.Wait(patience)) throw new IOException("the helper inside Box did not answer");
                if (wait.Result == null) throw new IOException("the helper inside Box closed");
                return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Message>(wait.Result);
            }
            catch (Exception e) { hands.Dispose(); hands = null; return Agent.Error(e.Message); }
        }
    }

    // The replay log: what the agent saw after each step, next to agent.log. Kept small: see Old.
    void Keep(string action, string png)
    {
        try
        {
            string folder = Path.Combine(Path.GetDirectoryName(log), "agent-replay");
            Directory.CreateDirectory(folder);
            string name = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-" + action + ".png";
            File.WriteAllBytes(Path.Combine(folder, name), Convert.FromBase64String(png));
            Write("  picture: agent-replay\\" + name);
            foreach (string gone in Old(folder)) File.Delete(gone);
        }
        catch (Exception e) { Write("  picture not saved: " + e.Message); }
    }

    // The pictures to drop: past the newest 200, past 50 MB in all, or more than a week old.
    internal static System.Collections.Generic.List<string> Old(string folder)
    {
        var kept = Directory.GetFiles(folder, "*.png");
        Array.Sort(kept); Array.Reverse(kept);   // newest first: the names start with the date and time
        var gone = new System.Collections.Generic.List<string>();
        long total = 0;
        for (int i = 0; i < kept.Length; i++)
        {
            var file = new FileInfo(kept[i]);
            total += file.Length;
            if (i >= 200 || total > 50L * 1024 * 1024 || (i > 0 && file.LastWriteTime < DateTime.Now.AddDays(-7))) gone.Add(kept[i]);
        }
        return gone;
    }

    void Write(string line)
    {
        try { File.AppendAllText(log, DateTime.Now.ToString("s") + " " + line.Replace('\r', ' ').Replace('\n', ' ') + Environment.NewLine); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
