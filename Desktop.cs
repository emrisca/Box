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

    public MouseLock(Form form)
    {
        this.form = form;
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
        Rectangle window = form.RectangleToScreen(form.ClientRectangle);
        if (!window.Contains(Cursor.Clip)) Cursor.Clip = window;
    }

    public void Dispose()
    {
        timer.Dispose();
        Cursor.Clip = Rectangle.Empty;
        if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
    }
}

static class Desktop
{
    // The control reports connection changes only as COM events (IMsTscAxEvents).
    static readonly Guid Events = new Guid("336D5562-EFA8-482E-8CB3-C5C0FC7A7DB6");
    const int OnLoginComplete = 3, OnDisconnected = 4;
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    static void Say(string text) { MessageBox.Show(text, "Box"); }
    public static void Dark(IntPtr window) { int yes = 1; DwmSetWindowAttribute(window, 20, ref yes, 4); }   // dark title bar

    static void Log(string text)
    {
        try { File.AppendAllText(Path.Combine(Application.StartupPath, "Box.log"), DateTime.Now.ToString("s") + " " + text + Environment.NewLine); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    static DialogResult AskClose(Form owner)
    {
        var ask = new Form { Text = "Close Box", ClientSize = new Size(420, 140), FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, BackColor = Color.Black, ForeColor = Color.White, Font = new Font("Segoe UI", 10) };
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
        ask.HandleCreated += delegate { Dark(ask.Handle); };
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
        var form = new Form { Text = "Box", Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath), ClientSize = new Size(1280, 720), FormBorderStyle = FormBorderStyle.FixedSingle, MaximizeBox = false };
        var rdp = new Rdp { Dock = DockStyle.Fill };
        ((System.ComponentModel.ISupportInitialize)rdp).BeginInit();
        form.Controls.Add(rdp);
        ((System.ComponentModel.ISupportInitialize)rdp).EndInit();

        Dark(form.Handle);
        bool closing = false;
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
                client.SecuredSettings2.KeyboardHookMode = 1;   // Windows key combinations go to the second desktop
                object yes = true;
                ((IMsRdpExtendedSettings)rdp.Ocx).set_Property("ConnectToChildSession", ref yes);
                // Relative mouse: the game gets movement instead of positions, so turning never stops at an edge.
                ((IMsRdpExtendedSettings)rdp.Ocx).set_Property("AllowRelativeMouseMode", ref yes);
                ComEventsHelper.Combine(rdp.Ocx, Events, OnLoginComplete, new Action(delegate { Log("signed in"); }));
                ComEventsHelper.Combine(rdp.Ocx, Events, OnDisconnected, new Action<int>(delegate(int reason)
                {
                    int extended = (int)client.ExtendedDisconnectReason;
                    string text = "Disconnected (reason " + reason + ", extended " + extended + ").";
                    Log(text);
                    if (closing) return;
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
            if (e.CloseReason == CloseReason.UserClosing && Native.WTSGetChildSessionId(out id) && id != uint.MaxValue)
            {
                var answer = AskClose(form);
                if (answer == DialogResult.Cancel) { e.Cancel = true; return; }
                closing = true;
                if (answer == DialogResult.Yes && !Native.WTSLogoffSession(IntPtr.Zero, id, false))
                    Say("Could not sign it out (error " + Marshal.GetLastWin32Error() + "). It is still running.");
            }
            closing = true;
        };
        using (new MouseLock(form)) Application.Run(form);
        Sound.MuteOthers(false);
    }
}
