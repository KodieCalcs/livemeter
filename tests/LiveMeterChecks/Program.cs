using LiveMeter;

static void Equal(double actual, double expected, string label)
{
    if (Math.Abs(actual - expected) > 1e-8) throw new Exception($"{label}: {actual} != {expected}");
}
var engine = new Engine();
void Clock(int ms, double world) => engine.Clock($"{ms}\t1\tupdate\t{world}\t0\t1\t1\t0\t0\t0.1");
void Hit(int ms) => engine.Feed($"1\t{ms}\t0x1\t0x2\t100\t0\t1\t0\tRemielle_Normal01\tRemielle_Normal01_AttackProperty");
Clock(0, 0); Clock(1000, 1); Hit(1000); Clock(2000, 2); Hit(2000);
var before = engine.Damage();
Equal(before.fight, 1, "active fight duration");
Equal(before.rows.Single(r => r.Name == "Team").Dps, 200, "DPS before pause");
Clock(22000, 2); // Twenty wall-clock seconds elapsed, zero simulation seconds.
Thread.Sleep(30); // Reader/UI wall time alone must never alter this snapshot.
var paused = engine.Damage();
Equal(paused.now, before.now, "paused clock");
Equal(paused.fight, before.fight, "paused denominator");
Equal(paused.rows.Single(r => r.Name == "Team").Dps, 200, "paused DPS");
Equal(paused.rows.Single(r => r.Name == "Team").RollDps, 200, "paused rolling DPS");
Clock(23000, 3); Hit(23000);
var resumed = engine.Damage();
Equal(resumed.fight, 2, "resume excludes pause gap");
Equal(resumed.rows.Single(r => r.Name == "Team").Dps, 150, "resumed DPS");
Equal(resumed.rows.Single(r => r.Name == "Team").RollDps, 150, "rolling window retains paused hits");
var map = new BattleClock();
map.Feed("0\t1\tawake\t999");
if (map.Available) throw new Exception("Stale Awake sample accepted");
map.Feed("0\t1\tupdate\t0"); map.Feed("1000\t0.5\tupdate\t0.5");
Equal(map.Map(0.5), 0.25, "slow motion interpolation");
map.Feed("1100\t1\tupdate\t0.1"); Equal(map.Latest, 0.5, "clock cannot reverse");
engine.Reset(); Equal(engine.Now(), 0, "reset clears battle clock");
Console.WriteLine("PASS: paused and resumed DPS, rolling window, slow motion, stale Awake, monotonic clock, reset");

// A growing hit file can flush before its clock file; samples must not permanently compress hits.
var delayed = new Engine();
void C(Engine e,int ms,double world) => e.Clock($"{ms}\t1\tupdate\t{world}\t0\t1\t1\t0\t0\t0.1");
void H(Engine e,int ms) => e.Feed($"1\t{ms}\t0x1\t0x2\t100\t0\t1\t0\tRemielle_Normal01\tRemielle_Normal01_AttackProperty");
C(delayed,0,0); C(delayed,1000,1); H(delayed,1000); H(delayed,3000); H(delayed,11000);
C(delayed,11000,11);
var replay = new Engine(); C(replay,0,0); C(replay,1000,1); C(replay,11000,11);
H(replay,1000); H(replay,3000); H(replay,11000);
Equal(delayed.Damage().fight,10,"late clock sample preserves full combat duration");
Equal(delayed.Damage().rows.Single(r=>r.Name=="Team").Dps,30,"late clock DPS");
Equal(delayed.Damage().rows.Single(r=>r.Name=="Team").Dps,replay.Damage().rows.Single(r=>r.Name=="Team").Dps,"live and replay average agree");
Equal(delayed.Damage().rows.Single(r=>r.Name=="Team").RollDps,replay.Damage().rows.Single(r=>r.Name=="Team").RollDps,"live and replay rolling agree");
C(delayed,31000,11); Equal(delayed.Damage().fight,10,"pause after delayed flush");
var historyFolder = Path.Combine(Path.GetTempPath(),"livemeter-history-"+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(historyFolder);
try {
 var current=Path.Combine(historyFolder,"damage-result.tsv");
 if(BattleFiles.ListInHistory(current,current)) throw new Exception("unfinished live battle listed as completed");
 File.WriteAllText(Path.Combine(historyFolder,"combat-log.json"),"{}");
 if(!BattleFiles.ListInHistory(current,current)) throw new Exception("latest completed battle hidden from history");
 if(!BattleFiles.ListInHistory(current,current+".next")) throw new Exception("previous battle hidden from history");
} finally { File.Delete(Path.Combine(historyFolder,"combat-log.json")); Directory.Delete(historyFolder); }
Console.WriteLine("PASS: delayed clock streaming equals replay, full combat duration, pause, latest completed history");

var legacy = new Engine(); H(legacy,1000); H(legacy,2000); H(legacy,12000);
Equal(legacy.Damage().fight,1,"legacy idle-gap fallback remains available");
var frozen = new Engine { Frozen = true }; C(frozen,0,0); C(frozen,11000,11); H(frozen,1000); H(frozen,3000);
Equal(frozen.Damage().fight,2,"finished battle stops at last captured damage");
Console.WriteLine("PASS: legacy clock fallback and finished-battle clock");

var sparse = new Engine(); C(sparse,0,0); C(sparse,1000,1); H(sparse,1000); H(sparse,11000);
Equal(sparse.Damage().now,11,"captured hits advance sparse clock");
Equal(sparse.Damage().fight,10,"sparse clock full duration");
Equal(sparse.Damage().rows.Single(r=>r.Name=="Team").Dps,20,"sparse clock DPS");
sparse.State("12000\tprop\t0x1\t0x1\t0\t0\t0\t0\t0\t0\t0\tvalue");
Equal(sparse.Damage().now,12,"captured state advances time between attacks");
sparse.Clock("12000\t1\tupdate\t12\t100\t1\t1\t0\t1\t0.1");
sparse.State("32000\tprop\t0x1\t0x1\t0\t0\t0\t0\t0\t0\t0\tvalue");
Equal(sparse.Damage().now,12,"pause state stops projected game events");
sparse.Clock("32000\t1\tupdate\t32\t101\t1\t1\t0\t0\t0.1");
sparse.State("33000\tprop\t0x1\t0x1\t0\t0\t0\t0\t0\t0\t0\tvalue");
Equal(sparse.Damage().now,13,"resume excludes world integration during pause");
Thread.Sleep(30); Equal(sparse.Damage().now,13,"PC time still cannot advance game clock");
Console.WriteLine("PASS: sparse samples, continuous event updates, explicit pause and resume, no PC clock");

// Shared export contract: only level/max/enabled; disabled Potential uses level 0.
static PotentialLoadout ReadPotential(string json)
{
    using var document = System.Text.Json.JsonDocument.Parse(json);
    return PotentialLoadout.Read(document.RootElement);
}
var potential = ReadPotential("{\"potential\":{\"level\":3,\"max\":6,\"enabled\":true}}");
Equal(potential.Level.Value, 3, "Potential unlocked level");
if (potential.Label != "Potential 3/6") throw new Exception("Potential label");
var disabledPotential = ReadPotential("{\"potential\":{\"level\":0,\"max\":6,\"enabled\":false}}");
Equal(disabledPotential.Level.Value, 0, "disabled Potential level is zero");
if (disabledPotential.Label != "Potential 0/6 (off)") throw new Exception("disabled Potential label");
foreach (var json in new[] { "{}", "{\"potential\":null}", "{\"potential\":{\"max\":\"invalid\"}}" })
    if (ReadPotential(json) != null) throw new Exception("missing Potential fabricated");
var unknownPotential = ReadPotential("{\"potential\":{\"level\":null,\"max\":6,\"enabled\":true}}");
if (unknownPotential.Level != null) throw new Exception("unknown Potential fabricated");
Console.WriteLine("PASS: Potential level, disabled state, old reports, no Potential, unknown level");

// Versioned schema-5 fixtures: poison the other version's final-damage field.
foreach (bool current in new[] { false, true })
{
    string client = current ? "CNBetaWin3.4.3" : "CNBetaWin3.4.2";
    var bytes = new byte[0x2b0];
    BitConverter.TryWriteBytes(bytes.AsSpan(current ? 0xa0 : 0xc8), 0x123UL);
    BitConverter.TryWriteBytes(bytes.AsSpan(current ? 0x58 : 0x60), 0x456UL);
    BitConverter.TryWriteBytes(bytes.AsSpan(current ? 0x1f8 : 0x1c0), 987654321d);
    BitConverter.TryWriteBytes(bytes.AsSpan(current ? 0x1c0 : 0x1f8), 12345d);
    BitConverter.TryWriteBytes(bytes.AsSpan(current ? 0x178 : 0x1ac), 12.5f);
    BitConverter.TryWriteBytes(bytes.AsSpan(current ? 0x120 : 0x108), 4.25f);
    bytes[current ? 0x1a0 : 0x11c] = 1;
    string Hex(string value) => Convert.ToHexString(System.Text.Encoding.Unicode.GetBytes(value));
    var decoder = new ResultFeed();
    decoder.Normalize($"# schema=5 client={client}");
    decoder.Normalize("sequence\telapsed_ms\tresult_hex\ta8s10_hex\ta8s18_hex\ta8s20_hex");
    string row = $"1\t1000\t{Convert.ToHexString(bytes)}\t{Hex("Remielle_Normal01")}\t{Hex(current ? "unrelated-other" : "Remielle_Normal01_AttackProperty")}\t{Hex(current ? "Remielle_Normal01_AttackProperty" : "unrelated-other")}";
    var normalized = decoder.Normalize(row)?.Split('\t') ?? throw new Exception(client + " result rejected");
    if (normalized[2] != "0x123" || normalized[3] != "0x456" || normalized[5] != "1") throw new Exception(client + " identity/crit layout");
    Equal(double.Parse(normalized[4], System.Globalization.CultureInfo.InvariantCulture),12345,client + " final double damage");
    Equal(double.Parse(normalized[6], System.Globalization.CultureInfo.InvariantCulture),12.5,client + " daze");
    Equal(double.Parse(normalized[7], System.Globalization.CultureInfo.InvariantCulture),4.25,client + " buildup");
    if (normalized[8] != "Remielle_Normal01" || normalized[9] != "Remielle_Normal01_AttackProperty") throw new Exception(client + " ability/property slots");
    if (decoder.Normalize(row.Replace(Convert.ToHexString(bytes),"00")) != null) throw new Exception("truncated result accepted");
    if (decoder.Normalize(row.Replace(Convert.ToHexString(bytes),"invalid")) != null) throw new Exception("malformed result accepted");
    decoder.Normalize("# schema=5 client=CNBetaWin9.0.0");
    if (decoder.Normalize(row) != null) throw new Exception("unknown client accepted");
    decoder.Normalize($"# schema=99 client={client}");
    if (decoder.Normalize(row) != null) throw new Exception("unknown schema accepted");
}
Console.WriteLine("PASS: 3.4.2/3.4.3 result layouts, final double damage, property slots, unknown and malformed rows");

// Actual native contracts: wrappers 7/2/6, nested field27 plain varint 60000.
byte[] score343 = [0x3a, 0x05, 0xd8, 0x01, 0xe0, 0xd4, 0x03];
byte[] score342 = [0x12, 0x05, 0xd8, 0x01, 0xe0, 0xd4, 0x03];
byte[] score341 = [0x32, 0x05, 0xd8, 0x01, 0xe0, 0xd4, 0x03];
if (SettlementScore.Read(score343,"CNBetaWin3.4.3") != 60000 || SettlementScore.Read(score342,"CNBetaWin3.4.2") != 60000 || SettlementScore.Read(score341,"CNBetaWin3.4.1") != 60000) throw new Exception("versioned settlement score");
if (SettlementScore.Read(score341) != 60000 || SettlementScore.Read(score342) != 60000) throw new Exception("legacy score fallback");
if (SettlementScore.Read(score342,"CNBetaWin3.4.3") != null || SettlementScore.Read(score343,"CNBetaWin9.0.0") != null || SettlementScore.Read(score343[..^1],"CNBetaWin3.4.3") != null) throw new Exception("wrong-version/malformed score fabricated");
Console.WriteLine("PASS: 3.4.3/3.4.2/3.4.1 settlement scores and malformed/wrong-version rejection");
