// Reads text out of the picture on screen, for games, videos, images and programs that show no controls.
// Uses the text recognition built into Windows: nothing is downloaded and nothing leaves the PC.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Message = System.Collections.Generic.Dictionary<string, object>;

static partial class Desk
{
    public class Word { public string Text; public Rectangle Box; public List<Word> Parts; }

    [ComImport, Guid("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IByteAccess { void GetBuffer(out IntPtr buffer, out uint length); }

    static void Fill(SoftwareBitmap bitmap, byte[] pixels)
    {
        using (var locked = bitmap.LockBuffer(BitmapBufferAccessMode.Write))
        using (var memory = locked.CreateReference())
        {
            IntPtr start; uint length;
            ((IByteAccess)memory).GetBuffer(out start, out length);
            Marshal.Copy(pixels, 0, start, (int)Math.Min(length, pixels.Length));
        }
    }

    static T Done<T>(IAsyncOperation<T> job)
    {
        var until = DateTime.Now.AddSeconds(20);
        while (job.Status == AsyncStatus.Started) { if (DateTime.Now > until) throw new Exception("reading the picture took too long"); Thread.Sleep(5); }
        return job.GetResults();
    }

    // The lines of text in a picture, each with where it is in that picture.
    public static List<Word> Lines(Bitmap picture)
    {
        var engine = OcrEngine.TryCreateFromUserProfileLanguages();
        if (engine == null) throw new Exception("Windows has no text recognition for this account's language. It can be added under Settings, Time & language, Language.");
        // small text reads much better at twice the size, as far as Windows accepts
        double grow = Math.Min(2.0, (double)OcrEngine.MaxImageDimension / Math.Max(picture.Width, picture.Height));
        int width = Math.Max(1, (int)(picture.Width * grow)), height = Math.Max(1, (int)(picture.Height * grow));
        var found = Recognise(engine, Pixels(picture, width, height), width, height, grow);
        // Large outlined numbers on a busy background (a score, a hand total) are often missed the first time.
        // Read once more with only the near-white lettering kept, and take the numbers that were not there.
        byte[] light;
        using (var ink = Ink(picture)) light = Pixels(ink, width, height);
        var more = new List<Word>();
        foreach (var line in Recognise(engine, light, width, height, grow))
            foreach (var word in line.Parts)
                if (System.Text.RegularExpressions.Regex.IsMatch(word.Text, @"^[$€£]?\d[\d,.:%]*$")
                    && !found.Exists(had => had.Parts.Exists(p => p.Box.IntersectsWith(word.Box) && System.Text.RegularExpressions.Regex.IsMatch(p.Text, @"\d"))))
                    more.Add(new Word { Text = word.Text, Box = word.Box, Parts = new List<Word> { word } });
        found.AddRange(more);
        return found;
    }

    static byte[] Pixels(Bitmap picture, int width, int height)
    {
        var pixels = new byte[width * height * 4];
        using (var big = new Bitmap(width, height, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(big))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.DrawImage(picture, new Rectangle(0, 0, width, height));
            }
            var data = big.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
            big.UnlockBits(data);
        }
        return pixels;
    }

    // Black where the picture is nearly white, white everywhere else.
    static Bitmap Ink(Bitmap picture)
    {
        var copy = picture.Clone(new Rectangle(0, 0, picture.Width, picture.Height), PixelFormat.Format32bppArgb);
        var data = copy.LockBits(new Rectangle(0, 0, copy.Width, copy.Height), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        var line = new int[copy.Width];
        for (int y = 0; y < copy.Height; y++)
        {
            var at = new IntPtr(data.Scan0.ToInt64() + (long)y * data.Stride);
            Marshal.Copy(at, line, 0, line.Length);
            for (int x = 0; x < line.Length; x++)
                line[x] = (line[x] & 0xFF) > 190 && ((line[x] >> 8) & 0xFF) > 190 && ((line[x] >> 16) & 0xFF) > 190 ? unchecked((int)0xFF000000) : -1;
            Marshal.Copy(line, 0, at, line.Length);
        }
        copy.UnlockBits(data);
        return copy;
    }

    static List<Word> Recognise(OcrEngine engine, byte[] pixels, int width, int height, double grow)
    {
        var found = new List<Word>();
        using (var bitmap = new SoftwareBitmap(BitmapPixelFormat.Bgra8, width, height, BitmapAlphaMode.Ignore))
        {
            Fill(bitmap, pixels);
            foreach (var line in Done(engine.RecognizeAsync(bitmap)).Lines)
            {
                var around = Rectangle.Empty;
                var parts = new List<Word>();
                foreach (var word in line.Words)
                {
                    var r = word.BoundingRect;
                    var box = new Rectangle((int)(r.X / grow), (int)(r.Y / grow), (int)(r.Width / grow), (int)(r.Height / grow));
                    around = around.IsEmpty ? box : Rectangle.Union(around, box);
                    parts.Add(new Word { Text = word.Text, Box = box });
                }
                found.Add(new Word { Text = line.Text, Box = around, Parts = parts });
            }
        }
        return found;
    }

    // Letters and digits only, so "Start game!" matches "start game".
    static string Plain(string text) { return System.Text.RegularExpressions.Regex.Replace(text.ToLowerInvariant(), @"[^\p{L}\p{Nd}]", ""); }

    // Where these words are written: whole words of one line, however long the line is around them.
    public static List<Word> Spots(List<Word> lines, string wanted)
    {
        var found = new List<Word>();
        string goal = Plain(wanted);
        if (goal == "") return found;
        foreach (var line in lines)
            for (int from = 0; from < line.Parts.Count; from++)
            {
                string got = ""; var box = Rectangle.Empty; int to = from;
                for (; to < line.Parts.Count && got.Length < goal.Length; to++)
                {
                    got += Plain(line.Parts[to].Text);
                    box = box.IsEmpty ? line.Parts[to].Box : Rectangle.Union(box, line.Parts[to].Box);
                }
                if (got != goal) continue;
                found.Add(new Word { Text = line.Text, Box = box });
                from = to - 1;
            }
        // a line that is exactly the words wins over the words inside a sentence
        var exact = found.FindAll(w => Plain(w.Text) == goal);
        return exact.Count > 0 ? exact : found;
    }

    // The part of the screen being worked in: the window in use, and in a browser only the web page, so that
    // toolbars, tabs and the taskbar do not come with every reading.
    static Rectangle Looking()
    {
        var screen = new Rectangle(System.Drawing.Point.Empty, Agent.Desktop_().Size);
        var window = Working();
        if (window == IntPtr.Zero) return screen;
        var whole = Rectangle.Intersect(screen, Seen(window));
        if (whole.Width < 100 || whole.Height < 80) return screen;
        int id; GetWindowThreadProcessId(window, out id);
        try
        {
            using (var p = System.Diagnostics.Process.GetProcessById(id))
                if (!System.Text.RegularExpressions.Regex.IsMatch(p.ProcessName, "^(librewolf|firefox|chrome|msedge|brave|opera|vivaldi)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return whole;
            if (Frozen(window)) return whole;
            return Apart(delegate
            {
                foreach (System.Windows.Automation.AutomationElement e in System.Windows.Automation.AutomationElement.FromHandle(window).FindAll(System.Windows.Automation.TreeScope.Descendants,
                    new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.ControlTypeProperty, System.Windows.Automation.ControlType.Document)))
                {
                    var b = e.Current.BoundingRectangle;
                    if (e.Current.IsOffscreen || b.IsEmpty) continue;
                    var page = Rectangle.Intersect(whole, new Rectangle((int)b.X, (int)b.Y, (int)b.Width, (int)b.Height));
                    if (page.Width > whole.Width / 2 && page.Height > whole.Height / 2) return page;
                }
                return whole;
            });
        }
        catch (Exception) { return whole; }
    }

    // Windows can miss large lettering when it reads a big area in one go (a banner over cards), and finds it
    // when given less at a time. Overlapping bands across the area, to look through when the whole did not have it.
    static List<Rectangle> Bands(Rectangle part)
    {
        var bands = new List<Rectangle>();
        if (part.Height < 300) return bands;
        for (int y = part.Y; y < part.Bottom - 85; y += 85) bands.Add(new Rectangle(part.X, y, part.Width, Math.Min(170, part.Bottom - y)));
        return bands;
    }

    static List<Word> OnScreen(Rectangle part)
    {
        using (var picture = new Bitmap(part.Width, part.Height, PixelFormat.Format32bppArgb))
        {
            using (Pointer.Aside()) using (var g = Graphics.FromImage(picture)) g.CopyFromScreen(part.Location, System.Drawing.Point.Empty, part.Size);
            var lines = Lines(picture);
            foreach (var line in lines)
            {
                line.Box.Offset(part.Location);
                foreach (var word in line.Parts) word.Box.Offset(part.Location);
            }
            return lines;
        }
    }

    // A ref for words that exist only as pixels, so a click can use them like a control. Empty if they are not there.
    static string Seen(string name, IntPtr window, double scale)
    {
        var screen = new Rectangle(System.Drawing.Point.Empty, Agent.Desktop_().Size);
        var part = window == IntPtr.Zero ? screen : Rectangle.Intersect(screen, Seen(window));
        if (part.Width < 8 || part.Height < 8) return "";
        List<Word> spots;
        try { spots = Spots(OnScreen(part), name); }
        catch (Exception) { return ""; }   // no text recognition for this language
        if (spots.Count == 0) return "";
        if (spots.Count > 1)
        {
            var said = new StringBuilder(spots.Count + " places on screen say \"" + name + "\"; click one with x and y:");
            for (int i = 0; i < spots.Count && i < 8; i++)
                said.Append('\n').Append(spots[i].Text).Append(" @ ").Append((int)((spots[i].Box.X + spots[i].Box.Width / 2) * scale)).Append(',').Append((int)((spots[i].Box.Y + spots[i].Box.Height / 2) * scale));
            throw new ArgumentException(said.ToString());
        }
        var b = spots[0].Box;
        var id = "p" + (++pictured);
        spotted[id] = new Word { Text = name, Box = b };
        return id;
    }
    static readonly Dictionary<string, Word> spotted = new Dictionary<string, Word>();
    static int pictured;

    // window: only that window. x, y, width, height: only that part, in screenshot pixels. find: only matching lines.
    public static Message ReadPicture(Message m, double scale)
    {
        if (m.ContainsKey("cells")) return ReadCells(m, scale);
        var screen = new Rectangle(System.Drawing.Point.Empty, Agent.Desktop_().Size);
        var part = screen;
        if (Agent.Text(m, "window") == "" && Agent.Text(m, "width") == "") part = Rectangle.Intersect(screen, Looking());
        else if (Agent.Text(m, "window") != "")
        {
            var w = Target(Agent.Text(m, "window"));
            if (!IsWindow(w)) throw new ArgumentException("no window has that id; use list_windows");
            part = Rectangle.Intersect(screen, Seen(w));
        }
        else if (Agent.Text(m, "width") != "")
            part = Rectangle.Intersect(screen, new Rectangle((int)(Agent.Number(m, "x") / scale), (int)(Agent.Number(m, "y") / scale),
                (int)(Agent.Number(m, "width") / scale), (int)(Agent.Number(m, "height") / scale)));
        if (part.Width < 8 || part.Height < 8) throw new ArgumentException("that part of the screen is empty");
        var wanted = Agent.Text(m, "find").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries);
        var said = new StringBuilder();
        using (var picture = new Bitmap(part.Width, part.Height, PixelFormat.Format32bppArgb))
        {
            using (Pointer.Aside()) using (var g = Graphics.FromImage(picture)) g.CopyFromScreen(part.Location, System.Drawing.Point.Empty, part.Size);
            var lines = Lines(picture);
            Func<Word, bool> asked = l => Array.Exists(wanted, w => l.Text.IndexOf(w.Trim(), StringComparison.OrdinalIgnoreCase) >= 0);
            if (wanted.Length > 0 && !lines.Exists(l => asked(l)))
                foreach (var band in Bands(part))
                {
                    var more = OnScreen(band).FindAll(l => asked(l));
                    if (more.Count == 0) continue;
                    foreach (var l in more) l.Box.Offset(-part.X, -part.Y);   // as if from the one picture
                    lines = more;
                    break;
                }
            // one by one with words: lines run several things together, as in a grid of numbers
            if (Agent.Text(m, "words") == "True") { var each = new List<Word>(); foreach (var l in lines) each.AddRange(l.Parts); lines = each; }
            foreach (var line in lines)
            {
                if (wanted.Length > 0 && !Array.Exists(wanted, part1 => line.Text.IndexOf(part1.Trim(), StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                said.Append(line.Text).Append(" @ ")
                    .Append((int)((part.X + line.Box.X + line.Box.Width / 2) * scale)).Append(',')
                    .Append((int)((part.Y + line.Box.Y + line.Box.Height / 2) * scale)).Append('\n');
                if (said.Length > 12000) { said.Append("(more text; give window, a part of the screen or find)\n"); break; }
            }
        }
        return new Message { { "ok", true }, { "text", said.Length == 0 ? (wanted.Length > 0 ? "No line of text matches." : "No text found.") : "text @ centre (click with x and y)\n" + said } };
    }
}
