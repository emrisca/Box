// Box's looks. The windows are written in the Midnight colours; Paint swaps in the chosen theme.
// "sunflower" and "sunflower-ink" are based on the sunflower-riso-green theme, including its flower.
using System;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using Media = System.Windows.Media;

class Theme
{
    public string Id, Name, Back, Fore, Bar, Card, Line, Dim, Hover, Font;
    public int Radius;
    public bool Flower;

    const string Sans = "Segoe UI Variable Text, Segoe UI", Mono = "IBM Plex Mono, Cascadia Mono, Consolas";

    public static readonly Theme[] All =
    {
        new Theme { Id = "midnight", Name = "Midnight", Back = "#000000", Fore = "#FFFFFF", Bar = "#0C0C0C", Card = "#262626", Line = "#333333",
            Dim = "#9A9A9A", Hover = "#282828", Font = Sans, Radius = 8 },
        new Theme { Id = "sunflower", Name = "Sunflower", Back = "#446A59", Fore = "#ECE5D2", Bar = "#1D1D1B", Card = "#050A08", Line = "#111111",
            Dim = "#D3DACB", Hover = "#29382F", Font = Mono, Flower = true },
        new Theme { Id = "sunflower-ink", Name = "Sunflower Ink", Back = "#1D1D1B", Fore = "#ECE5D2", Bar = "#111613", Card = "#446958", Line = "#446958",
            Dim = "#A9BBA9", Hover = "#29382F", Font = Mono, Flower = true },
    };

    public static Theme Now
    {
        get { string id = Extras.ThemeId; foreach (var t in All) if (t.Id == id) return t; return All[0]; }
    }

    public static string Paint(string xaml)
    {
        var t = Now;
        xaml = Regex.Replace(xaml, "#(000000|FFFFFF|0C0C0C|262626|333333|9A9A9A)(?![0-9A-Fa-f])", delegate(Match m)
        {
            switch (m.Groups[1].Value)
            {
                case "000000": return t.Back;
                case "FFFFFF": return t.Fore;
                case "0C0C0C": return t.Bar;
                case "262626": return t.Card;
                case "333333": return t.Line;
                default: return t.Dim;
            }
        });
        return xaml.Replace(Sans, t.Font).Replace("CornerRadius='8'", "CornerRadius='" + t.Radius + "'")
            .Replace("CornerRadius='12'", "CornerRadius='" + t.Radius * 3 / 2 + "'");
    }

    public static Media.Brush Brush(string colour) { return new Media.SolidColorBrush((Media.Color)Media.ColorConverter.ConvertFromString(colour)); }
    public static System.Drawing.Color Gdi(string colour) { return System.Drawing.ColorTranslator.FromHtml(colour); }

    // The theme's sunflower: three-ink paths on a 2000x1125 sheet, one "ink path" per line.
    public static Media.ImageSource Art()
    {
        var drawing = new Media.DrawingGroup();
        using (var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("sunflower.txt")))
        {
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                var ink = Brush(line[0] == 'c' ? "#ECE5D2" : line[0] == 'k' ? "#1B1B1B" : "#446958");
                drawing.Children.Add(new Media.GeometryDrawing(ink, null, Media.Geometry.Parse("F1 " + line.Substring(2))));
            }
        }
        var image = new Media.DrawingImage(drawing);
        image.Freeze();
        return image;
    }
}
