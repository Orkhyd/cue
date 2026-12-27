using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Cue.Core;

namespace Cue.App;

sealed class Assistant : IDisposable
{
    const int Pause = 450;
    sealed record Pending(nint Window, string Draft, List<Hit> Hits, System.Windows.Rect Bounds, Caret? Caret, int Index = 0, string? Reply = null) { public Stored Item => Hits[Index].Item; }

    readonly Store store; readonly Settings settings; readonly ScreenReader screen; readonly Overlay overlay;
    readonly KeyGate gate = new();
    readonly BlockingCollection<Action> work = [];
    readonly System.Threading.Timer pause, hold;
    readonly Native.HookProc keyProc, mouseProc;
    nint keyHook, mouseHook;
    long typed;
    Pending? pending;
    readonly WriteReply write;
    CancellationTokenSource? writing;
    (nint Window, string Draft) asked;
    readonly List<string> unwanted = [];

    public delegate Task<string> WriteReply(Settings settings, bool agent, string app, string title, string conversation, string draft, IReadOnlyList<string> unwanted, CancellationToken stop);

    public Assistant(Store store, Settings settings, ScreenReader screen, Overlay overlay, WriteReply? write = null)
    {
        this.write = write ?? Replies.Write;
        (this.store, this.settings, this.screen, this.overlay) = (store, settings, screen, overlay);
        (keyProc, mouseProc) = (OnKey, OnMouse);
        pause = new(_ => Do(LookForReference));
        hold = new(_ => { if (gate.Expired(Environment.TickCount64)) { Hide(); Native.Press(KeyGate.Tab, Native.OwnKeys); } });
        new Thread(() => { foreach (var a in work.GetConsumingEnumerable()) try { a(); } catch (Exception e) { Log.Write(e); } }) { IsBackground = true, Name = "assistant" }.Start();
        var ready = new ManualResetEventSlim();
        Exception? failed = null;
        new Thread(() =>
        {
            keyHook = Native.SetWindowsHookExW(13, keyProc, Native.GetModuleHandleW(null), 0);
            if (keyHook == 0) failed = new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            mouseHook = Native.SetWindowsHookExW(14, mouseProc, Native.GetModuleHandleW(null), 0);
            ready.Set();
            Application.Run();
        })
        { IsBackground = true, Name = "keys", Priority = ThreadPriority.AboveNormal }.Start();
        ready.Wait();
        if (failed is not null) throw failed;
    }

    public bool Offering => gate.Offer;
    void Do(Action a) { if (!work.IsAddingCompleted) work.Add(a); }
    void Ui(Action a) { overlay.Dispatcher.BeginInvoke(a); }
    void Hide() => Ui(overlay.Dismiss);

    nint OnMouse(int code, nint message, nint data)
    {
        if (code >= 0 && message is 0x0201 or 0x0204 or 0x0207) { gate.MouseDown(); Drop(); Withdraw(); }
        return Native.CallNextHookEx(mouseHook, code, message, data);
    }

    void Drop()
    {
        if (Interlocked.Exchange(ref writing, null) is not { } w) return;
        gate.Busy = false;
        _ = w.CancelAsync();
        Hide();
    }

    void Withdraw() { if (gate.Offer && !gate.Holding) { gate.Offer = false; Hide(); } }

    unsafe nint OnKey(int code, nint message, nint data)
    {
        if (code < 0) return Native.CallNextHookEx(keyHook, code, message, data);
        var k = (Native.KeyboardHook*)data;
        if (k->Extra == Native.OwnKeys || settings.Paused) return Native.CallNextHookEx(keyHook, code, message, data);
        bool down = message is 0x0100 or 0x0104;
        int vk = (int)k->Vk;
        var action = gate.Key(vk, down, Native.Modifiers(), Environment.TickCount64);
        switch (action)
        {
            case KeyAction.Swallow:
                if (gate.Holding && down) { hold.Change(KeyGate.DoubleMs + 20, Timeout.Infinite); Ui(overlay.Held); }
                return 1;
            case KeyAction.Accept: Ui(overlay.Accepted); Do(() => Insert(send: false)); return 1;
            case KeyAction.AcceptAndSend: Ui(overlay.Accepted); Do(() => Insert(send: true)); return 1;
            case KeyAction.Next: Do(() => Choose(1)); return 1;
            case KeyAction.Previous: Do(() => Choose(-1)); return 1;
            case KeyAction.Dismiss: Drop(); Hide(); return 1;
            case KeyAction.ReplayTabThenKey:
                Hide(); Touched();
                Native.Press(KeyGate.Tab, Native.OwnKeys); Native.Press(vk, Native.OwnKeys, up: false);
                return 1;
            case KeyAction.Reply: Do(Reply); break;
            default:
                bool modifier = vk is >= 0xA0 and <= 0xA5 or 0x10 or 0x11 or 0x12 or 0x5B or 0x5C;
                if (down && !modifier) { Drop(); Withdraw(); Touched(); }
                break;
        }
        return Native.CallNextHookEx(keyHook, code, message, data);
    }

    void Touched() { Interlocked.Exchange(ref typed, Environment.TickCount64); pause.Change(Pause, Timeout.Infinite); }

    void LookForReference()
    {
        if (gate.Busy || gate.Offer) return;
        var at = Interlocked.Read(ref typed);
        if (screen.Focused() is not { } f || screen.Draft(f) is not { Length: > 0 } draft) return;
        var hits = Search.Offers(store, draft, settings, DateTimeOffset.Now);
        if (hits.Count == 0) return;
        if (Interlocked.Read(ref typed) != at || Native.GetForegroundWindow() != f.Window) return;
        var caret = screen.Caret(f);
        if (Interlocked.Read(ref typed) != at) return;
        pending = new(f.Window, draft, hits, f.Bounds, caret);
        gate.Choices = hits.Count;
        gate.Completion = false;
        gate.Offer = true;
        ShowOffer(pending);
    }

    void Choose(int step)
    {
        if (pending is not { Reply: null } p || !gate.Offer) return;
        pending = p with { Index = (p.Index + step + p.Hits.Count) % p.Hits.Count };
        ShowOffer(pending);
    }

    void ShowOffer(Pending p)
    {
        bool prompt = p.Item.Kind == "prompt";
        var name = Search.OneLine(prompt ? p.Item.Text : p.Item.Title is { Length: > 0 } t ? t : p.Item.Url);
        var from = prompt ? p.Item.App : new Uri(p.Item.Url).Host;
        Ui(() => { if (gate.Offer) overlay.Offer(name, from.StartsWith("www.") ? from[4..] : from, p.Index, p.Hits.Count, p.Bounds, p.Caret); });
    }

    void Insert(bool send)
    {
        try
        {
            if (pending is not { } p) return;
            pending = null;
            if (p.Reply is not null) unwanted.Clear();
            var addition = p.Reply ?? Search.Insertion(p.Item);
            if (screen.Focused() is not { } box || box.Window != p.Window || Typed(box) != p.Draft)
            {
                if (p.Reply is not null) Ui(() => overlay.Say("Not added: the text box changed.", p.Bounds, 2500));
                return;
            }
            if (p.Caret is { } at) { overlay.Dispatcher.Invoke(() => overlay.Cover(at, addition)); overlay.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background); }
            if (!Native.Type(addition, Native.OwnKeys, () => Native.GetForegroundWindow() == p.Window)) return;
            bool all = Arrived(p.Window, p.Draft + addition);
            if (all) Thread.Sleep(40);
            if (!send || Native.GetForegroundWindow() != p.Window) return;
            if (!all) { Ui(() => overlay.Say("Added, not sent. Press Enter to send.", box.Bounds, 3000)); return; }
            if (box.Terminal) Thread.Sleep(250);
            if (Native.GetForegroundWindow() == p.Window) Native.Press(KeyGate.Enter, Native.OwnKeys);
        }
        finally { Ui(overlay.Finish); }
    }

    bool Arrived(nint window, string whole)
    {
        static string Bare(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));
        var want = Bare(whole);
        for (var clock = System.Diagnostics.Stopwatch.StartNew(); clock.ElapsedMilliseconds < 2500; Thread.Sleep(15))
        {
            if (Native.GetForegroundWindow() != window) return false;
            if (screen.Focused() is { } now && now.Window == window && Typed(now) is { } text && Bare(text) == want) return true;
        }
        return false;
    }

    string? Typed(Focus f) => f.Terminal ? screen.Draft(f) : f.Editable ? f.Text : null;

    void Reply()
    {
        if (!settings.Replies || gate.Busy || screen.Focused() is not { } f) return;
        void Refuse(string why) => Ui(() => overlay.Say(why, f.Bounds, 3000));
        bool browser = screen.IsBrowser(f.App), agent = screen.IsAgent(f);
        var typed = Typed(f);
        if (typed is null) { if (agent || browser) Refuse(f.Terminal ? "Start Claude Code or Codex here first: Cue leaves a plain shell alone." : "Click in a text box first."); return; }
        if (!agent && !browser && !Settings.Named(settings.ChatApps, f.App)) { Refuse($"{f.App} is not in ChatApps or AgentApps in the settings."); return; }
        if (browser && (f.Page is null || screen.Private(f.Window) || Privacy.CleanUrl(f.Url, settings) is null)) { Refuse("Not on this page: it is private or excluded."); return; }
        var text = f.Terminal ? f.Text : screen.Read(f.Window, 40000)?.Text ?? (agent ? f.Text : null);
        if (text is null) { Refuse($"The text of {f.App} cannot be read."); return; }
        const int most = 12000;
        if (text.Length > most) text = agent || !browser ? text[^most..] : text[..most];
        gate.Offer = false;
        pending = null;
        if (asked != (f.Window, typed)) { asked = (f.Window, typed); unwanted.Clear(); }
        string[] before = [.. unwanted.TakeLast(5)];
        var title = Native.Title(f.Window);
        var caret = screen.Caret(f);
        var mine = new CancellationTokenSource();
        Interlocked.Exchange(ref writing, mine);
        gate.Busy = true;
        Ui(() => { if (Volatile.Read(ref writing) == mine) overlay.Writing(f.Bounds, caret); });
        _ = Task.Run(async () =>
        {
            string? answer = null, problem = null;
            try { answer = await write(settings, agent, f.App, title, text, typed, before, mine.Token); }
            catch (Exception) when (mine.IsCancellationRequested) { return; }
            catch (InvalidOperationException e) { Log.Write(e); problem = e.Message; }
            catch (Exception e) { Log.Write(e); problem = "It failed. See errors.log."; }
            if (string.IsNullOrWhiteSpace(answer)) problem ??= "Claude had nothing to add.";
            Do(() =>
            {
                if (Volatile.Read(ref writing) != mine) return;
                if (problem is not null) { if (Finish(mine)) Ui(() => overlay.Say(problem, f.Bounds, 5000)); return; }
                if (screen.Focused() is not { } now || now.Window != f.Window || Typed(now) != typed) { if (Finish(mine)) Hide(); return; }
                unwanted.Add(answer!);
                pending = new(f.Window, typed, [], f.Bounds, caret, Reply: answer);
                gate.Choices = 1;
                gate.Completion = true;
                if (!Finish(mine)) return;
                Ui(() => { if (gate.Offer) overlay.Suggest(answer!, f.Bounds, caret); });
            });

            bool Finish(CancellationTokenSource w)
            {
                if (problem is null && pending?.Reply is not null) gate.Offer = true;
                if (Interlocked.CompareExchange(ref writing, null, w) != w) { gate.Offer = false; return false; }
                gate.Busy = false;
                return true;
            }
        });
    }

    public void Dispose()
    {
        if (keyHook != 0) Native.UnhookWindowsHookEx(keyHook);
        if (mouseHook != 0) Native.UnhookWindowsHookEx(mouseHook);
        pause.Dispose(); hold.Dispose(); work.CompleteAdding();
    }
}
