using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;

namespace Cue.App;

sealed record Lettering(string Font, double Size, int Weight, bool Italic, double Line, Color? Ink)
{
    static readonly Uri Fonts = new(Path.Combine(AppContext.BaseDirectory, "fonts") + Path.DirectorySeparatorChar);

    public static FontFamily Family(string name)
    {
        name = Regex.Replace(name, @"[^\p{L}\p{N} _-]", "").Trim();
        if (name.StartsWith("Inter", StringComparison.OrdinalIgnoreCase)) return new(Fonts, "./#Inter, Segoe UI");
        var kin = Regex.IsMatch(name, @"(?i)mono|code|consol|courier|terminal") ? "Cascadia Mono, Consolas"
            : Regex.IsMatch(name, @"(?i)(?<!sans[ -]?)serif|georgia|times|garamond|tiempos|merriweather|lora\b") ? "Georgia" : "Segoe UI Variable Text, Segoe UI";
        return new(name.Length == 0 ? kin : $"{name}, {kin}");
    }

    public static Typeface Face(string font, int weight, bool italic) =>
        new(Family(font), italic ? FontStyles.Italic : FontStyles.Normal, FontWeight.FromOpenTypeWeight(Math.Clamp(weight, 100, 900)), FontStretches.Normal);

    public static double Fit(string sample, double width, Typeface face) =>
        width / new FormattedText(sample, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, 100, Brushes.Black, 1).WidthIncludingTrailingWhitespace * 100;

    public static bool Likely(double ratio, double scale) => ratio / scale is > 0.65 and < 4;
}
