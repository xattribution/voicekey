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

    public static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Voicekey");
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
            // Started from a copy on this PC, so it works before network drives connect.
            var here = Environment.ProcessPath!; var local = Path.Combine(Home, "Voicekey.exe");
            if (!string.Equals(here, local, StringComparison.OrdinalIgnoreCase)) { Directory.CreateDirectory(Home); File.Copy(here, local, true); }
            k.SetValue("Voicekey", $"\"{local}\" --tray");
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
