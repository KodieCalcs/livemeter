using System.Drawing.Text;
using System.Reflection;
using System.Runtime.InteropServices;

namespace LiveMeter;

// Keep the collection and its unmanaged font data alive for the process lifetime.
static class OverlayFont
{
    static readonly PrivateFontCollection fonts = new();
    static readonly IntPtr memory;
    public static readonly FontFamily Family;
    static OverlayFont()
    {
        using var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("hud.font.MontHeavy.ttf")
            ?? throw new InvalidOperationException("Embedded overlay font missing");
        using var data=new MemoryStream();stream.CopyTo(data);var bytes=data.ToArray();
        memory=Marshal.AllocCoTaskMem(bytes.Length);Marshal.Copy(bytes,0,memory,bytes.Length);
        fonts.AddMemoryFont(memory,bytes.Length);
        Family=fonts.Families.Single();
    }
}
