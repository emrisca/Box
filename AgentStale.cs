// A click by position is only as good as the look it came from. The helper remembers which window was where when
// it last answered the agent, and refuses the click if something else is now under that spot.
using System;
using System.Collections.Generic;
using System.Drawing;
using Message = System.Collections.Generic.Dictionary<string, object>;

static partial class Desk
{
    static List<KeyValuePair<IntPtr, Rectangle>> seenWindows;
    static Size seenSize;

    static List<KeyValuePair<IntPtr, Rectangle>> Layout()
    {
        var all = new List<KeyValuePair<IntPtr, Rectangle>>();
        foreach (var w in Windows()) if (Real(w) && !IsIconic(w)) all.Add(new KeyValuePair<IntPtr, Rectangle>(w, Seen(w)));   // top first
        return all;
    }

    public static void Remember() { seenWindows = Layout(); seenSize = Agent.Desktop_().Size; }

    public static void MustBeAsSeen(System.Drawing.Point at)
    {
        if (seenWindows == null) return;
        if (seenSize != Agent.Desktop_().Size) throw new Exception("the Box desktop changed size since you last looked, so nothing was clicked; look again");
        var now = Layout();
        var was = seenWindows.Find(w => w.Value.Contains(at));
        var nowAt = now.Find(w => w.Value.Contains(at));
        if (was.Key == nowAt.Key && Math.Abs(was.Value.X - nowAt.Value.X) < 8 && Math.Abs(was.Value.Y - nowAt.Value.Y) < 8
            && Math.Abs(was.Value.Width - nowAt.Value.Width) < 8 && Math.Abs(was.Value.Height - nowAt.Value.Height) < 8) return;
        string what = nowAt.Key == IntPtr.Zero ? "that spot is now empty desktop" : was.Key == nowAt.Key ? "\"" + Title(nowAt.Key) + "\" moved or changed size" : "\"" + Title(nowAt.Key) + "\" is now at that spot";
        throw new Exception(what + " since you last looked, so nothing was clicked; look again");
    }
}
