using System.Globalization;
using System.Text;
using System.Text.Json;

namespace LiveMeter;

static class Logger344Checks
{
    static void Equal(double actual, double expected, string label)
    {
        if (Math.Abs(actual - expected) > 0.000001) throw new Exception($"{label}: {actual} != {expected}");
    }
    static string Hex(string value) => Convert.ToHexString(Encoding.Unicode.GetBytes(value));
    static readonly string[] EmittedHeader = ReadHeader();
    static string[] ReadHeader()
    {
        using var stream = typeof(Logger344Checks).Assembly.GetManifestResourceStream("damage-result-344-header.txt");
        using var reader = new StreamReader(stream ?? throw new Exception("Missing extracted logger header fixture"));
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.TrimEnd('\r').Replace("\\t", "\t")).ToArray();
    }
    static string Header => EmittedHeader[1];
    static string MakeRow(Dictionary<string, string> values) => string.Join('\t', Header.Split('\t').Select(k => values.GetValueOrDefault(k, "")));

    // Independent fixture constants from the supplied 3.4.4 logger's emitted
    // per-hit-log.mjs LAYOUTS entry and damage_ceil reader, not the app layout.
    static string Row(int sequence, int elapsed, double applied = 1200, byte crit = 3)
    {
        var bytes = new byte[0x2b0];
        BitConverter.TryWriteBytes(bytes.AsSpan(0x50), 0x123UL);
        BitConverter.TryWriteBytes(bytes.AsSpan(0x80), 0x456UL);
        BitConverter.TryWriteBytes(bytes.AsSpan(0x118), 987654321.75); // intermediate damage must not enter totals
        BitConverter.TryWriteBytes(bytes.AsSpan(0x268), applied);
        // Old final-damage slots must not supply this build's damage. The old
        // 0x1f8 double overlaps the current daze float, which is written last.
        BitConverter.TryWriteBytes(bytes.AsSpan(0x1c0), 7654321d);
        BitConverter.TryWriteBytes(bytes.AsSpan(0x1f8), 5432109d);
        BitConverter.TryWriteBytes(bytes.AsSpan(0x1fc), 12.5f);
        BitConverter.TryWriteBytes(bytes.AsSpan(0x14c), 4.25f);
        BitConverter.TryWriteBytes(bytes.AsSpan(0xf8), 203);
        bytes[0x1d8] = crit;
        return MakeRow(new()
        {
            ["sequence"] = sequence.ToString(), ["elapsed_ms"] = elapsed.ToString(), ["result_hex"] = Convert.ToHexString(bytes),
            ["a8s10_length"] = "12", ["a8s10_hex"] = Hex("Kafka_Normal"),
            ["a8s20_length"] = "20", ["a8s20_hex"] = Hex("Kafka_AttackProperty"),
            ["a8s28_length"] = "15", ["a8s28_hex"] = Hex("unrelated-other")
        });
    }
    static void Start(Engine engine)
    {
        engine.Feed(EmittedHeader[0]);
        engine.Feed(Header);
    }
    public static void Run()
    {
        var decoder = new ResultFeed();
        decoder.Normalize(EmittedHeader[0]);
        decoder.Normalize(Header);
        var row = Row(1, 1000);
        var cells = decoder.Normalize(row)?.Split('\t') ?? throw new Exception("3.4.4 result rejected");
        if (cells[2] != "0x123" || cells[3] != "0x456" || cells[5] != "1" || cells[12] != "Electric")
            throw new Exception("3.4.4 entity, crit or element layout");
        Equal(double.Parse(cells[4], CultureInfo.InvariantCulture), 1200, "3.4.4 applied final damage");
        Equal(double.Parse(cells[6], CultureInfo.InvariantCulture), 12.5, "3.4.4 applied daze");
        Equal(double.Parse(cells[7], CultureInfo.InvariantCulture), 4.25, "3.4.4 applied buildup");
        if (cells[8] != "Kafka_Normal" || cells[9] != "Kafka_AttackProperty")
            throw new Exception("3.4.4 ordered ability/property slots");
        var invalid = row.Split('\t');
        int resultIndex = Array.IndexOf(Header.Split('\t'), "result_hex");
        invalid[resultIndex] = "00";
        if (decoder.Normalize(string.Join('\t', invalid)) != null) throw new Exception("3.4.4 truncated result accepted");
        invalid[resultIndex] = "invalid";
        if (decoder.Normalize(string.Join('\t', invalid)) != null) throw new Exception("3.4.4 malformed result accepted");
        var nonfinite = Convert.FromHexString(row.Split('\t')[resultIndex]);
        BitConverter.TryWriteBytes(nonfinite.AsSpan(0x268), double.PositiveInfinity);
        invalid[resultIndex] = Convert.ToHexString(nonfinite);
        if (decoder.Normalize(string.Join('\t', invalid)) != null) throw new Exception("3.4.4 nonfinite damage accepted");
        decoder.Normalize("# schema=99 client=CNBetaWin3.4.4");
        if (decoder.Normalize(row) != null) throw new Exception("Unknown 3.4.4 schema accepted");
        decoder.Normalize("# schema=5 client=CNBetaWin3.4.6");
        if (decoder.Normalize(row) != null) throw new Exception("Unknown client accepted with 3.4.4 layout");
        Console.WriteLine("PASS 3.4.4 applied final damage, entities, crit, daze, buildup, element, slots and invalid-row rejection");

        foreach (var (client, first, second) in new[]
            { ("CNBetaWin3.4.2", 0x98, 0xa8), ("CNBetaWin3.4.3", 0x48, 0xc8), ("CNBetaWin3.4.4", 0x98, 0xa0) })
        {
            var oldDecoder = new ResultFeed();
            oldDecoder.Normalize($"# schema=5 client={client}");
            oldDecoder.Normalize(Header);
            oldDecoder.Config("elapsed_ms\tskillId\tattackEffect\tgroundHitEffect\tdownHitEffect\tskyHitEffect");
            oldDecoder.Config("0\t1581007\t0x1234\t0\t0\t0");
            oldDecoder.Config("0\t1581007\t0\t0x6789\t0\t0");
            var oldBytes = new byte[0x2b0];
            BitConverter.TryWriteBytes(oldBytes.AsSpan(first), 0x1234UL);
            BitConverter.TryWriteBytes(oldBytes.AsSpan(second), 0x6789UL);
            var oldRow = row.Split('\t');
            oldRow[resultIndex] = Convert.ToHexString(oldBytes);
            if (oldDecoder.Normalize(string.Join('\t', oldRow))?.Split('\t')[10] != "1581007")
                throw new Exception(client + " exact effect-pointer skill attribution");
            oldDecoder.Config("0\t1581008\t0x1234\t0\t0\t0");
            if (oldDecoder.Normalize(string.Join('\t', oldRow))?.Split('\t')[10] != "0")
                throw new Exception(client + " ambiguous effect pointer fabricated skill ID");
        }
        Console.WriteLine("PASS 3.4.2/3.4.3/3.4.4 exact native effect-pointer skill attribution and ambiguity rejection");

        var live = new Engine();
        Start(live);
        live.Clock("0\t1\tupdate\t0\t0\t1\t1\t0\t0\t0.1");
        live.Feed(Row(1, 1000));
        live.Feed(Row(2, 11000)); // damage file may flush before its clock sample
        live.Clock("11000\t1\tupdate\t11\t0\t1\t1\t0\t0\t0.1");
        Equal(live.Team.Damage, 2400, "3.4.4 growing live damage");
        Equal(live.Damage().fight, 10, "3.4.4 growing live duration");
        Equal(live.Damage().rows.Single(x => x.Name == "Team").Dps, 240, "3.4.4 growing live DPS");
        live.Clock("11000\t1\tupdate\t11\t0\t1\t1\t0\t1\t0.1");
        live.State("21000\tztag\tx\t\t\t\t\t\t\t\tPausedMenuCallback");
        live.Clock("31000\t1\tupdate\t31\t0\t1\t1\t0\t1\t0.1");
        Equal(live.Damage().fight, 10, "3.4.4 paused duration");
        Equal(live.Damage().rows.Single(x => x.Name == "Team").Dps, 240, "3.4.4 paused DPS");
        live.Clock("31000\t1\tupdate\t31\t0\t1\t1\t0\t0\t0.1");
        live.Feed(Row(3, 36000, 600, 0));
        live.Clock("36000\t1\tupdate\t36\t0\t1\t1\t0\t0\t0.1");
        Equal(live.Team.Damage, 3000, "3.4.4 resumed damage");
        Equal(live.Damage().fight, 15, "3.4.4 resumed duration");
        Equal(live.Damage().rows.Single(x => x.Name == "Team").Dps, 200, "3.4.4 resumed DPS");
        Console.WriteLine("PASS 3.4.4 growing raw result feed, delayed clock flush, pause and resume DPS");

        byte[] packet = [0x0a, 0x05, 0xd8, 0x01, 0xee, 0xf9, 0x03]; // wrapper1 / score27=64750
        if (SettlementScore.Read(packet, "CNBetaWin3.4.4") != 64750 ||
            SettlementScore.Read(packet, "CNBetaWin3.4.3") != null ||
            SettlementScore.Read(packet[..^1], "CNBetaWin3.4.4") != null)
            throw new Exception("3.4.4 score wrapper or malformed/wrong-client rejection");
        string folder = Path.Combine(Path.GetTempPath(), "livemeter-344-report-" + Guid.NewGuid());
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllBytes(Path.Combine(folder, "endbattle_fixture.pb"), packet);
            File.WriteAllText(Path.Combine(folder, "combat-log.json"), JsonSerializer.Serialize(new
            {
                gameVersion = "CNBetaWin3.4.4", durationSeconds = 15,
                startingStats = new[] { new { member = "Kafka" } },
                hits = new
                {
                    columns = new[] { "time_s", "attacker", "target", "skill_id", "ability", "attack_tags", "damage", "daze", "anomaly_buildup", "during_stun", "crit" },
                    rows = new object[][] { new object[] { 1, "Kafka", "Boss", "1651001", "Kafka_Normal", "AttackNormal", 2400, 12.5, 4.25, "No", "Yes" }, new object[] { 15, "Kafka", "Boss", "1651001", "Kafka_Normal", "AttackNormal", 600, 0, 0, "No", "No" } }
                }
            }));
            var report = ReportData.Load(folder, "3.4.4 fixture") ?? throw new Exception("3.4.4 report missing");
            if (report.Score != 64750 || report.Members.Single().Name != "Kafka" || report.Enemy != "Boss" || report.Skills.Count == 0)
                throw new Exception("3.4.4 settled report score, team or skills missing");
            Equal(report.TotalDamage, 3000, "3.4.4 settled report damage");
            Equal(report.Dps, 200, "3.4.4 settled report DPS");
        }
        finally { Directory.Delete(folder, true); }
        Console.WriteLine("PASS 3.4.4 settlement score and full settled ReportData.Load");
    }
}
