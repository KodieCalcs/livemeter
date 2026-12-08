using System.Reflection;
using System.Text.Json;

namespace LiveMeter;

static class OverlayCatalog
{
    public sealed record Move(string Key, string Label, string Name, string Icon, int[] Ids);
    public sealed record Profile(int Id, string Name, string Element, List<Move> Major);
    public sealed record Skill(string Name, string Icon, string Agent, bool Hold = false, string InputMode = "direct", string HoldMode = "unknown");
    public static readonly Dictionary<string,int> AnimatorAliases = new(StringComparer.Ordinal);
    public static readonly Dictionary<int, Skill> Skills = new();
    public static readonly Dictionary<int, Profile> Agents = new();
    public static readonly Dictionary<string, int> Properties = new(StringComparer.Ordinal);
    static readonly Dictionary<string, Dictionary<string,int>> ClientProperties = new(StringComparer.Ordinal);
    public static readonly Dictionary<int, Move> MajorById = new();
    public static readonly Dictionary<string,Move> AvailableCounters = new();
    public static readonly Dictionary<int,HashSet<string>> DefaultMoves = new();
    public static readonly Dictionary<string,HashSet<string>> TeamMoves = new();
    static OverlayCatalog()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("overlay-catalog.json");
        if (stream == null) return;
        using var doc = JsonDocument.Parse(stream);
        foreach (var p in doc.RootElement.GetProperty("skills").EnumerateObject())
            Skills[int.Parse(p.Name)] = new(p.Value.GetProperty("name").GetString(), p.Value.GetProperty("icon").GetString(), p.Value.GetProperty("agent").GetString(), p.Value.TryGetProperty("hold",out var held) && held.GetBoolean(), p.Value.TryGetProperty("inputMode",out var mode) ? mode.GetString() : "direct", p.Value.TryGetProperty("holdMode",out var hm) ? hm.GetString() : "unknown");
        foreach (var p in doc.RootElement.GetProperty("properties").EnumerateObject()) Properties[p.Name] = p.Value.GetInt32();
        if(doc.RootElement.TryGetProperty("clientProperties",out var clients))
            foreach(var client in clients.EnumerateObject())
                ClientProperties[client.Name]=client.Value.EnumerateObject().ToDictionary(p=>p.Name,p=>p.Value.GetInt32(),StringComparer.Ordinal);
        if(doc.RootElement.TryGetProperty("teams",out var teams))
            foreach(var team in teams.EnumerateObject())TeamMoves[team.Name]=team.Value.EnumerateArray().Select(x=>x.GetString()).ToHashSet();
        foreach (var p in doc.RootElement.GetProperty("agents").EnumerateArray())
        {
            var moves = p.GetProperty("major").EnumerateArray().Select(m => new Move(m.GetProperty("key").GetString(), m.GetProperty("label").GetString(), m.GetProperty("name").GetString(), m.GetProperty("icon").GetString(), m.GetProperty("ids").EnumerateArray().Select(i=>i.GetInt32()).ToArray())).ToList();
            var profile = new Profile(p.GetProperty("id").GetInt32(), p.GetProperty("name").GetString(), p.GetProperty("element").GetString(), moves);
            Agents[profile.Id] = profile;
            if(p.TryGetProperty("animatorAliases",out var aliases))
                foreach(var alias in aliases.EnumerateArray())AnimatorAliases.Add(alias.GetString(),profile.Id);
            DefaultMoves[profile.Id] = p.TryGetProperty("defaultMajorKeys",out var defaults) ? defaults.EnumerateArray().Select(x=>x.GetString()).ToHashSet() : moves.Select(m=>m.Key).ToHashSet();
            foreach (var move in moves) foreach (int id in move.Ids) MajorById[id] = move;
        }
        foreach(var profile in Agents.Values){
            foreach(var move in profile.Major)AvailableCounters[move.Key]=move;
            foreach(var group in Skills.Where(p=>p.Key/1000==profile.Id).GroupBy(p=>p.Value.Name)){
                var ids=group.Select(p=>p.Key).Order().ToArray();
                if(profile.Major.Any(m=>m.Name==group.Key&&m.Ids.Order().SequenceEqual(ids)))continue;
                string key=profile.Id+":custom:"+group.Key;
                AvailableCounters[key]=new(key,group.Key,group.Key,group.First().Value.Icon,ids);
            }
        }
    }
    public static HashSet<string> MovesForTeam(IEnumerable<int> team)
    {
        var ids=team.Where(Agents.ContainsKey).Distinct().Order().ToArray();
        string key=string.Join(',',ids);
        return TeamMoves.TryGetValue(key,out var moves)?moves:ids.SelectMany(id=>DefaultMoves.GetValueOrDefault(id,new())).ToHashSet();
    }
    public static int PropertyId(string name, string client = null) => client != null && ClientProperties.TryGetValue(client,out var map)
        ? map.GetValueOrDefault(name ?? "") : Properties.GetValueOrDefault(name ?? "");
    public static string Short(string title) => title.Contains(':') ? title[(title.IndexOf(':')+1)..].Trim() : title;
}
