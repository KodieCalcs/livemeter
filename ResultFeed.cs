using System.Globalization;
using System.Text;

namespace LiveMeter;

/// <summary>Adapts the supplied logger's versioned schema-5 result rows to the live engine.
/// Offsets and string slots match that logger's emitted per-hit-log.mjs layout.
/// Unknown clients/schemas are deliberately not decoded with these offsets.</summary>
sealed class ResultFeed
{
    Dictionary<string, int> columns;
    sealed record Layout(int Attacker, int Target, int Damage, int Crit, int Daze, int Buildup, string PropertyColumn);
    static readonly Layout Version342 = new(0xc8, 0x60, 0x1f8, 0x11c, 0x1ac, 0x108, "a8s18_hex");
    static readonly Layout Version343 = new(0xa0, 0x58, 0x1c0, 0x1a0, 0x178, 0x120, "a8s20_hex");
    Layout layout;

    public string Normalize(string line)
    {
        if (line.StartsWith("#"))
        {
            if (line.Contains("schema="))
            {
                var tokens = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                layout = !tokens.Contains("schema=5") ? null
                    : tokens.Contains("client=CNBetaWin3.4.2") ? Version342
                    : tokens.Contains("client=CNBetaWin3.4.3") ? Version343 : null;
            }
            return null;
        }
        var fields = line.Split('\t');
        if (fields[0] == "sequence")
        {
            columns = fields.Contains("result_hex")
                ? fields.Select((name, index) => (name, index)).ToDictionary(p => p.name, p => p.index)
                : null;
            return null;
        }
        if (columns == null) return line; // Existing damage-live format.
        if (layout == null) return null;
        string Get(string key) => columns.TryGetValue(key, out int i) && i < fields.Length ? fields[i] : "";
        try
        {
            byte[] result = Convert.FromHexString(Get("result_hex"));
            if (result.Length < 0x290) return null;
            double damage = BitConverter.ToDouble(result, layout.Damage);
            double daze = BitConverter.ToSingle(result, layout.Daze);
            double buildup = BitConverter.ToSingle(result, layout.Buildup);
            if (!double.IsFinite(damage) || !double.IsFinite(daze) || !double.IsFinite(buildup)) return null;
            string Text(string key) => Encoding.Unicode.GetString(Convert.FromHexString(Get(key)));
            return string.Join('\t', Get("sequence"), Get("elapsed_ms"),
                "0x" + BitConverter.ToUInt64(result, layout.Attacker).ToString("x"),
                "0x" + BitConverter.ToUInt64(result, layout.Target).ToString("x"),
                damage.ToString("R", CultureInfo.InvariantCulture), result[layout.Crit] == 0 ? "0" : "1",
                daze.ToString("R", CultureInfo.InvariantCulture), buildup.ToString("R", CultureInfo.InvariantCulture),
                Text("a8s10_hex"), Text(layout.PropertyColumn));
        }
        catch (FormatException) { return null; }
    }
}
