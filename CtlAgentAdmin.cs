namespace LiveMeter;

sealed partial class CtlTab
{
    readonly Choice potentialLevel = new() { Placeholder = "Choose a level" };
    readonly Segment potential = new("P0", "P1", "P2", "P3", "P4", "P5", "P6");
    readonly Caption potentialNote = new("P0 locks Potential. Materials are unchanged.");
    readonly Caption unlockNote = new("Already-owned agents keep their progress.");
    readonly Pill applyPotential = new("Apply Potential") { Primary = true };
    readonly Pill applyUnlock = new("Unlock agent") { Primary = true };

    void InitializeAgentAdmin()
    {
        Reg(4, potentialLevel, potential, potentialNote, applyPotential);
        Reg(5, unlockNote, applyUnlock);
        agentId.Box.TextChanged += (_, _) => RefreshPotentialLevels();
        potentialLevel.Changed += () => {
            if (int.TryParse(potentialLevel.Selected.Split('·')[0].Trim(), out var level) && potential.Selected != level)
                potential.Selected = level;
        };
        potential.SelectedChanged += (_, _) => {
            var label = potential.Selected == 0 ? "0 · Locked" : potential.Selected.ToString();
            if (potentialLevel.Items.Contains(label)) potentialLevel.Selected = label;
        };
        RefreshPotentialLevels();
        applyPotential.Click += (_, _) => SubmitAgentAdmin(true);
        applyUnlock.Click += (_, _) => SubmitAgentAdmin(false);
    }

    void RefreshPotentialLevels()
    {
        var previous = potentialLevel.Selected;
        var id = agentId.Box.Text.Trim();
        var levels = int.TryParse(id, out var avatar) && CtlAgentCommands.PotentialMax.TryGetValue(avatar, out var max)
            ? Enumerable.Range(0, max + 1).Select(i => i == 0 ? "0 · Locked" : i.ToString()).ToArray()
            : Array.Empty<string>();
        potentialLevel.SetItems(levels);
        if (levels.Length > 1 && previous.Length == 0) potentialLevel.Selected = "1";
        potential.Enabled = potentialLevel.Enabled = applyPotential.Enabled = levels.Length > 0;
    }

    void SubmitAgentAdmin(bool potential)
    {
        string[] args;
        string error;
        var ok = potential
            ? CtlAgentCommands.TryPotential(uidBox.Box.Text.Trim(), agentId.Box.Text.Trim(), potentialLevel.Selected, out args, out error)
            : CtlAgentCommands.TryUnlock(uidBox.Box.Text.Trim(), agentId.Box.Text.Trim(), out args, out error);
        var note = potential ? potentialNote : unlockNote;
        if (!ok) { note.Text = error; note.GuiColor = Color.FromArgb(255, 120, 110); Err(error); return; }
        note.GuiColor = null;
        note.Text = "Check command activity, then reopen the agent in game.";
        Run(args);
    }

    void LayoutLegacyAgentAdmin(int y, int width)
    {
        var note = page == 4 ? potentialNote : unlockNote;
        var left = Math.Min(P(360), (int)(width * 0.34)); var rx = left + P(24); var rw = width - rx;
        agentSearch.SetBounds(0, y, left, P(34)); agentTable.SetBounds(0, y + P(42), left, P(400));
        agentBadge.SetBounds(rx, y, rw, P(96)); agentId.SetBounds(rx, y + P(216), P(220), P(36));
        foreach (var c in new Control[] { agentSearch, agentTable, agentBadge, agentId }) c.Visible = true;
        if (page == 4) { potentialLevel.SetBounds(rx, y + P(114), P(220), P(36)); potential.SetBounds(rx, y + P(160), potential.TotalWidth, P(36)); }
        note.SetBounds(rx, y + P(274), rw, P(40));
        Place(page == 4 ? applyPotential : applyUnlock, rx, y + P(330));
    }
}
