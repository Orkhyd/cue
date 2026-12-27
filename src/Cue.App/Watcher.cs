using Cue.Core;

namespace Cue.App;

sealed class Watcher(Store store, Settings settings, ScreenReader screen)
{
    const int Dwell = 3, Again = 60;

    public void Start() => new Thread(Loop) { IsBackground = true, Name = "watcher" }.Start();

    void Loop()
    {
        (nint, string) front = default;
        DateTime since = default, kept = default, imported = default;
        while (true)
        {
            Thread.Sleep(1000);
            try
            {
                if (settings.Paused) continue;
                var now = DateTime.UtcNow;
                if (now - imported > TimeSpan.FromMinutes(10)) { imported = now; Importers.Run(store, settings); }
                var window = Native.GetForegroundWindow();
                if (window == 0 || Native.Idle() > TimeSpan.FromMinutes(2)) continue;
                var title = Native.Title(window);
                if (front != (window, title)) { front = (window, title); since = now; kept = default; continue; }
                if ((now - since).TotalSeconds < Dwell || (now - kept).TotalSeconds < Again) continue;
                kept = now;
                if (Capture(window, title) is { } item && Native.Title(window) == title) store.Add(item);
            }
            catch (Exception e) { Log.Write(e); }
        }
    }

    public Item? Capture(nint window, string title)
    {
        var app = Native.App(window);
        if (app.Length == 0 || title.Length == 0 || app == "Cue.App" || Settings.Named(settings.ExcludedApps, app)) return null;
        var at = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (screen.IsBrowser(app))
        {
            if (screen.Private(window)) return null;
            return screen.Read(window, 8000) is { Url.Length: > 0 } p ? new("web", app, title, p.Url, settings.CapturePageText ? p.Text : "", at) : null;
        }
        var text = settings.CapturePageText && Settings.Named(settings.ChatApps, app) ? screen.Read(window, 8000)?.Text ?? "" : "";
        return new("app", app, title, "", text, at);
    }
}

static class Log
{
    static readonly Lock gate = new();
    public static void Write(Exception e)
    {
        try
        {
            lock (gate)
            {
                var file = Path.Combine(Settings.Home, "errors.log");
                if (File.Exists(file) && new FileInfo(file).Length > 1_000_000) File.Delete(file);
                File.AppendAllText(file, $"{DateTime.Now:s} {e.GetType().Name}\n{e.StackTrace}\n");
            }
        }
        catch (IOException) { }
    }
}
