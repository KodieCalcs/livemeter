using System.Diagnostics;
using System.Text.Json;

namespace LiveMeter;

/// <summary>The lists the CTL tab picks from: agents, W-Engines, disc sets, stats and spreads, plus the Hadal entrances (ctl.json, built in).</summary>
static class CtlData
{
    public sealed record Stat(string Name, int Id, int[] Slots, int? Main, int? Sub);
    public sealed record Spread(string Name, string Set4, string Set2, string Slot4, string Slot5, string Slot6, Dictionary<string, int> Weights);

    public static readonly SortedDictionary<string, int> Avatars = new(StringComparer.OrdinalIgnoreCase), Weapons = new(StringComparer.OrdinalIgnoreCase), Disks = new(StringComparer.OrdinalIgnoreCase);
    public static readonly List<(string name, string type)> Hadal = new();
    public static readonly List<Stat> Stats = new();
    public static readonly List<Spread> Spreads = new();

    static CtlData()
    {
        try
        {
            using var s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("ctl.json");
            using var doc = JsonDocument.Parse(s!);
            var r = doc.RootElement;
            foreach (var p in r.GetProperty("avatars").EnumerateObject()) Avatars[p.Name] = p.Value.GetInt32();
            foreach (var p in r.GetProperty("weapons").EnumerateObject()) Weapons[p.Name] = p.Value.GetInt32();
            foreach (var p in r.GetProperty("disks").EnumerateObject()) Disks[p.Name] = p.Value.GetInt32();
            foreach (var h in r.GetProperty("hadal").EnumerateArray()) Hadal.Add((h.GetProperty("name").GetString()!, h.GetProperty("type").GetString()!));
            foreach (var t in r.GetProperty("stats").EnumerateArray())
                Stats.Add(new Stat(t.GetProperty("name").GetString()!, t.GetProperty("id").GetInt32(), t.GetProperty("slots").EnumerateArray().Select(x => x.GetInt32()).ToArray(),
                    t.GetProperty("main").ValueKind == JsonValueKind.Null ? null : t.GetProperty("main").GetInt32(), t.GetProperty("sub").ValueKind == JsonValueKind.Null ? null : t.GetProperty("sub").GetInt32()));
            foreach (var p in r.GetProperty("spreads").EnumerateArray())
                Spreads.Add(new Spread(p.GetProperty("name").GetString()!, p.GetProperty("set4").GetString()!, p.GetProperty("set2").GetString()!, p.GetProperty("slot4").GetString()!,
                    p.GetProperty("slot5").GetString()!, p.GetProperty("slot6").GetString()!, p.GetProperty("weights").EnumerateObject().ToDictionary(w => w.Name, w => w.Value.GetInt32())));
        }
        catch { }
    }
    public static Stat Find(string name) => Stats.FirstOrDefault(s => s.Name == name);
}

/// <summary>One stat choice: a drop-down of stats, an amount (rolls), and a custom id and value for anything not in the list.</summary>
sealed class StatPick
{
    public const string None = "(none)", Custom = "Custom…";
    public readonly ComboBox Combo = new() { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat };
    public readonly NumericUpDown Amount = new() { Minimum = 0, Maximum = 15, Value = 0 };
    public readonly TextBox CustomId = new() { PlaceholderText = "stat id", Visible = false }, CustomValue = new() { PlaceholderText = "value", Visible = false };
    public bool IsMain;

    public StatPick(bool isMain)
    {
        IsMain = isMain;
        Combo.SelectedIndexChanged += (_, _) => { bool c = (Combo.SelectedItem as string) == Custom; CustomId.Visible = CustomValue.Visible = c; Amount.Enabled = (Combo.SelectedItem as string) != None; };
    }

    public void SetItems(IEnumerable<string> names, bool withNone)
    {
        var keep = Combo.SelectedItem as string;
        Combo.Items.Clear();
        if (withNone) Combo.Items.Add(None);
        foreach (var n in names) Combo.Items.Add(n);
        Combo.Items.Add(Custom);
        Combo.SelectedItem = keep != null && Combo.Items.Contains(keep) ? keep : Combo.Items[0];
    }
    public void Choose(string name) { if (name != null && Combo.Items.Contains(name)) Combo.SelectedItem = name; }

    /// <summary>The stat id and value to send; false when it is (none), or when a custom entry is not numeric (error says why).</summary>
    public bool Resolve(out int id, out int value, out string error)
    {
        id = value = 0; error = null;
        var sel = Combo.SelectedItem as string;
        if (sel == null || sel == None) return false;
        if (sel == Custom)
        {
            if (!int.TryParse(CustomId.Text.Trim(), out id) || !int.TryParse(CustomValue.Text.Trim(), out value)) { error = "enter a number for the custom stat's id and value"; return false; }
            return true;
        }
        var st = CtlData.Find(sel); if (st == null) return false;
        var v = IsMain ? st.Main : st.Sub;
        if (v == null) { error = sel + " has no value as " + (IsMain ? "a main stat" : "a substat"); return false; }
        id = st.Id; value = v.Value; return true;
    }
}

/// <summary>
/// The CTL tab: sends commands to the running game server through rmctl.exe (kick, agent mindscape and level, W-Engines, drive discs,
/// whole disc sets from a preset, Hadal entrances). Pick things from lists or type an id, press Run, and read the answer in the log.
/// </summary>
sealed class CtlView : Panel
{
    readonly string settingsFile = Path.Combine(AppContext.BaseDirectory, "livemeter-ctl.txt");
    string rmctl = "";
    float k = 1;
    int P(float v) => (int)(v * k);
    Font F(float pt, FontStyle st = FontStyle.Regular) => Theme.Font(pt, st, DeviceDpi);

    TextBox rmctlBox, uidBox; RichTextBox log; Panel body; readonly List<Button> sectionButtons = new(); readonly List<Panel> sections = new();
    // avatar
    ComboBox avName; TextBox avId; RadioButton avMind, avLevel; NumericUpDown avValue; PictureBox avPic;
    // weapon
    ComboBox wpName; TextBox wpId; NumericUpDown wpLevel, wpMod, wpPhase;
    // disc
    ComboBox dkSet, dkSlot; TextBox dkId; NumericUpDown dkLevel; StatPick dkMain; readonly StatPick[] dkSub = new StatPick[4];
    // disc set
    ComboBox ssSet4, ssSet2, ssPreset; NumericUpDown ssLevel; readonly ComboBox[] ssMain = new ComboBox[3]; readonly StatPick[] ssMains = new StatPick[6]; readonly StatPick[,] ssSub = new StatPick[6, 4];
    readonly Label[] ssSlotLabel = new Label[6];
    // more
    NumericUpDown rndAmount;
    bool built;
    [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern int SetWindowTheme(IntPtr hwnd, string app, string list);
    public void RunDev(params string[] args) => Run(args);
    public void ShowSection(int i) { if (!built && IsHandleCreated) Build(); if (built) Show(Math.Clamp(i, 0, sections.Count - 1)); }

    public CtlView() { Visible = false; AutoScroll = false; }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); if (!built) Build(); }
    protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); if (built) { int sec = sections.FindIndex(s => s.Visible); Build(); Show(Math.Max(0, sec)); } }

    // ---------- building ----------
    Control Style(Control c)
    {
        c.Font = F(9.5f); c.ForeColor = Theme.Text;
        switch (c)
        {
            case ComboBox cb: cb.BackColor = Color.FromArgb(44, 44, 46); cb.FlatStyle = FlatStyle.Flat; break;
            case TextBox or NumericUpDown: c.BackColor = Color.FromArgb(44, 44, 46); break;
            case Label: c.BackColor = Color.Transparent; c.ForeColor = Theme.Dim; break;
            case RadioButton or CheckBox: c.BackColor = Color.Transparent; break;
        }
        return c;
    }
    Label Lbl(Control parent, string text, int x, int y, bool strong = false)
    {
        var l = (Label)Style(new Label { Text = text, AutoSize = true, Left = P(x), Top = P(y), UseMnemonic = false });
        if (strong) { l.ForeColor = Theme.Text; l.Font = F(10f, FontStyle.Bold); }
        parent.Controls.Add(l); return l;
    }
    T Add<T>(Control parent, T c, int x, int y, int w = 0, int h = 0) where T : Control
    {
        Style(c); c.Left = P(x); c.Top = P(y); if (w > 0) c.Width = P(w); if (h > 0) c.Height = P(h); parent.Controls.Add(c); return c;
    }
    Button Btn(Control parent, string text, int x, int y, int w, Action click, bool accent = true)
    {
        var b = new Button { Text = text, Left = P(x), Top = P(y), Width = P(w), Height = P(30), FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, Font = F(9.5f), UseMnemonic = false };
        b.FlatAppearance.BorderSize = accent ? 0 : 1; b.FlatAppearance.BorderColor = Color.FromArgb(70, 70, 74);
        b.BackColor = accent ? Theme.Accent : Color.FromArgb(52, 52, 55); b.ForeColor = Color.White;
        b.FlatAppearance.MouseOverBackColor = accent ? Color.FromArgb(60, 150, 255) : Color.FromArgb(66, 66, 70);
        b.Click += (_, _) => click(); parent.Controls.Add(b); return b;
    }
    static int IdOf(string text, IDictionary<string, int> map)
    {
        text = (text ?? "").Trim();
        if (map.TryGetValue(text, out var id)) return id;
        int i = text.LastIndexOf('#'); if (i >= 0 && int.TryParse(text[(i + 1)..], out id)) return id;
        return int.TryParse(text, out id) ? id : 0;
    }
    ComboBox Picker(Control parent, IDictionary<string, int> map, int x, int y, int w)
    {
        var cb = Add(parent, new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, AutoCompleteMode = AutoCompleteMode.SuggestAppend, AutoCompleteSource = AutoCompleteSource.ListItems }, x, y, w);
        cb.Items.AddRange(map.Keys.Cast<object>().ToArray());
        if (cb.Items.Count > 0) cb.SelectedIndex = 0;
        return cb;
    }
    StatPick StatBox(Control parent, bool isMain, int x, int y, int comboW, bool amount, int cx = -1)
    {
        var sp = new StatPick(isMain);
        Add(parent, sp.Combo, x, y, comboW);
        if (amount) Add(parent, sp.Amount, x + comboW + 8, y, 56);
        Add(parent, sp.CustomId, x, y + 28, 90); Add(parent, sp.CustomValue, x + 98, y + 28, 90);
        return sp;
    }
    static IEnumerable<string> StatNames(bool main, int slot) => CtlData.Stats.Where(s => main ? s.Main.HasValue && s.Slots.Contains(slot) : s.Sub.HasValue).Select(s => s.Name);

    void Build()
    {
        k = DeviceDpi / 96f; built = true;
        SuspendLayout(); Controls.Clear(); sectionButtons.Clear(); sections.Clear(); BackColor = Color.Transparent;
        ResolveRmctl();

        // top bar: where rmctl is, whose uid, kick
        var top = new Panel { Dock = DockStyle.Top, Height = P(58), BackColor = Color.Transparent };
        Lbl(top, "rmctl.exe  (the game server must be running)", 4, 2);
        rmctlBox = Add(top, new TextBox { Text = rmctl }, 4, 22, 330);
        rmctlBox.TextChanged += (_, _) => { rmctl = rmctlBox.Text.Trim(); SaveSettings(); };
        Btn(top, "Browse…", 342, 20, 84, () => { using var d = new OpenFileDialog { Filter = "rmctl.exe|rmctl.exe|Programs|*.exe", Title = "Find rmctl.exe (kaysanrooms\\bin)" }; if (d.ShowDialog() == DialogResult.OK) rmctlBox.Text = d.FileName; }, false);
        Lbl(top, "Player UID", 442, 2);
        uidBox = Add(top, new TextBox { Text = savedUid }, 442, 22, 80);
        uidBox.TextChanged += (_, _) => { savedUid = uidBox.Text.Trim(); SaveSettings(); };
        Btn(top, "Kick player", 532, 20, 100, () => { if (Uid(out var u)) Run("kick-player", u); }, false);

        // section buttons
        var nav = new Panel { Dock = DockStyle.Top, Height = P(44), BackColor = Color.Transparent };
        string[] names = { "Agent", "W-Engine", "Disc", "Disc set", "Hadal", "More" };
        for (int i = 0; i < names.Length; i++) { int ix = i; sectionButtons.Add(Btn(nav, names[i], 4 + i * 100, 8, 94, () => Show(ix), false)); }

        log = new RichTextBox { Dock = DockStyle.Bottom, Height = P(96), ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = Color.FromArgb(24, 24, 26), ForeColor = Theme.Dim, Font = new Font("Consolas", 9.5f * DeviceDpi / 72f, GraphicsUnit.Pixel) };
        log.Text = oldLog; log.SelectionStart = log.TextLength;
        body = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent, AutoScroll = true };
        Controls.Add(body); Controls.Add(log); Controls.Add(nav); Controls.Add(top);
        try { SetWindowTheme(body.Handle, "DarkMode_Explorer", null); SetWindowTheme(log.Handle, "DarkMode_Explorer", null); } catch { }

        foreach (var build in new Action<Panel>[] { BuildAgent, BuildWeapon, BuildDisc, BuildDiscSet, BuildHadal, BuildMore })
        {
            var p = new Panel { Dock = DockStyle.Top, Height = P(620), BackColor = Color.Transparent, Visible = false, AutoSize = false };
            build(p); sections.Add(p); body.Controls.Add(p);
        }
        ResumeLayout(true); Show(0);
    }

    string savedUid = "666", oldLog = "";
    void Show(int i)
    {
        for (int s = 0; s < sections.Count; s++)
        {
            sections[s].Visible = s == i;
            sectionButtons[s].BackColor = s == i ? Theme.Accent : Color.FromArgb(52, 52, 55);
        }
    }

    // ---------- sections ----------
    void BuildAgent(Panel p)
    {
        p.Height = P(260);
        Lbl(p, "Change an agent's mindscape or level (they must be logged in)", 4, 6, true);
        Lbl(p, "Agent  (type to search, or type an id)", 4, 40);
        avName = Picker(p, CtlData.Avatars, 4, 60, 300);
        Lbl(p, "Agent id", 320, 40); avId = Add(p, new TextBox(), 320, 60, 90);
        avPic = Add(p, new PictureBox { SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Transparent }, 430, 28, 90, 90);
        void sync() { int id = IdOf(avName.Text, CtlData.Avatars); avId.Text = id == 0 ? "" : id.ToString(); var pic = Portraits.For(avName.Text); avPic.Image = pic; }
        avName.TextChanged += (_, _) => sync(); avName.SelectedIndexChanged += (_, _) => sync(); sync();
        avMind = Add(p, new RadioButton { Text = "Mindscape (0–6)", Checked = true, AutoSize = true }, 4, 104);
        avLevel = Add(p, new RadioButton { Text = "Level (1–60)", AutoSize = true }, 180, 104);
        Lbl(p, "Value", 4, 138);
        avValue = Add(p, new NumericUpDown { Minimum = 0, Maximum = 6, Value = 6 }, 4, 158, 80);
        EventHandler mode = (_, _) => { if (avMind.Checked) { avValue.Minimum = 0; avValue.Maximum = 6; avValue.Value = 6; } else { avValue.Minimum = 1; avValue.Maximum = 60; avValue.Value = 60; } };
        avMind.CheckedChanged += mode; avLevel.CheckedChanged += mode;
        Btn(p, "Run", 4, 204, 110, () =>
        {
            if (!Uid(out var u)) return;
            int id = int.TryParse(avId.Text.Trim(), out var i) ? i : IdOf(avName.Text, CtlData.Avatars);
            if (id == 0) { Err("pick an agent"); return; }
            Run("mod-avatar-meta", avMind.Checked ? "talents" : "level", u, id.ToString(), avValue.Value.ToString());
        });
    }

    void BuildWeapon(Panel p)
    {
        p.Height = P(280);
        Lbl(p, "Give a W-Engine", 4, 6, true);
        Lbl(p, "W-Engine  (type to search, or type an id)", 4, 40);
        wpName = Picker(p, CtlData.Weapons, 4, 60, 330);
        Lbl(p, "Item id", 350, 40); wpId = Add(p, new TextBox(), 350, 60, 90);
        void sync() { int id = IdOf(wpName.Text, CtlData.Weapons); wpId.Text = id == 0 ? "" : id.ToString(); }
        wpName.TextChanged += (_, _) => sync(); wpName.SelectedIndexChanged += (_, _) => sync(); sync();
        Lbl(p, "Level (0–60)", 4, 104); wpLevel = Add(p, new NumericUpDown { Minimum = 0, Maximum = 60, Value = 60 }, 4, 124, 80);
        Lbl(p, "Modification level (0–5)", 110, 104); wpMod = Add(p, new NumericUpDown { Minimum = 0, Maximum = 5, Value = 5 }, 110, 124, 80);
        Lbl(p, "Phase (1–5)", 270, 104); wpPhase = Add(p, new NumericUpDown { Minimum = 1, Maximum = 5, Value = 1 }, 270, 124, 80);
        wpLevel.ValueChanged += (_, _) => { int lv = (int)wpLevel.Value; wpMod.Value = lv <= 10 ? 0 : Math.Min((lv - 1) / 10, 5); };
        Btn(p, "Run", 4, 176, 110, () =>
        {
            if (!Uid(out var u)) return;
            int id = int.TryParse(wpId.Text.Trim(), out var i) ? i : IdOf(wpName.Text, CtlData.Weapons);
            if (id == 0) { Err("pick a W-Engine"); return; }
            Run("create-weapon", u, id.ToString(), wpLevel.Value.ToString(), wpMod.Value.ToString(), wpPhase.Value.ToString());
        });
    }

    void BuildDisc(Panel p)
    {
        p.Height = P(520);
        Lbl(p, "Make one drive disc", 4, 6, true);
        Lbl(p, "Disc set  (type to search)", 4, 40); dkSet = Picker(p, CtlData.Disks, 4, 60, 260);
        Lbl(p, "Slot", 280, 40); dkSlot = Add(p, new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }, 280, 60, 60); dkSlot.Items.AddRange(new object[] { 1, 2, 3, 4, 5, 6 }); dkSlot.SelectedIndex = 0;
        Lbl(p, "Disc id", 356, 40); dkId = Add(p, new TextBox(), 356, 60, 96);
        Lbl(p, "Level (1–15)", 470, 40); dkLevel = Add(p, new NumericUpDown { Minimum = 1, Maximum = 15, Value = 15 }, 470, 60, 70);
        void id() { int s = IdOf(dkSet.Text, CtlData.Disks); if (s != 0) dkId.Text = (s * 100 + 40 + dkSlot.SelectedIndex + 1).ToString(); }
        dkSet.TextChanged += (_, _) => id(); dkSet.SelectedIndexChanged += (_, _) => id();
        dkSlot.SelectedIndexChanged += (_, _) => { id(); dkMain.SetItems(StatNames(true, dkSlot.SelectedIndex + 1), false); };
        id();
        Lbl(p, "Main stat", 4, 104); dkMain = StatBox(p, true, 4, 124, 220, false);
        dkMain.SetItems(StatNames(true, 1), false);
        for (int i = 0; i < 4; i++)
        {
            int y = 170 + i * 56; Lbl(p, "Substat " + (i + 1) + "   (amount = number of rolls)", 4, y);
            dkSub[i] = StatBox(p, false, 4, y + 20, 220, true); dkSub[i].SetItems(StatNames(false, 0), true);
            if (i < CtlData.Stats.Count(s => s.Sub.HasValue)) dkSub[i].Choose(StatNames(false, 0).ElementAt(i));
        }
        Btn(p, "Run", 4, 400, 110, () =>
        {
            if (!Uid(out var u)) return;
            if (!dkMain.Resolve(out var mid, out var mval, out var err)) { Err(err ?? "pick a main stat"); return; }
            if (!int.TryParse(dkId.Text.Trim(), out var did)) { Err("disc id must be a number"); return; }
            var args = new List<string> { "create-equip", u, did.ToString(), dkLevel.Value.ToString(), "5", mid.ToString(), mval.ToString(), "0" };
            foreach (var s in dkSub)
            {
                if (s.Resolve(out var sid, out var sval, out var e2)) { args.Add(sid.ToString()); args.Add(sval.ToString()); args.Add(s.Amount.Value.ToString()); }
                else if (e2 != null) { Err(e2); return; }
            }
            Run(args.ToArray());
        });
    }

    void BuildDiscSet(Panel p)
    {
        p.Height = P(1180);
        Lbl(p, "Make a whole disc set: pick a preset (or the sets and mains yourself), check the six discs, then run them", 4, 6, true);
        Lbl(p, "Preset  (sets, main stats and substats for one agent)", 4, 40);
        ssPreset = Add(p, new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, AutoCompleteMode = AutoCompleteMode.SuggestAppend, AutoCompleteSource = AutoCompleteSource.ListItems }, 4, 60, 260);
        ssPreset.Items.AddRange(CtlData.Spreads.Select(s => s.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).Cast<object>().ToArray());
        if (ssPreset.Items.Count > 0) ssPreset.SelectedIndex = 0;
        Btn(p, "Apply preset", 276, 58, 110, ApplyPreset);
        Lbl(p, "4-piece set", 4, 104); ssSet4 = Picker(p, CtlData.Disks, 4, 124, 240);
        Lbl(p, "2-piece set", 260, 104); ssSet2 = Picker(p, CtlData.Disks, 260, 124, 240);
        Lbl(p, "Level (1–15)", 516, 104); ssLevel = Add(p, new NumericUpDown { Minimum = 1, Maximum = 15, Value = 15 }, 516, 124, 70);
        string[] slotNames = { "Slot 4 main", "Slot 5 main", "Slot 6 main" };
        for (int i = 0; i < 3; i++)
        {
            Lbl(p, slotNames[i], 4 + i * 210, 168);
            ssMain[i] = Add(p, new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }, 4 + i * 210, 188, 195);
            ssMain[i].Items.AddRange(StatNames(true, 4 + i).Cast<object>().ToArray()); ssMain[i].SelectedIndex = 0;
            int slot = 4 + i; ssMain[i].SelectedIndexChanged += (_, _) => RefreshSlotLabels();
        }
        for (int d = 0; d < 6; d++)
        {
            int y = 236 + d * 150;
            ssSlotLabel[d] = Lbl(p, "", 4, y, true);
            for (int i = 0; i < 4; i++)
            {
                ssSub[d, i] = StatBox(p, false, 4 + (i % 2) * 290, y + 24 + (i / 2) * 62, 215, true);
                ssSub[d, i].SetItems(StatNames(false, 0), true); ssSub[d, i].Combo.SelectedIndex = 0;
            }
            int dd = d; Btn(p, "Run this disc", 380, y - 6, 130, () => RunSetDisc(dd), false);
        }
        Btn(p, "Run all 6 discs", 4, 236 + 6 * 150 + 4, 150, () => { for (int d = 0; d < 6; d++) RunSetDisc(d); });
        RefreshSlotLabels();
    }

    CtlData.Stat MainForSlot(int slot)
    {
        if (slot <= 3) return CtlData.Stats.FirstOrDefault(s => s.Main.HasValue && s.Slots.Contains(slot));
        var name = ssMain[slot - 4].SelectedItem as string; return name == null ? null : CtlData.Find(name);
    }
    void RefreshSlotLabels()
    {
        for (int d = 0; d < 6; d++) { var m = MainForSlot(d + 1); if (ssSlotLabel[d] != null) ssSlotLabel[d].Text = $"Disc {d + 1}  -  main stat: {m?.Name ?? "?"}"; }
    }

    void ApplyPreset()
    {
        var sp = CtlData.Spreads.FirstOrDefault(s => string.Equals(s.Name, ssPreset.Text.Trim(), StringComparison.OrdinalIgnoreCase));
        if (sp == null) { Err("pick a preset from the list"); return; }
        if (CtlData.Disks.ContainsKey(sp.Set4)) ssSet4.Text = sp.Set4; else Err("set not found: " + sp.Set4);
        if (CtlData.Disks.ContainsKey(sp.Set2)) ssSet2.Text = sp.Set2; else Err("set not found: " + sp.Set2);
        foreach (var (cb, name) in new[] { (ssMain[0], sp.Slot4), (ssMain[1], sp.Slot5), (ssMain[2], sp.Slot6) }) if (cb.Items.Contains(name)) cb.SelectedItem = name;
        for (int d = 0; d < 6; d++) for (int i = 0; i < 4; i++) { ssSub[d, i].Combo.SelectedIndex = 0; ssSub[d, i].Amount.Value = 0; }
        string[] order = { "Crit Rate", "Crit DMG", "ATK%", "Flat ATK", "HP%", "Flat HP", "DEF%", "Flat DEF", "Flat PEN", "Anomaly Proficiency" };
        var ranked = order.Where(n => sp.Weights.TryGetValue(n, out var w) && w > 0).OrderByDescending(n => sp.Weights[n]).ThenBy(n => Array.IndexOf(order, n)).ToList();
        var main = Enumerable.Range(1, 6).Select(s => MainForSlot(s)?.Name).ToArray();
        var count = new int[6]; var has = Enumerable.Range(0, 6).Select(_ => new HashSet<string>()).ToArray();
        foreach (var stat in ranked)
        {
            int remaining = sp.Weights[stat];
            while (remaining > 0)
            {
                int disc = -1;
                for (int d = 0; d < 6; d++) if (count[d] < 4 && !has[d].Contains(stat) && main[d] != stat) { disc = d; break; }
                if (disc < 0) { Err($"couldn't place {stat}: {remaining} roll(s) left over"); break; }
                int amount = Math.Min(remaining, 5);
                var pick = ssSub[disc, count[disc]]; pick.Choose(stat); pick.Amount.Value = amount;
                has[disc].Add(stat); count[disc]++; remaining -= amount;
            }
        }
        RefreshSlotLabels(); Info($"preset \"{sp.Name}\" applied: {sp.Set4} 4pc, {sp.Set2} 2pc");
    }

    void RunSetDisc(int d)
    {
        if (!Uid(out var u)) return;
        int slot = d + 1; var main = MainForSlot(slot);
        if (main == null || main.Main == null) { Err("no main stat for disc " + slot); return; }
        int set = IdOf(slot <= 4 ? ssSet4.Text : ssSet2.Text, CtlData.Disks);
        if (set == 0) { Err("pick the " + (slot <= 4 ? "4-piece" : "2-piece") + " set"); return; }
        var args = new List<string> { "create-equip", u, (set * 100 + 40 + slot).ToString(), ssLevel.Value.ToString(), "5", main.Id.ToString(), main.Main.Value.ToString(), "0" };
        for (int i = 0; i < 4; i++)
        {
            var s = ssSub[d, i];
            if (s.Resolve(out var sid, out var sval, out var e)) { args.Add(sid.ToString()); args.Add(sval.ToString()); args.Add(s.Amount.Value.ToString()); }
            else if (e != null) { Err(e); return; }
        }
        Run(args.ToArray());
    }

    void BuildHadal(Panel p)
    {
        p.Height = P(60 + CtlData.Hadal.Count * 40);
        Lbl(p, "Open a Hadal / Deadly Assault entrance with a zone id", 4, 6, true);
        for (int i = 0; i < CtlData.Hadal.Count; i++)
        {
            var (name, type) = CtlData.Hadal[i]; int y = 40 + i * 40;
            var nl = Lbl(p, name, 4, y + 5); nl.ForeColor = Theme.Text;
            Lbl(p, type, 250, y + 6);
            var id = Add(p, new TextBox { PlaceholderText = "zone id" }, 520, y, 110);
            Btn(p, "Run", 640, y - 2, 70, () => { if (string.IsNullOrWhiteSpace(id.Text)) { Err("enter a zone id for " + name); return; } if (!uint.TryParse(id.Text.Trim(), out _)) { Err("zone id must be a number"); return; } Run("mod-hadal-entrance", type, id.Text.Trim()); });
        }
    }

    void BuildMore(Panel p)
    {
        p.Height = P(200);
        Lbl(p, "Random drive discs", 4, 6, true);
        Lbl(p, "How many (1–4095)", 4, 40); rndAmount = Add(p, new NumericUpDown { Minimum = 1, Maximum = 4095, Value = 5 }, 4, 60, 100);
        Btn(p, "Run", 120, 58, 110, () => { if (Uid(out var u)) Run("random-equip", u, rndAmount.Value.ToString()); });
        Lbl(p, "Kick and the player UID are in the bar at the top.", 4, 120);
    }

    // ---------- running ----------
    bool Uid(out string uid)
    {
        uid = (uidBox?.Text ?? "").Trim();
        if (!uint.TryParse(uid, out _)) { Err("enter the player's UID (a number) at the top"); return false; }
        return true;
    }

    void ResolveRmctl()
    {
        try { if (File.Exists(settingsFile)) { var l = File.ReadAllLines(settingsFile); if (l.Length > 0) rmctl = l[0].Trim(); if (l.Length > 1 && l[1].Trim().Length > 0) savedUid = l[1].Trim(); } } catch { }
        if (File.Exists(rmctl)) return;
        // look for a kaysanrooms build near the app: bin\rmctl.exe in this folder or up to four levels above, or in a sibling kaysanrooms folder
        var dir = AppContext.BaseDirectory;
        for (int i = 0; i < 5 && dir != null; i++, dir = Path.GetDirectoryName(dir))
            foreach (var cand in new[] { Path.Combine(dir, "rmctl.exe"), Path.Combine(dir, "bin", "rmctl.exe"), Path.Combine(dir, "kaysanrooms", "bin", "rmctl.exe") })
                if (File.Exists(cand)) { rmctl = cand; return; }
    }
    void SaveSettings() { try { File.WriteAllLines(settingsFile, new[] { rmctl, savedUid }); } catch { } }

    void Run(params string[] args)
    {
        if (!File.Exists(rmctl)) { Err("rmctl.exe not found - use Browse… at the top and pick kaysanrooms\\bin\\rmctl.exe"); return; }
        Info("> rmctl " + string.Join(' ', args));
        var exe = rmctl;
        new Thread(() =>
        {
            try
            {
                var psi = new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe)!, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                foreach (var a in args) psi.ArgumentList.Add(a);
                using var pr = Process.Start(psi)!;
                var o = pr.StandardOutput.ReadToEnd() + pr.StandardError.ReadToEnd();
                if (!pr.WaitForExit(15000)) { try { pr.Kill(); } catch { } Post("timed out: is the server running?", true); return; }
                if (o.Trim().Length > 0) Post(o.Trim(), pr.ExitCode != 0);
                Post(pr.ExitCode == 0 ? "sent (rmctl does not say whether the server acted on it - check in game)" : $"failed (exit {pr.ExitCode}). Is the server running, and is the player logged in?", pr.ExitCode != 0);
            }
            catch (Exception ex) { Post("error: " + ex.Message, true); }
        }) { IsBackground = true }.Start();
    }

    void Post(string text, bool error) { try { if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)(() => Write(text, error ? Color.FromArgb(255, 120, 110) : Color.FromArgb(150, 220, 150)))); } catch { } }
    void Info(string text) => Write(text, Color.FromArgb(130, 190, 255));
    void Err(string text) => Write(text, Color.FromArgb(255, 120, 110));
    void Write(string text, Color c)
    {
        if (log == null) return;
        log.SelectionStart = log.TextLength; log.SelectionColor = c; log.AppendText(text + "\n"); log.ScrollToCaret(); oldLog = log.Text;
    }
}
