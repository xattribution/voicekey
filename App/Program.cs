using System.Diagnostics;
using System.IO;
using System.Windows;
using Forms = System.Windows.Forms;
namespace Voicekey;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args is ["--speech", var from, var to]) return Helper.Serve(from, to, Engine.OpenSpeech);
        if (args.Contains("--selftest")) return SelfTest.Run(args);
        if (args.Contains("--typetest")) return SelfTest.Typing(args[^1]);
        if (args.Contains("--picture")) return SelfTest.Picture(args[^1]);
        using var one = new Mutex(true, Settings.Name + ".One", out var mine);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, Settings.Name + ".Show");
        if (!mine) { show.Set(); return 0; }
        using var quit = new EventWaitHandle(false, EventResetMode.AutoReset, Settings.Name + ".Quit"); // the installer and uninstaller set this
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown, ThemeMode = ThemeMode.System };
        app.DispatcherUnhandledException += (_, e) => { Settings.Log(e.Exception.ToString()); e.Handled = true; };
        var engine = new Engine();
        var overlay = new Overlay(engine);
        SettingsWindow? window = null;
        void Open() => app.Dispatcher.Invoke(() => { if (window is null) { window = new SettingsWindow(engine); window.Closed += (_, _) => window = null; window.Show(); } window.WindowState = WindowState.Normal; window.Activate(); });
        new Thread(() => { while (show.WaitOne()) Open(); }) { IsBackground = true }.Start();

        new Thread(() => { quit.WaitOne(); app.Dispatcher.BeginInvoke(() => app.Shutdown()); }) { IsBackground = true }.Start();
        static System.Drawing.Icon Picture(string name) => new(Application.GetResourceStream(new Uri("pack://application:,,,/" + name)).Stream, Forms.SystemInformation.SmallIconSize);
        using var icon = Picture("voicekey.ico"); using var live = Picture("listening.ico");
        using var tray = new Forms.NotifyIcon { Icon = icon, Text = "Voicekey", Visible = true, ContextMenuStrip = new() };
        tray.ContextMenuStrip.Items.Add("Settings", null, (_, _) => Open());
        tray.ContextMenuStrip.Items.Add("Quit", null, (_, _) => app.Shutdown());
        tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Open(); };
        void Follow()
        {
            tray.Icon = engine.Talk.Now == Dictation.Mode.Listening ? live : icon;
            tray.Text = engine.Talk.Now switch { Dictation.Mode.Listening => "Voicekey: listening", Dictation.Mode.Setup => "Voicekey: needs its speech model", Dictation.Mode.Loading => "Voicekey: getting ready", _ => "Voicekey: ready" };
        }
        engine.Talk.Changed += () => app.Dispatcher.BeginInvoke(Follow);
        Follow(); _ = Tray.ShowByClock();
        engine.Talk.Failed += m => app.Dispatcher.BeginInvoke(() => tray.ShowBalloonTip(5000, "Dictation stopped", m, Forms.ToolTipIcon.Warning));
        engine.Talk.Needed += Open;

        engine.Hooks.Start();
        _ = engine.Start();
        if (!args.Contains("--tray")) Open();
        app.Run();
        tray.Visible = false;
        return 0;
    }
}

/// Dictation on Windows.
sealed class Engine : IDesk
{
    public static readonly ModelFile File = ModelFile.Parakeet(Settings.Home);
    /// With a graphics card the processor only prepares the sound, so a few threads are plenty.
    static readonly int Threads = Math.Clamp(Environment.ProcessorCount / 4, 2, 6);

    public Settings Set { get; } = Settings.Load();
    public Hooks Hooks { get; }
    public Dictation Talk { get; }
    Mic? _mic;

    [System.Runtime.InteropServices.DllImport("kernel32")] static extern bool SetProcessWorkingSetSize(nint process, nint min, nint max);

    public Engine()
    {
        Talk = new(this, OpenHelper, LoadCutter);
        Talk.Model.Freed += () => SetProcessWorkingSetSize(-1, -1, -1);
        Hooks = new(Talk.Gesture) { Key = () => Set.Key };
        Hooks.Touched += Talk.Touched;
    }

    public static ISpeech OpenHelper() => new Helper(Environment.ProcessPath!, "--speech");
    public static Speech OpenSpeech() { Speech.Init(Path.Combine(AppContext.BaseDirectory, "native")); return new(File.Path_, Threads); }

    public async Task Start()
    {
        if (!File.Here) { Talk.NeedsModel(); return; }
        _ = Task.Run(CleanTemp);
        await Talk.Start(Warmup());
    }

    public bool OpenMic()
    {
        try { _mic = new Mic(Set.Mic, Talk.Heard, e => Talk.MicLost(e.Message)); return true; }
        catch (Exception e) { Settings.Log(e.ToString()); Talk.MicLost(e.Message); return false; }
    }
    public void CloseMic() { var m = _mic; _mic = null; try { m?.Dispose(); } catch (System.Runtime.InteropServices.COMException) { } }
    public ITarget Target() => new Keyboard();
    public bool CleanUp => Set.CleanUp;
    public IReadOnlyList<string> Words => Set.Words;
    public void Log(string what) => Settings.Log(what);

    /// Each version unpacks itself into its own temp folder. Remove those of older versions.
    static void CleanTemp()
    {
        var mine = new DirectoryInfo(AppContext.BaseDirectory);
        if (mine.Parent is not { Name: "Voicekey" } all || all.Parent?.Name != ".net") return;
        foreach (var d in all.GetDirectories()) if (d.Name != mine.Name) try { d.Delete(true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static byte[] Packed(string name)
    {
        using var f = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/" + name)).Stream;
        using var m = new MemoryStream(); f.CopyTo(m); return m.ToArray();
    }
    public static float[] Warmup()
    {
        var b = Packed("warmup.wav"); var f = new float[(b.Length - 44) / 2];
        for (int i = 0; i < f.Length; i++) f[i] = BitConverter.ToInt16(b, 44 + i * 2) / 32768f;
        return f;
    }
    public static Cutter LoadCutter() => new(Packed("cleanup.onnx"), Cutter.Lines(Packed("cleanup.txt")));
}
