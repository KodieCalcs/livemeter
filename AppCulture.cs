using System.Globalization;

namespace LiveMeter;

static class AppCulture
{
    public static void Initialize()
    {
        // Keep existing English/invariant formatting while allowing WinForms to
        // resolve real cultures for keyboard layouts and IME language changes.
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
    }
}
