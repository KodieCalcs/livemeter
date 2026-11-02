using System.Globalization;

namespace LiveMeter;

/// <summary>Maps capture timestamps onto the world's recorded simulation clock.
/// Never advances just because the reader's wall clock advances.</summary>
sealed class BattleClock
{
    readonly List<(double capture, double world)> samples = new();
    public bool Available => samples.Count > 0;
    public double Latest => Available ? samples[^1].world : 0;
    public void Clear() => samples.Clear();
    public void Feed(string line)
    {
        var f = line.Split('\t');
        if (f.Length < 4 || f[2] == "awake") return; // Awake can still refer to the previous scene.
        if (!double.TryParse(f[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var ms) ||
            !double.TryParse(f[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var world) ||
            !double.IsFinite(ms) || !double.IsFinite(world)) return;
        double capture = ms / 1000;
        if (Available && (capture < samples[^1].capture || world < Latest)) return;
        if (Available && capture == samples[^1].capture) samples[^1] = (capture, world);
        else samples.Add((capture, world));
    }
    public double Map(double capture)
    {
        if (!Available) return capture;
        if (capture >= samples[^1].capture) return Latest;
        if (capture <= samples[0].capture) return samples[0].world;
        int lo = 0, hi = samples.Count - 1;
        while (hi - lo > 1) { int mid = (lo + hi) / 2; if (samples[mid].capture <= capture) lo = mid; else hi = mid; }
        var a = samples[lo]; var b = samples[hi];
        return a.world + (b.world - a.world) * (capture - a.capture) / (b.capture - a.capture);
    }
}
