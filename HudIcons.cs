using System.Reflection;
namespace LiveMeter;
static class HudIcons
{
    static readonly Dictionary<string,Image> images = new();
    public static Image For(string kind)
    {
        if (kind.StartsWith("Vortex:") || kind.StartsWith("Abloom:") || kind.StartsWith("Luminize:")) kind = kind[(kind.IndexOf(':')+1)..];
        string asset = kind switch {
            "Normal" or "Hold" => "Icon_Normal", "EX" => "Icon_SpecialReady",
            "Special" => "Icon_Special", "Ultimate" => "Icon_UltimateReady",
            "Chain" => "Icon_QTE", "Switch" or "DefensiveAssist" or "EvasiveAssist" => "Icon_Switch", "Dash" or "Dodge" => "Icon_Evade",
            "Burn" => "Fire", "Shock" => "Electric", "Corruption" => "Ether", "Abloom" or "Luminize" => "Icon_Special",
            "Assault" => "Physical", "Shatter" => "Ice", "Frostburn" => "Frost",
            "Windswept" or "Vortex" => "Wind", _ => kind };
        if (images.TryGetValue(asset,out var image)) return image;
        using var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("hud."+asset+".png");
        if (stream==null) return null;
        using var source=Image.FromStream(stream);
        return images[asset]=new Bitmap(source);
    }
}
