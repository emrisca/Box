// Watches for you using the Box window while an agent is at work, so the agent can be paused.
// It only looks at whether a click or key press went to Box; nothing is recorded or passed on.
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

class TakeOver : IDisposable
{
    delegate IntPtr Hook(int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int kind, Hook hook, IntPtr module, int thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point at);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window, int which);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);

    readonly Form form;
    readonly Func<int> top;          // height of the title bar, whose buttons are not "using Box"
    readonly Action used;
    readonly Hook mouse, keys;       // kept so they are not collected while Windows holds them
    IntPtr mouseHook, keyHook;

    public TakeOver(Form form, Func<int> top, Action used)
    {
        this.form = form; this.top = top; this.used = used;
        mouse = delegate(int code, IntPtr message, IntPtr data)
        {
            int m = (int)message;
            if (code >= 0 && (m == 0x201 || m == 0x204 || m == 0x207 || m == 0x20A))
            {
                var at = new Point(Marshal.ReadInt32(data), Marshal.ReadInt32(data, 4));
                if (GetAncestor(WindowFromPoint(at), 2) == form.Handle && at.Y >= form.PointToScreen(Point.Empty).Y + top()) used();
            }
            return CallNextHookEx(IntPtr.Zero, code, message, data);
        };
        keys = delegate(int code, IntPtr message, IntPtr data)
        {
            if (code >= 0 && ((int)message == 0x100 || (int)message == 0x104) && GetForegroundWindow() == form.Handle)
            {
                int key = Marshal.ReadInt32(data);
                // Modifiers alone and Box's own Ctrl+Alt shortcuts do not count.
                bool modifier = (key >= 0xA0 && key <= 0xA5) || (key >= 0x10 && key <= 0x12);
                if (!modifier && !(GetAsyncKeyState(0x11) < 0 && GetAsyncKeyState(0x12) < 0)) used();
            }
            return CallNextHookEx(IntPtr.Zero, code, message, data);
        };
        Install();
        // The Remote Desktop control takes the keyboard with a hook of its own; ours has to be newer to see the keys.
        var again = new Timer { Interval = 700 };
        again.Tick += delegate { again.Stop(); Install(); };
        form.Activated += delegate { again.Stop(); again.Start(); };
        form.Disposed += delegate { again.Dispose(); Dispose(); };
    }

    void Install()
    {
        Dispose();
        mouseHook = SetWindowsHookEx(14, mouse, GetModuleHandle(null), 0);
        keyHook = SetWindowsHookEx(13, keys, GetModuleHandle(null), 0);
    }

    public void Dispose()
    {
        if (mouseHook != IntPtr.Zero) UnhookWindowsHookEx(mouseHook);
        if (keyHook != IntPtr.Zero) UnhookWindowsHookEx(keyHook);
        mouseHook = keyHook = IntPtr.Zero;
    }
}
