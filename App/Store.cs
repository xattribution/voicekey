using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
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

/// A speech model file, fetched once and checked against its known fingerprint.
sealed record ModelFile(string Name, string Url, long Size, string Sha256)
{
    public string Path_ => Path.Combine(Settings.Home, "models", Name);
    public bool Here => File.Exists(Path_) && new FileInfo(Path_).Length == Size;

    static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };
    public async Task Fetch(Action<long> got, CancellationToken stop)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path_)!);
        var part = Path_ + ".part";
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                long have = File.Exists(part) ? new FileInfo(part).Length : 0;
                if (have < Size)
                {
                    using var q = new HttpRequestMessage(HttpMethod.Get, Url);
                    if (have > 0) q.Headers.Range = new(have, null);
                    using var r = await Http.SendAsync(q, HttpCompletionOption.ResponseHeadersRead, stop);
                    r.EnsureSuccessStatusCode();
                    if (r.StatusCode != System.Net.HttpStatusCode.PartialContent) have = 0;
                    await using var o = new FileStream(part, have > 0 ? FileMode.Append : FileMode.Create);
                    await using var i = await r.Content.ReadAsStreamAsync(stop);
                    var b = new byte[1 << 20]; int n;
                    while ((n = await i.ReadAsync(b, stop)) > 0) { await o.WriteAsync(b.AsMemory(0, n), stop); have += n; got(have); }
                }
                string sum; await using (var f = File.OpenRead(part)) sum = Convert.ToHexStringLower(await SHA256.HashDataAsync(f, stop));
                if (sum != Sha256) { File.Delete(part); throw new IOException($"{Name} arrived damaged."); }
                File.Move(part, Path_, true); return;
            }
            catch (Exception e) when (attempt < 4 && e is HttpRequestException or IOException && !stop.IsCancellationRequested) { await Task.Delay(2000 << attempt, stop); }
        }
    }
}
