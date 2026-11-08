namespace LiveMeter;

// Shared presentation row. Stacks is the numeric badge slot; V2 supplies cumulative move/proc counts.
static class OverlayFeed
{
    public sealed record Row(string Key, string Agent, string Label, int? Stacks, double? Remaining, double? Duration, double Age, string Icon = "", bool Held = false);
}
