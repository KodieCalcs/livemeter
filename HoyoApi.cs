using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LiveMeter;

/// <summary>
/// Reads an agent's equipped drive discs from the HoYoLAB Battle Chronicle with the user's own cookie values (ltuid_v2 and ltoken_v2).
/// The values are kept next to the exe, encrypted for this Windows user, and are only ever sent to hoyolab.com.
/// </summary>
static class HoyoApi
{
    const string Salt = "6s25p5ox5y14umn1p61aqyyvbvvl3lrt";
    const string Record = "https://sg-act-public-api.hoyolab.com/event/game_record_zzz/api/zzz";
    const string Cards = "https://sg-public-api.hoyolab.com/event/game_record/card/wapi/getGameRecordCard";
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(25) };
    static readonly string file = Path.Combine(AppContext.BaseDirectory, "livemeter-hoyolab.dat");
    public static string LastRaw = "";

    /// <summary>Raised for a rejected cookie, so the caller can ask for it again.</summary>
    public sealed class CookieRejected : Exception { public CookieRejected(string m) : base(m) { } }

    // ---------- the saved cookie values ----------
    public static bool Saved => File.Exists(file);
    public static (string uid, string token)? Load()
    {
        try
        {
            if (!File.Exists(file)) return null;
            var plain = Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(file), null, DataProtectionScope.CurrentUser)).Split('\n');
            return plain.Length >= 2 && plain[0].Length > 0 && plain[1].Length > 0 ? (plain[0].Trim(), plain[1].Trim()) : null;
        }
        catch { return null; }
    }
    public static void Save(string uid, string token) =>
        File.WriteAllBytes(file, ProtectedData.Protect(Encoding.UTF8.GetBytes(uid.Trim() + "\n" + token.Trim()), null, DataProtectionScope.CurrentUser));
    public static void Forget() { try { File.Delete(file); } catch { } }

    // ---------- requests ----------
    static string Ds()
    {
        long t = DateTimeOffset.UtcNow.ToUnixTimeSeconds(); const string letters = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ";
        var r = new string(Enumerable.Range(0, 6).Select(_ => letters[Random.Shared.Next(letters.Length)]).ToArray());
        var hash = Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes($"salt={Salt}&t={t}&r={r}"))).ToLowerInvariant();
        return $"{t},{r},{hash}";
    }

    static async Task<JsonElement> Get(string url, (string uid, string token) login)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("Cookie", $"ltuid_v2={login.uid}; ltoken_v2={login.token}");
        req.Headers.TryAddWithoutValidation("DS", Ds());
        req.Headers.TryAddWithoutValidation("x-rpc-app_version", "1.5.0");
        req.Headers.TryAddWithoutValidation("x-rpc-client_type", "5");
        req.Headers.TryAddWithoutValidation("x-rpc-language", "en-us");
        req.Headers.TryAddWithoutValidation("x-rpc-lang", "en-us");
        req.Headers.TryAddWithoutValidation("Origin", "https://act.hoyolab.com");
        req.Headers.TryAddWithoutValidation("Referer", "https://act.hoyolab.com/");
        req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36");
        using var resp = await http.SendAsync(req);
        var text = await resp.Content.ReadAsStringAsync(); LastRaw = text;
        using var doc = JsonDocument.Parse(text); var root = doc.RootElement.Clone();
        int code = root.TryGetProperty("retcode", out var rc) ? rc.GetInt32() : 0;
        if (code != 0)
        {
            string msg = root.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "";
            if (code is -100 or -10001) throw new CookieRejected("HoYoLAB doesn't accept those cookie values (code " + code + "). Copy ltuid_v2 and ltoken_v2 again; they may have expired or been pasted wrong.");
            throw new Exception(code switch
            {
                10102 => "HoYoLAB says your Battle Chronicle isn't public. In HoYoLAB open your profile, Privacy, and turn on Battle Chronicle, then try again.",
                _ => $"HoYoLAB answered code {code}: {msg}"
            });
        }
        return root.GetProperty("data");
    }

    public sealed record Agent(int Id, string Name, int Level);

    /// <summary>The account's Zenless Zone Zero uid and server, found from the cookie itself.</summary>
    public static async Task<(string uid, string server)> FindRole((string uid, string token) login)
    {
        var data = await Get($"{Cards}?uid={Uri.EscapeDataString(login.uid)}", login);
        foreach (var card in data.GetProperty("list").EnumerateArray())
            if (card.TryGetProperty("game_id", out var g) && g.GetInt32() == 8)
                return (card.GetProperty("game_role_id").GetString()!, card.GetProperty("region").GetString()!);
        throw new Exception("That HoYoLAB account has no Zenless Zone Zero character on its Battle Chronicle.");
    }

    public static async Task<List<Agent>> Agents((string uid, string token) login, (string uid, string server) role)
    {
        var data = await Get($"{Record}/avatar/basic?server={role.server}&role_id={role.uid}", login);
        var list = new List<Agent>();
        foreach (var a in data.GetProperty("avatar_list").EnumerateArray())
        {
            string name = Str(a, "name_mi18n") ?? Str(a, "full_name_mi18n") ?? Str(a, "name") ?? "Agent " + a.GetProperty("id").GetInt32();
            list.Add(new Agent(a.GetProperty("id").GetInt32(), name, a.TryGetProperty("level", out var lv) && lv.ValueKind == JsonValueKind.Number ? lv.GetInt32() : 0));
        }
        return list.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    static string Str(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>The discs one agent has equipped.</summary>
    public static async Task<List<ScannedDisc>> Discs((string uid, string token) login, (string uid, string server) role, int agentId)
    {
        var data = await Get($"{Record}/avatar/info?server={role.server}&role_id={role.uid}&id_list%5B%5D={agentId}", login);
        return Parse(data.GetProperty("avatar_list")[0]);
    }

    /// <summary>Turns an avatar_list entry (its "equip" array) into the same row texts the picture reader produces, so one parser handles both.</summary>
    public static List<ScannedDisc> Parse(JsonElement agent)
    {
        var rows = new List<string>();
        if (!agent.TryGetProperty("equip", out var equip) || equip.ValueKind != JsonValueKind.Array) return new();
        foreach (var e in equip.EnumerateArray().OrderBy(x => x.TryGetProperty("equipment_type", out var p) && p.ValueKind == JsonValueKind.Number ? p.GetInt32() : 0))
        {
            int slot = e.TryGetProperty("equipment_type", out var et) && et.ValueKind == JsonValueKind.Number ? et.GetInt32() : 0;
            string name = Str(e, "name") ?? "";
            if (!System.Text.RegularExpressions.Regex.IsMatch(name, @"\[\d\]"))
            {
                string set = e.TryGetProperty("equip_suit", out var es) && es.ValueKind == JsonValueKind.Object ? Str(es, "name") ?? "" : "";
                name = $"{(set.Length > 0 ? set : name)} [{slot}]";
            }
            rows.Add(name);
            rows.Add("Lv. " + (e.TryGetProperty("level", out var lv) && lv.ValueKind == JsonValueKind.Number ? lv.GetInt32() : 15));
            foreach (var key in new[] { "main_properties", "properties" })
                if (e.TryGetProperty(key, out var props) && props.ValueKind == JsonValueKind.Array)
                    foreach (var p in props.EnumerateArray())
                        rows.Add($"{Str(p, "property_name")} {Str(p, "base")}");
        }
        var discs = new Dictionary<int, ScannedDisc>();
        DiscScan.ParseRows(rows, discs);
        return discs.Values.OrderBy(d => d.Slot).ToList();
    }
}
