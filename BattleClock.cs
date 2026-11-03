using System.Globalization;

namespace LiveMeter;

/// <summary>Maps capture timestamps onto the world's recorded simulation clock.
/// Beyond the latest sample, projects captured game-event timestamps using its recorded speed and pause state. Never advances from the PC clock.</summary>
sealed class BattleClock
{
    readonly List<(double capture, double world, double rate, bool paused)> samples = new();
    public bool Available => samples.Count > 0;
    double lastSourceWorld;
    public double Latest => Available ? samples[^1].world : 0;
    public double LatestCapture => Available ? samples[^1].capture : 0;
    public void Clear() { samples.Clear(); lastSourceWorld = 0; }
    public void Feed(string line)
    {
        var f = line.Split('\t');
        if (f.Length < 4 || f[2] == "awake") return; // Awake can still refer to the previous scene.
        if (!double.TryParse(f[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var ms) ||
            !double.TryParse(f[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var world) ||
            !double.IsFinite(ms) || !double.IsFinite(world)) return;
        double capture = ms / 1000;
        if (Available && (capture < samples[^1].capture || world < lastSourceWorld)) return;
        bool paused = f.Length > 8 && double.TryParse(f[8], NumberStyles.Float, CultureInfo.InvariantCulture, out var pause) && pause > 0;
        double rate = double.TryParse(f[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var scale) && double.IsFinite(scale) ? Math.Max(0, scale) : 1;
        double kept = Available ? Latest + (samples[^1].paused ? 0 : world - lastSourceWorld) : world;
        lastSourceWorld = world;
        var sample = (capture, kept, paused ? 0 : rate, paused);
        if (Available && capture == samples[^1].capture) samples[^1] = sample;
        else samples.Add(sample);
    }
    public double Map(double capture)
    {
        if (!Available) return capture;
        if (capture >= samples[^1].capture) {
            var last = samples[^1];
            return last.world + (capture - last.capture) * last.rate;
        }
        if (capture <= samples[0].capture) return samples[0].world;
        int lo = 0, hi = samples.Count - 1;
        while (hi - lo > 1) { int mid = (lo + hi) / 2; if (samples[mid].capture <= capture) lo = mid; else hi = mid; }
        var a = samples[lo]; var b = samples[hi];
        return a.world + (b.world - a.world) * (capture - a.capture) / (b.capture - a.capture);
    }
}
