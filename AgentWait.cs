// Waiting for things that only show as pixels: words in a game, a colour, a moving progress bar.
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Threading;
using Message = System.Collections.Generic.Dictionary<string, object>;

static partial class Desk
{
    static Color Pixel(System.Drawing.Point at)
    {
        using (var one = new Bitmap(1, 1))
        {
            using (Pointer.Aside()) using (var g = Graphics.FromImage(one)) g.CopyFromScreen(at, System.Drawing.Point.Empty, new Size(1, 1));
            return one.GetPixel(0, 0);
        }
    }

    // Close enough: video and smooth edges are never exactly the colour asked for.
    public static bool Near(Color a, Color b) { return Math.Abs(a.R - b.R) <= 32 && Math.Abs(a.G - b.G) <= 32 && Math.Abs(a.B - b.B) <= 32; }

    // Returns the phrase that showed up, when words were waited for; several are separated by |.
    public static string WaitForPicture(Message m, double scale, int seconds)
    {
        if (Agent.Text(m, "sound") == "True") { WaitForSound(Agent.Text(m, "gone") == "True", seconds); return ""; }
        bool gone = Agent.Text(m, "gone") == "True", changed = Agent.Text(m, "changed") == "True";
        string color = Agent.Text(m, "color");
        var words = Agent.Text(m, "seen").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries);
        string found = "";
        var template = Agent.Text(m, "png") == "" ? null : FromPng(Agent.Text(m, "png"));
        if (color == "" && !changed && words.Length == 0 && template == null) throw new ArgumentException("give seen, color or changed");
        var screen = new Rectangle(System.Drawing.Point.Empty, Agent.Desktop_().Size);
        // words are looked for where read_picture would read them; colours and changes anywhere on the screen
        var part = words.Length > 0 ? Rectangle.Intersect(screen, Looking()) : screen;
        if (Agent.Text(m, "window") != "") part = Rectangle.Intersect(screen, Seen(Target(Agent.Text(m, "window"))));
        else if (Agent.Text(m, "width") != "")
            part = Rectangle.Intersect(screen, new Rectangle((int)(Agent.Number(m, "x") / scale), (int)(Agent.Number(m, "y") / scale),
                (int)(Agent.Number(m, "width") / scale), (int)(Agent.Number(m, "height") / scale)));
        if (part.Width < 1 || part.Height < 1) throw new ArgumentException("that part of the screen is empty");
        var wanted = Color.Empty; var at = System.Drawing.Point.Empty; Bitmap before = null;
        if (color != "")
        {
            wanted = ColorTranslator.FromHtml(color.StartsWith("#") ? color : "#" + color);
            at = new System.Drawing.Point((int)(Agent.Number(m, "x") / scale), (int)(Agent.Number(m, "y") / scale));
        }
        if (changed) before = Grab(part);
        var until = DateTime.Now.AddSeconds(seconds);
        string showing = "";
        int turn = 0;
        try
        {
            do
            {
                if (changed)
                {
                    using (var now = Grab(part)) if (!Difference(before, now).IsEmpty) return "";
                }
                else
                {
                    bool there;
                    if (template != null) { using (var now = Grab(part)) there = Match(now, template).Count > 0; }
                    else if (color != "") there = Near(Pixel(at), wanted);
                    else
                    {
                        var lines = OnScreen(part);
                        var hit = Array.Find(words, w => Spots(lines, w).Count > 0);
                        // then smaller pieces: one each time while there is time to wait, all of them on the last look
                        var bands = Bands(part);
                        bool last = gone || DateTime.Now.AddMilliseconds(600) >= until;
                        for (int k = 0; hit == null && k < (last ? bands.Count : Math.Min(1, bands.Count)); k++)
                        {
                            var piece = OnScreen(bands[(turn + k) % bands.Count]);
                            hit = Array.Find(words, w => Spots(piece, w).Count > 0);
                        }
                        turn++;
                        showing = string.Join(" | ", lines.ConvertAll(l => l.Text));
                        there = hit != null; found = hit == null ? "" : hit.Trim();
                    }
                    if (there != gone) return found;
                }
                if (DateTime.Now >= until) break;   // one look was all that was asked for
                Thread.Sleep(changed || color != "" ? 100 : template != null ? 200 : 400);
            }
            while (DateTime.Now < until);
        }
        finally { if (before != null) before.Dispose(); }
        throw new Exception("it did not happen within " + seconds + " seconds"
            + (showing == "" ? "" : ". Words showing now: " + (showing.Length > 600 ? showing.Substring(0, 600) + "..." : showing)));
    }

    static Bitmap Grab(Rectangle part)
    {
        var picture = new Bitmap(part.Width, part.Height, PixelFormat.Format32bppArgb);
        using (Pointer.Aside()) using (var g = Graphics.FromImage(picture)) g.CopyFromScreen(part.Location, System.Drawing.Point.Empty, part.Size);
        return picture;
    }
}
