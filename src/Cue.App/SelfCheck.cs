using System.Drawing;
using System.Windows.Forms;
using Cue.Core;

namespace Cue.App;

static class SelfCheck
{
    public static int Run(string report)
    {
        var home = Directory.CreateTempSubdirectory("cue-check").FullName;
        Environment.SetEnvironmentVariable("CUE_HOME", home);
        var lines = new List<string>(); int failed = 0, asked = 0, escapes = 0;
        void Check(string what, bool ok, string detail = "") { lines.Add($"{(ok ? "ok  " : "FAIL")} {what}{(ok || detail.Length == 0 ? "" : " | " + detail)}"); if (!ok) failed++; }

        var settings = new Settings { AgentApps = ["Cue.App"] };
        using (var store = new Store(settings))
        {
            store.Add(new("web", "zen", "Ana on X: flying keys", "https://x.com/ana/status/1", "", DateTimeOffset.UtcNow.AddHours(-1).ToUnixTimeMilliseconds()));
            var overlay = new Overlay();
            using var assistant = new Assistant(store, settings, new ScreenReader(settings), overlay, async (_, _, _, _, _, draft, unwanted, stop) =>
            {
                Interlocked.Increment(ref asked);
                await Task.Delay(400, stop);
                return $" answer {unwanted.Count + 1}";
            });
            using var form = new Form { Text = "Cue self-check", Size = new(700, 200), StartPosition = FormStartPosition.CenterScreen, TopMost = true };
            var box = new TextBox { Multiline = true, AcceptsTab = true, Dock = DockStyle.Fill, Font = new Font("Segoe UI", 12) };
            box.KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) escapes++; };
            box.KeyUp += (_, e) => { if (e.KeyCode == Keys.Escape) escapes++; };
            form.Controls.Add(box);
            form.Shown += (_, _) =>
            {
                form.Activate(); box.Focus();
                var window = form.Handle;
                new Thread(() =>
                {
                    string Text() => form.Invoke(() => box.Text);
                    bool Front() => Native.GetForegroundWindow() == window;
                    bool Wait(Func<bool> done, int ms) { for (int t = 0; t < ms; t += 25) { if (done()) return true; Thread.Sleep(25); } return done(); }
                    void Tab() { if (Front()) Native.Press(KeyGate.Tab, 0); else lines.Add($"     another window took the front: {Native.App(Native.GetForegroundWindow())}"); }
                    void Prompt(string s) { form.Invoke(() => { box.Clear(); box.Focus(); }); Native.Type(s, 0, Front); }
                    const string Draft = "make it move like that tweet i saw about flying keys";
                    try
                    {
                        Check("window is in front", Wait(Front, 1500));
                        if (Front())
                        {
                            Prompt(Draft);
                            Check("offer appears", Wait(() => assistant.Offering && form.Invoke(() => overlay.Shown), 4000), Text());
                            Check("overlay leaves the keyboard alone", Front());
                            Tab(); Thread.Sleep(80); Tab();
                            var want = Draft + " → Ana on X: flying keys: https://x.com/ana/status/1 ";
                            Check("Tab Tab adds the link", Wait(() => Text() == want, 3000), Text());
                            Check("overlay is gone", Wait(() => !form.Invoke(() => overlay.Shown), 500));

                            Prompt(Draft); Wait(() => assistant.Offering, 4000);
                            Tab();
                            Check("a single Tab reaches the app", Wait(() => Text() == Draft + "\t", 1500), Text());

                            Prompt(Draft); Wait(() => assistant.Offering, 4000);
                            Tab(); Thread.Sleep(50); if (Front()) Native.Press(0x31, 0);
                            Check("Tab then a key keeps their order", Wait(() => Text().StartsWith(Draft + "\t") && Text().Length == Draft.Length + 2, 1500), Text());

                            Prompt("fix the failing test"); Thread.Sleep(1200);
                            Check("no offer without a reference", !assistant.Offering);
                            Tab();
                            Check("Tab is untouched without an offer", Wait(() => Text().EndsWith('\t'), 800), Text());

                            bool slow = true, seen = false;
                            void Slow(object? _, EventArgs __) { if (!slow) return; Thread.Sleep(8); if (box.Text.Length > Draft.Length + 1 && box.Text != want && !overlay.Shown) seen = true; }
                            box.TextChanged += Slow;
                            slow = false; Prompt(Draft); Wait(() => assistant.Offering, 4000); slow = true; Tab(); Thread.Sleep(80); Tab();
                            Check("a slow app never shows half of it", Wait(() => Text() == want, 5000) && !seen, Text());
                            Check("and the cover goes when it is done", Wait(() => !form.Invoke(() => overlay.Shown), 1500));
                            slow = false; box.TextChanged -= Slow;

                            void Ctrl() { if (Front()) Native.Press(KeyGate.RightCtrl, 0); }
                            void Esc() { if (Front()) Native.Press(KeyGate.Esc, 0); }
                            bool Label() => form.Invoke(() => overlay.Shown);
                            const string Start = "ok now can you";
                            Prompt(Start); Thread.Sleep(600); Ctrl();
                            Check("right Ctrl shows a completion", Wait(() => assistant.Offering, 3000));
                            Check("and types nothing", Text() == Start, Text());
                            Ctrl(); Wait(() => !assistant.Offering, 500);
                            Check("right Ctrl again asks for another", Wait(() => assistant.Offering, 3000) && asked == 2, $"asked {asked}");
                            Tab(); Thread.Sleep(80); Tab();
                            Check("Tab Tab adds that one", Wait(() => Text() == Start + " answer 2", 2000), Text());

                            Prompt(Start); Thread.Sleep(600); Ctrl(); Wait(() => assistant.Offering, 3000);
                            Esc(); Thread.Sleep(300);
                            Check("Esc drops it, and the app sees no Esc", !assistant.Offering && !Label() && Text() == Start && escapes == 0, $"{Text()} esc {escapes}");
                            Ctrl(); Wait(() => assistant.Offering, 3000); Native.Type("x", 0, Front); Thread.Sleep(300);
                            Check("typing drops it", !assistant.Offering && !Label() && Text() == Start + "x", Text());

                            Prompt(Start); Thread.Sleep(600); Ctrl(); Thread.Sleep(150); Esc(); Thread.Sleep(900);
                            Check("Esc while writing stops it", !assistant.Offering && !Label() && Text() == Start && escapes == 0, $"{Text()} esc {escapes}");
                            Ctrl(); Thread.Sleep(150); Native.Type("y", 0, Front); Thread.Sleep(900);
                            Check("typing while writing stops it", !assistant.Offering && !Label() && Text() == Start + "y", Text());
                            Prompt(Start); Thread.Sleep(600); Ctrl(); Wait(() => assistant.Offering, 3000);
                            if (Front()) Native.Press(KeyGate.Enter, 0);
                            Check("Enter adds it, then presses Enter once", Wait(() => Text() == Start + " answer 1\r\n", 3000), Text());
                            Prompt(Draft); Wait(() => assistant.Offering, 4000); if (Front()) Native.Press(KeyGate.Enter, 0); Thread.Sleep(500);
                            Check("Enter on a link sends only what was typed", Text() == Draft + "\r\n", Text());
                            Prompt(Draft); Wait(() => assistant.Offering, 4000); Tab(); Thread.Sleep(80); Tab();
                            Check("a link still works after that", Wait(() => Text() == want, 3000), Text());
                        }
                    }
                    catch (Exception e) { Check("run", false, e.ToString()); }
                    form.Invoke(form.Close);
                })
                { IsBackground = true }.Start();
            };
            Application.Run(form);
        }
        Directory.Delete(home, true);
        File.WriteAllLines(report, lines);
        return failed == 0 ? 0 : 1;
    }

    public static int Probe(string report)
    {
        var settings = new Settings(); var screen = new ScreenReader(settings);
        var lines = new List<string>();
        var t = new Thread(() =>
        {
            foreach (var p in System.Diagnostics.Process.GetProcesses().Where(p => p.MainWindowHandle != 0))
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                bool browser = screen.IsBrowser(p.ProcessName);
                var page = screen.Read(p.MainWindowHandle, 8000);
                try
                {
                    var boxes = System.Windows.Automation.AutomationElement.FromHandle(p.MainWindowHandle).FindAll(System.Windows.Automation.TreeScope.Descendants,
                        new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.ControlTypeProperty, System.Windows.Automation.ControlType.Edit));
                    foreach (System.Windows.Automation.AutomationElement b in boxes)
                    {
                        var c = System.Diagnostics.Stopwatch.StartNew(); var at = screen.Caret(p.MainWindowHandle, b);
                        lines.Add($"    box {b.Current.BoundingRectangle}: {(at is null ? "uses the label: " + screen.Why : $"x={at.X:0} top={at.Top:0} height={at.Height:0} back={at.Back} {at.Look}")} ms={c.ElapsedMilliseconds}");
                    }
                }
                catch (Exception e) { lines.Add("    boxes: " + e.GetType().Name); }
                lines.Add($"{p.ProcessName} pid={p.Id} browser={browser} private={(browser ? screen.Private(p.MainWindowHandle) : "-")} url={page?.Url.Length > 0} text={page?.Text.Length ?? -1} ms={clock.ElapsedMilliseconds}");
            }
        });
        t.Start(); t.Join();
        File.WriteAllLines(report, lines);
        return 0;
    }
}
