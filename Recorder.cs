// Show it once: while recording, notes what you click, type and press inside Box, by control name.
// The result is a recipe an agent reads and adapts; Box never replays it by itself. Passwords are left out.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

static class Recorder
{
    delegate IntPtr Hook(int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int kind, Hook hook, IntPtr module, int thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern short GetKeyState(int key);
    [DllImport("user32.dll")] static extern int ToUnicode(uint key, uint scan, byte[] state, StringBuilder text, int most, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder text, int most);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);

    class Event { public Point At; public bool Click; public int Button, Key; public string Char, Window; }

    static readonly List<string> steps = new List<string>();
    static Queue<Event> waiting;
    static Thread hooks, writer;
    static ApplicationContext loop;
    static Control poster;
    static volatile bool recording;

    public static bool Recording { get { return recording; } }

    static string Front() { var t = new StringBuilder(200); GetWindowText(GetForegroundWindow(), t, t.Capacity); return t.ToString(); }

    public static void Start(double scale)
    {
        if (recording) return;
        steps.Clear(); waiting = new Queue<Event>(); recording = true;
        var ready = new ManualResetEvent(false);
        hooks = new Thread(delegate()
        {
            // The hooks must return at once, so they only queue; names are looked up on another thread.
            Hook mouse = delegate(int code, IntPtr message, IntPtr data)
            {
                int m = (int)message;
                if (code >= 0 && (m == 0x201 || m == 0x204 || m == 0x207))
                    Add(new Event { Click = true, Button = m, At = new Point(Marshal.ReadInt32(data), Marshal.ReadInt32(data, 4)), Window = Front() });
                return CallNextHookEx(IntPtr.Zero, code, message, data);
            };
            Hook keys = delegate(int code, IntPtr message, IntPtr data)
            {
                if (code >= 0 && ((int)message == 0x100 || (int)message == 0x104))
                {
                    int key = Marshal.ReadInt32(data);
                    var state = new byte[256];
                    if (GetAsyncKeyState(0x10) < 0) state[0x10] = 0x80;
                    if ((GetKeyState(0x14) & 1) != 0) state[0x14] = 1;
                    var text = new StringBuilder(8);
                    bool chord = GetAsyncKeyState(0x11) < 0 || GetAsyncKeyState(0x12) < 0 || GetAsyncKeyState(0x5B) < 0;
                    int n = chord ? 0 : ToUnicode((uint)key, (uint)Marshal.ReadInt32(data, 4), state, text, 8, 4);
                    if (!((key >= 0x10 && key <= 0x12) || (key >= 0xA0 && key <= 0xA5) || key == 0x5B || key == 0x5C))
                        Add(new Event { Key = key, Char = n == 1 && !char.IsControl(text[0]) ? text.ToString() : null, Window = Front() });
                }
                return CallNextHookEx(IntPtr.Zero, code, message, data);
            };
            IntPtr a = SetWindowsHookEx(14, mouse, GetModuleHandle(null), 0), b = SetWindowsHookEx(13, keys, GetModuleHandle(null), 0);
            loop = new ApplicationContext();
            poster = new Control(); poster.CreateControl(); var handle = poster.Handle;
            ready.Set();
            Application.Run(loop);
            UnhookWindowsHookEx(a); UnhookWindowsHookEx(b);
            GC.KeepAlive(mouse); GC.KeepAlive(keys);
        }) { IsBackground = true };
        hooks.SetApartmentState(ApartmentState.STA);
        writer = new Thread(delegate() { Write(scale); }) { IsBackground = true };
        hooks.Start(); ready.WaitOne(3000); writer.Start();
    }

    static void Add(Event e) { lock (waiting) { waiting.Enqueue(e); Monitor.Pulse(waiting); } }

    static void Write(double scale)
    {
        var typed = new StringBuilder(); string typedIn = "";
        bool secret = false; string secretIn = null;
        Action flush = delegate
        {
            if (typed.Length > 0) steps.Add("type \"" + typed + "\" in \"" + typedIn + "\"");
            typed.Length = 0;
        };
        while (true)
        {
            Event e;
            lock (waiting)
            {
                while (waiting.Count == 0 && recording) Monitor.Wait(waiting, 200);
                if (waiting.Count == 0) break;
                e = waiting.Dequeue();
            }
            if (e.Click)
            {
                flush(); secret = false; secretIn = null;
                string on = Desk.At(e.At, "");
                steps.Add((e.Button == 0x204 ? "right click " : e.Button == 0x207 ? "middle click " : "click ") + (on == "" ? "" : on + " ")
                    + "in \"" + e.Window + "\" at " + (int)(e.At.X * scale) + "," + (int)(e.At.Y * scale));
            }
            else if (e.Char != null)
            {
                if (secretIn == e.Window) continue;
                if (typed.Length == 0 || e.Window != typedIn)
                {
                    flush(); typedIn = e.Window; secret = Desk.At(null, "") == "password field";
                    if (secret) { secretIn = e.Window; steps.Add("(a password is typed here; ask the user to do this step) in \"" + e.Window + "\""); continue; }
                }
                typed.Append(e.Char);
            }
            else
            {
                if (secret && (e.Key == 8 || e.Key == 46)) continue;
                if (e.Key == 8 && typed.Length > 0) { typed.Length--; continue; }
                flush(); secret = false; secretIn = null;
                steps.Add("press " + Name(e.Key) + " in \"" + e.Window + "\"");
            }
        }
        flush();
    }

    static string Name(int key)
    {
        string name = key == 13 ? "enter" : key == 27 ? "esc" : key == 8 ? "backspace" : key == 46 ? "delete" : key == 32 ? "space" : key == 9 ? "tab"
            : ((Keys)key).ToString().ToLowerInvariant();
        if (name.Length == 2 && name[0] == 'd' && char.IsDigit(name[1])) name = name.Substring(1);
        if (GetAsyncKeyState(0x10) < 0) name = "shift+" + name;
        if (GetAsyncKeyState(0x12) < 0) name = "alt+" + name;
        if (GetAsyncKeyState(0x5B) < 0) name = "win+" + name;
        if (GetAsyncKeyState(0x11) < 0) name = "ctrl+" + name;
        return name;
    }

    public static string Stop()
    {
        if (!recording) return "";
        recording = false;
        lock (waiting) Monitor.Pulse(waiting);
        writer.Join(10000);
        poster.BeginInvoke(new Action(delegate { loop.ExitThread(); }));
        hooks.Join(3000);
        var text = new StringBuilder();
        for (int i = 0; i < steps.Count; i++) text.Append(i + 1).Append(". ").Append(steps[i]).Append("\r\n");
        return text.ToString();
    }
}
