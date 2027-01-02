// The Box window: a Windows child session shown through Windows' own Remote Desktop control.
using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

[ComImport, Guid("302D8188-0052-4807-806A-362B628F9AC5"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMsRdpExtendedSettings
{
    void set_Property([MarshalAs(UnmanagedType.BStr)] string name, [In, MarshalAs(UnmanagedType.Struct)] ref object value);
    [return: MarshalAs(UnmanagedType.Struct)] object get_Property([MarshalAs(UnmanagedType.BStr)] string name);
}

class Rdp : AxHost
{
    public Rdp() : base("A0C63C30-F08D-4AB4-907C-34905D770C7D") { }   // Microsoft's RDP client control
    public object Ocx { get { return GetOcx(); } }
}

// Right Ctrl toggles the mouse lock. It is swallowed, so the second desktop never sees it.
class MouseLock : IDisposable
{
    delegate IntPtr Hook(int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int id, Hook hook, IntPtr module, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string name);

    readonly Form form;
    readonly Hook callback;   // kept in a field so it is not garbage collected while Windows holds it
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 100 };
    IntPtr hook;
    bool locked, down, ctrl, alt;

    readonly Control area;

    public MouseLock(Form form, Control area)
    {
        this.form = form;
        this.area = area;
        callback = OnKey;
        Install();
        timer.Tick += delegate
        {
            // The newest hook is asked first. The RDP control adds its own when it gets focus, so ours is renewed.
            if (!down) Install();
            if (locked) Clip();   // Windows drops the clip on its own now and then
        };
        timer.Start();
        form.Deactivate += delegate { Set(false); down = ctrl = alt = false; };
        Set(false);
    }

    void Install()
    {
        IntPtr old = hook;
        hook = SetWindowsHookEx(13, callback, GetModuleHandle(null), 0);   // WH_KEYBOARD_LL
        if (old != IntPtr.Zero) UnhookWindowsHookEx(old);
    }

    IntPtr OnKey(int code, IntPtr message, IntPtr data)
    {
        const int RightCtrl = 0xA3, LeftCtrl = 0xA2, LeftAlt = 0xA4, RightAlt = 0xA5, Escape = 0x1B, Enter = 0x0D;
        if (code >= 0 && GetForegroundWindow() == form.Handle)
        {
            // Followed here because the RDP control takes these keys before Windows records them.
            int key = Marshal.ReadInt32(data);
            bool held = (message.ToInt64() & 1) == 0;
            if (key == LeftCtrl) ctrl = held;
            if (key == LeftAlt || key == RightAlt) alt = held;
            if (key == Escape && held && ctrl && alt) { form.BeginInvoke(new Action(LetGo)); return (IntPtr)1; }
            if (key == Enter && held && ctrl && alt && form is BoxForm)
            {
                form.BeginInvoke(new Action(delegate { Set(false); ((BoxForm)form).ToggleFull(); }));
                return (IntPtr)1;
            }
        }
        if (code >= 0 && Marshal.ReadInt32(data) == RightCtrl && GetForegroundWindow() == form.Handle)
        {
            bool press = (message.ToInt64() & 1) == 0;   // WM_(SYS)KEYDOWN are even, the KEYUPs odd
            if (press && !down) form.BeginInvoke(new Action(delegate { Set(!locked); }));
            down = press;
            return (IntPtr)1;
        }
        return CallNextHookEx(hook, code, message, data);
    }

    [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int w, int h, int flags);

    // Ctrl+Alt+Esc: give the mouse and keyboard back. Box goes behind your other windows rather than being
    // minimised, so whatever runs inside it carries on. Its size stays, so the second desktop sees no change.
    void LetGo()
    {
        Desktop.Log("left Box with Ctrl+Alt+Esc");
        Set(false);
        down = ctrl = alt = false;
        form.TopMost = false;   // pinned or not, getting out must uncover the other windows
        SetWindowPos(form.Handle, (IntPtr)1, 0, 0, 0, 0, 0x13);   // to the bottom, same size and place
        SetForegroundWindow(GetShellWindow());
    }

    void Set(bool on)
    {
        locked = on;
        if (on) Clip(); else Cursor.Clip = Rectangle.Empty;
        form.Text = "Box  -  " + (on ? "mouse kept inside (Right Ctrl frees it)" : "Right Ctrl keeps the mouse inside")
            + "  -  Ctrl+Alt+Enter full screen  -  Ctrl+Alt+Esc leaves Box";
    }

    // A tighter clip inside the window is the RDP control's own mouse capture: leave that one alone.
    void Clip()
    {
        Rectangle window = area.RectangleToScreen(area.ClientRectangle);
        if (!window.Contains(Cursor.Clip)) Cursor.Clip = window;
    }

    public void Dispose()
    {
        timer.Dispose();
        Cursor.Clip = Rectangle.Empty;
        if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
    }
}

// A borderless window that can still be resized, maximised and minimised. The padding around its contents
// is the edge you drag.
class BoxForm : Form
{
    public const int Grip = 5;
    public bool Full, Sizing;   // covering the whole screen; being dragged or resized right now
    public bool IsParked { get { return parked != null; } }
    public bool Agentic;        // Agent mode: never minimise, because Windows then stops drawing the second desktop
    Point? parked;              // where the window was before it was moved out of sight

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int w, int h, int flags);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetShellWindow();

    public void Minimise()
    {
        if (!Agentic) { WindowState = FormWindowState.Minimized; return; }
        Park();
        SetForegroundWindow(GetShellWindow());   // so that the taskbar button brings it back
    }

    // Far off every screen, same size, still drawing. Does not take the focus.
    public void Park()
    {
        if (WindowState == FormWindowState.Minimized) ShowWindow(Handle, 4);   // restore without activating
        if (parked != null) return;
        parked = Location;
        SetWindowPos(Handle, IntPtr.Zero, -30000, -30000, 0, 0, 0x15);
    }

    protected override void OnActivated(EventArgs e)
    {
        if (parked != null) { Location = parked.Value; parked = null; }
        base.OnActivated(e);
    }
    public event Action Settled;   // a drag or resize just ended

    // For an agent that needs more room: sizes the window so the desktop gets the asked size, within your screen.
    // Keeps the focus and the stacking order as they are. A window moved out of sight stays there.
    public Size DesktopSize(string size, int width, int height, int bar)
    {
        if (Full) throw new InvalidOperationException("Box is full screen; leave it that way or ask the user.");
        if (WindowState != FormWindowState.Normal) ShowWindow(Handle, 4);
        var work = Screen.FromPoint(parked ?? Location).WorkingArea;
        int w, h;
        if (size == "full") { w = work.Width; h = work.Height; }
        else if (size == "normal") { w = 1280 + 2 * Grip; h = 720 + bar + 2 * Grip; }
        else if (width >= 800 && height >= 600) { w = Math.Min(width + 2 * Grip, work.Width); h = Math.Min(height + bar + 2 * Grip, work.Height); }
        else throw new ArgumentException("give size full or normal, or a width of at least 800 and a height of at least 600");
        var at = parked ?? Location;
        var place = new Point(Math.Max(work.X, Math.Min(at.X, work.Right - w)), Math.Max(work.Y, Math.Min(at.Y, work.Bottom - h)));
        if (parked != null) parked = place;
        SetWindowPos(Handle, IntPtr.Zero, parked != null ? -30000 : place.X, parked != null ? -30000 : place.Y, w, h, 0x14);
        if (Settled != null) Settled();
        return new Size(w - 2 * Grip, h - bar - 2 * Grip);
    }
    protected override CreateParams CreateParams { get { var p = base.CreateParams; p.Style |= 0x30000; return p; } }   // minimise and maximise boxes

    Rectangle before;   // where the window was before it was made large

    // The whole of the screen's working area, whatever its size.
    Size Large() { return Screen.FromHandle(Handle).WorkingArea.Size; }

    public bool IsLarge { get { return Size == Large(); } }

    Rectangle windowed;

    // Covers the screen, taskbar included. Ctrl+Alt+Enter and the title bar button both come here.
    public void ToggleFull()
    {
        if (WindowState != FormWindowState.Normal) WindowState = FormWindowState.Normal;
        Full = !Full;
        if (Full) { windowed = Bounds; Bounds = Screen.FromHandle(Handle).Bounds; } else Bounds = windowed;
        Padding = new Padding(Full ? 0 : Grip);
        if (Settled != null) Settled();
    }

    // Not a Windows "maximise": the window stays an ordinary one, so dragging it around keeps its size.
    public void ToggleMaximize()
    {
        if (Full) return;
        if (WindowState == FormWindowState.Maximized) { WindowState = FormWindowState.Normal; return; }
        if (IsLarge && !before.IsEmpty) { Bounds = before; return; }
        before = Bounds;
        Bounds = Screen.FromHandle(Handle).WorkingArea;
        if (Settled != null) Settled();
    }

    protected override void OnResize(EventArgs e)
    {
        Padding = new Padding(Full || WindowState == FormWindowState.Maximized ? 0 : Grip);
        base.OnResize(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (Agentic && m.Msg == 0x112 && ((long)m.WParam & 0xFFF0) == 0xF020) { Minimise(); return; }   // SC_MINIMIZE
        base.WndProc(ref m);
        if (m.Msg == 0x231) Sizing = true;                                          // WM_ENTERSIZEMOVE
        if (m.Msg == 0x232) { Sizing = false; if (Settled != null) Settled(); }     // WM_EXITSIZEMOVE
        if (m.Msg != 0x84 || Full || WindowState != FormWindowState.Normal) return;   // WM_NCHITTEST
        long at = m.LParam.ToInt64();
        var p = PointToClient(new Point((short)(at & 0xFFFF), (short)((at >> 16) & 0xFFFF)));
        const int corner = 16;
        bool left = p.X < Grip, right = p.X >= ClientSize.Width - Grip, top = p.Y < Grip, bottom = p.Y >= ClientSize.Height - Grip;
        if (!(left || right || top || bottom)) return;
        bool nearLeft = p.X < corner, nearRight = p.X >= ClientSize.Width - corner, nearTop = p.Y < corner, nearBottom = p.Y >= ClientSize.Height - corner;
        int hit = nearTop && nearLeft ? 13 : nearTop && nearRight ? 14 : nearBottom && nearLeft ? 16 : nearBottom && nearRight ? 17
            : left ? 10 : right ? 11 : top ? 12 : 15;
        m.Result = (IntPtr)hit;
    }
}

static class Desktop
{
    // The control reports connection changes only as COM events (IMsTscAxEvents).
    static readonly Guid Events = new Guid("336D5562-EFA8-482E-8CB3-C5C0FC7A7DB6");
    const int OnLoginComplete = 3, OnDisconnected = 4;
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);

    static void Say(string text) { MessageBox.Show(text, "Box"); }
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr w, IntPtr l);

    static void Drag(Form form, Control handle)
    {
        handle.MouseDown += delegate(object s, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || (form is BoxForm && ((BoxForm)form).Full)) return;
            if (e.Clicks == 2 && form is BoxForm) { ((BoxForm)form).ToggleMaximize(); return; }
            ReleaseCapture(); SendMessage(form.Handle, 0xA1, (IntPtr)2, IntPtr.Zero);   // as if the title bar was grabbed
        };
    }

    static Button BarButton(string glyph, string name, Color hover, EventHandler click)
    {
        var button = new Button { Text = glyph, AccessibleName = name, Dock = DockStyle.Right, FlatStyle = FlatStyle.Flat, Font = new Font("Segoe MDL2 Assets", 8), TabStop = false };
        button.FlatAppearance.BorderSize = 0; button.FlatAppearance.MouseOverBackColor = hover;
        button.Click += click;
        return button;
    }

    // The custom title bar: drag it to move, with minimise and close on the right.
    static void AddBar(BoxForm form, Control picture)
    {
        float scale; using (var g = form.CreateGraphics()) scale = g.DpiX / 96;
        int height = (int)(40 * scale);
        var tip = new ToolTip();
        var bar = new Panel { Dock = DockStyle.Top, Height = height, BackColor = Theme.Gdi(Theme.Now.Bar), ForeColor = Theme.Gdi(Theme.Now.Fore) };
        var title = new BarTitle(form, scale);
        Drag(form, title);
        var max = BarButton("\uE922", "Maximize", Theme.Gdi(Theme.Now.Hover), delegate { form.ToggleMaximize(); });
        form.Resize += delegate { max.Text = form.WindowState == FormWindowState.Maximized || form.IsLarge ? "\uE923" : "\uE922"; };
        var min = BarButton("\uE921", "Minimize", Theme.Gdi(Theme.Now.Hover), delegate { form.Minimise(); });
        var close = BarButton("\uE8BB", "Close", Color.FromArgb(196, 43, 28), delegate { form.Close(); });
        Button mute = null;
        mute = BarButton("\uE767", "Mute", Theme.Gdi(Theme.Now.Hover), delegate
        {
            Sound.Silenced = !Sound.Silenced;
            mute.Text = Sound.Silenced ? "\uE74F" : "\uE767";
            mute.AccessibleName = Sound.Silenced ? "Unmute" : "Mute";
            mute.ForeColor = Sound.Silenced ? Color.FromArgb(255, 176, 32) : Theme.Gdi(Theme.Now.Fore);
            tip.SetToolTip(mute, mute.AccessibleName + " Box");
            try { Sound.ApplyMute(); } catch (Exception e) { Log("mute failed: " + e.Message); }
        });
        tip.SetToolTip(mute, "Mute Box");
        mute.Width = (int)(46 * scale);
        min.Width = max.Width = close.Width = (int)(46 * scale);
        Button pin = null;
        Action showPin = delegate
        {
            bool on = Extras.OnTop;
            form.TopMost = on;
            pin.Text = on ? "\uE840" : "\uE718";
            pin.AccessibleName = on ? "Stop keeping on top" : "Keep on top";
            tip.SetToolTip(pin, pin.AccessibleName);
        };
        pin = BarButton("\uE718", "Keep on top", Theme.Gdi(Theme.Now.Hover), delegate { Extras.OnTop = !Extras.OnTop; showPin(); });
        pin.Width = (int)(46 * scale);
        showPin();
        form.Activated += delegate { form.TopMost = Extras.OnTop; };   // Ctrl+Alt+Esc lowers it until you come back
        var full = BarButton("\uE740", "Full screen", Theme.Gdi(Theme.Now.Hover), delegate { form.ToggleFull(); });
        full.Width = (int)(46 * scale);
        tip.SetToolTip(full, "Full screen (Ctrl+Alt+Enter)");
        bar.Controls.Add(title); bar.Controls.Add(BarUi.Rule(scale)); bar.Controls.Add(pin); bar.Controls.Add(full); bar.Controls.Add(mute); bar.Controls.Add(BarUi.Rule(scale)); bar.Controls.Add(min); bar.Controls.Add(max); bar.Controls.Add(close);
        form.BackColor = bar.BackColor;
        form.Padding = new Padding(BoxForm.Grip);
        form.ClientSize = new Size(1280 + 2 * BoxForm.Grip, 720 + height + 2 * BoxForm.Grip);
        form.MinimumSize = new Size(640 + 2 * BoxForm.Grip, 360 + height + 2 * BoxForm.Grip);
        form.Controls.Add(bar);
        picture.BringToFront();   // so it fills what the bar leaves

        // In full screen the bar is hidden. Resting the pointer on the top edge lays it over the picture, without
        // resizing the picture; moving away hides it again.
        var reveal = new System.Windows.Forms.Timer { Interval = 100 };
        bool wasFull = false;
        int resting = 0;
        reveal.Tick += delegate
        {
            if (form.Full != wasFull)
            {
                wasFull = form.Full; resting = 0;
                full.Text = wasFull ? "\uE73F" : "\uE740";
                full.AccessibleName = wasFull ? "Leave full screen" : "Full screen";
                if (wasFull) bar.Visible = false;
                else { bar.Dock = DockStyle.Top; bar.Visible = true; picture.BringToFront(); }
            }
            if (!form.Full) return;
            var screen = Screen.FromControl(form).Bounds;
            var at = Cursor.Position;
            resting = at.Y <= screen.Top + 1 && screen.Contains(at) && Control.MouseButtons == MouseButtons.None ? resting + 1 : 0;
            if (!bar.Visible && resting >= 3)
            {
                bar.Dock = DockStyle.None;
                bar.SetBounds(0, 0, form.ClientSize.Width, height);
                bar.Visible = true; bar.BringToFront();
            }
            else if (bar.Visible && at.Y > screen.Top + height) bar.Visible = false;
        };
        form.Disposed += delegate { reveal.Dispose(); };
        reveal.Start();
    }

    // Agent mode: the pipes, and a marker in the title bar that says so and stops the agent when clicked.
    static void AddAgent(BoxForm form, Control picture)
    {
        form.Agentic = true;
        var host = new AgentHost(Path.Combine(Application.StartupPath, "agent.log"), Account.InUse ? Account.Sid(Account.Chosen) : null);
        // While an agent is at work the picture is view only. Otherwise your mouse, merely passing over Box, moves the
        // agent's pointer and loses your own arrow. Take over gives it back to you at once.
        Action share = delegate
        {
            bool watching = !host.Paused && !host.Stopped && !host.Teaching && (DateTime.Now - host.LastUsed).TotalSeconds < 30;
            if (picture.Enabled == watching) picture.Enabled = !watching;
        };
        host.Asked += delegate
        {
            form.BeginInvoke(share);
            // Minimised some other way, such as Win+D: Windows would not draw it, so move it out of sight instead.
            form.BeginInvoke(new Action(delegate { if (form.WindowState == FormWindowState.Minimized) { form.Park(); Thread.Sleep(300); } }));
        };
        float scale; using (var g = form.CreateGraphics()) scale = g.DpiX / 96;
        host.Finished += delegate { form.BeginInvoke(new Action(delegate { Deliver.Attention(form); })); };
        host.Resize = delegate(System.Collections.Generic.Dictionary<string, object> asked)
        {
            return (Size)form.Invoke(new Func<Size>(delegate
            {
                int bar = 0;
                foreach (Control c in form.Controls) if (c is Panel && c.Dock == DockStyle.Top && c.Visible) bar = c.Height;
                object v;
                return form.DesktopSize(asked.TryGetValue("size", out v) ? "" + v : "", asked.TryGetValue("width", out v) ? Convert.ToInt32(v) : 0,
                    asked.TryGetValue("height", out v) ? Convert.ToInt32(v) : 0, bar);
            }));
        };
        host.Confirm = delegate(string what) { return (bool)form.Invoke(new Func<bool>(delegate { return Risk.Ask(what, Extras.Remote != "" && Extras.RemoteApprove ? 90 : 60); })); };
        // While an agent is at work, its pointer moves must not drag yours along.
        PointerGuard.Hold = delegate { return !host.Paused && (DateTime.Now - host.LastUsed).TotalSeconds < 15; };
        var teach = new Pill(scale, 74);
        teach.Say("Teach", Theme.Gdi(Theme.Now.Dim), null, false);
        teach.Click += delegate
        {
            try
            {
                if (!host.Teaching) { host.Record(true); teach.Say("Stop rec", Color.FromArgb(255, 90, 90), Color.FromArgb(255, 90, 90), false); return; }
                string steps = host.Record(false); teach.Say("Teach", Theme.Gdi(Theme.Now.Dim), null, false);
                if (steps == "") { Choose(form, "Teach", "Nothing was recorded.", "OK"); return; }
                Directory.CreateDirectory(Recipes.Folder);
                string name = Recipes.Save("", steps);
                if (Choose(form, "Saved", "Saved as \"" + name + "\". Open it to check or rename it.", "Done", "Open") == 1)
                    System.Diagnostics.Process.Start("notepad.exe", "\"" + Path.Combine(Recipes.Folder, name + ".txt") + "\"");
            }
            catch (Exception e) { Choose(form, "Teach", e.Message, "OK"); }
        };
        MiniPlayer mini = null;
        bool dismissed = false;   // closed with its X: stays away until Box has been back in sight
        var state = new Pill(scale, 128) { Quiet = true, Enabled = true };
        var stop = new Pill(scale, 62);
        stop.Click += delegate { host.Stopped = !host.Stopped; if (host.Stopped) host.Release(); };
        // Only this button pauses the agent: clicking or typing in Box does not.
        var take = new Pill(scale, 92);
        take.Click += delegate { host.Paused = !host.Paused; if (host.Paused) host.Release(); };
        // The phone viewer follows its switch, which the start screen (another process) flips.
        RemoteView remote = null; string remoteFor = "";
        var look = new System.Windows.Forms.Timer { Interval = 500 };
        look.Tick += delegate
        {
            var at = Extras.Remote == "" ? null : RemoteView.Address();
            string wantedRemote = at == null ? "" : at + " " + Extras.Remote;
            if (wantedRemote != remoteFor)
            {
                remoteFor = wantedRemote;
                if (remote != null) { remote.Dispose(); remote = null; }
                if (at != null)
                    try
                    {
                        remote = new RemoteView(at, RemoteView.Port, Extras.Remote, host.Peek,
                            delegate
                            {
                                bool working = DateTime.Now - host.LastUsed < TimeSpan.FromSeconds(10);
                                return new System.Collections.Generic.Dictionary<string, object> {
                                    { "doing", host.Stopped ? "Agent stopped" : host.Paused ? "You have control" : working ? host.Doing : host.HasHands ? "Agent ready" : "Agent not ready" },
                                    { "paused", host.Paused }, { "stopped", host.Stopped }, { "question", host.Asking }, { "choices", host.Offered },
                                    { "confirm", Extras.RemoteApprove ? Risk.Waiting : "" }, { "waitingOnPc", !Extras.RemoteApprove && Risk.Waiting != "" } };
                            },
                            delegate(string what, string text)
                            {
                                if (what == "takeover") { host.Paused = true; host.Release(); }
                                else if (what == "handback") host.Paused = false;
                                else if (what == "stop") { host.Stopped = true; host.Release(); }
                                else if (what == "allow") host.Stopped = false;
                                else if (what == "approve" || what == "deny")
                                {
                                    // only when the user has said this phone may answer, and only the question it was shown
                                    if (Extras.RemoteApprove && text == Risk.Waiting && text != "") Risk.Decide(what == "approve");
                                }
                                else host.Reply(text);
                            });
                        Log("phone viewer on " + at);
                    }
                    catch (Exception e) { Log("phone viewer could not start: " + e.Message); }
            }
            share();
            bool busy = DateTime.Now - host.LastUsed < TimeSpan.FromSeconds(10);
            bool hidden = (form.IsParked || form.WindowState == FormWindowState.Minimized) && Extras.MiniView;
            if (!hidden) dismissed = false;
            if (hidden && !dismissed && mini == null && form.IsParked)
            {
                mini = new MiniPlayer(form, host.Peek);
                mini.Open = delegate { form.Activate(); };
                mini.Take = delegate { host.Paused = !host.Paused; if (host.Paused) host.Release(); };
                mini.Stop = delegate { host.Stopped = !host.Stopped; if (host.Stopped) host.Release(); };
                mini.Dismiss = delegate { dismissed = true; mini.Close(); mini = null; };
                mini.Show();
            }
            else if (!hidden && mini != null) { mini.Close(); mini = null; }
            Color dim = Theme.Gdi(Theme.Now.Dim), fore = Theme.Gdi(Theme.Now.Fore), warn = BarUi.Warn;
            if (host.Stopped) state.Say("Agent stopped", warn, warn, false);
            else if (host.Paused) state.Say("You have control", warn, warn, false);
            else if (DateTime.Now - host.DoneAt < TimeSpan.FromSeconds(60) && !busy) state.Say(host.DoneFailed ? "Agent gave up" : "Agent finished", fore, host.DoneFailed ? warn : Color.FromArgb(61, 220, 132), false);
            else if (busy) state.Say("Agent working", fore, Theme.Gdi(Theme.Now.Accent), false);
            else if (host.HasHands) state.Say("Agent ready", dim, Color.FromArgb(61, 220, 132), false);
            else state.Say("Agent not ready", dim, dim, false);
            if (mini != null)
            {
                bool done = DateTime.Now - host.DoneAt < TimeSpan.FromSeconds(60) && !busy;
                mini.Say(host.Stopped ? "Agent stopped" : host.Paused ? "You have control" : done ? (host.DoneFailed ? "Agent gave up" : "Agent finished")
                        : busy ? host.Doing : host.HasHands ? "Agent ready" : "Agent not ready",
                    host.Stopped || host.Paused || (done && host.DoneFailed) ? warn : busy ? Theme.Gdi(Theme.Now.Accent) : host.HasHands ? Color.FromArgb(61, 220, 132) : dim,
                    host.Paused, host.Stopped, busy && !host.Stopped && !host.Paused);
            }
            // In a narrow window the less important ones make way.
            int wide = (int)(form.ClientSize.Width / scale);
            state.Visible = wide >= 900; teach.Visible = wide >= 730 || host.Teaching;
            take.Say(host.Paused ? "Hand back" : "Take over", host.Paused ? warn : fore, null, host.Paused);
            stop.Say(host.Stopped ? "Allow" : "Stop", host.Stopped ? warn : busy ? Color.FromArgb(255, 120, 100) : dim, null, host.Stopped);
        };
        look.Start();
        form.Disposed += delegate { look.Dispose(); if (mini != null) mini.Close(); if (remote != null) remote.Dispose(); };
        foreach (Control c in form.Controls)
            if (c is Panel && c.Dock == DockStyle.Top)
            {
                // Left to right after the title: status, Take over, Stop, Teach.
                foreach (Control part in new Control[] { teach, stop, take, state }) { c.Controls.Add(part); c.Controls.SetChildIndex(part, 1); }
                // Everything that is not a button drags the window: the bar itself, its rules and the status words.
                Drag(form, c); Drag(form, state);
                foreach (Control inside in c.Controls) if (!(inside is Button) && !(inside is BarTitle)) Drag(form, inside);
                // Files dropped on the title bar go to the agent's drop box.
                var parts = new System.Collections.Generic.List<Control> { c };
                foreach (Control inside in c.Controls) parts.Add(inside);
                foreach (Control part in parts)
                {
                    part.AllowDrop = true;
                    part.DragEnter += delegate(object s, DragEventArgs e) { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
                    part.DragDrop += delegate(object s, DragEventArgs e) { DropBox.Add((string[])e.Data.GetData(DataFormats.FileDrop)); };
                }
            }
    }

    public static void Log(string text)
    {
        try { File.AppendAllText(Path.Combine(Application.StartupPath, "Box.log"), DateTime.Now.ToString("s") + " " + text + Environment.NewLine); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    // Box's own dark dialog. Returns which button was pressed; the first is the default, the last is Escape.
    static int Choose(Form owner, string title, string text, params string[] names)
    {
        float scale; using (var g = owner.CreateGraphics()) scale = g.DpiX / 96;
        Func<int, int> px = delegate(int v) { return (int)(v * scale); };
        var ask = new Form { Text = title, ClientSize = new Size(px(440), px(190)), FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.CenterParent,
            ShowInTaskbar = false, BackColor = Theme.Gdi(Theme.Now.Back), ForeColor = Theme.Gdi(Theme.Now.Fore), Font = new Font("Segoe UI", 10) };
        ask.Controls.Add(new Label { Text = title, Location = new Point(px(20), px(18)), AutoSize = true, Font = new Font("Segoe UI Semibold", 13) });
        ask.Controls.Add(new Label { Text = text, Location = new Point(px(20), px(54)), Size = new Size(px(400), px(72)), ForeColor = Theme.Gdi(Theme.Now.Dim) });
        int chosen = names.Length - 1;
        for (int i = 0; i < names.Length; i++)
        {
            int index = i;
            var button = new Button { Text = names[i], Location = new Point(px(20 + i * 136), px(136)), Size = new Size(px(128), px(36)), FlatStyle = FlatStyle.Flat };
            button.FlatAppearance.BorderColor = Theme.Gdi(Theme.Now.Line);
            button.Click += delegate { chosen = index; ask.Close(); };
            if (i == 0) { button.BackColor = Theme.Gdi(Theme.Now.Accent); button.ForeColor = Theme.Gdi(Theme.Now.OnAccent); ask.AcceptButton = button; }
            if (i == names.Length - 1) ask.CancelButton = button;
            ask.Controls.Add(button);
        }
        ask.Paint += delegate(object s, PaintEventArgs e) { e.Graphics.DrawRectangle(Pens.DimGray, 0, 0, ask.Width - 1, ask.Height - 1); };
        Drag(ask, ask);
        using (ask) ask.ShowDialog(owner);
        return chosen;
    }

    // What a lost connection means, in words. The codes are Remote Desktop's.
    static void Explain(int reason, int extended, bool signedIn, out string title, out string text)
    {
        if (extended == 12 || extended == 2) { title = "Box was signed out"; text = "The second desktop was signed out, so anything running in it has closed."; }
        else if (extended == 5) { title = "Box was opened elsewhere"; text = "Another connection took over the second desktop."; }
        else if (!signedIn) { title = "Box did not sign in"; text = "Check the password (not your PIN). If it changed, use Forget on the start screen and save it again."; }
        else { title = "Connection lost"; text = "The second desktop is usually still running. Reconnect to get back to it."; }
        text += "  (code " + reason + "/" + extended + ")";
    }

    public static int Open()
    {
        bool first;
        using (var one = new Mutex(true, "Local\\Box.window", out first))
        {
            if (!first)
            {
                foreach (var p in System.Diagnostics.Process.GetProcessesByName("Box"))
                    if (p.MainWindowTitle.StartsWith("Box  -")) SetForegroundWindow(p.MainWindowHandle);
                return 0;
            }
            Show();
            return 0;
        }
    }

    static void Show()
    {
        bool enabled;
        if (!Native.WTSIsChildSessionsEnabled(out enabled) || !enabled) { Say("Open Box and turn on \"Second desktop\" first."); return; }
        // An existing second desktop keeps its account, so switching needs a sign out first.
        string running = Account.SessionUser(), wanted = Account.Chosen ?? Environment.UserName;
        if (running != "" && !running.Equals(wanted, StringComparison.OrdinalIgnoreCase))
        {
            Say("Box is still signed in as " + running + ". On Box's start screen, pick " + wanted + " under \"Box signs in as\" to switch.");
            return;
        }
        Application.EnableVisualStyles();
        Application.EnableVisualStyles();
        var form = new BoxForm { Text = "Box", Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath), ClientSize = new Size(1280, 720), FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.CenterScreen };
        var rdp = new Rdp { Dock = DockStyle.Fill };
        ((System.ComponentModel.ISupportInitialize)rdp).BeginInit();
        form.Controls.Add(rdp);
        ((System.ComponentModel.ISupportInitialize)rdp).EndInit();

        AddBar(form, rdp);
        bool closing = false, signedIn = false;
        string limit = Extras.Picture;
        int refused = 0;
        DateTime recovered = DateTime.MinValue;   // last automatic reconnect
        // Once the window has stopped changing size, give the second desktop the same resolution. While it is
        // still being dragged the picture is only stretched, which stays smooth.
        var fit = new System.Windows.Forms.Timer { Interval = 150 };
        Size sent = new Size(1280, 720);
        Action soon = delegate { fit.Stop(); fit.Interval = 150; fit.Start(); };
        fit.Tick += delegate
        {
            if (form.Sizing) return;   // not while the mouse still holds the edge
            fit.Stop();
            if (!signedIn || form.WindowState == FormWindowState.Minimized) return;
            var size = Extras.Fit(rdp.Width, rdp.Height, limit);
            if (size == sent) return;
            try
            {
                dynamic client = rdp.Ocx;
                client.UpdateSessionDisplaySettings((uint)size.Width, (uint)size.Height, (uint)size.Width, (uint)size.Height, 0u, 100u, 100u);
                sent = size; refused = 0;
                Log("resolution " + size.Width + "x" + size.Height);
            }
            catch (Exception e)
            {
                // Windows refuses for a few seconds after signing in, so ask again before giving up.
                if (++refused < 10) { fit.Interval = 1000; fit.Start(); }
                else Log("resolution stays, picture is scaled: " + e.Message);
            }
        };
        rdp.SizeChanged += delegate { soon(); };
        form.Settled += soon;
        form.Shown += delegate
        {
            try
            {
                dynamic client = rdp.Ocx;
                client.Server = "localhost";
                client.DesktopWidth = 1280;
                client.DesktopHeight = 720;
                client.ColorDepth = 32;
                client.AdvancedSettings9.EnableCredSspSupport = true;
                client.AdvancedSettings9.SmartSizing = true;   // scales the picture until the resolution has caught up
                string account, password;
                if (Account.InUse) { client.UserName = Account.Chosen; client.Domain = Environment.MachineName; }
                if (Settings.Recall(out account, out password) && (Account.InUse ? account.Equals(Account.Full, StringComparison.OrdinalIgnoreCase)
                        : account.Equals(Settings.AccountName, StringComparison.OrdinalIgnoreCase) || account.Equals(Environment.MachineName + "\\" + Environment.UserName, StringComparison.OrdinalIgnoreCase)))
                {
                    if (!Account.InUse) client.UserName = account;
                    client.AdvancedSettings9.ClearTextPassword = password;
                    Log("using the saved password");
                }
                client.SecuredSettings2.KeyboardHookMode = 1;   // Windows key combinations go to the second desktop
                object yes = true;
                ((IMsRdpExtendedSettings)rdp.Ocx).set_Property("ConnectToChildSession", ref yes);
                // Relative mouse: the game gets movement instead of positions, so turning never stops at an edge.
                ((IMsRdpExtendedSettings)rdp.Ocx).set_Property("AllowRelativeMouseMode", ref yes);
                ComEventsHelper.Combine(rdp.Ocx, Events, OnLoginComplete, new Action(delegate
                {
                    Log("signed in"); signedIn = true; refused = 0; soon();
                    if (PointerGuard.Install("mstscax.dll") == 0) Log("could not guard your pointer");
                    string who = Account.SessionUser();
                    if (Account.InUse && who != "" && !who.Equals(Account.Chosen, StringComparison.OrdinalIgnoreCase))
                        form.BeginInvoke(new Action(delegate { Choose(form, "Signed in as " + who, "Box asked for " + Account.Chosen + " but Windows signed in your own account.", "OK"); }));
                }));
                ComEventsHelper.Combine(rdp.Ocx, Events, OnDisconnected, new Action<int>(delegate(int reason)
                {
                    int extended = (int)client.ExtendedDisconnectReason;
                    Log("Disconnected (reason " + reason + ", extended " + extended + ").");
                    if (closing) return;
                    string title, text;
                    Explain(reason, extended, signedIn, out title, out text);
                    if (!signedIn && extended != 12 && extended != 2 && extended != 5)
                        text = "Box tried to sign in as " + (Account.Chosen ?? Environment.UserName) + ". " + (!Account.InUse && Settings.AccountName.StartsWith("MicrosoftAccount") ? "Windows wants your Microsoft account password here. " : "") + text;
                    // 3/17 is what follows a crash of Windows' remote display driver (RdpIdd). The second desktop is
                    // still running, so go straight back, unless it happened less than a minute ago.
                    bool recover = signedIn && reason == 3 && extended == 17 && DateTime.Now - recovered > TimeSpan.FromMinutes(1);
                    signedIn = false;
                    // Not from inside the event: the control is still busy with it.
                    form.BeginInvoke(new Action(delegate
                    {
                        if (recover) recovered = DateTime.Now;
                        else
                        {
                            if (form.WindowState == FormWindowState.Minimized) form.WindowState = FormWindowState.Normal;
                            if (Choose(form, title, text, "Reconnect", "Close") != 0) { closing = true; form.Close(); return; }
                        }
                        try
                        {
                            sent = Extras.Fit(rdp.Width, rdp.Height, limit);
                            client.DesktopWidth = sent.Width;
                            client.DesktopHeight = sent.Height;
                            Log(recover ? "reconnecting by itself" : "reconnecting");
                            client.Connect();
                        }
                        catch (Exception e) { Log("could not reconnect: " + e); Say("Could not reconnect: " + e.Message); closing = true; form.Close(); }
                    }));
                }));
                Sound.Receive(Log);
                if (Extras.AgentMode) AddAgent(form, rdp);
                uint childId;
                // A RunOnce entry is used by the next sign in, so only set it when this connect is one.
                if (Extras.AgentMode && !Account.InUse && !(Native.WTSGetChildSessionId(out childId) && childId != uint.MaxValue)) Extras.ArmFastStart(true);
                Log("connecting");
                client.Connect();
            }
            catch (Exception e) { Log("could not connect: " + e); Say("Could not connect: " + e.Message); }
        };
        form.FormClosing += delegate(object s, FormClosingEventArgs e)
        {
            uint id;
            // Ask only when the user closes the window, never while Windows is shutting down.
            if (!closing && e.CloseReason == CloseReason.UserClosing && Native.WTSGetChildSessionId(out id) && id != uint.MaxValue)
            {
                int pressed = Choose(form, "Close Box", "Keep your programs running in the background?", "Keep running", "Sign out", "Cancel");
                var answer = pressed == 0 ? DialogResult.No : pressed == 1 ? DialogResult.Yes : DialogResult.Cancel;
                if (answer == DialogResult.Cancel) { e.Cancel = true; return; }
                closing = true;
                if (answer == DialogResult.Yes && Settings.SignOut() != 0) Say("Box was not signed out. It is still running.");
            }
            closing = true;
        };
        using (new MouseLock(form, rdp)) Application.Run(form);
        Sound.Silenced = false; Sound.ApplyMute();   // Windows would remember a mute
    }
}
