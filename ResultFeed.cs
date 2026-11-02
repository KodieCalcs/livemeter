using System.Globalization;
using System.Text;

namespace LiveMeter;

/// <summary>Adapts the supplied 3.4.2 logger's schema-5 result rows to the live engine.
/// Offsets and string slots match that logger's emitted per-hit-log.mjs layout.
/// Unknown clients/schemas are deliberately not decoded with these offsets.</summary>
sealed class ResultFeed
{
    Dictionary<string, int> columns;
    bool supported;

    public string Normalize(string line)
    {
        if (line.StartsWith("#"))
        {
            if (line.Contains("schema="))
                supported = line.Split(' ').Contains("schema=5") && line.Split(' ').Contains("client=CNBetaWin3.4.2");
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
        if (!supported) return null;
        string Get(string key) => columns.TryGetValue(key, out int i) && i < fields.Length ? fields[i] : "";
        try
        {
            byte[] result = Convert.FromHexString(Get("result_hex"));
            if (result.Length < 0x290) return null;
            double damage = BitConverter.ToDouble(result, 0x1f8);
            double daze = BitConverter.ToSingle(result, 0x1ac);
            double buildup = BitConverter.ToSingle(result, 0x108);
            if (!double.IsFinite(damage) || !double.IsFinite(daze) || !double.IsFinite(buildup)) return null;
            string Text(string key) => Encoding.Unicode.GetString(Convert.FromHexString(Get(key)));
            return string.Join('\t', Get("sequence"), Get("elapsed_ms"),
                "0x" + BitConverter.ToUInt64(result, 0xc8).ToString("x"),
                "0x" + BitConverter.ToUInt64(result, 0x60).ToString("x"),
                damage.ToString("R", CultureInfo.InvariantCulture), result[0x11c] == 0 ? "0" : "1",
                daze.ToString("R", CultureInfo.InvariantCulture), buildup.ToString("R", CultureInfo.InvariantCulture),
                Text("a8s10_hex"), Text("a8s18_hex"));
        }
        catch (FormatException) { return null; }
    }
}
