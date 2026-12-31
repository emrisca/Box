// Box: a second Windows desktop in a window. This file is the start screen and the setup switches.
//   Box.exe                    the start screen
//   Box.exe open               the Box window
//   Box.exe sound [auto]       the sound helper, inside the Box window
//   Box.exe admin <what> on|off   one setup switch, started by the start screen with a UAC prompt
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

static class Native
{
    [DllImport("wtsapi32.dll", SetLastError = true)] public static extern bool WTSEnableChildSessions(bool enable);
    [DllImport("wtsapi32.dll", SetLastError = true)] public static extern bool WTSIsChildSessionsEnabled(out bool enabled);
    [DllImport("wtsapi32.dll", SetLastError = true)] public static extern bool WTSGetChildSessionId(out uint id);
    [DllImport("wtsapi32.dll", SetLastError = true)] public static extern bool WTSLogoffSession(IntPtr server, uint id, bool wait);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] public static extern bool LockWorkStation();
}

// Everything Box changes in Windows is in this class, each with its way back.
static class Settings
{
    const string Stations = @"SYSTEM\CurrentControlSet\Control\Terminal Server\WinStations", Frame = "DWMFRAMEINTERVAL";
    const string Hello = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\PasswordLess\Device", HelloValue = "DevicePasswordLessBuildVersion";
    const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "BoxSound";

    static string SoundCommand { get { return "\"" + Process.GetCurrentProcess().MainModule.FileName + "\" sound auto"; } }
    static object Read(RegistryKey root, string path, string name) { using (var k = root.OpenSubKey(path)) return k == null ? null : k.GetValue(name); }

    public static bool Desktop { get { bool on; return Native.WTSIsChildSessionsEnabled(out on) && on; } }
    public static bool Smooth { get { return Equals(Read(Registry.LocalMachine, Stations, Frame), 15); } }
    public static bool HasHello { get { return Read(Registry.LocalMachine, Hello, HelloValue) != null; } }
    public static bool Password { get { return !Equals(Read(Registry.LocalMachine, Hello, HelloValue), 2); } }
    public static bool Sound { get { return Equals(Read(Registry.CurrentUser, Run, RunName), SoundCommand); } }

    public static void SetSound(bool on)
    {
        using (var k = Registry.CurrentUser.CreateSubKey(Run))
            if (on) k.SetValue(RunName, SoundCommand); else k.DeleteValue(RunName, false);
    }

    // Runs elevated. Returns 0 when it worked.
    public static int Admin(string what, bool on)
    {
        try
        {
            if (what == "desktop" || (what == "all" && !on))
                if (!Native.WTSEnableChildSessions(on)) return 1;
            if (what == "smooth" || (what == "all" && !on))
                using (var k = Registry.LocalMachine.OpenSubKey(Stations, true))
                    if (on) k.SetValue(Frame, 15, RegistryValueKind.DWord); else k.DeleteValue(Frame, false);
            if (what == "password")
                using (var k = Registry.LocalMachine.OpenSubKey(Hello, true))
                    k.SetValue(HelloValue, on ? 0 : 2, RegistryValueKind.DWord);
            return 0;
        }
        catch (Exception) { return 1; }
    }
}

class Home
{
    const string Xaml = @"
<Window xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
        Title='Box' Width='640' SizeToContent='Height' ResizeMode='CanMinimize' WindowStyle='None' WindowStartupLocation='CenterScreen'
        Background='#000000' Foreground='#FFFFFF' FontFamily='Segoe UI Variable Text, Segoe UI' FontSize='14' UseLayoutRounding='True'>
  <Window.Resources>
    <Style TargetType='Button'>
      <Setter Property='Foreground' Value='#FFFFFF'/><Setter Property='Background' Value='#000000'/><Setter Property='BorderBrush' Value='#333333'/>
      <Setter Property='Padding' Value='14,8'/><Setter Property='BorderThickness' Value='1'/><Setter Property='Cursor' Value='Hand'/>
      <Setter Property='Template'><Setter.Value>
        <ControlTemplate TargetType='Button'>
          <Border x:Name='b' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='8' Padding='{TemplateBinding Padding}'>
            <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.8'/></Trigger>
            <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='#FFFFFF'/></Trigger>
            <Trigger Property='IsEnabled' Value='False'><Setter TargetName='b' Property='Opacity' Value='0.35'/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value></Setter>
    </Style>
  </Window.Resources>
  <Border BorderBrush='#262626' BorderThickness='1'>
  <StackPanel>
  <DockPanel x:Name='Bar' Height='36' Background='#0C0C0C'>
    <Button x:Name='Close' AutomationProperties.Name='Close' DockPanel.Dock='Right' Content='&#xE8BB;' FontFamily='Segoe MDL2 Assets' FontSize='10' Width='46' Padding='0' BorderThickness='0' Background='#0C0C0C' ToolTip='Close'/>
    <Button x:Name='Minimize' AutomationProperties.Name='Minimize' DockPanel.Dock='Right' Content='&#xE921;' FontFamily='Segoe MDL2 Assets' FontSize='10' Width='46' Padding='0' BorderThickness='0' Background='#0C0C0C' ToolTip='Minimize'/>
    <TextBlock Text='Box' Margin='14,0,0,0' VerticalAlignment='Center' FontSize='12' Foreground='#9A9A9A'/>
  </DockPanel>
  <StackPanel Margin='32,24,32,24'>
    <StackPanel Orientation='Horizontal'>
      <Image x:Name='Mark' Width='40' Height='40' Margin='0,0,14,0'/>
      <StackPanel>
        <TextBlock Text='Box' FontSize='24' FontWeight='SemiBold'/>
        <TextBlock Text='A second desktop in a window. Play in it, click out to get back.' Foreground='#9A9A9A'/>
      </StackPanel>
    </StackPanel>
    <Border BorderBrush='#262626' BorderThickness='1' CornerRadius='12' Padding='16,14' Margin='0,22,0,0'>
      <DockPanel>
        <Ellipse x:Name='Light' Width='12' Height='12' Margin='0,0,14,0' VerticalAlignment='Center'/>
        <StackPanel>
          <TextBlock x:Name='Ready' FontSize='16' FontWeight='SemiBold'/>
          <TextBlock x:Name='Why' Foreground='#9A9A9A' TextWrapping='Wrap'/>
        </StackPanel>
      </DockPanel>
    </Border>
    <TextBlock Text='Set up' FontSize='16' FontWeight='SemiBold' Margin='0,22,0,8'/>
    <StackPanel x:Name='Rows'/>
    <Border BorderBrush='#262626' BorderThickness='0,1,0,0' Padding='0,16,0,0'>
      <StackPanel>
        <TextBlock Text='While you play' FontSize='16' FontWeight='SemiBold' Margin='0,0,0,6'/>
        <TextBlock TextWrapping='Wrap' Foreground='#9A9A9A' LineHeight='22'>
          Close Roblox on your main desktop first. When Box asks you to sign in, type your Windows password, not your PIN.<LineBreak/>
          <Run Foreground='#FFFFFF'>Right Ctrl</Run> keeps the mouse inside the window.<LineBreak/>
          <Run Foreground='#FFFFFF'>Shift Lock, then Ctrl+Alt+\</Run> lets the camera turn without hitting an edge.
        </TextBlock>
      </StackPanel>
    </Border>
    <TextBlock x:Name='Status' TextWrapping='Wrap' Foreground='#9A9A9A' Margin='0,16,0,12' MinHeight='20'/>
    <DockPanel LastChildFill='False'>
      <Button x:Name='Remove' Content='Undo all setup' DockPanel.Dock='Left'/>
      <Button x:Name='Start' Content='Start Box' DockPanel.Dock='Right' Background='#FFFFFF' Foreground='#000000' BorderBrush='#FFFFFF' FontWeight='SemiBold' Padding='28,10' IsDefault='True'/>
      <Button x:Name='SignOut' Content='Sign out Box' DockPanel.Dock='Right' Margin='0,0,10,0'/>
    </DockPanel>
  </StackPanel>
  </StackPanel>
  </Border>
</Window>";

    readonly Window window = (Window)XamlReader.Parse(Xaml);
    readonly TextBlock status;
    readonly Button start, signOut, remove;
    readonly StackPanel rows;
    bool busy;
    string drawn = "";

    Home()
    {
        status = (TextBlock)window.FindName("Status"); rows = (StackPanel)window.FindName("Rows");
        start = (Button)window.FindName("Start"); signOut = (Button)window.FindName("SignOut"); remove = (Button)window.FindName("Remove");
        var icon = System.Drawing.Icon.ExtractAssociatedIcon(Process.GetCurrentProcess().MainModule.FileName);
        var image = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        ((Image)window.FindName("Mark")).Source = image; window.Icon = image;
        ((DockPanel)window.FindName("Bar")).MouseLeftButtonDown += delegate { window.DragMove(); };
        ((Button)window.FindName("Close")).Click += delegate { window.Close(); };
        ((Button)window.FindName("Minimize")).Click += delegate { window.WindowState = WindowState.Minimized; };

        start.Click += delegate { Process.Start(Process.GetCurrentProcess().MainModule.FileName, "open"); status.Text = "Opening Box. Sign in if Windows asks."; };
        signOut.Click += delegate
        {
            if (MessageBox.Show("Sign out of Box? Games running in it will close.", "Box", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
            uint id;
            if (Native.WTSGetChildSessionId(out id) && id != uint.MaxValue) status.Text = Native.WTSLogoffSession(IntPtr.Zero, id, false) ? "Signing Box out." : "Windows could not sign it out.";
        };
        remove.Click += delegate
        {
            if (MessageBox.Show("Turn off the second desktop, smooth picture and sound helper?\n\nThe password sign-in switch stays as it is; use its own button.", "Box", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
            Elevate("all", false, delegate { Settings.SetSound(false); });
        };

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += delegate { Refresh(); };
        timer.Start();
        Refresh();
    }

    // One elevated copy of Box per switch, so the start screen itself never runs as administrator.
    void Elevate(string what, bool on, Action then)
    {
        busy = true; drawn = ""; Refresh();
        status.Text = "Waiting for the administrator prompt. It can hide behind a full screen game.";
        var exe = Process.GetCurrentProcess().MainModule.FileName;
        ThreadPool.QueueUserWorkItem(delegate
        {
            string said;
            bool ok = false;
            try
            {
                using (var p = Process.Start(new ProcessStartInfo(exe, "admin " + what + " " + (on ? "on" : "off")) { Verb = "runas", UseShellExecute = true }))
                { p.WaitForExit(); ok = p.ExitCode == 0; }
                said = ok ? "Done." : "Windows refused that change.";
            }
            catch (System.ComponentModel.Win32Exception) { said = "Cancelled. Nothing was changed."; }
            window.Dispatcher.BeginInvoke(new Action(delegate
            {
                if (ok && then != null) then();
                if (ok && what == "smooth") said = "Done. Sign out of Box and start it again to see the change.";
                if (ok && what == "password" && on) said = "Done. Now lock your PC (Win+L) and sign in once with your password.";
                busy = false; drawn = ""; status.Text = said; Refresh();
            }));
        });
    }

    void Refresh()
    {
        uint id;
        bool running = Native.WTSGetChildSessionId(out id) && id != uint.MaxValue;
        bool desktop = Settings.Desktop, smooth = Settings.Smooth, password = Settings.Password, sound = Settings.Sound, hello = Settings.HasHello;
        start.IsEnabled = desktop && !busy; signOut.Visibility = running ? Visibility.Visible : Visibility.Collapsed; remove.IsEnabled = !busy;
        Indicate(desktop, smooth, sound, hello && !password, running);
        string now = "" + desktop + smooth + password + sound + hello + busy;
        if (now == drawn) return;   // redraw only on a change, so keyboard focus stays put
        drawn = now;
        rows.Children.Clear();
        Row("Second desktop", "Required. Lets Windows open the desktop that Box shows.", desktop, desktop ? "Turn off" : "Turn on", true,
            delegate { Elevate("desktop", !desktop, null); });
        Row("Smooth picture", "About 60 frames a second instead of 30.", smooth, smooth ? "Turn off" : "Turn on", true,
            delegate { Elevate("smooth", !smooth, null); });
        if (hello) Row("Password sign-in", "Needed with a Microsoft account if Box keeps rejecting your password. Turns off \"Windows Hello only\".",
            password, password ? "Require Hello" : "Allow", true, delegate { Elevate("password", !password, null); });
        Row("Faster sound", "Starts a small helper each time Box signs in.", sound, sound ? "Turn off" : "Turn on", false,
            delegate { Settings.SetSound(!sound); drawn = ""; status.Text = sound ? "Sound helper off." : "Done. It starts at the next Box sign in."; Refresh(); });
    }

    static bool RobloxHere()
    {
        int here = Process.GetCurrentProcess().SessionId;
        foreach (var p in Process.GetProcessesByName("RobloxPlayerBeta")) if (p.SessionId == here) return true;
        return false;
    }

    // The light at the top: green means Start Box should work, amber means something is in the way.
    void Indicate(bool desktop, bool smooth, bool sound, bool passwordBlocked, bool running)
    {
        string head = "Ready to go", why = smooth && sound ? "Everything is switched on." : "Works now. Optional and off: "
            + (smooth ? "faster sound" : sound ? "smooth picture" : "smooth picture, faster sound") + ".";
        bool good = false;
        if (!desktop) { head = "Not ready yet"; why = "Turn on Second desktop below."; }
        else if (RobloxHere()) { head = "Close Roblox first"; why = "Roblox is open on this desktop. Close it before you start it in Box."; }
        else if (passwordBlocked) { head = "Sign-in may fail"; why = "Windows Hello only is on. If Box rejects your password, use Allow under Password sign-in."; }
        else { good = true; if (running) { head = "Box is running"; why = "Start Box brings you back to it."; } }
        ((TextBlock)window.FindName("Ready")).Text = head;
        ((TextBlock)window.FindName("Why")).Text = why;
        ((System.Windows.Shapes.Ellipse)window.FindName("Light")).Fill = new SolidColorBrush(good ? Color.FromRgb(0x3D, 0xDC, 0x84) : Color.FromRgb(0xFF, 0xB0, 0x20));
    }

    void Row(string title, string text, bool on, string action, bool admin, Action click)
    {
        var line = new DockPanel { Margin = new Thickness(0, 12, 0, 12) };
        var button = new Button { Content = action, MinWidth = 130, IsEnabled = !busy, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0),
            ToolTip = admin ? "Asks for administrator permission" : "No administrator permission needed" };
        System.Windows.Automation.AutomationProperties.SetName(button, title + ": " + action);
        button.Click += delegate { click(); };
        DockPanel.SetDock(button, Dock.Right); line.Children.Add(button);
        var dot = new System.Windows.Shapes.Ellipse { Width = 9, Height = 9, Margin = new Thickness(0, 6, 14, 0), VerticalAlignment = VerticalAlignment.Top,
            Stroke = Brushes.White, StrokeThickness = 1.5, Fill = on ? Brushes.White : Brushes.Transparent };
        DockPanel.SetDock(dot, Dock.Left); line.Children.Add(dot);
        var words = new StackPanel();
        words.Children.Add(new TextBlock { Text = title + (on ? "  ·  on" : "  ·  off") + (admin ? "  ·  admin" : ""), FontWeight = FontWeights.SemiBold });
        words.Children.Add(new TextBlock { Text = text, Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0x9A, 0x9A)), TextWrapping = TextWrapping.Wrap });
        line.Children.Add(words);
        rows.Children.Add(new Border { BorderBrush = new SolidColorBrush(Color.FromRgb(0x26, 0x26, 0x26)), BorderThickness = new Thickness(0, 1, 0, 0), Child = line });
    }

    [STAThread]
    static int Main(string[] args)
    {
        string mode = args.Length > 0 ? args[0] : "";
        if (mode == "admin") return args.Length == 3 ? Settings.Admin(args[1], args[2] == "on") : 1;
        if (mode == "sound") { Sound.Helper(args.Length > 1 && args[1] == "auto"); return 0; }
        Native.SetProcessDPIAware();
        if (mode == "open") return Desktop.Open();
        if (Native.GetSystemMetrics(0x1000) != 0) { MessageBox.Show("You are already inside Box.", "Box"); return 0; }
        new Application().Run(new Home().window);
        return 0;
    }
}
