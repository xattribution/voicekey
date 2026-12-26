using System.Security.Cryptography;
namespace Voicekey;

/// A speech model file, fetched once and checked against its known fingerprint.
public sealed record ModelFile(string Home, string Name, string Url, long Size, string Sha256)
{
    /// NVIDIA Parakeet Unified, English, 0.6B.
    public static ModelFile Parakeet(string home) => new(home, "parakeet-unified-en-0.6b-Q4_K_M.gguf", "https://huggingface.co/handy-computer/parakeet-unified-en-0.6b-gguf/resolve/7e948f21b7bdbac698d3318db9d350f1096f3b6c/parakeet-unified-en-0.6b-Q4_K_M.gguf", 477274496, "a8bf3de2b393bd14ead5a858c3748d5e3b07a20fdeabdd3b498fba4f463fa929");

    public string Path_ => Path.Combine(Home, "models", Name);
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
