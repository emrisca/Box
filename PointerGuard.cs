// Keeps your mouse yours while an agent works.
//
// When the agent moves its pointer, Microsoft's Remote Desktop control (mstscax.dll) moves yours to match
// whenever Box is the front window, even under the pointer of another window. It offers no setting for that, so
// Box swaps the control's entry for SetCursorPos, in this process only, for one that can say no. Nothing on
// disk changes and it ends with the process.
using System;
using System.Runtime.InteropServices;

static class PointerGuard
{
    delegate bool Move(int x, int y);

    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
    [DllImport("kernel32.dll")] static extern bool VirtualProtect(IntPtr address, IntPtr size, int protect, out int old);

    public static Func<bool> Hold;          // true while your pointer must not be moved
    public static int Refused;              // how many moves were turned down, for the log and the tests
    static readonly Move ours = Filter;     // kept so it is never collected while the control holds it
    static IntPtr done;

    static bool Filter(int x, int y)
    {
        var hold = Hold;
        if (hold != null && hold()) { Refused++; return true; }
        return SetCursorPos(x, y);
    }

    // Call once the control is loaded. Returns how many entries point at the filter now; 0 means it could not.
    public static int Install(string module)
    {
        IntPtr start = GetModuleHandle(module);
        if (start == IntPtr.Zero) return 0;
        if (start == done) return 1;
        int swapped = 0;
        int header = Marshal.ReadInt32(start, 0x3C);
        int optional = header + 24;
        bool wide = Marshal.ReadInt16(start, optional) == 0x20B;
        int directories = optional + (wide ? 112 : 96);
        // ordinary imports (entry 1, 20 bytes each) and delayed ones (entry 13, 32 bytes each)
        foreach (var table in new[] { new[] { 1, 20, 12, 0, 16 }, new[] { 13, 32, 4, 16, 12 } })
        {
            int at = Marshal.ReadInt32(start, directories + table[0] * 8);
            if (at == 0) continue;
            for (; Marshal.ReadInt32(start, at + table[2]) != 0; at += table[1])
            {
                int names = Marshal.ReadInt32(start, at + table[3]), slots = Marshal.ReadInt32(start, at + table[4]);
                if (names == 0) continue;
                for (int i = 0; ; i++)
                {
                    long name = Marshal.ReadIntPtr(start, names + i * IntPtr.Size).ToInt64();
                    if (name == 0) break;
                    if (name < 0) continue;   // by number, not by name
                    if (Marshal.PtrToStringAnsi(new IntPtr(start.ToInt64() + name + 2)) != "SetCursorPos") continue;
                    var slot = new IntPtr(start.ToInt64() + slots + i * IntPtr.Size);
                    int old;
                    if (!VirtualProtect(slot, new IntPtr(IntPtr.Size), 0x04, out old)) continue;
                    Marshal.WriteIntPtr(slot, Marshal.GetFunctionPointerForDelegate(ours));
                    VirtualProtect(slot, new IntPtr(IntPtr.Size), old, out old);
                    swapped++;
                }
            }
        }
        if (swapped > 0) done = start;
        return swapped;
    }
}
