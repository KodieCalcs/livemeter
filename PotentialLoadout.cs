using System.Text.Json;

namespace LiveMeter;

sealed record PotentialLoadout(int? Level, int Max, bool? Enabled)
{
    public string Label => $"Potential {Level?.ToString() ?? "?"}/{Max}" +
        (Enabled == false ? " (off)" : Enabled == null ? " (state unknown)" : "");

    public static PotentialLoadout Read(JsonElement avatar)
    {
        if (!avatar.TryGetProperty("potential", out var p) || p.ValueKind != JsonValueKind.Object) return null;
        if (!p.TryGetProperty("max", out var max) || max.ValueKind != JsonValueKind.Number || !max.TryGetInt32(out int limit) || limit <= 0) return null;
        int? level = ReadLevel(p, "level", limit);
        bool? enabled = p.TryGetProperty("enabled", out var state) ? state.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null,
        } : null;
        return new(level, limit, enabled);
    }

    static int? ReadLevel(JsonElement p, string field, int max) =>
        p.TryGetProperty(field, out var value) && value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt32(out int n) && n >= 0 && n <= max ? n : null;
}
