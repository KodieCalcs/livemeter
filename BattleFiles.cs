namespace LiveMeter;

static class BattleFiles
{
    public static string LatestCapture(IEnumerable<string> paths) => paths
        .OrderByDescending(File.GetCreationTimeUtc).FirstOrDefault() ?? "";
    public static bool HudMatchesCapture(string selected,string latest) => selected.Length>0 &&
        string.Equals(selected,latest,StringComparison.OrdinalIgnoreCase) &&
        !Path.GetFileName(Path.GetDirectoryName(latest)).StartsWith("after battle",StringComparison.OrdinalIgnoreCase) &&
        !Path.GetFileName(Path.GetDirectoryName(latest)).Equals("lobby",StringComparison.OrdinalIgnoreCase);
    public static bool ListInHistory(string feed, string currentFeed) =>
        !string.Equals(feed, currentFeed, StringComparison.OrdinalIgnoreCase) ||
        File.Exists(Path.Combine(Path.GetDirectoryName(feed)!, "combat-log.json"));
}
