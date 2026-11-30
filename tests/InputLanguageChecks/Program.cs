using System.Globalization;
using System.Reflection;
using System.Windows.Forms;

class Checks
{
    [STAThread]
    static int Main(string[] args)
    {
        void Check(bool condition, string name)
        {
            if (!condition) throw new Exception(name);
            Console.WriteLine("PASS: " + name);
        }

        bool expectRejection = args.Contains("--expect-invariant-rejection");

        var assembly = Assembly.LoadFrom(Path.GetFullPath(args[0]));
        var initialize = assembly.GetType("LiveMeter.AppCulture").GetMethod("Initialize");
        if (!expectRejection)
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("fr-FR");
            initialize.Invoke(null, null);
            Check(CultureInfo.CurrentCulture.Equals(CultureInfo.InvariantCulture) &&
                  CultureInfo.CurrentUICulture.Equals(CultureInfo.InvariantCulture), "app keeps invariant formatting under a non-English user culture");
            Check(1.5.ToString() == "1.5" && double.Parse("1.5") == 1.5, "existing decimal parsing and display remain unchanged");
            Check(Task.Run(() => CultureInfo.CurrentCulture.Equals(CultureInfo.InvariantCulture)).GetAwaiter().GetResult(), "background work inherits invariant formatting");
            Check(CultureInfo.GetCultureInfo(0x0c01).Name == "ar-EG", "reported keyboard culture can be resolved");
        }

        var textBoxType = assembly.GetType("LiveMeter.GuiTextBox");
        using var form = new Form();
        using var textBox = (TextBox)Activator.CreateInstance(textBoxType, nonPublic: true);
        form.Controls.Add(textBox);
        _ = form.Handle;
        int changes = 0;
        form.InputLanguageChanged += (_, e) =>
        {
            Check(e.InputLanguage.Culture.LCID == 0x0c01, "language change reaches WinForms with the requested culture");
            changes++;
        };
        var message = Message.Create(textBox.Handle, 0x51 /* WM_INPUTLANGCHANGE */, IntPtr.Zero, new IntPtr(0x0c01));
        var wndProc = textBoxType.GetMethod("WndProc", BindingFlags.Instance | BindingFlags.NonPublic);
        try { wndProc.Invoke(textBox, new object[] { message }); }
        catch (TargetInvocationException ex) when (expectRejection && ex.InnerException is CultureNotFoundException)
        {
            Console.WriteLine("PASS: old invariant runtime reproduces CultureNotFoundException through the real GuiTextBox input-language message");
            return 0;
        }
        if (expectRejection) throw new Exception("Old runtime did not reproduce the reported exception");
        Check(changes == 1, "real GuiTextBox dispatch completes without swallowing the input-language message");
        return 0;
    }
}
