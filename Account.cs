// The optional second account: a separate Windows account for the second desktop, with its own files and sign-ins.
// Creating and removing it runs elevated. The password is typed into that elevated window, handed to Windows,
// and not kept. Box only ever removes an account it created itself.
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using Microsoft.Win32;

static class Account
{
    const string Machine = @"SOFTWARE\Box", Mine = @"Software\Box", Run = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";

    // The other account cannot read this user's folder, so it gets its own copy of Box here.
    static string Shared { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Box"); } }

    static string Read(RegistryKey root, string path, string name) { using (var k = root.OpenSubKey(path)) return k == null ? null : k.GetValue(name) as string; }
    public static string Name { get { return Read(Registry.LocalMachine, Machine, "Account"); } }        // the one Box made
    public static bool InUse { get { return Name != null && Read(Registry.CurrentUser, Mine, "UseAccount") == "1"; } }
    public static void Use(bool on) { using (var k = Registry.CurrentUser.CreateSubKey(Mine)) k.SetValue("UseAccount", on ? "1" : "0"); }
    public static string Full { get { return Environment.MachineName + "\\" + Name; } }

    public static bool CopyIsCurrent
    {
        get
        {
            var copy = new FileInfo(Path.Combine(Shared, "Box.exe"));
            var own = new FileInfo(Process.GetCurrentProcess().MainModule.FileName);
            return copy.Exists && copy.Length == own.Length && copy.LastWriteTimeUtc == own.LastWriteTimeUtc;
        }
    }

    public static SecurityIdentifier Sid(string name)
    {
        try { return (SecurityIdentifier)new NTAccount(Environment.MachineName, name).Translate(typeof(SecurityIdentifier)); }
        catch (IdentityNotMappedException) { return null; }
    }

    // ------------------------------------------------------------ who is signed in to the second desktop
    [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode)] static extern bool WTSQuerySessionInformation(IntPtr server, uint session, int what, out IntPtr answer, out int size);
    [DllImport("wtsapi32.dll")] static extern void WTSFreeMemory(IntPtr memory);

    public static string SessionUser()
    {
        uint id; IntPtr answer; int size;
        if (!Native.WTSGetChildSessionId(out id) || id == uint.MaxValue || !WTSQuerySessionInformation(IntPtr.Zero, id, 5, out answer, out size)) return "";
        try { return Marshal.PtrToStringUni(answer); } finally { WTSFreeMemory(answer); }
    }

    // ------------------------------------------------------------ elevated part
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct UserInfo { public string name, password; public int age, privilege; public string home, comment; public int flags; public string script; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Member { public string name; }
    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)] static extern int NetUserAdd(string server, int level, ref UserInfo user, out int bad);
    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)] static extern int NetUserDel(string server, string name);
    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)] static extern int NetLocalGroupAddMembers(string server, string group, int level, ref Member member, int count);
    [DllImport("userenv.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool DeleteProfile(string sid, string path, string computer);

    public static int Create(string name, string password)
    {
        var user = new UserInfo { name = name, password = password, privilege = 1, comment = "Second desktop for Box", flags = 0x10201 };
        int bad;
        return NetUserAdd(null, 1, ref user, out bad);
    }

    // Users, and Remote Desktop Users so it can unlock its session. Windows Home has no second group.
    static void Join(string name, string groupSid)
    {
        string group;
        try { group = ((NTAccount)new SecurityIdentifier(groupSid).Translate(typeof(NTAccount))).Value; }
        catch (IdentityNotMappedException) { return; }
        var member = new Member { name = Environment.MachineName + "\\" + name };
        NetLocalGroupAddMembers(null, group.Substring(group.IndexOf('\\') + 1), 3, ref member, 1);
    }

    // The copy, and a startup entry for every account that starts the sound helper (it leaves at once on a main desktop).
    public static void Share()
    {
        var only = new DirectorySecurity();
        only.SetAccessRuleProtection(true, false);
        string[] who = { "S-1-5-18", "S-1-5-32-544", "S-1-5-32-545" };
        for (int i = 0; i < who.Length; i++)
            only.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(who[i]), i < 2 ? FileSystemRights.FullControl : FileSystemRights.ReadAndExecute,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        Directory.CreateDirectory(Shared);
        Directory.SetAccessControl(Shared, only);
        var copy = Path.Combine(Shared, "Box.exe");
        File.Delete(copy);
        File.Copy(Process.GetCurrentProcess().MainModule.FileName, copy);
        using (var k = Registry.LocalMachine.CreateSubKey(Run)) k.SetValue("BoxSoundAll", "\"" + copy + "\" sound auto");
    }

    // Runs elevated. 0 done, 1 failed (already explained on screen), 2 cancelled.
    public static int Add()
    {
        var window = (Window)XamlReader.Parse(Theme.Paint(@"
<Window xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
        Title='Second account' Width='460' SizeToContent='Height' WindowStyle='None' ResizeMode='NoResize' WindowStartupLocation='CenterScreen'
        Topmost='True' Background='#000000' Foreground='#FFFFFF' FontFamily='Segoe UI Variable Text, Segoe UI' FontSize='14'>
  <Border BorderBrush='#333333' BorderThickness='1' Padding='24'>
    <StackPanel>
      <TextBlock Text='Create a second account' FontSize='18' FontWeight='SemiBold'/>
      <TextBlock TextWrapping='Wrap' Foreground='#9A9A9A' Margin='0,6,0,16'
        Text='A standard Windows account for Box, with its own files and sign-ins. Pick a new password for it. You will type it when Box signs in.'/>
      <TextBlock Text='Name'/>
      <TextBox x:Name='Name' Text='BoxPlayer' MaxLength='20' Margin='0,4,0,12' Padding='8,6' Background='#0C0C0C' Foreground='#FFFFFF' CaretBrush='#FFFFFF' BorderBrush='#333333'/>
      <TextBlock Text='New password'/>
      <PasswordBox x:Name='First' Margin='0,4,0,12' Padding='8,6' Background='#0C0C0C' Foreground='#FFFFFF' CaretBrush='#FFFFFF' BorderBrush='#333333'/>
      <TextBlock Text='Same password again'/>
      <PasswordBox x:Name='Again' Margin='0,4,0,10' Padding='8,6' Background='#0C0C0C' Foreground='#FFFFFF' CaretBrush='#FFFFFF' BorderBrush='#333333'/>
      <TextBlock x:Name='Problem' TextWrapping='Wrap' Foreground='#FFB020' MinHeight='20' Margin='0,0,0,10'/>
      <StackPanel Orientation='Horizontal' HorizontalAlignment='Right'>
        <Button x:Name='Cancel' Content='Cancel' IsCancel='True' Padding='18,8' Margin='0,0,10,0'/>
        <Button x:Name='Create' Content='Create account' IsDefault='True' Padding='18,8' Background='#FFFFFF' Foreground='#000000' BorderBrush='#FFFFFF'/>
      </StackPanel>
    </StackPanel>
  </Border>
</Window>"));
        window.Resources.Add(typeof(Button), ((Window)XamlReader.Parse(Theme.Paint(Home.Xaml))).Resources[typeof(Button)]);
        var name = (TextBox)window.FindName("Name"); var first = (PasswordBox)window.FindName("First"); var again = (PasswordBox)window.FindName("Again");
        var problem = (TextBlock)window.FindName("Problem");
        int result = 2;
        ((Button)window.FindName("Create")).Click += delegate
        {
            string who = name.Text.Trim();
            if (!Regex.IsMatch(who, "^[A-Za-z0-9_-]{1,20}$")) { problem.Text = "Use letters, numbers, - or _ for the name."; return; }
            if (first.Password == "" || first.Password != again.Password) { problem.Text = "Type the same password twice. It cannot be empty."; return; }
            if (Name != null || Sid(who) != null) { problem.Text = "There is already an account by that name. Pick another."; return; }
            int error = Create(who, first.Password);
            if (error != 0) { problem.Text = error == 2245 ? "Windows says that password is too short or too simple." : "Windows could not create it (error " + error + ")."; return; }
            try
            {
                using (var k = Registry.LocalMachine.CreateSubKey(Machine)) k.SetValue("Account", who);   // first, so it can be removed
                Join(who, "S-1-5-32-545");
                Join(who, "S-1-5-32-555");
                Share();
                result = 0;
            }
            catch (Exception e) { problem.Text = "The account exists, but setup did not finish: " + e.Message; result = 1; return; }
            window.Close();
        };
        window.Loaded += delegate { first.Focus(); };
        window.ShowDialog();
        return result;
    }

    // Runs elevated: the account, its files, and the shared copy.
    public static int Remove()
    {
        string name = Name;
        if (name == null) return 0;
        var sid = Sid(name);
        if (sid != null)
        {
            // 2 = there was never a profile, because it never signed in.
            if (!DeleteProfile(sid.Value, null, null) && Marshal.GetLastWin32Error() != 2) return 1;
            if (NetUserDel(null, name) != 0) return 1;
        }
        using (var k = Registry.LocalMachine.OpenSubKey(Run, true)) k.DeleteValue("BoxSoundAll", false);
        if (Directory.Exists(Shared)) Directory.Delete(Shared, true);
        Registry.LocalMachine.DeleteSubKeyTree(Machine, false);
        return 0;
    }
}
