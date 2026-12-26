using System.Diagnostics; using Voicekey;
if (args is ["--speech", var from, var to]) return Helper.Serve(from, to, () => { Speech.Init(Environment.GetEnvironmentVariable("VK_NATIVE")!); return new Speech(Environment.GetEnvironmentVariable("VK_MODEL")!); });
int bad = 0; void Is(bool ok, string what) { if (!ok) { bad++; Console.WriteLine("FAIL " + what); } }

// The screen must equal the target after any sequence of edits.
var rnd = new Random(7);
var vocab = "the a server config 👍 café Friday, friday no wait. down again I it's Friday the".Split(' ');
string Mix() => string.Join(" ", Enumerable.Range(0, rnd.Next(0, 90)).Select(_ => vocab[rnd.Next(vocab.Length)]));
foreach (var arrows in new[] { true, false })
{
    var scr = new Screen { Arrows = arrows }; var ty = new Typist(scr); var was = "";
    for (int i = 0; i < 6000; i++)
    {
        // Half the time a few words change, as in real life. The other half everything does.
        var w = Text.Words(was).ToList(); for (int c = rnd.Next(1, 5); c > 0 && w.Count > 2; c--) { int at = rnd.Next(w.Count); if (rnd.Next(3) == 0) w.RemoveAt(at); else if (rnd.Next(2) == 0) w.Insert(at, vocab[rnd.Next(vocab.Length)]); else w[at] = vocab[rnd.Next(vocab.Length)]; }
        var t = rnd.Next(2) == 0 && w.Count > 0 ? string.Join(" ", w) : Mix();
        if (i % 2 == 0) ty.Live(t); else ty.Final(t);
        if (scr.Text != ty.Shown || !scr.AtEnd || was.Length <= 900 && i % 2 == 1 && scr.Text != t) { Is(false, $"typist diverged (arrows {arrows})\n want {ty.Shown}\n got  {scr.Text}"); break; }
        if (i % 2 == 1 && !Text.Words(scr.Text).Select(Text.Bare).SequenceEqual(Text.Words(t).Select(Text.Bare))) { Is(false, "a far word change was lost"); break; }
        was = ty.Shown;
    }
}
{
    var para = string.Join(" ", Enumerable.Repeat("this is a long dictation that goes on for quite a while and says many things", 16));
    var s1 = new Screen(); var t1 = new Typist(s1); t1.Final("Hey " + para); int before = s1.Keys; s1.Back = 0; t1.Final("Hi " + para);
    Is(s1.Back <= 3, $"a fix at the start deletes only that word ({s1.Back} characters)");
    Console.WriteLine($"one word fixed at the start of {para.Length} characters: {s1.Back} deleted, {s1.Keys - before} keys");
}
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
// Words in [brackets] are taken out.
void Cut(string a, string b) { var w = new List<string>(); var g0 = new List<bool>(); bool on = false; foreach (var x in a.Split(' ')) { var y = x; if (y.StartsWith('[')) { on = true; y = y[1..]; } bool end = y.EndsWith(']'); if (end) y = y[..^1]; w.Add(y); g0.Add(on); if (end) on = false; } var t = Text.Without([.. w], [.. g0]); Is(t == b, $"cut: {a}\n   got  {t}\n   want {b}"); }
Cut("Move it to [Thursday, no wait,] Friday at 3 PM.", "Move it to Friday at 3 PM.");
Cut("Send it to [five people. Actually, make that] seven people.", "Send it to seven people.");
Cut("[I want it green. Scratch that.] make it blue.", "Make it blue.");
Cut("Can you tell [John, I mean] Jake, that it works?", "Can you tell Jake, that it works?");
Cut("Turn the knob, [uh, no.] The big one.", "Turn the knob, the big one.");
Cut("Let's meet at the, [uh, at the] coffee shop.", "Let's meet at the coffee shop.");
Cut("It is done, [I think, no.]", "It is done.");
Cut("Fine. [We could,] we could go.", "Fine. We could go.");

// The tokenizer and model must give the numbers they gave where the model was made.
var home = Path.Combine(AppContext.BaseDirectory, "cleanup"); using var cutter = new Cutter(File.ReadAllBytes(Path.Combine(home, "cleanup.onnx")), File.ReadLines(Path.Combine(home, "cleanup.txt")));
using (var d = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(home, "ref.json"))))
{
    double worst = 0; int flips = 0, all = 0; foreach (var r in d.RootElement.EnumerateArray()) { var got = cutter.Odds(Text.Words(r[0].GetString()!)); int i = 0; foreach (var x in r[1].EnumerateArray()) { var w = x.GetDouble(); worst = Math.Max(worst, Math.Abs(w - got[i])); if (w > Cutter.Sure != got[i] > Cutter.Sure) flips++; i++; all++; } }
    Is(flips <= all / 200, $"model parity: {flips} of {all} words differ, worst {worst:0.000}"); Console.WriteLine($"model parity: {flips} of {all} differ, worst {worst:0.000}");
    var t0 = Stopwatch.GetTimestamp(); for (int i = 0; i < 20; i++) cutter.Clean("So I think we should move the exercise to Thursday, no wait, Friday at three, and can you restart the server and check the backup before then because the last one failed?"); Console.WriteLine($"cleanup takes {Stopwatch.GetElapsedTime(t0).TotalMilliseconds / 20:0.0} ms a sentence");
}
// Long dictations go through in overlapping parts.
var calm = string.Join(" ", File.ReadLines(Path.Combine(home, "final.tsv")).Select(l => l.Split('\t')).Where(p => p[1] == "=" && p[0].Split(' ').Length > 5).Select(p => p[0]));
var after = cutter.Clean(calm); Is(Text.Words(calm).Length - Text.Words(after).Length <= 3, $"long text keeps its words: {Text.Words(calm).Length} to {Text.Words(after).Length}");
var slipped = calm + " Move it to Thursday, no wait, Friday at three. " + calm; var mended = cutter.Clean(slipped); Is(mended.Contains("Move it to Friday at three.") && Text.Words(slipped).Length - Text.Words(mended).Length is >= 3 and <= 9, $"a slip in the middle of a long text ({Text.Words(slipped).Length} to {Text.Words(mended).Length})");
foreach (var keep in new[] { "The old plan was to drive up in the morning, but the road is closed until noon, so we would be better off leaving after lunch.", "I wanted to paint it myself, but the landlord hired someone.", "My first idea was to use the red one, and then I saw the blue one in the shop.", "We used to meet on Mondays at the office, but now we meet on Tuesdays online.", "It started raining around six, and the game was called off." })
    Is(cutter.Clean(keep) == keep, "a real clause was dropped: " + cutter.Clean(keep));
Is(cutter.Clean("") == "" && cutter.Clean("Okay.") == "Okay." && cutter.Clean(new string('x', 5000) + " yes") != "", "odd input");

// Hold to talk, two taps to stay on, one tap for nothing.
string log = ""; var g = new Gesture { Begin = () => log += "b", Confirm = () => log += "c", Cancel = () => log += "x", End = held => log += held ? "H" : "L" };
void Keys(string want, string what, params int[] steps) { log = ""; for (int i = 0; i < steps.Length; i++) { if (steps[i] < 0) { g.Reset(); Thread.Sleep(-steps[i]); continue; } if (i % 2 == 0) g.Down(); else g.Up(); Thread.Sleep(steps[i]); } for (int i = 0; i < 40 && log.Length < want.Length; i++) Thread.Sleep(50); Thread.Sleep(500); Is(log == want, $"{what}: {log}, want {want}"); }
Keys("bx", "one tap", 60, 500);
Keys("bcH", "hold", 600, 60);
Keys("bcL", "two taps, then one", 60, 100, 60, 500, 60, 500);
Keys("bcL", "second tap held", 60, 100, 700, 300, 60, 500);
Keys("bxbx", "two slow taps", 60, 600, 60, 600);
Keys("bcHbcH", "hold twice in a row", 400, 30, 400, 400);
Keys("bcbx", "a click while on, then one tap", 60, 100, 60, 100, -50, 50, 60, 500);
Is(Text.KeepStop("We can leave.", "We can leave") == "We can leave.", "keeps the full stop"); Is(Text.KeepStop("We can leave.", "We can leave now") == "We can leave now", "no stop after new words"); Is(Text.KeepStop("", "Hi") == "Hi", "nothing shown yet");
Console.WriteLine($"logic checks done, {bad} failed");
if (args.Length == 2 && args[0] == "exam")
{
    int[] right = new int[2], of = new int[2];
    foreach (var l in File.ReadLines(args[1]).Where(l => l.Contains('\t')))
    {
        var p = l.Split('\t'); int same = p[1] == "=" ? 1 : 0; var want = same == 1 ? p[0] : p[1]; var got = cutter.Clean(Text.Tidy(p[0]));
        bool ok = Text.Words(got).Select(Text.Bare).SequenceEqual(Text.Words(want).Select(Text.Bare)); of[same]++; if (ok) right[same]++;
        if (!ok) Console.WriteLine($"  MISS  {p[0]}\n     -> {got}"); else if (got != want) Console.WriteLine($"  style {got}\n   want {want}");
    }
    Console.WriteLine($"slips fixed {right[0]}/{of[0]}, clean sentences left alone {right[1]}/{of[1]}");
}
if (args.Length < 3) return bad;

Speech.Init(args[0]);
if (args is [_, _, "helper"])
{
    Func<ISpeech> make = () => new Helper(Environment.ProcessPath!, "--speech"); Environment.SetEnvironmentVariable("VK_NATIVE", args[0]); Environment.SetEnvironmentVariable("VK_MODEL", args[1]);
    var m = new Model(make, Console.WriteLine); using var u = m.Use(); var jfk = Wav(Path.Combine(AppContext.BaseDirectory, "cleanup", "warmup.wav"));
    var said = m.Run(jfk, ["Voicekey"]); Is(said.StartsWith("And so, my fellow Americans"), "helper answers: " + said);
    foreach (var p in Process.GetProcessesByName("Test").Where(p => p.Id != Environment.ProcessId)) p.Kill();
    Is(m.Run(jfk, []) == said, "a helper that died is replaced"); u.Dispose(); m.Free(); Thread.Sleep(500);
    Is(Process.GetProcessesByName("Test").Length == 1, "no helper is left behind"); Console.WriteLine($"helper checks done, {bad} failed"); return bad;
}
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
    readonly List<string> _t = []; int _at; public int Edits, Back, Keys; public bool Arrows { get; init; } = true; public double KeyTime => 0.5;
    public string Text => string.Concat(_t); public bool AtEnd => _at == _t.Count;
    public bool Do(IReadOnlyList<Step> steps)
    {
        Edits++;
        foreach (var s in steps) switch (s.Move)
        {
            case Move.Left: _at -= s.Count; Keys += s.Count; if (_at < 0) throw new Exception("moved before the start"); break;
            case Move.Right: _at += s.Count; Keys += s.Count; if (_at > _t.Count) throw new Exception("moved past the end"); break;
            case Move.Back: if (s.Count > _at) throw new Exception("deleted too much"); _t.RemoveRange(_at - s.Count, s.Count); _at -= s.Count; Back += s.Count; Keys += s.Count; break;
            case Move.Type: foreach (var e in System.Globalization.StringInfo.GetTextElementEnumerator(s.Text) is var en ? All(en) : []) { _t.Insert(_at++, e); Keys++; } break;
        }
        return true;
    }
    static IEnumerable<string> All(System.Globalization.TextElementEnumerator e) { while (e.MoveNext()) yield return e.GetTextElement(); }
}
