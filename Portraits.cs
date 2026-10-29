namespace LiveMeter;

/// <summary>Agent portraits, embedded in the exe as portrait.&lt;avatar id&gt;.png and found by the agent's name.</summary>
static class Portraits
{
    static readonly Dictionary<string, Bitmap> cache = new(StringComparer.OrdinalIgnoreCase);

    public static Bitmap For(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        lock (cache)
        {
            if (cache.TryGetValue(name, out var have)) return have;
            Bitmap bmp = null;
            int id = ReportData.AgentIdByName(name);
            if (id != 0)
            {
                using var s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream($"portrait.{id}.png");
                if (s != null) { using var raw = new Bitmap(s); bmp = new Bitmap(raw); }
            }
            return cache[name] = bmp;
        }
    }
}
