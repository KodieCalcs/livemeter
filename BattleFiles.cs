namespace LiveMeter;

static class BattleFiles
{
    public static bool ListInHistory(string feed, string currentFeed) =>
        !string.Equals(feed, currentFeed, StringComparison.OrdinalIgnoreCase) ||
        File.Exists(Path.Combine(Path.GetDirectoryName(feed)!, "combat-log.json"));
}
