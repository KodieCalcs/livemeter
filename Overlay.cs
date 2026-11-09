namespace LiveMeter;

using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

/// <summary>
/// A small always-on-top window for playing with: team DPS, each character's DPS, total damage, and how long each
/// character's disc set bonus was up. Drag it anywhere; right-click or the x closes it.
/// </summary>
sealed class Overlay : Form
{
    readonly Func<Engine> source;
    readonly System.Windows.Forms.Timer timer = new() { Interval = 100 };
    List<Engine.DamageRow> rows = new();
    List<Engine.SetPart> sets = new();
    double teamDps, teamDamage, fight;
    Point dragFrom; bool dragging, closeHot;
    Rectangle closeRect;

    public event Action Closed2;

    public Overlay(Func<Engine> source)
    {
        this.source = source;
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None; DoubleBuffered = true; BackColor = Color.FromArgb(24, 24, 26); Opacity = 0.93;
        Text = "Live damage meter overlay";
        timer.Tick += (_, _) => Tick(); timer.Start();
        Tick();
        FormClosed += (_, _) => { timer.Stop(); Closed2?.Invoke(); };
    }

    protected override bool ShowWithoutActivation => true; // clicking the game must keep working; the overlay never steals focus
    protected override void OnShown(EventArgs e)
    {
        SetWindowLongPtr(Handle, -20, (IntPtr)(GetWindowLongPtr(Handle, -20).ToInt64() & ~0x08000000L));
        base.OnShown(e);
    }
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x21) { m.Result = (IntPtr)3; return; } // WM_MOUSEACTIVATE / MA_NOACTIVATE
        base.WndProc(ref m);
    }
    protected override CreateParams CreateParams
    {
        get { var p = base.CreateParams; p.ExStyle |= 0x08000000; p.ExStyle &= ~0x80; return p; } // Protect initial Show; clear NOACTIVATE in OnShown for WGC.
    }

    float S => DeviceDpi / 96f;
    Font F(float pt, FontStyle st = FontStyle.Regular, bool display = false) => Theme.Font(pt, st, DeviceDpi, display);
    const int Width0 = 340;

    void Tick()
    {
        var eng = source();
        var (_, f, all) = eng.Damage();
        var team = all.FirstOrDefault(r => r.Name == "Team");
        var chars = all.Where(r => r.Name != "Team" && !r.Name.StartsWith("Counter") && !r.Name.StartsWith("#") && !r.Name.StartsWith("Anomalies") && !r.Name.EndsWith("(Bangboo)")).OrderByDescending(r => r.Damage).ToList();
        var s = eng.SetUptimes();
        double td = team?.Dps ?? 0, tdmg = team?.Damage ?? 0;
        bool changed = chars.Count != rows.Count || s.Count != sets.Count || Math.Abs(td - teamDps) > 0.5 || Math.Abs(tdmg - teamDamage) > 0.5 || chars.Zip(rows).Any(p => Math.Abs(p.First.Dps - p.Second.Dps) > 0.5 || p.First.Name != p.Second.Name)
            || s.Zip(sets).Any(p => Math.Abs(p.First.Pct - p.Second.Pct) > 0.05 || p.First.Active != p.Second.Active || p.First.Stacks != p.Second.Stacks);
        rows = chars; sets = s; teamDps = td; teamDamage = tdmg; fight = f;
        int h = HeightFor();
        if (h != Height) { Height = h; ApplyShape(); changed = true; }
        if (changed) Invalidate();
    }

    int HeightFor()
    {
        float s = S;
        float h = 14 + 52 + 6 + 20 + Math.Max(1, rows.Count) * 24 + 8;
        if (sets.Count > 0) h += 8 + 18 + sets.Count * 20 + sets.Select(p => (p.Agent, p.Set)).Distinct().Count() * 24;
        return (int)((h + 12) * s);
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Width = (int)(Width0 * S); Height = HeightFor(); ApplyShape(); }
    protected override void OnDpiChanged(DpiChangedEventArgs e) { base.OnDpiChanged(e); Width = (int)(Width0 * S); Height = HeightFor(); ApplyShape(); Invalidate(); }
    protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); ApplyShape(); }

    void ApplyShape()
    {
        using var p = Theme.Round(new RectangleF(0, 0, Width, Height), 14 * S);
        var old = Region; Region = new Region(p); old?.Dispose();
    }

    static string N(double v) => v >= 1e6 ? (v / 1e6).ToString("0.00") + "M" : v >= 1e4 ? (v / 1e3).ToString("0.0") + "k" : v.ToString("N0");

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; float s = S; int W = Width;
        g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(BackColor);
        using (var lg = new LinearGradientBrush(new Rectangle(0, 0, W, (int)(80 * s)), Theme.White(18), Theme.White(0), 90f)) g.FillRectangle(lg, 0, 0, W, (int)(80 * s));
        int pad = (int)(16 * s), y = (int)(14 * s);

        // team DPS: the one big number
        Theme.Draw(g, "TEAM DPS", F(8f, FontStyle.Bold), Theme.Faint, new Rectangle(pad, y, W / 2, (int)(14 * s)));
        Theme.Draw(g, fight > 0 ? N(teamDps) : "-", F(30f, FontStyle.Bold, true), Theme.Text, new Rectangle(pad - 1, y + (int)(12 * s), W - pad * 2, (int)(42 * s)));
        closeRect = new Rectangle(W - pad - (int)(14 * s), y - (int)(4 * s), (int)(18 * s), (int)(18 * s));
        if (closeHot) Theme.Draw(g, "×", F(13f), Theme.Dim, closeRect, true);
        // total damage, right-aligned beside the big number
        Theme.Draw(g, "TOTAL DAMAGE", F(8f, FontStyle.Bold), Theme.Faint, new Rectangle(W / 2, y + (int)(22 * s), W / 2 - pad, (int)(14 * s)), true);
        Theme.Draw(g, N(teamDamage), F(14f, FontStyle.Bold), Theme.Text, new Rectangle(W / 2, y + (int)(36 * s), W / 2 - pad, (int)(22 * s)), true);
        y += (int)(66 * s);

        using (var pen = new Pen(Theme.White(22), 1f)) g.DrawLine(pen, pad, y, W - pad, y);
        y += (int)(8 * s);

        // each character
        double top = rows.Select(r => r.Dps).DefaultIfEmpty(1).Max();
        if (rows.Count == 0) Theme.Draw(g, "Waiting for the first hit", F(9.5f), Theme.Faint, new Rectangle(pad, y, W - pad * 2, (int)(24 * s)));
        foreach (var r in rows)
        {
            var c = Theme.For(r.Name); var line = new Rectangle(pad, y, W - pad * 2, (int)(22 * s));
            float bw = top > 0 ? (float)(r.Dps / top) * line.Width : 0;
            Theme.Fill(g, new RectangleF(line.X, line.Y, Math.Max(2, bw), line.Height), 6 * s, Theme.A(c, 46));
            Theme.Fill(g, new RectangleF(line.X, line.Y + 4 * s, 3 * s, line.Height - 8 * s), 1.5f * s, c);
            Theme.Draw(g, r.Name, F(9.5f, FontStyle.Bold), Theme.Text, new Rectangle(line.X + (int)(10 * s), line.Y, line.Width - (int)(90 * s), line.Height));
            Theme.Draw(g, N(r.Dps), F(9.5f, FontStyle.Bold), Theme.Text, new Rectangle(line.Right - (int)(80 * s), line.Y, (int)(74 * s), line.Height), true);
            y += (int)(24 * s);
        }

        // disc set bonuses: per character and set, every part with whether it is up now, its uptime and its stacks
        if (sets.Count > 0)
        {
            y += (int)(8 * s);
            Theme.Draw(g, "DISC SET BONUSES", F(8f, FontStyle.Bold), Theme.Faint, new Rectangle(pad, y, W - pad * 2, (int)(14 * s)));
            y += (int)(18 * s);
            foreach (var grp in sets.GroupBy(p => (p.Agent, p.Set)))
            {
                var c = grp.Key.Agent == "Squad" ? Theme.Dim : Theme.For(grp.Key.Agent);
                Theme.Fill(g, new RectangleF(pad, y + 6 * s, 8 * s, 8 * s), 4 * s, c);
                Theme.Draw(g, grp.Key.Agent, F(9f, FontStyle.Bold), Theme.Text, new Rectangle(pad + (int)(14 * s), y, (int)(92 * s), (int)(20 * s)));
                Theme.Draw(g, grp.Key.Set, F(9f), Theme.Dim, new Rectangle(pad + (int)(106 * s), y, W - pad * 2 - (int)(106 * s), (int)(20 * s)));
                y += (int)(20 * s);
                foreach (var p in grp)
                {
                    float dx = pad + 14 * s, dy = y + 7 * s;
                    if (p.Active) { Theme.Fill(g, new RectangleF(dx, dy, 8 * s, 8 * s), 4 * s, Theme.Good); }
                    else { using var pen = new Pen(Theme.Faint, 1.2f); g.DrawEllipse(pen, dx + 0.5f, dy + 0.5f, 7 * s, 7 * s); }
                    Theme.Draw(g, p.Part, F(9f), p.Active ? Theme.Text : Theme.Dim, new Rectangle(pad + (int)(30 * s), y, W - pad * 2 - (int)(30 * s) - (int)(96 * s), (int)(20 * s)));
                    if (p.Peak > 1) Theme.Draw(g, $"x{p.Stacks}/{p.Peak}", F(9f, FontStyle.Bold), p.Stacks > 0 ? Theme.Warn : Theme.Faint, new Rectangle(W - pad - (int)(96 * s), y, (int)(44 * s), (int)(20 * s)), true);
                    Theme.Draw(g, p.Pct.ToString("0") + "%", F(9.5f, FontStyle.Bold), p.Active ? Theme.Good : Theme.Dim, new Rectangle(W - pad - (int)(48 * s), y, (int)(48 * s), (int)(20 * s)), true);
                    y += (int)(20 * s);
                }
                y += (int)(4 * s);
            }
        }
        using var rim = new Pen(Theme.White(30), 1f); using var path = Theme.Round(new RectangleF(0.5f, 0.5f, W - 1, Height - 1), 14 * S); g.DrawPath(rim, path);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        bool hot = closeRect.Contains(e.Location);
        if (hot != closeHot) { closeHot = hot; Invalidate(closeRect); }
        if (dragging) Location = new Point(Location.X + e.X - dragFrom.X, Location.Y + e.Y - dragFrom.Y);
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Right || (e.Button == MouseButtons.Left && closeRect.Contains(e.Location))) { Close(); return; }
        if (e.Button == MouseButtons.Left) { dragging = true; dragFrom = e.Location; }
    }
    protected override void OnMouseUp(MouseEventArgs e) => dragging = false;
    protected override void OnMouseLeave(EventArgs e) { if (closeHot) { closeHot = false; Invalidate(); } }
}
