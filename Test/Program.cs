using System.Diagnostics; using Voicekey;
int bad = 0; void Is(bool ok, string what) { if (!ok) { bad++; Console.WriteLine("FAIL " + what); } }

// The screen must equal the target after any sequence of edits.
var scr = new Screen(); var ty = new Typist(scr); var rnd = new Random(7);
var vocab = "the a server config 👍 café Friday, friday no wait. down again I it's".Split(' ');
for (int i = 0; i < 4000; i++) { var t = string.Join(" ", Enumerable.Range(0, rnd.Next(0, 40)).Select(_ => vocab[rnd.Next(vocab.Length)])); if (i % 2 == 0) ty.Live(t); else ty.Final(t); if (scr.Text != ty.Shown || i % 2 == 1 && scr.Text != t) { Is(false, "typist diverged"); break; } }
var a = "One two three four five six seven eight nine ten eleven twelve thirteen fourteen fifteen sixteen seventeen eighteen nineteen twenty";
var k = Text.KeepSettled(a, a.Replace("One two", "On, too") + " twenty-one", 90);
Is(k.StartsWith("One two three") && k.EndsWith("twenty twenty-one"), "settled words stay: " + k);
void Tidy(string a, string b) { var t = Text.Tidy(a); Is(t == b, $"tidy: {a}\n   got  {t}\n   want {b}"); }
Tidy("Um, so I think we should, uh, move it to Friday.", "So I think we should move it to Friday.");
Tidy("And can you, can you restart the the server?", "And can you restart the server?");
Tidy("It's, it's not that hard, um.", "It's not that hard.");
Tidy("I know that that is fine. It was very, very good.", "I know that that is fine. It was very, very good.");
Tidy("Call 555 555 1234.", "Call 555 555 1234.");
Tidy("The umbrella is in the summer house. Uh-oh.", "The umbrella is in the summer house. Uh-oh.");
Tidy("Hmm. Let me check.", "Let me check.");
Tidy("No, no, leave it. Um. Fine.", "No, no, leave it. Fine.");
Tidy("um", "");
string[] mine = ["SPACEPAC", "TrueNAS", "Proxmox", "Den", "Quartermaster"];
void Spell(string a, string b) { var t = Text.Spell(a, mine); Is(t == b, $"spell: {a}\n   got  {t}\n   want {b}"); }
Spell("Move the spaceback exercise, and check the true NAS backup.", "Move the SPACEPAC exercise, and check the TrueNAS backup.");
Spell("Is prox mox's fan loud? (proxmox)", "Is Proxmox's fan loud? (Proxmox)");
Spell("It is true. NAS boxes hum in the garden.", "It is true. NAS boxes hum in the garden.");
Spell("Ask the quarter master about the space back there.", "Ask the Quartermaster about the space back there.");
Console.WriteLine($"logic checks done, {bad} failed");
if (args.Length < 3) return bad;

Speech.Init(args[0]);
var fast = new Speech(args[1]);
foreach (var f in args[2..])
{
    var pcm = Wav(f); var keys = new Screen(); var sw = Stopwatch.StartNew(); int runs = 0; double ms = 0;
    var s = new Session(p => { var t0 = sw.Elapsed; var r = fast.Run(p, []); ms += (sw.Elapsed - t0).TotalMilliseconds; runs++; return r; }, Text.Tidy, keys);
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
