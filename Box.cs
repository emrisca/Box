// Box: a second Windows desktop in a window. This file is the start screen and the setup switches.
//   Box.exe                    the start screen
//   Box.exe open               the Box window
//   Box.exe sound [auto]       the sound helper, inside the Box window
//   Box.exe autostart          opens the chosen program, inside the Box window
//   Box.exe agent [auto]       Agent mode's helper, inside the Box window
//   Box.exe quiet [auto]       Quiet start: closes the startup programs you picked, inside the Box window
//   Box.exe mcp                the MCP server an agent starts to use Box
//   Box.exe admin <what> on|off   one setup switch, started by the start screen with a UAC prompt
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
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
    internal static RegistryKey Machine = Registry.LocalMachine;   // the checks point this at a scratch key
    const string Stations = @"SYSTEM\CurrentControlSet\Control\Terminal Server\WinStations", Frame = "DWMFRAMEINTERVAL";
    const string Hello = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\PasswordLess\Device", HelloValue = "DevicePasswordLessBuildVersion";
    const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "BoxSound";

    static string SoundCommand { get { return "\"" + Process.GetCurrentProcess().MainModule.FileName + "\" sound auto"; } }
    static object Read(RegistryKey root, string path, string name) { using (var k = root.OpenSubKey(path)) return k == null ? null : k.GetValue(name); }

    public static bool Desktop { get { bool on; return Native.WTSIsChildSessionsEnabled(out on) && on; } }
    public static bool Smooth { get { return Equals(Read(Machine, Stations, Frame), 15); } }
    public static bool HasHello { get { return Read(Machine, Hello, HelloValue) != null; } }
    public static bool Password { get { return !Equals(Read(Machine, Hello, HelloValue), 2); } }
    // Optional: the Windows password, so Box can sign in without asking. Encrypted by Windows (DPAPI) for this
    // account only, under HKCU\Software\Box. Programs running as this user could decrypt it.
    const string Saved = @"Software\Box";
    // One saved sign-in for each account Box can use, so switching between them keeps both.
    public static string Slot(string account)
    {
        if (account.StartsWith("MicrosoftAccount\\", StringComparison.OrdinalIgnoreCase)) return Environment.UserName;
        return account.Substring(account.LastIndexOf('\\') + 1);
    }
    static string Current { get { return Account.Chosen ?? Environment.UserName; } }
    const string Each = Saved + @"\SignIns\";

    // Where that account's sign-in is kept: its own key, or the single one older versions wrote.
    static string Kept(string slot)
    {
        if (Read(Registry.CurrentUser, Each + slot, "Password") != null) return Each + slot;
        var old = Read(Registry.CurrentUser, Saved, "Account") as string;
        return old != null && Slot(old).Equals(slot, StringComparison.OrdinalIgnoreCase) && Read(Registry.CurrentUser, Saved, "Password") != null ? Saved : null;
    }

    public static bool Remembered { get { return Kept(Current) != null; } }
    public static bool RememberedFor(string slot) { return Kept(slot) != null; }

    public static void Remember(string account, string password)
    {
        Forget(Slot(account));
        using (var k = Registry.CurrentUser.CreateSubKey(Each + Slot(account)))
        {
            k.SetValue("Account", account);
            k.SetValue("Password", ProtectedData.Protect(Encoding.UTF8.GetBytes(password), null, DataProtectionScope.CurrentUser), RegistryValueKind.Binary);
        }
    }

    public static void Forget() { Forget(Current); }

    public static void Forget(string slot)
    {
        var where = Kept(slot);
        if (where == Saved) using (var k = Registry.CurrentUser.CreateSubKey(Saved)) { k.DeleteValue("Password", false); k.DeleteValue("Account", false); }
        Registry.CurrentUser.DeleteSubKeyTree(Each + slot, false);
    }

    public static void ForgetAll()
    {
        Registry.CurrentUser.DeleteSubKeyTree(Saved + @"\SignIns", false);
        using (var k = Registry.CurrentUser.CreateSubKey(Saved)) { k.DeleteValue("Password", false); k.DeleteValue("Account", false); }
    }

    public static bool Recall(out string account, out string password) { return Recall(Current, out account, out password); }

    public static bool Recall(string slot, out string account, out string password)
    {
        account = password = null;
        var where = Kept(slot);
        if (where == null) return false;
        account = Read(Registry.CurrentUser, where, "Account") as string;
        var sealedBytes = Read(Registry.CurrentUser, where, "Password") as byte[];
        if (account == null || sealedBytes == null) return false;
        try { password = Encoding.UTF8.GetString(ProtectedData.Unprotect(sealedBytes, null, DataProtectionScope.CurrentUser)); return true; }
        catch (CryptographicException) { return false; }
    }

    // The name Windows expects: the Microsoft account if there is one, otherwise the local one.
    public static string AccountName
    {
        get
        {
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\IdentityCRL\UserExtendedProperties"))
                if (k != null) foreach (var name in k.GetSubKeyNames()) if (name.Contains("@")) return "MicrosoftAccount\\" + name;
            return Environment.MachineName + "\\" + Environment.UserName;
        }
    }

    public static bool Sound { get { return Equals(Read(Registry.CurrentUser, Run, RunName), SoundCommand); } }

    public static void SetSound(bool on)
    {
        using (var k = Registry.CurrentUser.CreateSubKey(Run))
            if (on) k.SetValue(RunName, SoundCommand); else k.DeleteValue(RunName, false);
    }

    // Signs the second desktop out. Returns 0 when done, 2 if the administrator prompt was cancelled, else 1.
    // Another account's session needs administrator permission, so Windows refuses (error 5) and Box asks.
    public static int SignOut()
    {
        uint id;
        if (!Native.WTSGetChildSessionId(out id) || id == uint.MaxValue) return 0;
        if (Native.WTSLogoffSession(IntPtr.Zero, id, false)) return 0;
        if (Marshal.GetLastWin32Error() != 5) return 1;
        try
        {
            using (var p = Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, "admin signout on") { Verb = "runas", UseShellExecute = true }))
            { p.WaitForExit(); return p.ExitCode == 0 ? 0 : 1; }
        }
        catch (System.ComponentModel.Win32Exception) { return 2; }
    }

    // Runs elevated. Returns 0 when it worked.
    public static int Admin(string what, bool on)
    {
        try
        {
            if (what == "desktop" || (what == "all" && !on))
                if (!Native.WTSEnableChildSessions(on)) return 1;
            if (what == "smooth" || (what == "all" && !on))
                using (var k = Machine.OpenSubKey(Stations, true))
                    if (on) k.SetValue(Frame, 15, RegistryValueKind.DWord); else k.DeleteValue(Frame, false);
            if (what == "password")
                using (var k = Machine.OpenSubKey(Hello, true))
                    k.SetValue(HelloValue, on ? 0 : 2, RegistryValueKind.DWord);
            if (what == "account") return on ? Account.Add() : Account.Remove();
            if (what == "share") { if (on) Account.Share(); else Account.Unshare(); }
            if (what == "refresh") { Account.Share(); return SignOut(); }
            if (what == "all" && !on && Account.Name == null) Account.Unshare();
            if (what == "signout") return SignOut();
            return 0;
        }
        catch (Exception) { return 1; }
    }
}

class Home
{
    public const string Xaml = @"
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
    <Style TargetType='ScrollBar'>
      <Setter Property='Width' Value='8'/><Setter Property='MinWidth' Value='8'/><Setter Property='Background' Value='Transparent'/>
      <Setter Property='Template'><Setter.Value>
        <ControlTemplate TargetType='ScrollBar'>
          <Track x:Name='PART_Track' IsDirectionReversed='True'>
            <Track.Thumb>
              <Thumb>
                <Thumb.Template>
                  <ControlTemplate TargetType='Thumb'><Border Background='#333333' CornerRadius='4' Margin='1,0'/></ControlTemplate>
                </Thumb.Template>
              </Thumb>
            </Track.Thumb>
          </Track>
        </ControlTemplate>
      </Setter.Value></Setter>
    </Style>
    <Style TargetType='ContextMenu'>
      <Setter Property='Foreground' Value='#FFFFFF'/><Setter Property='FontFamily' Value='Segoe UI Variable Text, Segoe UI'/><Setter Property='FontSize' Value='14'/>
      <Setter Property='Template'><Setter.Value>
        <ControlTemplate TargetType='ContextMenu'>
          <Border Background='#0C0C0C' BorderBrush='#333333' BorderThickness='1' CornerRadius='8' Padding='4' MinWidth='190'>
            <StackPanel IsItemsHost='True'/>
          </Border>
        </ControlTemplate>
      </Setter.Value></Setter>
    </Style>
    <Style TargetType='MenuItem'>
      <Setter Property='Foreground' Value='#FFFFFF'/><Setter Property='Cursor' Value='Hand'/>
      <Setter Property='Template'><Setter.Value>
        <ControlTemplate TargetType='MenuItem'>
          <Border x:Name='b' Background='#0C0C0C' BorderThickness='1' BorderBrush='#0C0C0C' CornerRadius='8' Padding='12,8'>
            <ContentPresenter ContentSource='Header'/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsHighlighted' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='#FFFFFF'/></Trigger>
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
  <Grid>
  <!-- Behind the content and fading out, so it takes no room of its own. -->
  <Border x:Name='Flower' Width='330' Height='300' HorizontalAlignment='Right' VerticalAlignment='Top' IsHitTestVisible='False' Visibility='Collapsed'>
    <Border.OpacityMask>
      <RadialGradientBrush Center='0.66,0.34' GradientOrigin='0.66,0.34' RadiusX='0.62' RadiusY='0.62'>
        <GradientStop Color='Black' Offset='0.4'/><GradientStop Color='#B0000001' Offset='0.65'/><GradientStop Color='Transparent' Offset='0.98'/>
      </RadialGradientBrush>
    </Border.OpacityMask>
  </Border>
  <StackPanel Margin='32,24,32,24'>
    <DockPanel>
    <StackPanel Orientation='Horizontal'>
      <Image x:Name='Mark' Width='40' Height='40' Margin='0,0,14,0'/>
      <StackPanel>
        <TextBlock Text='Box' FontSize='24' FontWeight='SemiBold'/>
        <TextBlock Text='A second desktop in a window.' Foreground='#9A9A9A'/>
      </StackPanel>
    </StackPanel>
    </DockPanel>
    <Border BorderBrush='#262626' BorderThickness='1' CornerRadius='12' Padding='16,14' Margin='0,22,0,0'>
      <DockPanel>
        <Ellipse x:Name='Light' Width='12' Height='12' Margin='0,0,14,0' VerticalAlignment='Center'/>
        <StackPanel>
          <TextBlock x:Name='Ready' FontSize='16' FontWeight='SemiBold'/>
          <TextBlock x:Name='Why' Foreground='#9A9A9A' TextWrapping='Wrap'/>
        </StackPanel>
      </DockPanel>
    </Border>
    <Button x:Name='Update' Visibility='Collapsed' Margin='0,10,0,0'/>
    <StackPanel Orientation='Horizontal' Margin='0,22,0,8'>
      <Button x:Name='SetupTab' Content='Set up' FontWeight='SemiBold' Margin='0,0,8,0'/>
      <Button x:Name='OptionsTab' Content='Options' FontWeight='SemiBold' Margin='0,0,8,0'/>
      <Button x:Name='AgentTab' Content='Agent' FontWeight='SemiBold'/>
    </StackPanel>
    <ScrollViewer x:Name='Scroll' VerticalScrollBarVisibility='Auto'><StackPanel x:Name='Rows' Margin='0,0,6,0'/></ScrollViewer>
    <Border x:Name='Tips' BorderBrush='#262626' BorderThickness='0,1,0,0' Padding='0,16,0,0'>
      <StackPanel>
        <TextBlock Text='While you use it' FontSize='16' FontWeight='SemiBold' Margin='0,0,0,6'/>
        <TextBlock TextWrapping='Wrap' Foreground='#9A9A9A' LineHeight='22'>
          Programs that only run once per PC, like Roblox, must be closed on your main desktop first. When Box asks you to sign in, type your Windows password, not your PIN.<LineBreak/>
          <Run Foreground='#FFFFFF'>Right Ctrl</Run> keeps the mouse inside the window.<LineBreak/>
          <Run Foreground='#FFFFFF'>Ctrl+Alt+Enter</Run> fills the whole screen, and back.<LineBreak/>
          <Run Foreground='#FFFFFF'>Ctrl+Alt+Esc</Run> gets you out of Box, even when it fills the screen.<LineBreak/>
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
  </Grid>
  </StackPanel>
  </Border>
</Window>";

    readonly Window window = (Window)XamlReader.Parse(Theme.Paint(Xaml));
    internal static double ShortScreen;   // the checks: pretend the screen is only this tall

    // The window must fit the screen with Start Box in view. The list of switches gives way first and scrolls;
    // on a short screen (720 pixels, or 1080 at 150%) the tips go too.
    void Fit()
    {
        var work = SystemParameters.WorkArea;
        double room = ShortScreen > 0 ? ShortScreen : work.Height;
        var scroll = (ScrollViewer)window.FindName("Scroll");
        var tips = (Border)window.FindName("Tips");
        tips.Visibility = page == 0 ? Visibility.Visible : Visibility.Collapsed;
        double free = 0;
        for (int pass = 0; pass < 2; pass++)
        {
            scroll.MaxHeight = 120; window.UpdateLayout();
            free = room - (window.ActualHeight - scroll.ActualHeight);
            if (free >= 220 || tips.Visibility != Visibility.Visible) break;
            tips.Visibility = Visibility.Collapsed;
        }
        scroll.MaxHeight = Math.Max(120, free);
        window.UpdateLayout();
        // Centring happened at the old height: keep the title bar and the bottom on the screen.
        if (ShortScreen == 0 && window.IsLoaded && (window.Top < work.Top || window.Top + window.ActualHeight > work.Bottom))
            window.Top = Math.Max(work.Top, Math.Min(window.Top, work.Bottom - window.ActualHeight));
    }
    readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
    static int openPage;   // so a theme change reopens on the same tab
    readonly TextBlock status;
    readonly Button start, signOut, remove;
    readonly StackPanel rows;
    bool busy;
    int page;   // which tab is showing: 0 set up, 1 options, 2 agent
    string drawn = "";

    Home()
    {
        status = (TextBlock)window.FindName("Status"); rows = (StackPanel)window.FindName("Rows");
        window.AllowDrop = true;
        window.Drop += delegate(object s, DragEventArgs e)
        {
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files != null) status.Text = DropBox.Add(files) + " added to the drop box.";
        };
        start = (Button)window.FindName("Start"); signOut = (Button)window.FindName("SignOut"); remove = (Button)window.FindName("Remove");
        var icon = System.Drawing.Icon.ExtractAssociatedIcon(Process.GetCurrentProcess().MainModule.FileName);
        var image = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        ((Image)window.FindName("Mark")).Source = image; window.Icon = image;
        ((DockPanel)window.FindName("Bar")).MouseLeftButtonDown += delegate { window.DragMove(); };
        ((Button)window.FindName("Close")).Click += delegate { window.Close(); };
        ((Button)window.FindName("Minimize")).Click += delegate { window.WindowState = WindowState.Minimized; };

        start.Click += delegate
        {
            // signed in as someone else: offer the switch instead of refusing
            string running = Account.SessionUser(), wanted = Account.Chosen ?? Environment.UserName;
            if (running != "" && !running.Equals(wanted, StringComparison.OrdinalIgnoreCase)) SwitchTo(Account.Chosen ?? "");
            else StartBox();
        };
        signOut.Click += delegate
        {
            if (MessageBox.Show("Sign out of Box? Programs running in it will close.", "Box", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
            int result = Settings.SignOut();
            status.Text = result == 0 ? "Signing Box out." : result == 2 ? "Cancelled. Box is still running." : "Windows could not sign it out.";
        };
        remove.Click += delegate
        {
            if (MessageBox.Show("Turn off the second desktop, smooth picture, sound helper and every option, and forget any saved password?\n\nThe password sign-in switch stays as it is; use its own button.", "Box", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
            Elevate("all", false, delegate
            {
                Settings.SetSound(false); Settings.ForgetAll();
                Extras.Opens = ""; Quiet.Save(new System.Collections.Generic.Dictionary<string, string>()); Extras.AgentMode = false; Extras.Remote = ""; Extras.RemoteApprove = false; Extras.AgentShell = ""; Extras.AgentStart = false; Extras.AgentReplay = true; Extras.AskFirst = true; Extras.AskSend = true; Extras.DoneSound = true; Extras.MiniView = true; Extras.AgentCursor = true; Extras.AgentResize = false; Account.Choose(null); Extras.OnTop = false; Extras.Picture = ""; Extras.Updates = true; Extras.ThemeId = ""; Extras.AgentNotices = false; Extras.Guide = "";
            });
        };

        Button[] tabs = { (Button)window.FindName("SetupTab"), (Button)window.FindName("OptionsTab"), (Button)window.FindName("AgentTab") };
        Action<int> tab = delegate(int chosen)
        {
            page = chosen; drawn = "";
            for (int i = 0; i < tabs.Length; i++)
                if (i == chosen) tabs[i].BorderBrush = Theme.Brush(Theme.Now.Accent); else tabs[i].ClearValue(Control.BorderBrushProperty);
            Refresh();
        };
        tabs[0].Click += delegate { tab(0); };
        tabs[1].Click += delegate { tab(1); };
        tabs[2].Click += delegate { tab(2); };
        tab(openPage);
        if (Theme.Now.Header != null)
        {
            var flower = (Border)window.FindName("Flower");
            if (Theme.Now.Header == "sunflower")
                flower.Background = new ImageBrush(Theme.Art()) { Stretch = Stretch.Uniform, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(885, 235, 960, 870) };
            else if (Theme.Now.Header == "eyes")
                Eyes.Show(flower, window);
            else if (Theme.Now.Header == "grove")
                flower.Background = new ImageBrush(Theme.Grove()) { Stretch = Stretch.Uniform, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(500, 95, 300, 273) };
            else
            {
                // The knight from the waist up, over tartan that runs faintly behind everything.
                flower.Background = new ImageBrush(Theme.Knight()) { Stretch = Stretch.Uniform, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, 330, 300) };
                var wall = new System.Windows.Shapes.Rectangle { Fill = Theme.Tartan(), Opacity = 0.35, IsHitTestVisible = false };
                var behind = (Grid)flower.Parent;
                behind.Children.Insert(0, wall);
            }
            flower.Visibility = Visibility.Visible;
            var why = (TextBlock)window.FindName("Why");   // kept narrow, so the words stay off the petals
            why.MaxWidth = 270; why.HorizontalAlignment = HorizontalAlignment.Left;
        }
        var update = (Button)window.FindName("Update");
        update.Click += delegate { Process.Start(new ProcessStartInfo(Extras.Releases) { UseShellExecute = true }); };
        if (Extras.Updates) LookForUpdate();
        // A first time: nothing set up yet. Anyone who already uses Box is not walked through it.
        if (Extras.Guide == "") Extras.Guide = Settings.Desktop ? "off" : "on";

        window.Closed += delegate { timer.Stop(); };
        timer.Tick += delegate { Refresh(); };
        timer.Start();
        Refresh();
    }

    // One elevated copy of Box per switch, so the start screen itself never runs as administrator.
    void StartBox()
    {
        Process.Start(Process.GetCurrentProcess().MainModule.FileName, "open");
        status.Text = Settings.Remembered ? "Opening Box." : Account.InUse ? "Opening Box. Type " + Account.Chosen + "'s password when Windows asks."
            : "Opening Box. If Windows asks, type your " + (Settings.AccountName.StartsWith("MicrosoftAccount") ? "Microsoft account password, not your PIN." : "Windows password.");
    }

    // Changes which account Box uses, in one step: signs the other one out, then starts Box again. "" is you.
    void SwitchTo(string who)
    {
        string name = who == "" ? Environment.UserName : who, running = Account.SessionUser();
        if (running == "" || running.Equals(name, StringComparison.OrdinalIgnoreCase))
        {
            Account.Choose(who); drawn = ""; Refresh();
            status.Text = "Box will sign in as " + name + ".";
            return;
        }
        if (MessageBox.Show(window, "Switch Box to " + name + "?\n\nThis signs " + running + " out of Box, so the programs open there close. Save your work in Box first.",
                "Box", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        int result = Settings.SignOut();
        if (result != 0) { status.Text = result == 2 ? "Cancelled. Box is still signed in as " + running + "." : "Windows could not sign " + running + " out."; return; }
        Account.Choose(who); busy = true; drawn = ""; Refresh();
        status.Text = "Signing " + running + " out...";
        ThreadPool.QueueUserWorkItem(delegate
        {
            for (int i = 0; i < 100 && Account.SessionUser() != ""; i++) Thread.Sleep(200);
            window.Dispatcher.BeginInvoke(new Action(delegate
            {
                busy = false; drawn = ""; Refresh();
                if (Account.SessionUser() != "") { status.Text = "Box is still signing out. Click Start Box in a moment."; return; }
                // the old Box window only has "signed out" left to say, and would stop a new one from opening
                foreach (var p in Process.GetProcessesByName("Box"))
                    using (p) if (p.MainWindowTitle.StartsWith("Box  -")) try { p.Kill(); p.WaitForExit(3000); } catch (Exception) { }
                if (Settings.Desktop) StartBox();
            }));
        });
    }

    void Elevate(string what, bool on, Action then)
    {
        busy = true; drawn = ""; Refresh();
        status.Text = "Waiting for the administrator prompt. It can hide behind a full screen window.";
        var exe = Process.GetCurrentProcess().MainModule.FileName;
        ThreadPool.QueueUserWorkItem(delegate
        {
            string said;
            bool ok = false;
            try
            {
                using (var p = Process.Start(new ProcessStartInfo(exe, "admin " + what + " " + (on ? "on" : "off")) { Verb = "runas", UseShellExecute = true }))
                { p.WaitForExit(); ok = p.ExitCode == 0; said = ok ? "Done." : p.ExitCode == 2 ? "Cancelled. Nothing was changed." : "Windows refused that change."; }
            }
            catch (System.ComponentModel.Win32Exception) { said = "Cancelled. Nothing was changed."; }
            window.Dispatcher.BeginInvoke(new Action(delegate
            {
                if (ok && then != null) then();
                if (ok && what == "share" && on) said = "Done. Sign out of Box and start it again to use the new helpers.";
                if (ok && what == "refresh") said = "Helpers updated and Box signed out. Press Start Box to use them.";
                if (ok && what == "smooth") said = "Done. Sign out of Box and start it again to see the change.";
                if (ok && what == "password" && on) said = "Done. Now lock your PC (Win+L) and sign in once with your password.";
                if (ok && what == "account" && on) said = "Account ready. Sign out of Box if it is running, then Start Box. Install and sign in to your programs inside it the first time.";
                busy = false; drawn = ""; status.Text = said; Refresh();
            }));
        });
    }

    // One prompt does both: copy the new helpers, and sign out of Box so they are the ones that start next.
    void UpdateHelpers()
    {
        uint id;
        bool running = Native.WTSGetChildSessionId(out id) && id != uint.MaxValue;
        var answer = !running ? MessageBoxResult.No : MessageBox.Show(window,
            "The new helpers start the next time you sign in to Box.\n\nSign out of Box now too? Save your work in Box first: signing out closes everything in it.",
            "Box", MessageBoxButton.YesNoCancel, MessageBoxImage.None, MessageBoxResult.No);
        if (answer == MessageBoxResult.Cancel) return;
        Elevate(answer == MessageBoxResult.Yes ? "refresh" : "share", true, null);
    }

    string guideSays;

    void GuideRows(bool desktop, bool passwordBlocked, bool agent)
    {
        var step = Guide.Next(desktop, passwordBlocked, agent, Extras.Guide);
        if (step == Guide.Step.Desktop)
            Row("Start here: turn on the second desktop", "Windows needs this once before Box can show anything.", null, "Turn it on", true, delegate { Elevate("desktop", true, null); });
        else if (step == Guide.Step.Password)
            Row("Next: allow password sign-in", "Your PC only allows Windows Hello, which Box cannot use.", null, "Allow it", true, delegate { Elevate("password", true, null); });
        else if (step == Guide.Step.AgentMode)
            Row("Next: turn on Agent mode", "So an AI agent can use the Box desktop. Skip the guide if you only want Box for yourself.", null, "Turn it on", false,
                delegate { Extras.AgentMode = true; drawn = ""; Refresh(); });
        else if (step == Guide.Step.Connect)
            Row("Next: connect your agent", "Copy these settings into Hermes, Claude Code or another agent that speaks MCP.", null, "Copy settings", false,
                delegate { CopySettings(); Extras.Guide += " copied"; drawn = ""; Refresh(); });
        else if (step == Guide.Step.Show)
            Row("Last: watch an agent work", guideSays ?? "Box opens and types a hello in Notepad by itself.", null, "Show me", false, ShowDemo);
        else
            Row("You are all set", "Press Start Box whenever you want the second desktop.", null, "Close guide", false, delegate { Extras.Guide = "off"; drawn = ""; Refresh(); });
        if (step != Guide.Step.Done)
            Row("Skip the guide", "You can turn it back on under Options.", null, "Skip", false, delegate { Extras.Guide = "off"; drawn = ""; Refresh(); });
    }

    void CopySettings()
    {
        string exe = Process.GetCurrentProcess().MainModule.FileName.Replace("\\", "\\\\");
        Clipboard.SetText("{\"mcpServers\": {\"box\": {\"command\": \"" + exe + "\", \"args\": [\"mcp\"]}}}");
        status.Text = "Copied.";
    }

    void ShowDemo()
    {
        var exe = Process.GetCurrentProcess().MainModule.FileName;
        busy = true; drawn = ""; Refresh();
        Process.Start(exe, "open");
        Action<string> say = delegate(string words) { window.Dispatcher.BeginInvoke(new Action(delegate { status.Text = words; })); };
        ThreadPool.QueueUserWorkItem(delegate
        {
            string said; bool worked = false;
            try { said = Guide.Demo(exe, say); worked = true; }
            catch (Exception e) { said = "The demo did not run: " + e.Message; }
            window.Dispatcher.BeginInvoke(new Action(delegate
            {
                if (worked && Extras.Guide.StartsWith("on")) Extras.Guide += " shown";
                guideSays = worked ? null : said;
                busy = false; drawn = ""; status.Text = said; Refresh();
            }));
        });
    }

    void Refresh()
    {
        uint id;
        bool running = Native.WTSGetChildSessionId(out id) && id != uint.MaxValue;
        bool desktop = Settings.Desktop, smooth = Settings.Smooth, password = Settings.Password, sound = Settings.Sound, hello = Settings.HasHello, saved = Settings.Remembered;
        start.IsEnabled = desktop && !busy; signOut.Visibility = running ? Visibility.Visible : Visibility.Collapsed; remove.IsEnabled = !busy;
        Indicate(desktop, smooth, sound, hello && !password, running);
        string account = Account.Name;
        bool separate = Account.InUse, current = account == null || Account.CopyIsCurrent;
        string opens = Extras.Opens;
        string picture = Extras.Picture;
        bool onTop = Extras.OnTop, updates = Extras.Updates;
        bool agent = Extras.AgentMode, others = Account.ForOthers;
        string now = "" + Extras.RemoteApprove + Extras.Remote + RemoteView.Address() + Extras.Guide + Extras.AgentNotices + Extras.DoneSound + Extras.AskSend + Extras.AgentResize + Extras.AgentCursor + Extras.AskFirst + Extras.MiniView + Extras.AgentShell + Extras.AgentStart + Extras.AgentReplay + page + agent + others + Account.Chosen + opens + onTop + picture + updates + account + separate + current + Account.Stale + saved + desktop + smooth + password + sound + hello + busy;
        if (now == drawn) return;   // redraw only on a change, so keyboard focus stays put
        drawn = now;
        rows.Children.Clear();
        window.Dispatcher.BeginInvoke(new Action(Fit), DispatcherPriority.Loaded);   // once the rows are in
        if (Account.Stale)   // on every tab, above everything else
            Row("Helpers are out of date", "Box has changed since it was copied for other accounts, so they still run the old one. Afterwards, sign out of Box and start it again.", null,
                "Update", true, delegate { UpdateHelpers(); });
        if (page == 1) { Options(opens, onTop, picture, updates, separate); return; }
        if (page == 2) { AgentPage(agent, others); return; }
        if (page == 0 && Extras.Guide.StartsWith("on")) GuideRows(desktop, hello && !password, Extras.AgentMode);
        var names = new System.Collections.Generic.List<string> { Environment.UserName + " (you)" };
        var values = new System.Collections.Generic.List<Func<string>> { Fixed("") };
        foreach (string other in Account.Others()) { names.Add(other); values.Add(Fixed(other)); }
        if (names.Count > 1)
            Choice("Box signs in as", (Account.Chosen == null ? "Your own account, files and sign-ins." : "That account's own files and sign-ins.")
                    + (saved ? " Its password is saved." : " Windows asks for its password."),
                Account.Chosen ?? Environment.UserName + " (you)", true, names.ToArray(), values.ToArray(), SwitchTo);
        Row("Second desktop", "Required. Lets Windows open the desktop that Box shows.", desktop, desktop ? "Turn off" : "Turn on", true,
            delegate { Elevate("desktop", !desktop, null); });
        Row("Smooth picture", "About 60 frames a second instead of 30.", smooth, smooth ? "Turn off" : "Turn on", true,
            delegate { Elevate("smooth", !smooth, null); });
        if (hello) Row("Password sign-in", "Needed with a Microsoft account if Box keeps rejecting your password. Turns off \"Windows Hello only\".",
            password, password ? "Require Hello" : "Allow", true, delegate { Elevate("password", !password, null); });
        Row("Remember password", "Optional. Box signs in for you. Saves your Windows password on this PC.", saved, saved ? "Forget" : "Save password", false,
            delegate { if (saved) { Settings.Forget(); drawn = ""; status.Text = "Saved password removed."; Refresh(); } else AskPassword(); });
        Row("Second account", account == null ? "Optional. Box gets its own Windows account, files and sign-ins."
                : !current ? "Box was updated. The copy " + account + " uses needs updating too."
                : account + " exists. Pick it above to use it.",
            account == null ? (bool?)false : true, account == null ? "Set up" : !current ? "Update" : "Remove", true,
            delegate
            {
                if (account == null) { Elevate("account", true, delegate { Account.Use(true); }); return; }
                if (!current) { UpdateHelpers(); return; }
                if (Account.SessionUser().Equals(account, StringComparison.OrdinalIgnoreCase)) { status.Text = "Sign out of Box first."; return; }
                if (MessageBox.Show("Delete the account " + account + " and everything in it? This cannot be undone.", "Box", MessageBoxButton.OKCancel, MessageBoxImage.Warning) == MessageBoxResult.OK)
                    Elevate("account", false, delegate { Settings.Forget(account); Account.Use(false); });
            });
        Row("Faster sound", "Starts a small helper each time Box signs in.", sound, sound ? "Turn off" : "Turn on", false,
            delegate { Settings.SetSound(!sound); drawn = ""; status.Text = sound ? "Sound helper off." : "Done. It starts at the next Box sign in."; Refresh(); });
    }

    ContextMenu Menu(UIElement under)
    {
        var menu = new ContextMenu { Style = (Style)window.Resources[typeof(ContextMenu)] };
        if (under != null) { menu.PlacementTarget = under; menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom; }
        return menu;
    }

    MenuItem Item(string header) { return new MenuItem { Header = header, Style = (Style)window.Resources[typeof(MenuItem)] }; }

    // A row with a drop-down: what is picked now, and the choices. A choice returning null changes nothing.
    void Choice(string title, string text, string picked, bool enabled, string[] names, Func<string>[] values, Action<string> chosen)
    {
        var button = Row(title, text, null, picked + "  \u25BE", false, delegate { });
        button.MinWidth = 170;
        button.IsEnabled = enabled && !busy;
        var menu = Menu(button);
        for (int i = 0; i < names.Length; i++)
        {
            var value = values[i];
            var item = Item((names[i] == picked ? "\u25CF  " : "     ") + names[i]);
            item.Click += delegate { string v = value(); if (v != null) chosen(v); };
            menu.Items.Add(item);
        }
        button.Click += delegate { menu.IsOpen = true; };
    }

    static Func<string> Fixed(string value) { return delegate { return value; }; }

    // A new start screen in the new colours, where the old one was.
    void Restyle(string theme)
    {
        Extras.ThemeId = theme;
        openPage = 1;
        var next = new Home();
        next.window.WindowStartupLocation = WindowStartupLocation.Manual;
        next.window.Left = window.Left; next.window.Top = window.Top;
        next.window.Show();
        window.Close();
    }

    void AgentPage(bool agent, bool others)
    {
        string chosen = Account.Chosen;
        bool start = Extras.AgentStart, replay = Extras.AgentReplay, ask = Extras.AskFirst, mini = Extras.MiniView;
        Section("Connection");
        Row("Agent mode", "Lets an AI agent see and use the Box desktop while you use your own. Applies when Box next opens.", agent, agent ? "Turn off" : "Turn on", false,
            delegate
            {
                Extras.AgentMode = !agent; drawn = "";
                status.Text = agent ? "Agent mode off." : "Agent mode on. Sign out of Box and start it again.";
                Refresh();
            });
        if (chosen != null || others)
            Row("Helpers for other accounts", "Copies Box where " + (chosen ?? "other accounts") + " can run it. Needed for sound and Agent mode.", others,
                others ? "Remove" : "Set up", true, delegate { Elevate("share", !others, null); });
        Row("Connect an agent", "Copies the MCP settings to paste into Hermes, Claude Code or another agent.", null, "Copy", false, delegate { CopySettings(); });
        bool viewing = Extras.Remote != "";
        var tailnet = RemoteView.Address();
        Row("Phone viewer", tailnet == null && !viewing ? "Watch Box, Take over, Stop and answer the agent from your phone. Needs Tailscale running on this PC and on the phone."
                : viewing ? "On while the Box window is open, over your Tailscale only. Turn it off and on again for a new link."
                : "Watch Box, Take over, Stop and answer the agent from another of your Tailscale devices. Anyone with the link can, so keep it to yourself.",
            tailnet == null && !viewing ? (bool?)null : viewing, viewing ? "Turn off" : "Turn on", false, delegate
        {
            if (viewing) { Extras.Remote = ""; status.Text = "Phone viewer off. The old link no longer works."; }
            else if (tailnet == null) { status.Text = "Tailscale is not running on this PC."; return; }
            else
            {
                var key = RemoteView.NewKey();
                Extras.Remote = RemoteView.Hash(key);
                Clipboard.SetText(RemoteView.Link(tailnet, key));
                status.Text = "Link copied. Open it on your phone. If Windows asks about the firewall, allow private networks.";
            }
            drawn = ""; Refresh();
        });
        if (viewing)
        {
            bool approve = Extras.RemoteApprove;
            Row("Allow or Deny from the phone", "Lets the phone viewer answer the questions about risky steps. Anyone holding your link could then allow them.", approve, approve ? "Turn off" : "Turn on", false,
                delegate { Extras.RemoteApprove = !approve; drawn = ""; Refresh(); });
        }
        Section("Permissions");
        Row("Ask before risky steps", "Asks you before an agent deletes, sends, buys, installs and the like. It can miss some.", ask, ask ? "Turn off" : "Turn on", false,
            delegate { Extras.AskFirst = !ask; drawn = ""; Refresh(); });
        bool send = Extras.AskSend;
        Row("Ask before sending messages", "Asks you before an agent presses Enter in a message, reply or comment box.", send, send ? "Turn off" : "Turn on", false,
            delegate { Extras.AskSend = !send; drawn = ""; Refresh(); });
        bool shell = Extras.ShellAllowed;
        Row("Commands and files", chosen == null ? "Lets an agent run commands and read or write your files directly."
                : "Lets an agent run commands and read or write " + chosen + "'s files directly.", shell, shell ? "Turn off" : "Turn on", false, delegate
        {
            if (!shell && chosen == null && MessageBox.Show("Box signs in as you, so an agent could run any command and read or change any of your files, including saved sign-ins, without you seeing it.\n\nA separate account is safer. Turn this on for your own account anyway?",
                    "Box", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
            Extras.AgentShell = shell ? "" : chosen == null ? "own" : "account"; drawn = ""; Refresh();
        });
        Row("Let agents start Box", "An agent may open Box and sign in with your saved password while you are away.", start, start ? "Turn off" : "Turn on", false,
            delegate { Extras.AgentStart = !start; drawn = ""; Refresh(); });
        bool resize = Extras.AgentResize;
        bool notices = Extras.AgentNotices;
        Row("Let agents read notifications", "Notifications Windows has kept, which can hold messages and sign-in codes. Under your account that includes your own.", notices, notices ? "Turn off" : "Turn on", false,
            delegate { Extras.AgentNotices = !notices; drawn = ""; Refresh(); });
        Row("Let agents resize Box", "An agent may change the size of your Box window to fit programs on its desktop.", resize, resize ? "Turn off" : "Turn on", false,
            delegate { Extras.AgentResize = !resize; drawn = ""; Refresh(); });
        Section("Watching");
        bool cursor = Extras.AgentCursor;
        Row("Agent cursor", "Shows an orange cursor in Box with what the agent is about to do.", cursor, cursor ? "Turn off" : "Turn on", false,
            delegate { Extras.AgentCursor = !cursor; drawn = ""; Refresh(); });
        Row("Live mini view", "A small picture of Box stays on top while Box is minimized.", mini, mini ? "Turn off" : "Turn on", false,
            delegate { Extras.MiniView = !mini; drawn = ""; Refresh(); });
        Row("Replay pictures", "Saves what the agent saw after each step, in agent-replay next to Box. It can include private things on screen.", replay,
            replay ? "Turn off" : "Turn on", false, delegate { Extras.AgentReplay = !replay; drawn = ""; Refresh(); });
        bool chime = Extras.DoneSound;
        Row("Done chime", "Plays a short sound when an agent finishes its task.", chime, chime ? "Turn off" : "Turn on", false,
            delegate { Extras.DoneSound = !chime; drawn = ""; if (!chime) Deliver.Chime(); Refresh(); });
        Row("Replay timeline", "Step through what the agent did.", null, "Open", false, delegate { Timeline.Show(window); });
        Section("Drop box");
        Row("Give the agent files", "Or drop them on this window or the Box title bar.", null, "Add files...", false, delegate
        {
            var pick = new OpenFileDialog { Multiselect = true };
            if (pick.ShowDialog(window) == true) status.Text = DropBox.Add(pick.FileNames) + " added to the drop box.";
        });
        Row("Results from the agent", "What the agent hands back. Any account on this PC can read the drop box.", null, "Open", false, delegate
        {
            DropBox.Make(); Process.Start("explorer.exe", "\"" + DropBox.Out + "\"");
        });
    }

    void Options(string opens, bool onTop, string picture, bool updates, bool separate)
    {
        Section("Looks");
        var themes = new string[Theme.All.Length]; var ids = new Func<string>[Theme.All.Length];
        for (int i = 0; i < themes.Length; i++) { themes[i] = Theme.All[i].Name; ids[i] = Fixed(Theme.All[i].Id); }
        Choice("Theme", "Colours for Box. An open Box window changes when you next open it.", Theme.Now.Name, true, themes, ids, Restyle);
        Section("Box window");
        string[] sizes = { "Match window", "Up to 1440p", "Up to 1080p", "720p" }, limits = { "", "1440", "1080", "720" };
        int size = Math.Max(0, Array.IndexOf(limits, picture));
        Choice("Picture size", "Lower is smoother in a big window. Applies when you next open Box.", sizes[size], true, sizes,
            new[] { Fixed(limits[0]), Fixed(limits[1]), Fixed(limits[2]), Fixed(limits[3]) },
            delegate(string limit) { Extras.Picture = limit; drawn = ""; Refresh(); });
        Row("Always on top", "Keeps the Box window above your other windows. The pin in its title bar does the same.",
            onTop, onTop ? "Turn off" : "Turn on", false, delegate { Extras.OnTop = !onTop; drawn = ""; Refresh(); });
        Section("When Box signs in");
        string name = opens == "" ? "Nothing" : opens == "roblox" ? "Roblox" : System.IO.Path.GetFileNameWithoutExtension(opens);
        Func<string> browse = delegate
        {
            var file = new OpenFileDialog { Filter = "Programs and shortcuts|*.exe;*.lnk;*.url", DereferenceLinks = false };
            return file.ShowDialog(window) == true ? file.FileName : null;
        };
        Choice("Open at start", separate ? "Works only while Box signs in as you." : "Opens when Box signs in.",
            name.Length > 16 ? name.Substring(0, 15) + "\u2026" : name, !separate, new[] { "Nothing", "A program or shortcut...", "Roblox" },
            new[] { Fixed(""), browse, Fixed("roblox") },
            delegate(string what) { Extras.Opens = what; drawn = ""; status.Text = "Saved. It applies the next time Box signs in."; Refresh(); });
        int quiet = Quiet.Picked.Count;
        var pick = Row("Quiet start", separate ? "Works only while Box signs in as you."
                : quiet == 0 ? "Pick startup programs to close inside Box." : quiet + (quiet == 1 ? " program is" : " programs are") + " closed when Box signs in.",
            quiet > 0, "Choose...", false, delegate
            {
                if (!Quiet.Choose(window)) return;
                drawn = ""; status.Text = "Saved. It applies the next time Box signs in."; Refresh();
            });
        pick.IsEnabled = !separate && !busy;
        Section("App");
        bool guided = Extras.Guide.StartsWith("on");
        Row("Setup guide", "Walks through setting up Box on the Set up tab.", guided, guided ? "Turn off" : "Turn on", false,
            delegate { Extras.Guide = guided ? "off" : "on"; drawn = ""; Refresh(); });
        Row("Update notice", "Asks GitHub for the newest version when this screen opens. Nothing is downloaded.",
            updates, updates ? "Turn off" : "Turn on", false, delegate
            {
                Extras.Updates = !updates; drawn = ""; Refresh();
                if (!updates) LookForUpdate(); else ((Button)window.FindName("Update")).Visibility = Visibility.Collapsed;
            });
    }

    void LookForUpdate()
    {
        Extras.CheckForUpdate(delegate(string version)
        {
            window.Dispatcher.BeginInvoke(new Action(delegate
            {
                if (!Extras.Updates) return;
                var update = (Button)window.FindName("Update");
                update.Content = "Version " + version + " is available. Open the download page";
                update.Visibility = Visibility.Visible;
            }));
        });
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
        else if (Account.Stale) { head = "Helpers are out of date"; why = "Other accounts still run an older Box. Use Update below."; }
        else { good = true; if (running) { head = "Box is running"; why = "Start Box brings you back to it."; } }
        ((TextBlock)window.FindName("Ready")).Text = head;
        ((TextBlock)window.FindName("Why")).Text = why;
        ((System.Windows.Shapes.Ellipse)window.FindName("Light")).Fill = new SolidColorBrush(good ? Color.FromRgb(0x3D, 0xDC, 0x84) : Color.FromRgb(0xFF, 0xB0, 0x20));
    }

    // Asks for the password in Box's own dark window. It goes straight into Settings.Remember.
    void AskPassword()
    {
        var ask = (Window)XamlReader.Parse(Theme.Paint(@"
<Window xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
        Title='Save password' Width='460' SizeToContent='Height' WindowStyle='None' ResizeMode='NoResize' WindowStartupLocation='CenterOwner'
        ShowInTaskbar='False' Background='#000000' Foreground='#FFFFFF' FontFamily='Segoe UI Variable Text, Segoe UI' FontSize='14'>
  <Border x:Name='Frame' BorderBrush='#333333' BorderThickness='1' Padding='24'>
    <StackPanel>
      <TextBlock Text='Save password' FontSize='18' FontWeight='SemiBold'/>
      <TextBlock TextWrapping='Wrap' Foreground='#9A9A9A' Margin='0,6,0,16'
        Text='Box keeps it encrypted on this PC, for your Windows account. Any program running as you could still read it, so only do this on a PC you trust.'/>
      <TextBlock Text='Account'/>
      <TextBox x:Name='Account' Margin='0,4,0,12' Padding='8,6' Background='#0C0C0C' Foreground='#FFFFFF' CaretBrush='#FFFFFF' BorderBrush='#333333'/>
      <TextBlock Text='Password (not your PIN)'/>
      <PasswordBox x:Name='Secret' Margin='0,4,0,18' Padding='8,6' Background='#0C0C0C' Foreground='#FFFFFF' CaretBrush='#FFFFFF' BorderBrush='#333333'/>
      <StackPanel Orientation='Horizontal' HorizontalAlignment='Right'>
        <Button x:Name='Cancel' Content='Cancel' IsCancel='True' Margin='0,0,10,0'/>
        <Button x:Name='Save' Content='Save' IsDefault='True' Background='#FFFFFF' Foreground='#000000' BorderBrush='#FFFFFF' Padding='28,8'/>
      </StackPanel>
    </StackPanel>
  </Border>
</Window>"));
        ask.Owner = window;
        ask.Resources.Add(typeof(Button), window.Resources[typeof(Button)]);
        var account = (TextBox)ask.FindName("Account"); var secret = (PasswordBox)ask.FindName("Secret");
        account.Text = Account.InUse ? Account.Full : Settings.AccountName;
        ((Border)ask.FindName("Frame")).MouseLeftButtonDown += delegate(object s, System.Windows.Input.MouseButtonEventArgs e) { if (e.OriginalSource is Border) ask.DragMove(); };
        ((Button)ask.FindName("Save")).Click += delegate
        {
            if (account.Text.Trim() == "" || secret.Password == "") return;
            Settings.Remember(account.Text.Trim(), secret.Password);
            ask.DialogResult = true;
        };
        ask.Loaded += delegate { secret.Focus(); };
        bool saved = ask.ShowDialog() == true;
        secret.Clear();
        drawn = ""; status.Text = saved ? "Password saved. It is used the next time Box connects." : "Nothing was saved."; Refresh();
    }

    // A small heading over a group of related settings.
    void Section(string name)
    {
        rows.Children.Add(new TextBlock { Text = name.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.Bold,
            Foreground = Theme.Brush(Theme.Now.Accent), Margin = new Thickness(0, rows.Children.Count == 0 ? 2 : 18, 0, 6) });
    }

    Button Row(string title, string text, bool? on, string action, bool admin, Action click)
    {
        var line = new DockPanel { Margin = new Thickness(0, 9, 0, 9) };
        var button = new Button { Content = action, MinWidth = 130, IsEnabled = !busy, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0),
            ToolTip = admin ? "Asks for administrator permission" : "No administrator permission needed" };
        System.Windows.Automation.AutomationProperties.SetName(button, title + ": " + action);
        button.Click += delegate { click(); };
        DockPanel.SetDock(button, Dock.Right); line.Children.Add(button);
        var dot = new System.Windows.Shapes.Ellipse { Width = 9, Height = 9, Margin = new Thickness(0, 6, 14, 0), VerticalAlignment = VerticalAlignment.Top,
            Stroke = Theme.Brush(Theme.Now.Accent), StrokeThickness = 1.5, Fill = on == true ? Theme.Brush(Theme.Now.Accent) : Brushes.Transparent };
        if (on == null) dot.Visibility = Visibility.Collapsed;
        DockPanel.SetDock(dot, Dock.Left); line.Children.Add(dot);
        var words = new StackPanel();
        words.Children.Add(new TextBlock { Text = title + (on == null ? "" : on == true ? "  ·  on" : "  ·  off") + (admin ? "  ·  admin" : ""), FontWeight = FontWeights.SemiBold });
        words.Children.Add(new TextBlock { Text = text, Foreground = Theme.Brush(Theme.Now.Dim), TextWrapping = TextWrapping.Wrap });
        line.Children.Add(words);
        rows.Children.Add(new Border { BorderBrush = Theme.Brush(Theme.Now.Card), BorderThickness = new Thickness(0, 1, 0, 0), Child = line });
        return button;
    }

    [STAThread]
    static int Main(string[] args)
    {
        string mode = args.Length > 0 ? args[0] : "";
        if (mode == "admin") return args.Length == 3 ? Settings.Admin(args[1], args[2] == "on") : 1;
        if (mode == "mcp") { Agent.Mcp(Console.OpenStandardInput(), Console.OpenStandardOutput()); return 0; }
        if (mode == "demo") { try { Console.WriteLine(Guide.Demo(Process.GetCurrentProcess().MainModule.FileName, Console.WriteLine)); return 0; } catch (Exception e) { Console.WriteLine(e.Message); return 1; } }
        if (mode == "agent") { if (args.Length > 1 && args[1] == "launch") Agent.Launch(); else Agent.Helper(args.Length > 1 && args[1] == "auto"); return 0; }
        if (mode == "sound") { Sound.Helper(args.Length > 1 && args[1] == "auto"); return 0; }
        if (mode == "quiet") { Quiet.Start(); return 0; }
        if (mode == "autostart") { Extras.Autostart(); return 0; }
        Native.SetProcessDPIAware();
        if (mode == "open") return Desktop.Open();
        if (Native.GetSystemMetrics(0x1000) != 0) { MessageBox.Show("You are already inside Box.", "Box"); return 0; }
        new Application().Run(new Home().window);
        return 0;
    }
}
