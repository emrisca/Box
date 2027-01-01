// The Blacked Out theme's header: a crowd of small grey pixel eyes that watch the pointer and blink.
// Drawn here from scratch, after the look of the blacked-out-eyes theme.
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

static class Eyes
{
    const int Width = 165, Height = 150, Scale = 2;   // one art pixel is two screen units

    public static void Show(Border on, Window window)
    {
        var bitmap = new WriteableBitmap(Width, Height, 96, 96, PixelFormats.Gray8, null);
        var pixels = new byte[Width * Height];
        on.Background = new ImageBrush(bitmap) { Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(on, BitmapScalingMode.NearestNeighbor);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Action draw = delegate
        {
            Point look = new Point(Width / 3.0, Height);
            if (PresentationSource.FromVisual(on) != null)
            {
                var at = System.Windows.Forms.Cursor.Position;
                var p = on.PointFromScreen(new Point(at.X, at.Y));
                look = new Point(p.X / Scale, p.Y / Scale);
            }
            Paint(pixels, look, clock.Elapsed.TotalSeconds);
            bitmap.WritePixels(new Int32Rect(0, 0, Width, Height), pixels, Width, 0);
        };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        timer.Tick += delegate { if (window.WindowState != WindowState.Minimized) draw(); };
        window.Closed += delegate { timer.Stop(); };
        draw();
        timer.Start();
    }

    static void Paint(byte[] pixels, Point look, double time)
    {
        Array.Clear(pixels, 0, pixels.Length);
        var random = new Random(7);   // the same crowd every frame
        for (int row = 0; row * 19 < Height + 19; row++)
            for (int column = 0; column * 33 < Width + 33; column++)
            {
                int x = column * 33 + (row % 2) * 16 + random.Next(-2, 3), y = row * 19 + 4 + random.Next(-1, 2);
                int w = random.Next(11, 16), h = w / 2 + random.Next(0, 2);
                double every = 3 + random.NextDouble() * 5, phase = (time + random.NextDouble() * 8) % every;
                double open = phase < 0.24 ? Math.Abs(phase - 0.12) / 0.12 : 1;   // a blink
                double dx = look.X - x, dy = look.Y - y, far = Math.Max(1, Math.Sqrt(dx * dx + dy * dy)), reach = Math.Min(1, far / 30);
                Eye(pixels, x, y, w, h, open, dx / far * reach * w * 0.35, dy / far * reach * h * 0.3);
            }
    }

    static void Eye(byte[] pixels, int cx, int cy, int w, int h, double open, double lookX, double lookY)
    {
        double iris = h * 0.72;
        for (int y = -h - 3; y <= h + 1; y++)
            for (int x = -w; x <= w; x++)
            {
                int px = cx + x, py = cy + y;
                if (px < 0 || py < 0 || px >= Width || py >= Height) continue;
                double curve = 1 - (double)x * x / (w * w), lid = h * curve * open, crease = h * curve + 2.5;
                byte shade;
                if (Math.Abs(y) <= lid)
                {
                    double ix = x - lookX, iy = y - lookY, r = Math.Sqrt(ix * ix + iy * iy);
                    if (ix >= -iris * 0.5 && ix < -iris * 0.1 && iy >= -iris * 0.5 && iy < -iris * 0.1) shade = 235;   // the glint
                    else if (r < iris * 0.5) shade = 10;
                    else if (r < iris) shade = (byte)(r > iris - 1 ? 30 : 88);
                    else shade = (byte)(Math.Abs(y) > lid - 1.5 ? 105 : 165);
                }
                else if (Math.Abs(y) <= lid + 1) shade = 0;
                else if (y < 0 && Math.Abs(y + crease) < 0.6) shade = 60;
                else continue;
                pixels[py * Width + px] = shade;
            }
    }
}
