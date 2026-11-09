using System.Text.Json;
using System.Text.RegularExpressions;

namespace LiveMeter;

// Display-only: never replace the raw target identity used by report arithmetic.
static class EnemyNames
{
    static readonly Dictionary<string,string> catalog=Names.EnemyCatalog.ToDictionary(p=>p.Key[8..],p=>p.Value,StringComparer.Ordinal);
    static readonly Regex marker=new(@"(?<![A-Za-z0-9])(?:Monster_)?(?<code>"+string.Join("|",catalog.Keys.OrderByDescending(c=>c.Length).Select(Regex.Escape))+@")(?![A-Za-z0-9])",RegexOptions.Compiled|RegexOptions.CultureInvariant);
    static readonly Regex generic=new(@"^(?:enemy|monster|target)(?:$|[\s_(#])|^#\d",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);

    public static string Resolve(string folder,string raw)
    {
        raw=raw?.Trim()??"";
        if(raw.StartsWith("Monster_",StringComparison.Ordinal))return catalog.TryGetValue(raw[8..],out var direct)?direct:"Unknown enemy ("+raw[8..]+")";
        if(raw.Length>0&&!generic.IsMatch(raw))return raw;
        try{
            using var doc=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder,"combat-log.json")));
            return FromLog(doc.RootElement,raw);
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(JsonException){}
        return "Unknown enemy";
    }

    internal static string FromLog(JsonElement root,string target)
    {
        var evidence=new HashSet<string>(StringComparer.Ordinal);
        // Only metadata attached to this exact enemy counts. Ally abilities,
        // summons and unrelated enemies elsewhere in the file must not identify it.
        Collect("buffSpans","holder",new[]{"buff"});
        Collect("abilitySpecials","holder",new[]{"ability"});
        Collect("casts","member",new[]{"ability","other_skills"});
        Collect("skillStarts","member",new[]{"skill"});
        Collect("zoneTags","entity",new[]{"tag"});
        int best=0;var candidates=new HashSet<string>(StringComparer.Ordinal);
        var corroboration=new Dictionary<string,HashSet<string>>(StringComparer.Ordinal);
        var variants=new HashSet<string>(StringComparer.Ordinal);
        foreach(string value in evidence)foreach(Match match in marker.Matches(value)){
            if(value.Contains("Camera",StringComparison.OrdinalIgnoreCase))continue; // Shared camera helpers are not an identity.
            // Explicit graph/entity roots outrank shared phase/animation helpers.
            string prefix=value[..match.Index];
            int tier=prefix.EndsWith("Graph_",StringComparison.Ordinal)||match.Value.StartsWith("Monster_",StringComparison.Ordinal)?3:2;
            string code=match.Groups["code"].Value;
            if(tier==2&&code.Contains('_')){variants.Add(code[..code.IndexOf('_')]);continue;} // Shared variant helpers are not proof of a variant.
            string name=catalog[code];
            if(!corroboration.TryGetValue(name,out var markers))corroboration[name]=markers=new(StringComparer.Ordinal);
            markers.Add(value);
            if(tier<best)continue;
            if(tier>best){best=tier;candidates.Clear();}
            candidates.Add(name);
        }
        if(candidates.Count!=1)return "Unknown enemy";
        string chosen=candidates.Single();
        if(best<3&&corroboration[chosen].Count<2)return "Unknown enemy";
        bool uncertainVariant=best<3&&variants.Any(code=>catalog.TryGetValue(code,out var name)&&name==chosen);
        return chosen+(uncertainVariant?" (variant unconfirmed)":"");

        void Collect(string name,string owner,string[] fields){
            if(root.ValueKind!=JsonValueKind.Object||!root.TryGetProperty(name,out var t)||t.ValueKind!=JsonValueKind.Object||!t.TryGetProperty("columns",out var columns)||!t.TryGetProperty("rows",out var rows)||columns.ValueKind!=JsonValueKind.Array||rows.ValueKind!=JsonValueKind.Array)return;
            var cols=columns.EnumerateArray().Select(c=>c.ValueKind==JsonValueKind.String?c.GetString():"").ToArray();int oi=Array.IndexOf(cols,owner);if(oi<0)return;
            var indices=fields.Select(f=>Array.IndexOf(cols,f)).Where(i=>i>=0).ToArray();
            foreach(var row in rows.EnumerateArray()){
                if(row.ValueKind!=JsonValueKind.Array||Cell(row,oi)!=target)continue;
                foreach(int i in indices){var value=Cell(row,i);if(value.Length>0)evidence.Add(value);}
            }
            string Cell(JsonElement row,int i){
                if(i>=row.GetArrayLength())return "";var cell=row[i];
                if(cell.ValueKind==JsonValueKind.Number&&cell.TryGetInt32(out int index)&&t.TryGetProperty("values",out var values)&&values.ValueKind==JsonValueKind.Object&&values.TryGetProperty(cols[i],out var dictionary)&&dictionary.ValueKind==JsonValueKind.Array&&index>=0&&index<dictionary.GetArrayLength())cell=dictionary[index];
                return cell.ValueKind==JsonValueKind.String?cell.GetString()??"":"";
            }
        }
    }
}
