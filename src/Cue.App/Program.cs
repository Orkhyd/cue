using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using Microsoft.Win32;
using Cue.Core;

namespace Cue.App;

static class Program
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    [STAThread]
    static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        if (args is ["--self-check", var report]) return SelfCheck.Run(report);
        if (args is ["--preview", var folder]) return Preview.Run(folder);
        if (args is ["--probe", var file]) return SelfCheck.Probe(file);
        one = new Mutex(true, @"Local\Cue.App", out var first);
        if (!first) return 0;
        try { Tray(); return 0; }
        catch (Exception e)
        {
            Log.Write(e);
            MessageBox.Show(e.Message, "Cue could not start", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    static void Tray()
    {
        var settings = Settings.Load();
        using var store = new Store(settings);
        Importers.ClearLeftovers();
        var overlay = new Overlay(settings.SuggestionSize);
        var screen = new ScreenReader(settings);
        using var assistant = new Assistant(store, settings, screen, overlay);
        new Watcher(store, settings, screen).Start();

        using var on = Icon("cue.ico"); using var off = Icon("cue-paused.ico");
        using var menu = new ContextMenuStrip();
        using var tray = new NotifyIcon { Text = "Cue", Visible = true, ContextMenuStrip = menu };
        void Show() { tray.Icon = settings.Paused ? off : on; tray.Text = settings.Paused ? "Cue (paused)" : "Cue"; }
        var pause = new ToolStripMenuItem("Pause") { Checked = settings.Paused };
        pause.Click += (_, _) => { settings.Paused = pause.Checked = !settings.Paused; settings.Save(); overlay.Dismiss(); Show(); };
        var start = new ToolStripMenuItem("Start with Windows") { Checked = Registry.GetValue($@"HKEY_CURRENT_USER\{RunKey}", "Cue", null) is not null };
        start.Click += (_, _) =>
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (start.Checked) key.DeleteValue("Cue", false); else key.SetValue("Cue", $"\"{Environment.ProcessPath}\"");
            start.Checked = !start.Checked;
        };
        menu.Items.AddRange([pause, start, new ToolStripSeparator(),
            new ToolStripMenuItem("Open settings", null, (_, _) => Process.Start("notepad.exe", Settings.FilePath)),
            new ToolStripMenuItem("Restart to apply settings", null, (_, _) => { one!.ReleaseMutex(); one.Dispose(); Process.Start(Environment.ProcessPath!); Application.Exit(); }),
            new ToolStripMenuItem("Forget everything…", null, (_, _) =>
            {
                if (MessageBox.Show("Delete all stored history? This cannot be undone.", "Cue", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) == DialogResult.OK) store.Clear();
            }), new ToolStripSeparator(),
            new ToolStripMenuItem("Exit", null, (_, _) => Application.Exit())]);
        Show();
        Application.Run();
        tray.Visible = false;
    }

    static Mutex? one;

    static Icon Icon(string name)
    {
        using var file = typeof(Program).Assembly.GetManifestResourceStream(name)!;
        return new(file, SystemInformation.SmallIconSize);
    }
}
