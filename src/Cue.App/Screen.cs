using System.Windows.Automation;
using System.Windows.Automation.Text;
using System.Runtime.InteropServices;
using Cue.Core;
using Rect = System.Windows.Rect;

namespace Cue.App;

sealed record Focus(nint Window, string App, string Host, string Url, bool Terminal, bool Editable, string Text, Rect Bounds, AutomationElement? Page, AutomationElement Element);
sealed record Page(string Url, string Text);

sealed class ScreenReader(Settings settings)
{
    readonly HashSet<nint> awake = [];
    readonly Dictionary<nint, bool> privateWindows = [];

    static bool Gone(Exception e) => e is ElementNotAvailableException or COMException or InvalidOperationException or TimeoutException or ArgumentException or UnauthorizedAccessException;

    void Wake(nint window) { lock (awake) if (!awake.Add(window)) return; Native.WakeAccessibility(window); }

    public Focus? Focused()
    {
        var window = Native.GetForegroundWindow();
        if (window == 0) return null;
        var app = Native.App(window);
        if (Settings.Named(settings.ExcludedApps, app)) return null;
        Wake(window);
        try
        {
            var e = AutomationElement.FocusedElement;
            if (e is null || e.Current.IsPassword) return null;
            bool terminal = Settings.Named(settings.TerminalApps, app);
            var (page, url) = terminal ? (null, "") : PageOf(e);
            var text = terminal ? Visible(e) : Read(e, 8000);
            return new(window, app, Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : "", url, terminal, Editable(e), text ?? "", e.Current.BoundingRectangle, page, e);
        }
        catch (Exception x) when (Gone(x)) { return null; }
    }

    static bool Editable(AutomationElement e)
    {
        if (e.TryGetCurrentPattern(ValuePattern.Pattern, out var v) && !((ValuePattern)v).Current.IsReadOnly) return true;
        if (e.Current.ControlType == ControlType.Edit) return true;
        return e.TryGetCurrentPattern(TextPattern.Pattern, out var t) && ((TextPattern)t).DocumentRange.GetAttributeValue(TextPattern.IsReadOnlyAttribute) is false;
    }

    static string? Read(AutomationElement e, int max)
    {
        if (e.TryGetCurrentPattern(TextPattern.Pattern, out var t)) return Clean(((TextPattern)t).DocumentRange.GetText(max));
        if (e.TryGetCurrentPattern(ValuePattern.Pattern, out var v)) { var s = ((ValuePattern)v).Current.Value; return s.Length > max ? s[..max] : s; }
        return null;
    }

    public Caret? Caret(Focus f) => f.Terminal ? null : Caret(f.Window, f.Element);

    public string Why { get; private set; } = "";
    Caret? No(string why) { Why = why; return null; }

    public Caret? Caret(nint window, AutomationElement element)
    {
        try
        {
            if (!element.TryGetCurrentPattern(TextPattern.Pattern, out var p)) return No("no text pattern");
            var pattern = (TextPattern)p;
            var all = pattern.DocumentRange;
            var selection = pattern.GetSelection();
            var box = element.Current.BoundingRectangle;
            bool empty = Text(all).Trim().Length == 0;
            if (!empty && selection.Length != 1 || box.IsEmpty || box.Width < 120) return No($"{selection.Length} selections, box {box}");
            var caret = empty ? all : selection[0];
            var after = caret.Clone(); after.MoveEndpointByRange(TextPatternRangeEndpoint.End, all, TextPatternRangeEndpoint.End);
            if (!empty && (Text(caret).Length > 0 || Text(after).Trim().Length > 0)) return No($"{Text(caret).Length} selected, {Text(after).Trim().Length} after the cursor");

            double scale = Layered.Scale(box.X + box.Width / 2, box.Y + box.Height / 2);
            var near = caret.Clone(); if (!empty) near.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -1);
            var (font, points, weight, italic, ink) = Style(empty ? all : near);
            var face = Lettering.Face(font, weight, italic);
            double x, top, height, size = 0, line = 0;
            if (empty)
            {
                size = Learned(window, element, font, points, scale);
                if ((Last(all) ?? Placeholder(element, box)) is { } r) (x, top, height) = (r.X, r.Y, r.Height);
                else (x, top, height) = (box.X, box.Y, Math.Min(box.Height, size * 1.5));
            }
            else
            {
                Rect? found = null; var before = caret.Clone();
                for (int i = 0; i < 3 && found is null; i++)
                {
                    if (before.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -1) != -1 || Text(before).Contains('\n')) return No("a new line before the cursor");
                    found = Last(before);
                    if (found is { } r && i > 0) found = r with { Width = r.Width + i * r.Height * 0.22 };
                }
                if (found is not { } last) return No("no place for the last character");
                (x, top, height) = (last.Right, last.Y, last.Height);
                for (int n = 24; n >= 4 && size == 0; n /= 2)
                {
                    var piece = caret.Clone(); piece.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -n);
                    size = Measure(piece, points, face, scale);
                }
                if (size > 0) Remember(window, font, size / points);
                else size = Learned(window, element, font, points, scale);
                var tops = all.GetBoundingRectangles().Where(r => r.Height >= 8 && Math.Abs(r.Height - height) < 3).Select(r => r.Y).Distinct().Order().ToArray();
                line = tops.Zip(tops.Skip(1), (a, b) => b - a).Where(d => d >= height * 0.9 && d < height * 2.2).DefaultIfEmpty(0).Min();
            }
            if (top < box.Y - 4 || x < box.X - 4 || x > box.Right + 4 || top > box.Bottom) return No($"outside the box: {x:0},{top:0}");
            return Native.Pixel((int)box.Right - 3, (int)(top + height / 2)) is { } back ? new(box, x, top, height, new(font, size, weight, italic, line, ink), back) : No("no colour");
        }
        catch (Exception e) when (Gone(e)) { return No(e.GetType().Name); }
    }

    static string Text(TextPatternRange r) => Clean(r.GetText(9000));
    static string Clean(string s) => s.Replace("\uFFFC", "").Replace("\uFEFF", "").Replace("\u200B", "");
    static Rect? Last(TextPatternRange r) => r.GetBoundingRectangles().Where(x => x.Height >= 8).Select(x => (Rect?)x).LastOrDefault();

    static (string Font, double Points, int Weight, bool Italic, System.Windows.Media.Color? Ink) Style(TextPatternRange r)
    {
        object Get(AutomationTextAttribute a) => r.GetAttributeValue(a);
        return (Get(TextPattern.FontNameAttribute) as string ?? "", Get(TextPattern.FontSizeAttribute) is double d and > 3 and < 200 ? d : 10.5,
            Get(TextPattern.FontWeightAttribute) is int w and >= 100 and <= 900 ? w : 400, Get(TextPattern.IsItalicAttribute) is true,
            Get(TextPattern.ForegroundColorAttribute) is int c ? System.Windows.Media.Color.FromRgb((byte)c, (byte)(c >> 8), (byte)(c >> 16)) : null);
    }

    static double Measure(TextPatternRange piece, double points, System.Windows.Media.Typeface face, double scale)
    {
        var text = Text(piece);
        if (text.Length < 4 || text != text.Trim() || text.Contains('\n')) return 0;
        var rects = piece.GetBoundingRectangles().Where(q => q.Height >= 8).ToArray();
        if (rects.Length != 1) return 0;
        var size = Lettering.Fit(text, rects[0].Width, face);
        return double.IsFinite(size) && Lettering.Likely(size / points, scale) ? size : 0;
    }

    readonly Dictionary<(nint, string), (double Ratio, long At)> ratios = [];
    void Remember(nint window, string font, double ratio) { lock (ratios) ratios[(window, font)] = (ratio, Environment.TickCount64); }

    double Learned(nint window, AutomationElement element, string font, double points, double scale)
    {
        bool have; (double Ratio, long At) known;
        lock (ratios) have = ratios.TryGetValue((window, font), out known);
        if (!have) return Learn(window, element, font, points, scale);
        if (Environment.TickCount64 - known.At > 30_000) { Remember(window, font, known.Ratio); _ = Task.Run(() => Learn(window, element, font, points, scale)); }
        return known.Ratio * points;
    }

    double Learn(nint window, AutomationElement element, string font, double points, double scale)
    {
        var found = new List<double>();
        try
        {
            AutomationElement? page = null, at = element;
            for (int i = 0; i < 80 && at is not null; i++) { if (at.Current.ControlType == ControlType.Document) page = at; at = TreeWalker.ControlViewWalker.GetParent(at); }
            if (page is not null && page.TryGetCurrentPattern(TextPattern.Pattern, out var p))
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                foreach (var visible in ((TextPattern)p).GetVisibleRanges())
                {
                    var piece = visible.Clone(); piece.ExpandToEnclosingUnit(TextUnit.Format);
                    for (int i = 0; i < 150 && found.Count < 4 && clock.ElapsedMilliseconds < 350; i++)
                    {
                        if (Text(piece) is { Length: >= 6 and < 200 } t && t == t.Trim() && !t.Contains('\n') && piece.GetAttributeValue(TextPattern.FontNameAttribute) is string name && name == font)
                        {
                            var s = Style(piece);
                            if (Measure(piece, s.Points, Lettering.Face(s.Font, s.Weight, s.Italic), scale) is > 0 and var size) found.Add(size / s.Points);
                        }
                        if (piece.Move(TextUnit.Format, 1) == 0) break;
                    }
                    if (found.Count >= 4 || clock.ElapsedMilliseconds >= 350) break;
                }
            }
        }
        catch (Exception e) when (Gone(e)) { }
        found.Sort();
        var middle = found.Count < 2 ? 96.0 / 72 * scale : found[found.Count / 2];
        Remember(window, font, middle);
        return middle * points;
    }

    static Rect? Placeholder(AutomationElement element, Rect box)
    {
        if (TreeWalker.ControlViewWalker.GetParent(element) is not { } around) return null;
        foreach (AutomationElement t in around.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text)))
        {
            var r = t.Current.BoundingRectangle;
            if (!r.IsEmpty && r.Height is >= 8 and < 60 && r.X >= box.X - 2 && r.X < box.X + 24 && r.Y >= box.Y - 2 && r.Bottom <= box.Bottom + 2) return r;
        }
        return null;
    }

    static string? Visible(AutomationElement e) => e.TryGetCurrentPattern(TextPattern.Pattern, out var t)
        ? string.Join('\n', ((TextPattern)t).GetVisibleRanges().Select((TextPatternRange r) => r.GetText(20000))) : null;

    static string Address(AutomationElement document) =>
        document.TryGetCurrentPattern(ValuePattern.Pattern, out var v) && ((ValuePattern)v).Current.Value is { } s && s.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? s : "";

    static (AutomationElement?, string) PageOf(AutomationElement e)
    {
        (AutomationElement?, string) found = (null, "");
        var at = e;
        for (int i = 0; i < 80 && at is not null; i++)
        {
            if (at.Current.ControlType == ControlType.Document && Address(at) is { Length: > 0 } url) found = (at, url);
            at = TreeWalker.ControlViewWalker.GetParent(at);
        }
        return found;
    }

    public Page? Read(nint window, int max)
    {
        Wake(window);
        try
        {
            var root = AutomationElement.FromHandle(window);
            var documents = root.FindAll(TreeScope.Descendants, new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document), new PropertyCondition(AutomationElement.IsOffscreenProperty, false)));
            AutomationElement? best = null; double area = 0;
            foreach (AutomationElement d in documents)
            {
                var r = d.Current.BoundingRectangle;
                if (r.IsEmpty || r.Width * r.Height <= area) continue;
                (best, area) = (d, r.Width * r.Height);
            }
            if (best is null) return null;
            var url = Address(best);
            if (url.Length == 0) url = PageOf(best).Item2;
            return new(url, Read(best, max) ?? "");
        }
        catch (Exception x) when (Gone(x)) { return null; }
    }

    public bool Private(nint window)
    {
        if (Privacy.IsPrivateWindow(Native.Title(window))) return true;
        lock (privateWindows) if (privateWindows.TryGetValue(window, out var known)) return known;
        bool result;
        try
        {
            var root = AutomationElement.FromHandle(window);
            result = Privacy.IsPrivateWindow(root.Current.Name);
            var queue = new Queue<AutomationElement>([root]);
            for (int n = 0; !result && n < 600 && queue.TryDequeue(out var e); n++)
                for (var c = TreeWalker.ControlViewWalker.GetFirstChild(e); c is not null; c = TreeWalker.ControlViewWalker.GetNextSibling(c))
                {
                    var type = c.Current.ControlType;
                    if (type == ControlType.Document || type == ControlType.TabItem) continue;
                    if (type == ControlType.Button && Privacy.IsPrivateWindow(c.Current.Name)) { result = true; break; }
                    queue.Enqueue(c);
                }
        }
        catch (Exception x) when (Gone(x)) { return true; }
        lock (privateWindows) privateWindows[window] = result;
        return result;
    }

    public bool IsBrowser(string app) => Settings.Named(settings.BrowserApps, app);
    public bool IsAgent(Focus f) => f.Terminal || (IsBrowser(f.App) ? settings.AgentHosts.Any(h => Privacy.HostIs(f.Host, h)) : Settings.Named(settings.AgentApps, f.App));
    public string? Draft(Focus f) => !IsAgent(f) ? null : f.Terminal ? PromptText.FromTerminal(f.Text) : f.Editable ? f.Text : null;
}
