// Sound around Remote Desktop.
//   Box.exe sound   runs INSIDE the second desktop: captures what it plays and sends it over a local named pipe.
//   The Box window receives it, plays it, and mutes Remote Desktop's own
//               slower copy while the helper is connected. Without the helper you hear the normal sound.
// Nothing is installed, nothing is recorded to disk, and nothing leaves the PC.
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;

static class Sound
{
    public const string PipeName = "Box.sound";
    const int Rate = 48000, Frame = 8;                       // float, stereo, on both sides
    static readonly Guid Ours = new Guid("7B0C5C1E-2D0A-4E55-9C1B-5EC0ADD50001");
    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);

    // ------------------------------------------------------------ helper inside the second desktop
    public static void Helper(bool auto)
    {
        // "auto" is how the sign-in startup entry calls it: on the main desktop it then just leaves.
        if (GetSystemMetrics(0x1000) == 0)
        {
            if (!auto) MessageBox.Show("Run this inside the Box window.", "Box sound");
            return;
        }
        bool first;
        using (new Mutex(true, "Local\\Box.sound", out first))
        {
            if (!first) return;
            var icon = new NotifyIcon { Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath), Text = "Box sound (right-click to stop)", Visible = true, ContextMenuStrip = new ContextMenuStrip() };
            var menu = icon.ContextMenuStrip;
            menu.BackColor = Theme.Gdi(Theme.Now.Bar); menu.ForeColor = Theme.Gdi(Theme.Now.Fore); menu.RenderMode = ToolStripRenderMode.System; menu.ShowImageMargin = false;
            icon.ContextMenuStrip.Items.Add("Stop", null, delegate { Application.Exit(); });
            var sender = new Thread(Send) { IsBackground = true };
            sender.Start();
            Application.Run();
            icon.Visible = false;
        }
    }

    static void Send()
    {
        while (true)
        {
            try
            {
                using (var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.None, TokenImpersonationLevel.Identification))
                {
                    pipe.Connect(2000);
                    Capture(pipe, delegate { return pipe.IsConnected; });
                }
            }
            catch (Exception) { Thread.Sleep(1000); }   // Box window not there, or the sound device changed: try again
        }
    }

    public static void Capture(Stream to, Func<bool> running)
    {
        timeBeginPeriod(1);
        IAudioClient client = Open(0x20000 /* loopback */, 2000000);
        object o; Guid iid = typeof(IAudioCaptureClient).GUID; client.GetService(ref iid, out o);
        var capture = (IAudioCaptureClient)o;
        client.Start();
        try
        {
            while (running())
            {
                uint next; capture.GetNextPacketSize(out next);
                while (next > 0)
                {
                    IntPtr data; uint frames, flags; ulong position, qpc;
                    capture.GetBuffer(out data, out frames, out flags, out position, out qpc);
                    var bytes = new byte[frames * Frame];
                    if ((flags & 2) == 0) Marshal.Copy(data, bytes, 0, bytes.Length);
                    capture.ReleaseBuffer(frames);
                    to.Write(bytes, 0, bytes.Length);
                    capture.GetNextPacketSize(out next);
                }
                Thread.Sleep(3);
            }
        }
        finally { client.Stop(); }
    }

    // ------------------------------------------------------------ player on the main desktop
    static bool connected, listening;
    public static bool Silenced;   // the Mute button: everything Box plays

    public static void Receive(Action<string> log)
    {
        if (listening) return;
        listening = true;
        new Thread(delegate()
        {
            var me = WindowsIdentity.GetCurrent().User;
            var only = new PipeSecurity();   // this account, and never over the network
            only.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
            only.AddAccessRule(new PipeAccessRule(me, PipeAccessRights.FullControl, AccessControlType.Allow));
            var other = Account.InUse ? Account.Sid(Account.Chosen) : null;   // the other account's helper may connect too
            if (other != null) only.AddAccessRule(new PipeAccessRule(other, PipeAccessRights.ReadWrite, AccessControlType.Allow));
            var mute = new System.Threading.Timer(delegate { try { ApplyMute(); } catch (Exception e) { log("mute failed: " + e.Message); } }, null, 0, 1000);
            while (true)
            {
                try
                {
                    using (var pipe = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.None, 0, 0, only))
                    {
                        pipe.WaitForConnection();
                        log("sound helper connected");
                        connected = true;
                        try { Play(pipe); }
                        finally { connected = false; ApplyMute(); log("sound helper gone"); }
                    }
                }
                catch (Exception e) { log("sound: " + e.Message); Thread.Sleep(1000); }
                GC.KeepAlive(mute);
            }
        }) { IsBackground = true }.Start();
    }

    static void Play(Stream from)
    {
        IAudioClient client = Open(0, 2000000);
        object o; Guid iid = typeof(IAudioRenderClient).GUID; client.GetService(ref iid, out o);
        var render = (IAudioRenderClient)o;
        uint size; client.GetBufferSize(out size);
        client.Start();
        try
        {
            var buffer = new byte[65536]; int have = 0, got;
            while ((got = from.Read(buffer, have, buffer.Length - have)) > 0)
            {
                have += got;
                int frames = have / Frame;
                if (frames == 0) continue;
                uint queued; client.GetCurrentPadding(out queued);
                if (queued == 0) Put(render, null, Rate / 100, size);                // ran dry: 10 ms of slack
                if (queued < Rate / 20) Put(render, buffer, frames, size - queued);  // over 50 ms queued: drop, do not fall behind
                Buffer.BlockCopy(buffer, frames * Frame, buffer, 0, have -= frames * Frame);
            }
        }
        finally { client.Stop(); }
    }

    static void Put(IAudioRenderClient render, byte[] bytes, int frames, uint room)
    {
        frames = (int)Math.Min(frames, room);
        if (frames <= 0) return;
        IntPtr to; render.GetBuffer((uint)frames, out to);
        if (bytes != null) Marshal.Copy(bytes, 0, to, frames * Frame);
        render.ReleaseBuffer((uint)frames, bytes == null ? 2 : 0);   // 2 = silence
    }

    // Sets which of this program's sounds are muted: all of them if Silenced, otherwise only Remote Desktop's
    // copy while the helper is connected. Windows remembers this in the volume mixer, so it is set again each
    // second and undone on exit.
    public static void ApplyMute()
    {
        object o; Guid iid = typeof(IAudioSessionManager2).GUID; Speakers().Activate(ref iid, 23, IntPtr.Zero, out o);
        IAudioSessionEnumerator all; ((IAudioSessionManager2)o).GetSessionEnumerator(out all);
        int count; all.GetCount(out count);
        uint me = (uint)Process.GetCurrentProcess().Id;
        for (int i = 0; i < count; i++)
        {
            object session; all.GetSession(i, out session);
            var control = (IAudioSessionControl2)session;
            uint pid; control.GetProcessId(out pid);
            string id; control.GetSessionIdentifier(out id);
            if (pid != me) continue;
            bool relay = id.IndexOf(Ours.ToString(), StringComparison.OrdinalIgnoreCase) >= 0;
            Guid context = Guid.Empty; ((ISimpleAudioVolume)session).SetMute(Silenced || (connected && !relay), ref context);
        }
    }

    // ------------------------------------------------------------ WASAPI
    static IMMDevice Speakers()
    {
        IMMDevice device; ((IMMDeviceEnumerator)new Enumerator()).GetDefaultAudioEndpoint(0, 0, out device);
        return device;
    }

    static IAudioClient Open(int flags, long duration)
    {
        object o; Guid iid = typeof(IAudioClient).GUID; Speakers().Activate(ref iid, 23, IntPtr.Zero, out o);
        var client = (IAudioClient)o;
        IntPtr format = Marshal.AllocHGlobal(18);
        Marshal.WriteInt16(format, 0, 3); Marshal.WriteInt16(format, 2, 2); Marshal.WriteInt32(format, 4, Rate);
        Marshal.WriteInt32(format, 8, Rate * Frame); Marshal.WriteInt16(format, 12, Frame); Marshal.WriteInt16(format, 14, 32); Marshal.WriteInt16(format, 16, 0);
        Guid session = Ours;
        try { client.Initialize(0, flags | unchecked((int)0x88000000) /* let Windows convert the format */, duration, 0, format, ref session); }
        finally { Marshal.FreeHGlobal(format); }
        return client;
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Enumerator { }
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator { void EnumAudioEndpoints(); void GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device); }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice { void Activate(ref Guid iid, int context, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient
    {
        void Initialize(int share, int flags, long duration, long period, IntPtr format, ref Guid session);
        void GetBufferSize(out uint frames); void GetStreamLatency(out long latency); void GetCurrentPadding(out uint padding);
        void IsFormatSupported(int share, IntPtr format, out IntPtr closest); void GetMixFormat(out IntPtr format);
        void GetDevicePeriod(out long normal, out long minimum); void Start(); void Stop(); void Reset(); void SetEventHandle(IntPtr h);
        void GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object o);
    }
    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioCaptureClient
    {
        void GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong position, out ulong qpc);
        void ReleaseBuffer(uint frames); void GetNextPacketSize(out uint frames);
    }
    [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioRenderClient { void GetBuffer(uint frames, out IntPtr data); void ReleaseBuffer(uint frames, int flags); }
    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionManager2 { void GetAudioSessionControl(); void GetSimpleAudioVolume(); void GetSessionEnumerator(out IAudioSessionEnumerator e); }
    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionEnumerator { void GetCount(out int count); void GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session); }
    [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionControl2
    {
        void GetState(); void GetDisplayName(); void SetDisplayName(); void GetIconPath(); void SetIconPath(); void GetGroupingParam(); void SetGroupingParam();
        void RegisterAudioSessionNotification(); void UnregisterAudioSessionNotification();
        void GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id); void GetSessionInstanceIdentifier(); void GetProcessId(out uint pid);
    }
    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISimpleAudioVolume { void SetMasterVolume(float level, ref Guid context); void GetMasterVolume(out float level); void SetMute(bool mute, ref Guid context); void GetMute(out bool mute); }
}
