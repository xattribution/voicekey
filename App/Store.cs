using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;
namespace Voicekey;

sealed class Settings
{
    public int Key { get; set; } = 0xA3; // Right Ctrl
    public string Mic { get; set; } = "";
    public bool CleanUp { get; set; } = true;
    public List<string> Words { get; set; } = [];

    /// The installer test runs under another name, beside a real copy.
    public static readonly string Name = Environment.GetEnvironmentVariable("VOICEKEY_NAME") ?? "Voicekey";
    public static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Name);
    static string File_ => Path.Combine(Home, "settings.json");
    static readonly JsonSerializerOptions Nice = new() { WriteIndented = true };
    public static bool First => !File.Exists(File_);
    public static Settings Load() { try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(File_)) ?? new(); } catch (Exception e) when (e is IOException or JsonException) { return new(); } }
    public void Save() { Directory.CreateDirectory(Home); File.WriteAllText(File_ + ".new", JsonSerializer.Serialize(this, Nice)); File.Move(File_ + ".new", File_, true); }

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public static bool AtLogin
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue("Voicekey") is not null; }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (!value) { k.DeleteValue("Voicekey", false); return; }
            k.SetValue("Voicekey", $"\"{Environment.ProcessPath}\" --tray");
        }
    }

    public static void Log(string what)
    {
        try
        {
            var f = Path.Combine(Home, "voicekey.log"); Directory.CreateDirectory(Home);
            if (File.Exists(f) && new FileInfo(f).Length > 500_000) File.Delete(f);
            File.AppendAllText(f, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {what}{Environment.NewLine}");
        }
        catch (IOException) { }
    }
}

static class Tray
{
    /// Windows 11 hides new icons behind the arrow by the clock. Show ours, unless the person has already chosen.
    public static async Task ShowByClock()
    {
        for (int i = 0; i < 10; i++)
        {
            await Task.Delay(1000);
            using var all = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings"); if (all is null) return;
            foreach (var name in all.GetSubKeyNames())
            {
                using var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings\" + name, true);
                if (k?.GetValue("ExecutablePath") is not string path || !Same(path)) continue;
                if (k.GetValue("IsPromoted") is null) k.SetValue("IsPromoted", 1);
                return;
            }
        }
    }
    /// Windows may write the start of the path as a folder's ID, so compare what follows it.
    static bool Same(string path) => string.Equals(path, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)
        || path.StartsWith('{') && path.IndexOf('}') is > 0 and var i && Environment.ProcessPath!.EndsWith(path[(i + 1)..], StringComparison.OrdinalIgnoreCase);
}
