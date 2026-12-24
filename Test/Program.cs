using System.Diagnostics; using Voicekey;
int bad = 0; void Is(bool ok, string what) { if (!ok) { bad++; Console.WriteLine("FAIL " + what); } }

// The screen must equal the target after any sequence of edits.
var scr = new Screen(); var ty = new Typist(scr); var rnd = new Random(7);
var vocab = "the a server config 👍 café Friday, friday no wait. down again I it's".Split(' ');
for (int i = 0; i < 4000; i++) { var t = string.Join(" ", Enumerable.Range(0, rnd.Next(0, 40)).Select(_ => vocab[rnd.Next(vocab.Length)])); if (i % 2 == 0) ty.Live(t); else ty.Final(t); if (scr.Text != ty.Shown || i % 2 == 1 && scr.Text != t) { Is(false, "typist diverged"); break; } }
var a = "One two three four five six seven eight nine ten eleven twelve thirteen fourteen fifteen sixteen seventeen eighteen nineteen twenty";
var k = Text.KeepSettled(a, a.Replace("One two", "On, too") + " twenty-one", 90);
Is(k.StartsWith("One two three") && k.EndsWith("twenty twenty-one"), "settled words stay: " + k);
Is(Text.SameMessage("um so i think we should uh move the meeting to thursday no wait friday at three pm", "So I think we should move the meeting to Friday at 3 PM."), "accepts correction");
Is(!Text.SameMessage("can you explain how the garbage collector works in go", "Go uses a concurrent mark and sweep collector that runs alongside your program."), "rejects an answer");
Is(!Text.SameMessage("write me a poem about the ocean", "The waves roll in beneath the moon, a silver hush."), "rejects a poem");
Is(Text.SameMessage("my email is jared at example dot com", "My email is jared@example.com."), "accepts email");
Is(!Text.SameMessage("the the server is is down again and i need someone to restart it today please before noon", "Server down."), "rejects a summary");
Console.WriteLine($"logic checks done, {bad} failed");
if (args.Length < 4) return bad;

Speech.Init(args[0]);
var fast = new Speech(args[1]); var careful = args[2] == args[1] ? fast : new Speech(args[2]);
foreach (var f in args[3..])
{
    var pcm = Wav(f); var keys = new Screen(); var sw = Stopwatch.StartNew(); int runs = 0; double ms = 0;
    var s = new Session(p => { var t0 = sw.Elapsed; var r = fast.Run(p, []); ms += (sw.Elapsed - t0).TotalMilliseconds; runs++; return r; }, p => careful.Run(p, []), null, keys);
    var run = s.Run(); double first = 0;
    for (int i = 0; i < pcm.Length; i += 800) { s.Feed(pcm.AsSpan(i, Math.Min(800, pcm.Length - i))); await Task.Delay(50); if (first == 0 && keys.Text != "") first = sw.Elapsed.TotalSeconds; }
    var live = keys.Text; var t1 = sw.Elapsed; s.Stop(); await run;
    Console.WriteLine($"\n{Path.GetFileName(f)} {pcm.Length / 16000.0:0.0}s  first text {first:0.0}s  live runs {runs} avg {ms / Math.Max(1, runs):0}ms  final +{(sw.Elapsed - t1).TotalSeconds:0.0}s  edits {keys.Edits} backspaces {keys.Back}\n LIVE  {live}\n FINAL {keys.Text}");
    Is(keys.Text == s.Shown, "screen matches");
}
return bad;

static float[] Wav(string f) { var b = File.ReadAllBytes(f); int i = 12; while (BitConverter.ToInt32(b, i) != 0x61746164) i += 8 + BitConverter.ToInt32(b, i + 4); int n = Math.Min(BitConverter.ToInt32(b, i + 4), b.Length - i - 8) / 2; var r = new float[n]; for (int j = 0; j < n; j++) r[j] = BitConverter.ToInt16(b, i + 8 + j * 2) / 32768f; return r; }
class Screen : IKeys
{
    public string Text = ""; public int Edits, Back;
    public bool Edit(int n, string t) { Edits++; Back += n; var e = new System.Globalization.StringInfo(Text); int keep = e.LengthInTextElements - n; Text = (keep <= 0 ? "" : e.SubstringByTextElements(0, keep)) + t; return true; }
}
