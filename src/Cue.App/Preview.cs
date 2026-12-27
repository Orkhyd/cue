using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Cue.App;

static class Preview
{
    public static int Run(string folder)
    {
        Directory.CreateDirectory(folder);
        var overlay = new Overlay(new Cue.Core.Settings().SuggestionSize);
        var area = System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea;
        var near = new Rect(area.Right - 1, area.Bottom - 1, 1, 1);
        void Wait(int ms) { var f = new DispatcherFrame(); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) }; t.Tick += (_, _) => { t.Stop(); f.Continue = false; }; t.Start(); Dispatcher.PushFrame(f); }
        bool took = false;
        var watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
        watch.Tick += (_, _) => took |= Native.App(Native.GetForegroundWindow()) == "Cue.App";
        watch.Start();
        void Shot(string name)
        {
            var target = new RenderTargetBitmap(1290, (int)(Overlay.High * 1.5), 144, 144, PixelFormats.Pbgra32);
            var back = new DrawingVisual();
            using (var d = back.RenderOpen()) d.DrawRectangle(new SolidColorBrush(Color.FromRgb(120, 128, 140)), null, new(0, 0, 860, Overlay.High));
            target.Render(back); target.Render((Visual)overlay.Content);
            var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(target));
            using var file = File.Create(Path.Combine(folder, name + ".png")); png.Save(file);
        }
        overlay.Offer("LucasDuys/athren-recall", "github.com", 0, 3, near);
        Wait(40); Shot("1-in-a"); Wait(50); Shot("1-in-b"); Wait(400); Shot("2-offer");
        overlay.Offer("A much longer page title that has to be cut off because nobody wants a label across the screen", "blog.example.com", 1, 3, near); Wait(400); Shot("3-next");
        overlay.Held(); Wait(200); Shot("4-held");
        overlay.Accepted(); Wait(110); Shot("5-accepted"); Wait(500);
        bool gone = !overlay.IsVisible;
        overlay.Writing(near); Wait(600); Shot("6-writing");
        overlay.Suggest("run the tests and tell me if anything breaks", near); Wait(400); Shot("7-suggest");
        overlay.Suggest("check whether the export still works in the old browser, and if it does not, list what has to change before we ship it on Monday. Keep the current button where it is, and add a test for the empty file.", near); Wait(400); Shot("8-suggest-long");
        overlay.Say("Not added: the text box changed.", near, 600); Wait(300); Shot("9-message"); Wait(900);
        bool goneAgain = !overlay.IsVisible;
        var numbers = Path.Combine(folder, "ghost.txt");
        if (File.Exists(numbers))
        {
            var n = File.ReadAllText(numbers).Split(',').Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            double by = area.Bottom - 2, s = Layered.Scale(area.X + 9, area.Bottom - 9);
            Caret At(double x, double top, string sample, double wide) => new(new(area.X, by, n[0] * s, n[1] * s), area.X + x * s, by + top * s, n[4] * s,
                new("Inter", Lettering.Fit(sample, wide * s, Lettering.Face("Inter", 400, false)), 400, false, n.Length > 6 ? n[6] * s : 0, Color.FromRgb(250, 250, 250)), Color.FromRgb(51, 47, 61));
            void Picture(string name)
            {
                var root = (FrameworkElement)overlay.Inline.Content;
                var target = new RenderTargetBitmap((int)n[0], (int)Math.Ceiling(root.ActualHeight), 96, 96, PixelFormats.Pbgra32); target.Render(root);
                var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(target));
                using var file = File.Create(Path.Combine(folder, name + ".png")); png.Save(file);
            }
            var line = At(n[2], n[3], "ok now can you", n[5]);
            overlay.Writing(near, line); Wait(500); Picture("g1-wait");
            overlay.Suggest(" run the tests and tell me if anything breaks", near, line); Wait(120); Picture("g2-coming"); Wait(500); Picture("g3-short");
            overlay.Suggest(" check whether the export still works in the old browser, and if it does not, list what has to change before we ship it.", near, line); Wait(600); Picture("g4-long");
            File.WriteAllText(Path.Combine(folder, "top.txt"), ((overlay.Inline.Top * s - by) / s).ToString(System.Globalization.CultureInfo.InvariantCulture));
            overlay.Suggest(" " + string.Join(' ', Enumerable.Repeat("a very long answer that goes on", 40)), near, line); Wait(600); Picture("g8-cut");
            overlay.Offer("LucasDuys/athren-recall: Mention something you saw", "github.com", 0, 3, near, line); Wait(600); Picture("g5-link");
            overlay.Held(); Wait(200); Picture("g6-held"); overlay.Accepted();
            overlay.Cover(line, " → LucasDuys/athren-recall: Mention something you saw and press Tab twice: https://github.com/LucasDuys/athren-recall "); Wait(30); Picture("g7-accepted"); Wait(1200); Picture("g9-still");
            goneAgain &= overlay.Shown;
            overlay.Finish();
            goneAgain &= !overlay.Shown && !overlay.Inline.IsVisible;
        }
        overlay.Offer("One", "", 0, 1, near); Wait(300); overlay.Dismiss(); Wait(40); overlay.Offer("Two", "", 0, 1, near); Wait(500);
        File.WriteAllLines(Path.Combine(folder, "report.txt"), [$"hidden after accept: {gone}", $"hidden after message: {goneAgain}", $"stays when offered again: {overlay.IsVisible && overlay.Shown}", $"never took the front: {!took}"]);
        overlay.Close();
        return 0;
    }
}
