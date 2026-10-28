using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LiveMeter;

/// <summary>Codename -> in-game name, from the same table the combat-log summaries use.</summary>
static class Names
{
    static readonly Dictionary<string, string> table = Load();
    static readonly string[] codes = table.Keys.OrderByDescending(k => k.Length).ToArray();
    static readonly Regex generic = new(@"^(?:(?:Bangboo|Monster)_)?[^_]+", RegexOptions.Compiled);

    static Dictionary<string, string> Load()
    {
        var map = new Dictionary<string, string>();
        try
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("codenames.json");
            using var doc = JsonDocument.Parse(s!);
            foreach (var p in doc.RootElement.GetProperty("names").EnumerateObject())
                map[p.Name] = p.Value.GetProperty("name").GetString() ?? p.Name;
        }
        catch { }
        return map;
    }

    /// <summary>The codename a name starts with: a known one, else the first token (Bangboo_/Monster_ keep the next).</summary>
    public static string Codename(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        foreach (var c in codes) if (value == c || value.StartsWith(c + "_", StringComparison.Ordinal)) return c;
        var m = generic.Match(value);
        return m.Success ? m.Value : "";
    }

    public static string Display(string code) =>
        table.TryGetValue(code, out var n) ? n : code.StartsWith("Bangboo_") ? code[8..] + " (Bangboo)" : code.EndsWith("Origin") && code.Length > 6 ? Display(code[..^6]) : code;
}

sealed class Agent
{
    public string Name;
    public double Damage, Daze, Buildup;
    public int Hits, Crits;
    public readonly List<(double t, double d)> Recent = new();
    public readonly Dictionary<string, (double dmg, int hits)> Skills = new();
    public Agent(string name) { Name = name; }
}

sealed class Buff
{
    public string Holder, Name;
    public readonly List<(double s, double e)> Done = new();
    public int Applications;
}

/// <summary>Turns the logger's live rows (damage-live-*.tsv, state.tsv) into damage, DPS and buff uptime.</summary>
sealed class Engine
{
    public readonly object Gate = new();
    public double FirstHit = -1, LastT, WallAtLastT;
    // fight time counts only stretches with damage: a gap longer than IdleGap (a pause, a cutscene) is not counted
    public double ActiveSecs, LastDmgT = -1;
    public const double IdleGap = 5;
    const string Generic = "Anomalies and effects";
    sealed record Raw(double T, double Dmg, bool Crit, double Daze, double Buildup, string Skill);
    readonly Dictionary<string, List<Raw>> pending = new();

    static void Credit(Agent a, Raw r, int sign, bool skills)
    {
        a.Damage += sign * r.Dmg; a.Hits += sign; if (r.Crit) a.Crits += sign; a.Daze += sign * r.Daze; a.Buildup += sign * r.Buildup;
        if (r.Dmg > 0) { if (sign > 0) a.Recent.Add((r.T, r.Dmg)); else a.Recent.Remove((r.T, r.Dmg)); }
        if (!skills) return;
        var s = a.Skills.GetValueOrDefault(r.Skill);
        var next = (s.dmg + sign * r.Dmg, s.hits + sign);
        if (next.Item2 <= 0) a.Skills.Remove(r.Skill); else a.Skills[r.Skill] = next;
    }
    public double FightTime(double now) => ActiveSecs + (LastDmgT >= 0 ? Math.Min(IdleGap, Math.Max(0, now - LastDmgT)) : 0);
    public readonly Dictionary<string, Agent> Agents = new();
    public readonly Agent Team = new("Team");
    public readonly Dictionary<string, string> EntityName = new();
    public readonly Dictionary<string, double> Taken = new();
    public readonly Dictionary<string, Agent> Enemies = new();
    public double TakenTotal;
    public long FeedRows, StateRows;
    readonly Dictionary<(string holder, string name), Buff> buffs = new();
    readonly Dictionary<string, (Buff buff, double start)> open = new();
    static readonly Regex noise = new(@"^(__|Check|AFK|WalkToRun|Reflect|Default)", RegexOptions.Compiled);
    public double Window = 10;

    public void Reset()
    {
        lock (Gate)
        {
            FirstHit = -1; LastT = 0; WallAtLastT = 0; ActiveSecs = 0; LastDmgT = -1; FeedRows = StateRows = 0; TakenTotal = 0;
            Agents.Clear(); Team.Damage = Team.Daze = Team.Buildup = 0; Team.Hits = Team.Crits = 0;
            Team.Recent.Clear(); Team.Skills.Clear();
            EntityName.Clear(); pending.Clear(); Taken.Clear(); Enemies.Clear(); buffs.Clear(); open.Clear();
        }
    }

    static double D(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;

    void Touch(double t) { if (t > LastT) { LastT = t; WallAtLastT = Environment.TickCount64 / 1000.0; } }

    /// <summary>One damage-live row: sequence elapsed_ms attacker target damage crit daze buildup ability prop.</summary>
    public void Feed(string line)
    {
        if (line.Length == 0 || line[0] == '#' || line.StartsWith("sequence", StringComparison.Ordinal)) return;
        var f = line.Split('\t');
        if (f.Length < 10) return;
        double t = D(f[1]) / 1000.0, dmg = D(f[4]);
        string attacker = f[2].ToLowerInvariant(), target = f[3].ToLowerInvariant(), ability = f[8], prop = f[9];
        var code = Names.Codename((prop.Length > 0 ? prop : ability).TrimStart('#'));
        if (code.Length == 0) return;
        lock (Gate)
        {
            FeedRows++; Touch(t);
            // an enemy entity damaging itself is an execute or counter event landing on the enemy, so it counts as damage dealt
            bool selfHit = attacker == target && code.StartsWith("Monster_", StringComparison.Ordinal);
            if (code.StartsWith("Monster_", StringComparison.Ordinal) && !selfHit)
            {
                // an enemy hitting one of us (or a part event on the enemy itself)
                if (!Enemies.TryGetValue(attacker, out var en)) Enemies[attacker] = en = new Agent(Names.Display(code));
                if (dmg > 0)
                {
                    var who = EntityName.TryGetValue(target, out var n) ? n : "ally ..." + target[^Math.Min(5, target.Length)..];
                    Taken[who] = Taken.GetValueOrDefault(who) + dmg; TakenTotal += dmg;
                }
                return;
            }
            // Anomaly and status ticks carry the owning character's entity as attacker, so they are credited to that character.
            // If that entity has not been seen on a normal hit yet, they wait in the shared row and move over once it is.
            bool shared = code == "Player" && !selfHit;
            string name = selfHit ? "Counter or execute (enemy self-hit)"
                : shared ? (EntityName.TryGetValue(attacker, out var known) ? known : Generic)
                : Names.Display(code);
            bool learning = !selfHit && !shared;
            if (learning) EntityName[attacker] = name;
            if (!Agents.TryGetValue(name, out var a)) Agents[name] = a = new Agent(name);
            if (dmg <= 0 && f[6] == "0.000" && f[7] == "0.000") { a.Hits++; return; }
            if (FirstHit < 0 && dmg > 0) FirstHit = t;
            if (dmg > 0)
            {
                if (LastDmgT >= 0 && t > LastDmgT && t - LastDmgT <= IdleGap) ActiveSecs += t - LastDmgT;
                if (t > LastDmgT) LastDmgT = t;
            }
            var skill = ability.Length > 0 ? ability : Regex.Replace(prop[(code.Length + 1 <= prop.Length ? code.Length + 1 : 0)..], @"_?AttackProperty.*$", "", RegexOptions.IgnoreCase);
            var raw = new Raw(t, dmg, f[5] != "0", D(f[6]), D(f[7]), skill);
            Credit(a, raw, 1, true); Credit(Team, raw, 1, false);
            if (shared && name == Generic)
            {
                if (!pending.TryGetValue(attacker, out var waiting)) pending[attacker] = waiting = new List<Raw>();
                waiting.Add(raw);
            }
            if (learning && pending.Remove(attacker, out var moved) && Agents.TryGetValue(Generic, out var generic))
                foreach (var m in moved) { Credit(generic, m, -1, true); Credit(a, m, 1, true); }
        }
    }

    /// <summary>One state.tsv row; only the modifier attach/detach rows matter here.</summary>
    public void State(string line)
    {
        if (line.Length < 8) return;
        int i1 = line.IndexOf('\t'); if (i1 < 0) return;
        int i2 = line.IndexOf('\t', i1 + 1); if (i2 < 0) return;
        var kind = line.AsSpan(i1 + 1, i2 - i1 - 1);
        bool attach = kind.SequenceEqual("modA"), detach = kind.SequenceEqual("modD");
        if (!attach && !detach) return;
        var f = line.Split('\t');
        if (f.Length < 12) return;
        double t = D(f[0]) / 1000.0; string self = f[2].ToLowerInvariant(), holder = f[3].ToLowerInvariant(), name = f[11];
        if (name.Length == 0) return;
        lock (Gate)
        {
            StateRows++; Touch(t);
            if (attach)
            {
                if (open.ContainsKey(self)) return;
                if (!buffs.TryGetValue((holder, name), out var b)) buffs[(holder, name)] = b = new Buff { Holder = holder, Name = name };
                b.Applications++; open[self] = (b, t);
            }
            else if (open.Remove(self, out var o)) o.buff.Done.Add((o.start, t));
        }
    }

    /// <summary>A finished battle read from disk: the clock stops at the last damage instead of running on.</summary>
    public bool Frozen;
    public double Now() => Frozen ? Math.Max(LastDmgT, FirstHit) : Math.Max(LastT, LastT + (WallAtLastT > 0 ? Math.Min(5, Environment.TickCount64 / 1000.0 - WallAtLastT) : 0));
    public string HolderName(string ptr) => EntityName.TryGetValue(ptr, out var n) ? n : "?" + ptr[^Math.Min(5, ptr.Length)..];

    public sealed record DamageRow(string Name, double Damage, double Share, double Dps, double RollDps, int Hits, double CritPct, double Daze, double Buildup);
    public sealed record BuffRow(string Holder, string Buff, double UptimePct, bool Active, int Applications, double Seconds);
    public sealed record SkillRow(string Agent, string Skill, double Damage, double Share, int Hits);

    public (double now, double fight, List<DamageRow> rows) Damage()
    {
        lock (Gate)
        {
            double now = Now(), fight = FirstHit < 0 ? 0 : Math.Max(0.001, FightTime(now));
            var list = new List<DamageRow>();
            foreach (var a in Agents.Values.Concat(new[] { Team }).Where(a => a.Damage > 0 || a == Team && Team.Hits > 0))
            {
                double roll = 0;
                for (int i = a.Recent.Count - 1; i >= 0 && a.Recent[i].t > now - Window; i--) roll += a.Recent[i].d;
                double span = Math.Min(Window, fight == 0 ? Window : fight);
                list.Add(new DamageRow(a.Name, a.Damage, Team.Damage > 0 ? a.Damage / Team.Damage * 100 : 0,
                    fight > 0 ? a.Damage / fight : 0, span > 0 ? roll / span : 0, a.Hits, a.Hits > 0 ? a.Crits * 100.0 / a.Hits : 0, a.Daze, a.Buildup));
            }
            return (now, fight, list.OrderBy(r => r.Name == "Team" ? 1 : 0).ThenByDescending(r => r.Damage).ToList());
        }
    }

    public List<BuffRow> Buffs(bool allHolders, string filter)
    {
        lock (Gate)
        {
            double now0 = Now(), now = LastDmgT >= 0 ? Math.Min(now0, LastDmgT + IdleGap) : now0, start = FirstHit < 0 ? 0 : FirstHit, span = now - start;
            var rows = new List<BuffRow>();
            var openBy = open.Values.GroupBy(o => o.buff).ToDictionary(g => g.Key, g => g.Select(o => o.start).ToList());
            foreach (var b in buffs.Values)
            {
                var holder = HolderName(b.Holder);
                bool ours = Agents.ContainsKey(holder);
                if (!allHolders && (!ours || noise.IsMatch(b.Name))) continue;
                if (filter.Length > 0 && !b.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) && !holder.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
                var spans = b.Done.Select(x => (x.s, x.e)).ToList();
                bool active = openBy.TryGetValue(b, out var starts);
                if (active) spans.AddRange(starts!.Select(s => (s, now)));
                double total = Union(spans, start, now);
                rows.Add(new BuffRow(holder, b.Name, span > 0 ? Math.Min(100, total / span * 100) : 0, active, b.Applications, total));
            }
            return rows.OrderByDescending(r => r.UptimePct).ThenBy(r => r.Holder).ThenBy(r => r.Buff).ToList();
        }
    }

    static double Union(List<(double s, double e)> spans, double lo, double hi)
    {
        double sum = 0, curS = 0, curE = -1;
        foreach (var (s0, e0) in spans.OrderBy(x => x.s))
        {
            double s = Math.Max(s0, lo), e = Math.Min(e0, hi);
            if (e <= s) continue;
            if (curE < 0) { curS = s; curE = e; }
            else if (s <= curE) curE = Math.Max(curE, e);
            else { sum += curE - curS; curS = s; curE = e; }
        }
        return curE < 0 ? sum : sum + curE - curS;
    }

    public List<SkillRow> Skills()
    {
        lock (Gate)
        {
            var rows = new List<SkillRow>();
            foreach (var a in Agents.Values)
                foreach (var (skill, v) in a.Skills)
                    if (v.dmg > 0) rows.Add(new SkillRow(a.Name, skill, v.dmg, a.Damage > 0 ? v.dmg / a.Damage * 100 : 0, v.hits));
            return rows.OrderByDescending(r => r.Damage).Take(200).ToList();
        }
    }

    public List<(string who, double dmg)> TakenRows()
    {
        lock (Gate) return Taken.OrderByDescending(k => k.Value).Select(k => (k.Key, k.Value)).ToList();
    }
}

/// <summary>Reads what a growing file gained since the last call. Opens and closes the file every time so
/// the logger can move or delete it at the end of a battle.</summary>
sealed class Tail
{
    public string Path;
    long pos; byte[] carry = Array.Empty<byte>();
    public Tail(string path) { Path = path; }
    public List<string> Read()
    {
        var lines = new List<string>();
        try
        {
            using var fs = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (fs.Length < pos) { pos = 0; carry = Array.Empty<byte>(); }
            fs.Position = pos;
            var buf = new byte[Math.Min(fs.Length - pos, 8 << 20)];
            int n = fs.Read(buf, 0, buf.Length);
            if (n <= 0) return lines;
            pos += n;
            var all = new byte[carry.Length + n];
            Buffer.BlockCopy(carry, 0, all, 0, carry.Length); Buffer.BlockCopy(buf, 0, all, carry.Length, n);
            int start = 0;
            for (int i = 0; i < all.Length; i++)
                if (all[i] == (byte)'\n')
                {
                    int end = i > start && all[i - 1] == (byte)'\r' ? i - 1 : i;
                    lines.Add(Encoding.UTF8.GetString(all, start, end - start)); start = i + 1;
                }
            carry = all[start..];
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return lines;
    }
}
