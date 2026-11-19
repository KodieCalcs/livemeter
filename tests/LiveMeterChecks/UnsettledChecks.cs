namespace LiveMeter;

static class UnsettledChecks
{
    public static void Run()
    {
        var e=new Engine();
        foreach(var sample in new[]{"0\t1\tupdate\t0", "10000\t1\tupdate\t10", "20000\t1\tupdate\t10.0000001", "30000\t1\tupdate\t20"}) e.Clock(sample);
        foreach(var (ms,damage) in new[]{(1000,100),(15000,200),(25000,300),(29000,400)})
            e.Feed($"{ms}\t{ms}\ta\tb\t{damage}\t0\t1\t2\tKafka_Normal\tKafka_AttackProperty");
        var timeline=e.DamageTimeline();
        if(timeline.Length<2 || timeline.Any(p=>!double.IsFinite(p.dps)||p.dps>2000)) throw new Exception("Hitstop amplifies timeline DPS");
        double width=timeline[1].time-timeline[0].time;
        if(Math.Abs(timeline.Sum(p=>p.dps*width)-1000)>.001)throw new Exception("Timeline loses damage in hitstop");
        Console.WriteLine("PASS combat-time DPS bins retain all damage without near-zero hitstop division");
        var folder=Path.Combine(Path.GetTempPath(),"livemeter-unsettled-"+Guid.NewGuid());Directory.CreateDirectory(folder);
        try {
            if(ReportData.Load(folder,"Empty")!=null)throw new Exception("Empty folder manufactured report");
            File.WriteAllText(Path.Combine(folder,"timescale.tsv"),"0\t1\tupdate\t0\n10000\t1\tupdate\t10\n");
            var path=Path.Combine(folder,"damage-live-test.tsv");
            File.WriteAllText(path,"sequence\telapsed_ms\tattacker\ttarget\tdamage\tcrit\tdaze\tbuildup\tability\tprop\n1\t1000\ta\tb\t100\t1\t5\t6\tKafka_Normal\tKafka_AttackProperty\n2\t5000\ta\tb\t300\t0\t7\t8\tKafka_Normal\tKafka_AttackProperty\n3\t6000\tb\ta\t900\t0\t0\t0\tMonster_Boss_Normal\tMonster_Boss_AttackProperty\n");
            var before=File.ReadAllBytes(path);
            var r=ReportData.Load(folder,"Abandoned")??throw new Exception("Unsettled report missing");
            if(!r.Unsettled || !r.BuffEffectsUnavailable || r.Score!=null || r.TotalDamage!=400 || r.TotalDaze!=12 || r.Hits.Count!=2 || r.Members.Single().Name!="Kafka" || r.Skills.Count!=1 || r.CritPct!=50 || Math.Abs(r.Duration-4)>.001)
                throw new Exception("Unsettled hit/member/skill/clock accounting or missing-data status");
            if(!File.ReadAllBytes(path).SequenceEqual(before)||File.Exists(Path.Combine(folder,"combat-log.json")))throw new Exception("Report modified capture");
            File.Delete(path);
            File.WriteAllText(Path.Combine(folder,"damage-result-unknown.tsv"),"# schema=5 client=CNBetaWin9.9.9\nsequence\telapsed_ms\tresult_hex\n1\t1\t00\n");
            if(ReportData.Load(folder,"Unknown")!=null)throw new Exception("Unknown result schema manufactured report");
            Console.WriteLine("PASS unsettled report: team damage, enemy exclusion, skills, crit, clock, no invented settlement or capture writes");
        } finally { Directory.Delete(folder,true); }
    }
}
