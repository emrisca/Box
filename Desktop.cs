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
    bool locked, down;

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
        form.Deactivate += delegate { Set(false); down = false; };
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
        const int RightCtrl = 0xA3;
        if (code >= 0 && Marshal.ReadInt32(data) == RightCtrl && GetForegroundWindow() == form.Handle)
        {
            bool press = (message.ToInt64() & 1) == 0;   // WM_(SYS)KEYDOWN are even, the KEYUPs odd
            if (press && !down) form.BeginInvoke(new Action(delegate { Set(!locked); }));
            down = press;
            return (IntPtr)1;
        }
        return CallNextHookEx(hook, code, message, data);
    }

    void Set(bool on)
    {
        locked = on;
        if (on) Clip(); else Cursor.Clip = Rectangle.Empty;
        form.Text = "Box  -  " + (on ? "mouse kept inside (Right Ctrl frees it)" : "Right Ctrl keeps the mouse inside")
            + "  -  Ctrl+Alt+\\ relative mouse";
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
    protected override CreateParams CreateParams { get { var p = base.CreateParams; p.Style |= 0x30000; return p; } }   // minimise and maximise boxes

    public void ToggleMaximize()
    {
        var screen = Screen.FromHandle(Handle);
        var area = screen.WorkingArea;
        area.Location = new Point(area.X - screen.Bounds.X, area.Y - screen.Bounds.Y);
        MaximizedBounds = area;   // without this a borderless window covers the taskbar
        WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
    }

    protected override void OnResize(EventArgs e)
    {
        Padding = new Padding(WindowState == FormWindowState.Maximized ? 0 : Grip);
        base.OnResize(e);
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg != 0x84 || WindowState != FormWindowState.Normal) return;   // WM_NCHITTEST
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
            if (e.Button != MouseButtons.Left) return;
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
        int height = (int)(36 * scale);
        var bar = new Panel { Dock = DockStyle.Top, Height = height, BackColor = Color.FromArgb(12, 12, 12), ForeColor = Color.White };
        var title = new Label { Dock = DockStyle.Fill, Text = form.Text, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(10, 0, 0, 0), ForeColor = Color.FromArgb(154, 154, 154), Font = new Font("Segoe UI", 9) };
        form.TextChanged += delegate { title.Text = form.Text; };
        Drag(form, title);
        var max = BarButton("\uE922", "Maximize", Color.FromArgb(40, 40, 40), delegate { form.ToggleMaximize(); });
        form.Resize += delegate { max.Text = form.WindowState == FormWindowState.Maximized ? "\uE923" : "\uE922"; };
        var min = BarButton("\uE921", "Minimize", Color.FromArgb(40, 40, 40), delegate { form.WindowState = FormWindowState.Minimized; });
        var close = BarButton("\uE8BB", "Close", Color.FromArgb(196, 43, 28), delegate { form.Close(); });
        min.Width = max.Width = close.Width = (int)(46 * scale);
        bar.Controls.Add(title); bar.Controls.Add(min); bar.Controls.Add(max); bar.Controls.Add(close);
        form.BackColor = bar.BackColor;
        form.Padding = new Padding(BoxForm.Grip);
        form.ClientSize = new Size(1280 + 2 * BoxForm.Grip, 720 + height + 2 * BoxForm.Grip);
        form.MinimumSize = new Size(640 + 2 * BoxForm.Grip, 360 + height + 2 * BoxForm.Grip);
        form.Controls.Add(bar);
        picture.BringToFront();   // so it fills what the bar leaves
    }

    static void Log(string text)
    {
        try { File.AppendAllText(Path.Combine(Application.StartupPath, "Box.log"), DateTime.Now.ToString("s") + " " + text + Environment.NewLine); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    static DialogResult AskClose(Form owner)
    {
        var ask = new Form { Text = "Close Box", ClientSize = new Size(420, 140), FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.CenterParent,
            ShowInTaskbar = false, BackColor = Color.Black, ForeColor = Color.White, Font = new Font("Segoe UI", 10) };
        ask.Controls.Add(new Label { Text = "Keep your games running in the background?", Location = new Point(20, 22), AutoSize = true });
        string[] names = { "Keep running", "Sign out", "Cancel" };
        DialogResult[] results = { DialogResult.No, DialogResult.Yes, DialogResult.Cancel };
        for (int i = 0; i < 3; i++)
        {
            var button = new Button { Text = names[i], DialogResult = results[i], Location = new Point(20 + i * 130, 82), Size = new Size(120, 36), FlatStyle = FlatStyle.Flat };
            button.FlatAppearance.BorderColor = Color.FromArgb(60, 60, 60);
            if (i == 0) { button.BackColor = Color.White; button.ForeColor = Color.Black; ask.AcceptButton = button; }
            if (i == 2) ask.CancelButton = button;
            ask.Controls.Add(button);
        }
        ask.Paint += delegate(object s, PaintEventArgs e) { e.Graphics.DrawRectangle(Pens.DimGray, 0, 0, ask.Width - 1, ask.Height - 1); };
        Drag(ask, ask);
        using (ask) return ask.ShowDialog(owner);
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
        Application.EnableVisualStyles();
        Application.EnableVisualStyles();
        var form = new BoxForm { Text = "Box", Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath), ClientSize = new Size(1280, 720), FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.CenterScreen };
        var rdp = new Rdp { Dock = DockStyle.Fill };
        ((System.ComponentModel.ISupportInitialize)rdp).BeginInit();
        form.Controls.Add(rdp);
        ((System.ComponentModel.ISupportInitialize)rdp).EndInit();

        AddBar(form, rdp);
        bool closing = false, signedIn = false;
        // Once the window has stopped changing size, give the second desktop the same resolution.
        var fit = new System.Windows.Forms.Timer { Interval = 400 };
        Size sent = new Size(1280, 720);
        fit.Tick += delegate
        {
            fit.Stop();
            var size = new Size(rdp.Width & ~1, rdp.Height);
            if (!signedIn || form.WindowState == FormWindowState.Minimized || size == sent) return;
            try
            {
                dynamic client = rdp.Ocx;
                client.UpdateSessionDisplaySettings((uint)size.Width, (uint)size.Height, (uint)size.Width, (uint)size.Height, 0u, 100u, 100u);
                sent = size;
            }
            catch (Exception e) { Log("resolution stays, picture is scaled: " + e.Message); }
        };
        rdp.SizeChanged += delegate { fit.Stop(); fit.Start(); };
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
                if (Settings.Recall(out account, out password))
                {
                    client.UserName = account;
                    client.AdvancedSettings9.ClearTextPassword = password;
                    Log("using the saved password");
                }
                client.SecuredSettings2.KeyboardHookMode = 1;   // Windows key combinations go to the second desktop
                object yes = true;
                ((IMsRdpExtendedSettings)rdp.Ocx).set_Property("ConnectToChildSession", ref yes);
                // Relative mouse: the game gets movement instead of positions, so turning never stops at an edge.
                ((IMsRdpExtendedSettings)rdp.Ocx).set_Property("AllowRelativeMouseMode", ref yes);
                ComEventsHelper.Combine(rdp.Ocx, Events, OnLoginComplete, new Action(delegate { Log("signed in"); signedIn = true; fit.Start(); }));
                ComEventsHelper.Combine(rdp.Ocx, Events, OnDisconnected, new Action<int>(delegate(int reason)
                {
                    int extended = (int)client.ExtendedDisconnectReason;
                    string text = "Disconnected (reason " + reason + ", extended " + extended + ").";
                    Log(text);
                    if (closing) return;
                    closing = true;   // lost on its own, so there is nothing to ask when the window closes
                    // Not from inside the event: the control is still busy with it.
                    form.BeginInvoke(new Action(delegate { Say(text); form.Close(); }));
                }));
                Sound.Receive(Log);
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
                var answer = AskClose(form);
                if (answer == DialogResult.Cancel) { e.Cancel = true; return; }
                closing = true;
                if (answer == DialogResult.Yes && !Native.WTSLogoffSession(IntPtr.Zero, id, false))
                    Say("Could not sign it out (error " + Marshal.GetLastWin32Error() + "). It is still running.");
            }
            closing = true;
        };
        using (new MouseLock(form, rdp)) Application.Run(form);
        Sound.MuteOthers(false);
    }
}
