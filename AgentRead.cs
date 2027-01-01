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
    public class Word { public string Text; public Rectangle Box; }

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
        var found = new List<Word>();
        using (var bitmap = new SoftwareBitmap(BitmapPixelFormat.Bgra8, width, height, BitmapAlphaMode.Ignore))
        {
            Fill(bitmap, pixels);
            foreach (var line in Done(engine.RecognizeAsync(bitmap)).Lines)
            {
                var around = Rectangle.Empty;
                foreach (var word in line.Words)
                {
                    var r = word.BoundingRect;
                    var box = new Rectangle((int)(r.X / grow), (int)(r.Y / grow), (int)(r.Width / grow), (int)(r.Height / grow));
                    around = around.IsEmpty ? box : Rectangle.Union(around, box);
                }
                found.Add(new Word { Text = line.Text, Box = around });
            }
        }
        return found;
    }

    // window: only that window. x, y, width, height: only that part, in screenshot pixels. find: only matching lines.
    public static Message ReadPicture(Message m, double scale)
    {
        var screen = new Rectangle(System.Drawing.Point.Empty, Agent.Desktop_().Size);
        var part = screen;
        if (Agent.Text(m, "window") != "")
        {
            var w = new IntPtr(long.Parse(Agent.Text(m, "window")));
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
            using (var g = Graphics.FromImage(picture)) g.CopyFromScreen(part.Location, System.Drawing.Point.Empty, part.Size);
            foreach (var line in Lines(picture))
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
