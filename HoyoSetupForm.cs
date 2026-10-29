using System.Diagnostics;

namespace LiveMeter;

/// <summary>Where the user pastes their two HoYoLAB cookie values, with the steps to find them.</summary>
sealed class HoyoSetupForm : Form
{
    readonly TextBox uid = new(), token = new();
    public bool Changed;

    public HoyoSetupForm(float s, int dpi, string problem = null)
    {
        Font F(float pt, FontStyle st = FontStyle.Regular) => Theme.Font(pt, st, dpi);
        Text = "HoYoLAB cookie"; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent; BackColor = Color.FromArgb(36, 36, 38); ForeColor = Theme.Text; Font = F(10f);
        AutoScaleMode = AutoScaleMode.None; ClientSize = new Size((int)(640 * s), (int)(640 * s));
        int pad = (int)(20 * s), w = ClientSize.Width - pad * 2, y = pad;

        Controls.Add(new Label { Text = "Read your discs from HoYoLAB", Font = F(13f, FontStyle.Bold), Left = pad, Top = y, Width = w, Height = (int)(30 * s) }); y += (int)(36 * s);
        if (problem != null)
        {
            var p = new Label { Text = problem, Left = pad, Top = y, Width = w, Height = (int)(48 * s), ForeColor = Color.FromArgb(255, 130, 120), Font = F(10f) };
            Controls.Add(p); y += p.Height + (int)(6 * s);
        }
        var steps = new Label
        {
            Left = pad, Top = y, Width = w, Height = (int)(290 * s), ForeColor = Theme.Dim, Font = F(10f),
            Text = "You do this once. The app then asks HoYoLAB for your agents' discs, the same data your Battle Record page shows.\n\n" +
                   "1.  In Chrome, open hoyolab.com and make sure you are signed in.\n" +
                   "2.  Press F12 to open the developer tools.\n" +
                   "3.  Click the \"Application\" tab (if you don't see it, click the » at the top of the tools).\n" +
                   "4.  On the left, open \"Cookies\", then click \"https://www.hoyolab.com\".\n" +
                   "5.  Find the rows named  ltuid_v2  and  ltoken_v2.  Double-click each Value and copy it (Ctrl+C).\n" +
                   "6.  Paste them in the two boxes below.\n\n" +
                   "Also make sure your Battle Chronicle is public: in HoYoLAB open your profile, Privacy, and turn Battle Chronicle on.\n\n" +
                   "Keep these two values private: they let anyone act as your HoYoLAB account. They are stored encrypted on this PC for your Windows user only, and are only ever sent to hoyolab.com.",
        };
        Controls.Add(steps); y += steps.Height + (int)(6 * s);

        Controls.Add(new Label { Text = "ltuid_v2", Left = pad, Top = y, Width = w, Height = (int)(22 * s), ForeColor = Theme.Dim, Font = F(9.5f) }); y += (int)(22 * s);
        Style(uid, F(10.5f)); uid.SetBounds(pad, y, w, (int)(30 * s)); Controls.Add(uid); y += (int)(40 * s);
        Controls.Add(new Label { Text = "ltoken_v2", Left = pad, Top = y, Width = w, Height = (int)(22 * s), ForeColor = Theme.Dim, Font = F(9.5f) }); y += (int)(22 * s);
        Style(token, F(10.5f)); token.UseSystemPasswordChar = true; token.SetBounds(pad, y, w, (int)(30 * s)); Controls.Add(token); y += (int)(46 * s);

        var saved = HoyoApi.Load(); if (saved != null && problem == null) { uid.Text = saved.Value.uid; token.Text = saved.Value.token; }
        int bh = (int)(34 * s), x = pad;
        var open = Button("Open hoyolab.com", x, y, (int)(150 * s), bh, F(9.5f), false); open.Click += (_, _) => { try { Process.Start(new ProcessStartInfo("https://www.hoyolab.com/") { UseShellExecute = true }); } catch { } };
        var save = Button("Save", ClientSize.Width - pad - (int)(100 * s), y, (int)(100 * s), bh, F(9.5f), true);
        var cancel = Button("Cancel", save.Left - (int)(96 * s), y, (int)(88 * s), bh, F(9.5f), false);
        save.Click += (_, _) =>
        {
            if (uid.Text.Trim().Length == 0 || token.Text.Trim().Length == 0) { MessageBox.Show(this, "Paste both values.", "HoYoLAB cookie"); return; }
            try { HoyoApi.Save(uid.Text.Trim(), token.Text.Trim()); Changed = true; Close(); } catch (Exception ex) { MessageBox.Show(this, "Couldn't save that: " + ex.Message, "HoYoLAB cookie"); }
        };
        cancel.Click += (_, _) => Close();
        if (HoyoApi.Saved)
        {
            var forget = Button("Forget my cookie", open.Right + (int)(10 * s), y, (int)(150 * s), bh, F(9.5f), false);
            forget.Click += (_, _) => { HoyoApi.Forget(); Changed = true; Close(); };
        }
        ClientSize = new Size(ClientSize.Width, y + bh + pad); AcceptButton = save; CancelButton = cancel;
    }

    static void Style(TextBox t, Font f) { t.Font = f; t.BackColor = Color.FromArgb(52, 52, 55); t.ForeColor = Theme.Text; t.BorderStyle = BorderStyle.FixedSingle; }
    Button Button(string text, int x, int y, int w, int h, Font f, bool accent)
    {
        var b = new Button { Text = text, Left = x, Top = y, Width = w, Height = h, FlatStyle = FlatStyle.Flat, Font = f, ForeColor = Color.White, BackColor = accent ? Theme.Accent : Color.FromArgb(60, 60, 64), UseMnemonic = false, Cursor = Cursors.Hand };
        b.FlatAppearance.BorderSize = 0; Controls.Add(b); return b;
    }
}
