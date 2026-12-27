using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Cue.App;

sealed class Overlay : Window
{
    const double Room = 24, Gap = 8, Wide = 860;
    public const double High = 210;

    readonly Border pill = new() { CornerRadius = new(12), Padding = new(10, 7, 14, 7), BorderThickness = new(1), HorizontalAlignment = HorizontalAlignment.Left, Margin = new(Room), MaxWidth = Wide - 2 * Room };
    readonly TranslateTransform slide = new(), contentSlide = new();
    readonly ScaleTransform zoom = new(1, 1);
    readonly StackPanel row = new() { Orientation = Orientation.Horizontal }, content = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    readonly Border[] caps = [new(), new()];
    readonly System.Windows.Shapes.Ellipse[] dots = [new(), new(), new()];
    readonly StackPanel keys = new() { Orientation = Orientation.Horizontal, Margin = new(0, 0, 10, 0) }, wait = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new(3, 0, 11, 0) };
    readonly TextBlock title = new() { FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 460, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock detail = new() { Margin = new(9, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 170, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock count = new() { Margin = new(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    readonly DispatcherTimer timer = new();
    static Color Accent => Layered.Accent;
    readonly Ghost ghost;
    Color capColor, ink;
    int turn;

    public bool Shown => pillShown || ghost.Shown;
    public Ghost Inline => ghost;
    bool pillShown;
    static bool Moves => Layered.Moves;

    public Overlay(double size = 1)
    {
        ghost = new() { Zoom = double.IsFinite(size) ? Math.Clamp(size, 0.7, 2) : 1 };
        Layered.Setup(this);
        Width = Wide; Height = High; FontFamily = new("Segoe UI Variable Text, Segoe UI"); FontSize = 16;
        foreach (var cap in caps)
        {
            cap.CornerRadius = new(5); cap.Padding = new(7, 2, 7, 3); cap.Margin = new(0, 0, 4, 0); cap.VerticalAlignment = VerticalAlignment.Center; cap.BorderThickness = new(1, 1, 1, 2);
            cap.RenderTransformOrigin = new(0.5, 0.5); cap.RenderTransform = new ScaleTransform(1, 1);
            cap.Child = new TextBlock { Text = "Tab", FontSize = 12.5, FontWeight = FontWeights.SemiBold };
            keys.Children.Add(cap);
        }
        foreach (var dot in dots) { dot.Width = dot.Height = 6; dot.Margin = new(0, 0, 4, 0); dot.Fill = new SolidColorBrush(Accent); dot.RenderTransform = new TranslateTransform(); wait.Children.Add(dot); }
        content.RenderTransform = contentSlide;
        foreach (var e in new UIElement[] { title, detail, count }) content.Children.Add(e);
        foreach (var e in new UIElement[] { keys, wait, content }) row.Children.Add(e);
        pill.Child = row;
        pill.RenderTransformOrigin = new(0.5, 0.5);
        pill.RenderTransform = new TransformGroup { Children = { zoom, slide } };
        pill.Effect = new DropShadowEffect { BlurRadius = 20, ShadowDepth = 4, Direction = 270, Opacity = 0.35 };
        pill.Opacity = 0;
        Content = new Grid { Children = { pill } };
        timer.Tick += (_, _) => Dismiss();
        Dispatcher.UnhandledException += (_, e) => { Log.Write(e.Exception); e.Handled = true; };
    }

    public void Offer(string name, string from, int index, int of, Rect near, Caret? caret = null)
    {
        if (caret is not null) { Leave(); ghost.Suggest(caret, " → " + name, from + (of > 1 ? $"  ↓ {index + 1}/{of}" : "")); return; }
        ghost.Dismiss();
        bool swap = pillShown && keys.Visibility == Visibility.Visible;
        Fill(keysOn: true, waiting: false, name, from, of > 1 ? $"↓ {index + 1}/{of}" : "");
        foreach (var cap in caps) Light(cap, false);
        Appear(near, swap);
        if (swap) { Run(content, OpacityProperty, 0, 1, 160); Run(contentSlide, TranslateTransform.YProperty, 7, 0, 200); }
    }

    public void Suggest(string text, Rect near, Caret? caret = null)
    {
        if (caret is not null) { Leave(); ghost.Suggest(caret, text, "", "↵ send"); return; }
        ghost.Dismiss();
        text = text.Trim();
        bool stay = pillShown;
        Fill(keysOn: true, waiting: false, text, "↵ send", "");
        title.FontWeight = FontWeights.Normal; title.TextWrapping = TextWrapping.Wrap; title.MaxWidth = 500; title.MaxHeight = 96;
        foreach (var cap in caps) Light(cap, false);
        Appear(near, stay);
        if (stay) { Run(content, OpacityProperty, 0, 1, 180); Run(contentSlide, TranslateTransform.YProperty, 7, 0, 220); }
    }

    public void Held() { ghost.Held(); if (pillShown) Light(caps[0], true); }

    public void Cover(Caret caret, string whole) => ghost.Accepted(caret, whole);
    public void Finish() => ghost.Finish();

    public void Accepted()
    {
        ghost.Held(both: true);
        if (!pillShown) return;
        foreach (var cap in caps) Light(cap, true);
        Leave(rise: -10, milliseconds: 220, delay: 90);
    }

    public void Writing(Rect near, Caret? caret = null)
    {
        if (caret is not null) { Leave(); ghost.Wait(caret); return; }
        ghost.Dismiss();
        Fill(keysOn: false, waiting: true, "Claude is writing", "", "");
        Appear(near, false);
        for (int i = 0; i < dots.Length && Moves; i++)
        {
            var begin = TimeSpan.FromMilliseconds(i * 140);
            var ease = new SineEase { EasingMode = EasingMode.EaseInOut };
            dots[i].BeginAnimation(OpacityProperty, new DoubleAnimation(0.35, 1, TimeSpan.FromMilliseconds(420)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, BeginTime = begin, EasingFunction = ease });
            dots[i].RenderTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(1.5, -2.5, TimeSpan.FromMilliseconds(420)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, BeginTime = begin, EasingFunction = ease });
        }
    }

    public void Say(string text, Rect near, int milliseconds)
    {
        Fill(keysOn: false, waiting: false, text, "", "");
        ghost.Dismiss();
        Appear(near, pillShown);
        if (Moves)
        {
            var shake = new DoubleAnimationUsingKeyFrames();
            foreach (var (x, ms) in new[] { (0, 0), (-5, 50), (5, 110), (-3, 170), (2, 225), (0, 280) }) shake.KeyFrames.Add(new EasingDoubleKeyFrame(x, TimeSpan.FromMilliseconds(ms), new SineEase()));
            slide.BeginAnimation(TranslateTransform.XProperty, shake);
        }
        timer.Interval = TimeSpan.FromMilliseconds(milliseconds);
        timer.Start();
    }

    public void Dismiss() { ghost.Dismiss(); Leave(); }
    void Leave() { if (pillShown) Leave(rise: 5, milliseconds: 130, delay: 0); }

    void Fill(bool keysOn, bool waiting, string name, string from, string number)
    {
        timer.Stop();
        title.FontWeight = FontWeights.SemiBold; title.TextWrapping = TextWrapping.NoWrap; title.MaxWidth = 460; title.MaxHeight = double.PositiveInfinity;
        content.BeginAnimation(OpacityProperty, null); contentSlide.BeginAnimation(TranslateTransform.YProperty, null);
        bool light = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 0) is 1;
        ink = light ? Color.FromRgb(28, 28, 32) : Color.FromRgb(244, 244, 247);
        capColor = light ? Color.FromRgb(238, 238, 242) : Color.FromRgb(58, 58, 66);
        pill.Background = new SolidColorBrush(light ? Color.FromArgb(250, 255, 255, 255) : Color.FromArgb(248, 30, 30, 35));
        pill.BorderBrush = new SolidColorBrush(light ? Color.FromArgb(28, 0, 0, 0) : Color.FromArgb(38, 255, 255, 255));
        title.Foreground = new SolidColorBrush(ink);
        detail.Foreground = count.Foreground = new SolidColorBrush(Color.FromArgb(150, ink.R, ink.G, ink.B));
        (title.Text, detail.Text, count.Text) = (name, from, number);
        detail.Visibility = from.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        count.Visibility = number.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        keys.Visibility = keysOn ? Visibility.Visible : Visibility.Collapsed;
        wait.Visibility = waiting ? Visibility.Visible : Visibility.Collapsed;
        StopDots();
    }
    void StopDots() { foreach (var d in dots) { d.BeginAnimation(OpacityProperty, null); d.RenderTransform.BeginAnimation(TranslateTransform.YProperty, null); } }

    void Light(Border cap, bool on)
    {
        var fill = new SolidColorBrush(cap.Background is SolidColorBrush b ? b.Color : capColor);
        cap.Background = fill;
        cap.BorderBrush = new SolidColorBrush(Color.FromArgb(40, ink.R, ink.G, ink.B));
        ((TextBlock)cap.Child).Foreground = new SolidColorBrush(on ? Color.FromRgb(35, 25, 5) : ink);
        var target = on ? Accent : capColor;
        if (Moves) fill.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(target, TimeSpan.FromMilliseconds(90))); else fill.Color = target;
        foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) Run((ScaleTransform)cap.RenderTransform, p, on ? 1 : 0.94, on ? 0.94 : 1, 110);
    }

    void Appear(Rect near, bool stay)
    {
        turn++;
        Place(near);
        if (!IsVisible) Show();
        bool was = pillShown;
        pillShown = true;
        if (stay && was) { Run(pill, OpacityProperty, null, 1, 80); return; }
        slide.BeginAnimation(TranslateTransform.XProperty, null);
        Run(pill, OpacityProperty, null, 1, 150);
        Run(slide, TranslateTransform.YProperty, 10, 0, 260);
        foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) Run(zoom, p, 0.96, 1, 260);
    }

    void Leave(double rise, int milliseconds, int delay)
    {
        pillShown = false;
        timer.Stop();
        int mine = ++turn;
        Run(slide, TranslateTransform.YProperty, null, rise, milliseconds, delay);
        Run(pill, OpacityProperty, null, 0, milliseconds, delay, () => { if (mine == turn) { StopDots(); Hide(); } });
    }

    static void Run(IAnimatable on, DependencyProperty property, double? from, double to, int milliseconds, int delay = 0, Action? then = null)
    {
        var a = new DoubleAnimation { From = from, To = to, Duration = TimeSpan.FromMilliseconds(Moves ? milliseconds : 1), BeginTime = TimeSpan.FromMilliseconds(Moves ? delay : 0), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        if (then is not null) a.Completed += (_, _) => then();
        on.BeginAnimation(property, a);
    }

    void Place(Rect near)
    {
        if (near.IsEmpty || !double.IsFinite(near.Width + near.X + near.Y + near.Height)) { var c = System.Windows.Forms.Cursor.Position; near = new(c.X, c.Y, 0, 0); }
        var area = System.Windows.Forms.Screen.FromRectangle(new((int)near.X, (int)near.Y, (int)near.Width, (int)near.Height)).WorkingArea;
        double scale = Layered.Scale(area.X + area.Width / 2, area.Y + area.Height / 2);
        pill.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
        double width = (pill.DesiredSize.Width - 2 * Room) * scale, height = (pill.DesiredSize.Height - 2 * Room) * scale;
        double x = Math.Clamp(near.X, area.Left, Math.Max(area.Left, area.Right - width));
        bool above = near.Y - (Gap * scale) - height >= area.Top;
        double bottom = above ? near.Y - Gap * scale : Math.Min(near.Bottom + Gap * scale + height, area.Bottom);
        pill.VerticalAlignment = VerticalAlignment.Bottom;
        Layered.Put(this, x - Room * scale, bottom + (Room - High) * scale, Wide * scale, High * scale);
    }
}
