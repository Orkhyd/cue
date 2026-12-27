using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Cue.App;

sealed record Caret(Rect Box, double X, double Top, double Height, Lettering Look, Color Back);

sealed class Ghost : Window
{
    const int MostLines = 6;
    readonly TextBlock text = new() { TextWrapping = TextWrapping.Wrap, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    readonly Border first = new() { VerticalAlignment = VerticalAlignment.Top }, rest = new() { VerticalAlignment = VerticalAlignment.Top, CornerRadius = new(0, 0, 6, 6) };
    readonly Grid all = new();
    Border[] caps = [];
    Color ink, cap;
    int turn;

    public double Zoom { get; init; } = 1;
    public bool Shown { get; private set; }

    public Ghost()
    {
        Layered.Setup(this);
        TextOptions.SetTextFormattingMode(text, TextFormattingMode.Ideal);
        foreach (var e in new UIElement[] { first, rest, text }) all.Children.Add(e);
        Content = all;
    }

    public void Suggest(Caret at, string addition, string aside, string hint = "")
    {
        Lay(at, () =>
        {
            text.Inlines.Add(new Run(addition) { Foreground = Tone(0.5) });
            if (aside.Length > 0) text.Inlines.Add(new Run("  " + aside) { Foreground = Tone(0.32) });
            caps = [Cap(8), Cap(3)];
            var keys = new StackPanel { Orientation = Orientation.Horizontal, Children = { caps[0], caps[1] } };
            text.Inlines.Add(new InlineUIContainer(keys) { BaselineAlignment = BaselineAlignment.Center });
            if (hint.Length > 0) text.Inlines.Add(new Run("  " + hint) { Foreground = Tone(0.32) });
        });
        if (!Layered.Moves) return;
        var mask = new LinearGradientBrush { StartPoint = new(0, 0.5), EndPoint = new(1, 0.5) };
        var (edge, tail) = (new GradientStop(Colors.Black, 0), new GradientStop(Colors.Transparent, 0.12));
        mask.GradientStops.Add(edge); mask.GradientStops.Add(tail);
        text.OpacityMask = mask;
        var time = TimeSpan.FromMilliseconds(320); var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        double from = Math.Clamp((at.X - at.Box.X) / at.Box.Width, 0, 0.95);
        if (text.ActualHeight > text.LineHeight * 1.5) from = 0;
        edge.BeginAnimation(GradientStop.OffsetProperty, new DoubleAnimation(from, 1, time) { EasingFunction = ease });
        var end = new DoubleAnimation(from + 0.12, 1.12, time) { EasingFunction = ease };
        int mine = turn;
        end.Completed += (_, _) => { if (mine == turn) text.OpacityMask = null; };
        tail.BeginAnimation(GradientStop.OffsetProperty, end);
    }

    public void Wait(Caret at) => Lay(at, () =>
    {
        double size = Math.Max(4, text.FontSize * 0.34);
        for (int i = 0; i < 3; i++)
        {
            var dot = new System.Windows.Shapes.Ellipse { Width = size, Height = size, Margin = new(i == 0 ? size * 1.6 : size * 0.7, 0, 0, 0), Fill = new SolidColorBrush(Layered.Accent), Opacity = 0.9 };
            text.Inlines.Add(new InlineUIContainer(dot) { BaselineAlignment = BaselineAlignment.Center });
            if (Layered.Moves) dot.BeginAnimation(OpacityProperty, new DoubleAnimation(0.25, 1, TimeSpan.FromMilliseconds(420)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, BeginTime = TimeSpan.FromMilliseconds(i * 140), EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
        }
    });

    public void Held(bool both = false) { if (Shown) foreach (var c in caps.Take(both ? 2 : 1)) Light(c); }

    public void Accepted(Caret at, string whole)
    {
        Lay(at, () =>
        {
            text.Inlines.Add(new Run(whole) { Foreground = Tone(1) });
            caps = [Cap(8), Cap(3)];
            text.Inlines.Add(new InlineUIContainer(new StackPanel { Orientation = Orientation.Horizontal, Children = { caps[0], caps[1] } }) { BaselineAlignment = BaselineAlignment.Center });
        });
        foreach (var c in caps) Light(c);
    }

    public void Finish()
    {
        if (!Shown) return;
        Shown = false; turn++;
        text.Inlines.Clear(); Hide();
    }

    public void Dismiss() { if (Shown) Leave(90); }

    void Leave(int milliseconds)
    {
        Shown = false;
        int mine = ++turn;
        var a = new DoubleAnimation(0, TimeSpan.FromMilliseconds(Layered.Moves ? milliseconds : 1));
        a.Completed += (_, _) => { if (mine == turn) { text.Inlines.Clear(); Hide(); } };
        all.BeginAnimation(OpacityProperty, a);
    }

    SolidColorBrush Tone(double strength) => new(Color.FromArgb((byte)(255 * strength), ink.R, ink.G, ink.B));

    Border Cap(double left) => new()
    {
        CornerRadius = new(4),
        Padding = new(5, 0, 5, 1),
        Margin = new(left, 0, 0, 0),
        Background = new SolidColorBrush(cap),
        BorderThickness = new(1),
        BorderBrush = Tone(0.18),
        Child = new TextBlock { Text = "Tab", FontFamily = new("Segoe UI"), FontSize = Math.Max(9, text.FontSize * 0.74), FontWeight = FontWeights.SemiBold, Foreground = Tone(0.6), LineHeight = double.NaN, LineStackingStrategy = LineStackingStrategy.MaxHeight },
    };
    static void Light(Border c)
    {
        ((TextBlock)c.Child).Foreground = new SolidColorBrush(Color.FromRgb(35, 25, 5));
        ((SolidColorBrush)c.Background).BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(Layered.Accent, TimeSpan.FromMilliseconds(Layered.Moves ? 80 : 1)));
    }

    void Lay(Caret at, Action fill)
    {
        turn++;
        double scale = Layered.Scale(at.Box.X + at.Box.Width / 2, at.Box.Y + at.Box.Height / 2);
        static double Bright(Color c) => 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;
        bool dark = Bright(at.Back) < 128;
        ink = at.Look.Ink is { } own && Math.Abs(Bright(own) - Bright(at.Back)) > 70 ? own : dark ? Colors.White : Color.FromRgb(20, 20, 24);
        cap = dark ? Color.FromArgb(34, 255, 255, 255) : Color.FromArgb(16, 0, 0, 0);
        var face = Lettering.Face(at.Look.Font, at.Look.Weight, at.Look.Italic);
        (text.FontFamily, text.FontWeight, text.FontStyle) = (face.FontFamily, face.Weight, face.Style);
        double normal = at.Look.Size / scale;
        text.FontSize = normal * Zoom;
        double width = at.Box.Width / scale, line = Math.Max(at.Look.Line > 0 ? at.Look.Line / scale : normal * 1.5, Math.Max(at.Height / scale, text.FontSize * 1.2)), indent = Math.Max(0, (at.X - at.Box.X) / scale);
        text.LineHeight = line; text.Width = width; text.Height = double.NaN; text.TextTrimming = TextTrimming.None; text.OpacityMask = null;
        text.Inlines.Clear(); caps = []; text.Foreground = Tone(0.5);
        if (indent > 0) text.Inlines.Add(new InlineUIContainer(new Border { Width = Math.Min(indent, width), Height = 1 }));
        fill();
        text.Measure(new(width, double.PositiveInfinity));
        double height = Math.Max(line, text.DesiredSize.Height);
        double baseline = text.BaselineOffset - (height - line);
        if (height > line * MostLines + 1) { height = line * MostLines; text.TextTrimming = TextTrimming.WordEllipsis; }
        text.Height = height;
        first.Background = rest.Background = new SolidColorBrush(at.Back);
        first.Margin = new(indent + 2, 0, 0, 0); first.Height = line;
        rest.Margin = new(0, line, 0, 0); rest.Height = Math.Max(0, height - line);
        all.Width = width; all.Height = height;
        double letters = text.FontFamily.LineSpacing * normal, tall = at.Height / scale;
        double top = Math.Abs(tall - letters) <= 2 ? at.Top / scale + Math.Round(text.FontFamily.Baseline * normal) - baseline : at.Top / scale + (tall - line) / 2;
        if (!IsVisible) { all.BeginAnimation(OpacityProperty, null); all.Opacity = 0; }
        Layered.Put(this, at.Box.X, Math.Round(top * scale), at.Box.Width, height * scale);
        if (!IsVisible) Show();
        UpdateLayout();
        Shown = true;
        all.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(Layered.Moves ? 90 : 1)));
    }
}
