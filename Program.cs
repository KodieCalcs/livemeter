using System.Globalization;
using System.Text;

namespace LiveMeter;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        AppCulture.Initialize();
        if (args.Length == 2 && args[0] == "--ui-pulse-smoke") { ApplicationConfiguration.Initialize(); UiPulse.Smoke(args[1]); return 0; }
        if (args.Length == 2 && args[0] == "--overlay-v2-preview") { ApplicationConfiguration.Initialize(); OverlayV2.Preview(args[1]); return 0; }
        if (args.Length == 2 && args[0] == "--overlay-v2-smoke") { ApplicationConfiguration.Initialize(); OverlayV2.NativeSmoke(args[1]); return 0; }
        if (args.Length == 3 && args[0] == "--hud-dump") return HudDump(args[1],args[2]);
        // Headless check: LiveMeter.exe --dump <damage-live.tsv> <state.tsv|-> <out.txt>
        if (args.Length >= 4 && args[0] == "--dump") return Dump(args[1], args[2], args[3]);
        if (args.Length >= 3 && args[0] == "--reportdump") return ReportDump(args[1], args[2]);
        if (args.Length >= 3 && args[0] == "--scan")
        {
            ScanResult r;
            try { r = Task.Run(() => DiscScan.ScanAsync(File.ReadAllBytes(args[1]))).GetAwaiter().GetResult(); }
            catch (Exception ex) { File.WriteAllText(args[2], ex.ToString()); return 1; }
            var sb2 = new System.Text.StringBuilder();
            foreach (var d in r.Discs) sb2.AppendLine($"[{d.Slot}] {d.SetName} ({d.SetId}) Lv{d.Level} main={d.Main} subs={string.Join(", ", d.Subs.Select(x => x.stat + " +" + x.rolls))} notes={string.Join("; ", d.Notes)}");
            foreach (var w in r.Warnings) sb2.AppendLine("WARN " + w);
            sb2.AppendLine("--- raw ---"); foreach (var l in r.Lines) sb2.AppendLine(l);
            File.WriteAllText(args[2], sb2.ToString()); return 0;
        }
        ApplicationConfiguration.Initialize();
        if ((args.Length == 4 || args.Length == 5) && args[0] == "--apply-update") return UpdateWindow.Apply(args);
        _ = Task.Run(async()=>{await Task.Delay(3000);AppUpdate.CleanupStages();});
        using var main = new MainForm(args);
        bool normalLaunch=args.Length==0;
        bool updaterRelaunch=args.Length==1 && args[0] is "--updated" or "--skip-update";
        using var updates = normalLaunch || updaterRelaunch
            ? new BackgroundUpdate(main,autoCheck:normalLaunch&&!File.Exists(Path.Combine(AppContext.BaseDirectory, "LiveMeter.dll"))) : null;
        if(updates!=null)main.BindUpdates(updates);
        Application.Run(main);
        return 0;
    }

    static int HudDump(string folder,string output)
    {
        var e=new Engine();e.LoadClock(folder);
        void Read(string file,Action<string> accept) { var tail=new Tail(Path.Combine(folder,file)); for(List<string> batch;(batch=tail.Read()).Count>0;) foreach(var line in batch)accept(line); }
        Read("hits.tsv",e.HitConfig);Read("events.tsv",e.AnimationEvent);Read("input-live.tsv",e.State);Read("state.tsv",e.State);
        var file=Directory.GetFiles(folder,"damage-result-*.tsv").FirstOrDefault() ?? Directory.GetFiles(folder,"damage-live-*.tsv").FirstOrDefault();
        if(file==null)return 1;
        Read(Path.GetFileName(file),e.Feed);
        var hud=e.Hud();
        File.WriteAllText(output,System.Text.Json.JsonSerializer.Serialize(new { feedRows=e.FeedRows,actions=hud.actions,counters=hud.effects,castEvidence=e.HudEvidence() },new System.Text.Json.JsonSerializerOptions { WriteIndented=true }));return 0;
    }

    static int ReportDump(string folder, string outFile)
    {
        var r = ReportData.Load(folder, "Battle");
        if (r == null) { File.WriteAllText(outFile, "no combat-log.json"); return 1; }
        var sb = new StringBuilder(); var ci = CultureInfo.InvariantCulture;
        sb.AppendLine($"score={r.Score} start={ReportData.ReadStart(folder)}");
        sb.AppendLine($"duration={r.Duration} enemy={r.Enemy} totalDamage={r.TotalDamage:F0} dps={r.Dps:F0}");
        foreach (var m in r.Members) sb.AppendLine($"member {m.Name} M{m.Mindscape} potential=[{m.Potential?.Label ?? "unavailable"}] weapon={ReportData.WeaponName(m.WeaponId)} R{m.WeaponRefine} sets=[{string.Join(",", m.DiscSets.Select(ReportData.SetName))}] mains=[{string.Join("/", m.Mains)}] subs=[{string.Join("/", m.Subs)}] dmg={m.Damage:F0} share={m.Share:F1}%");
        sb.AppendLine("-- stun"); foreach (var s in r.Stun) sb.AppendLine($"{s.Agent}	{s.Hits}	{s.Damage:F0}	{s.InStun:F0}	{s.OutStun:F0}	{(s.Damage > 0 ? s.InStun / s.Damage * 100 : 0):F1}%");
        sb.AppendLine("-- anomalies"); foreach (var a in r.Anomalies) sb.AppendLine($"{a.Kind} ({a.Mv}%)	{a.Hits}	{a.Damage:F0}	{a.Agent}");
        sb.AppendLine("-- categories: " + string.Join(", ", r.Categories));
        sb.AppendLine("-- skills (first 12)"); foreach (var s in r.Skills.Take(12)) sb.AppendLine($"{s.Agent}	{s.Skill}	{s.SkillId}	{s.Category}	{s.Hits}	{s.Damage:F0}	{s.Daze:F2}");
        sb.AppendLine($"-- buffs ({r.Buffs.Count})"); foreach (var b in r.Buffs.Take(40)) sb.AppendLine($"{b.Name}	{b.Holder}	{b.Group}	{b.Effect}	{b.Uptime:F1}%	dmg {b.DamageShare:F0}% build {b.BuildupShare:F0}%");
        File.WriteAllText(outFile, sb.ToString());
        return 0;
    }

    static int Dump(string feed, string state, string outFile)
    {
        var e = new Engine();
        e.LoadClock(Path.GetDirectoryName(Path.GetFullPath(feed))!);
        var tf = new Tail(feed); for (List<string> g; (g = tf.Read()).Count > 0;) foreach (var l in g) e.Feed(l);
        if (state != "-") { var ts = new Tail(state); for (List<string> g; (g = ts.Read()).Count > 0;) foreach (var l in g) e.State(l); }
        var sb = new StringBuilder();
        var (now, fight, rows) = e.Damage();
        sb.AppendLine($"feedRows={e.FeedRows} stateRows={e.StateRows} now={now:F3} fight={fight:F3} firstHit={e.FirstHit:F3}");
        foreach (var r in rows)
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{r.Name}\tdmg={r.Damage:F0}\tshare={r.Share:F1}\tdps={r.Dps:F0}\thits={r.Hits}\tcrit%={r.CritPct:F1}\tdaze={r.Daze:F0}\tbuildup={r.Buildup:F0}"));
        sb.AppendLine("-- taken " + e.TakenTotal.ToString("F0", CultureInfo.InvariantCulture));
        foreach (var (who, d) in e.TakenRows()) sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{who}\t{d:F0}"));
        sb.AppendLine("-- buffs");
        foreach (var b in e.Buffs(false, "").Take(600))
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{b.Holder}\t{b.Buff}\tuptime={b.UptimePct:F1}\tapplied={b.Applications}\tsec={b.Seconds:F1}"));
        sb.AppendLine("-- skills");
        foreach (var s in e.Skills().Take(15))
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{s.Agent}\t{s.Skill}\t{s.Damage:F0}\t{s.Share:F1}\t{s.Hits}"));
        File.WriteAllText(outFile, sb.ToString());
        return 0;
    }
}
