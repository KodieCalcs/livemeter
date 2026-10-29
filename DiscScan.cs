using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.RegularExpressions;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace LiveMeter;

/// <summary>One drive disc read from a picture: its set, slot, level, main stat and substats (each with the number of upgrade rolls).</summary>
sealed class ScannedDisc
{
    public int Slot, SetId, Level = 15;
    public string SetName = "", Main = "";
    public List<(string stat, int rolls)> Subs = new();
    public List<string> Notes = new();
    public bool Ok => SetId > 0 && Main.Length > 0;
}

sealed class ScanResult
{
    public List<ScannedDisc> Discs = new();
    public List<string> Warnings = new();
    public List<string> Lines = new();
    public Bitmap Preview;
}

/// <summary>
/// Reads a picture of drive disc cards (two columns of cards, each with a title like "Feathered Fate [1]", "Lv. 15", the main stat and four substats
/// with a "+N" upgrade badge and a value) using Windows' built-in text recognition. The picture is cut into text rows first and each row is read on its own,
/// enlarged, which is far more reliable than reading the whole picture at once. Substat upgrades come from the value (value / base roll - 1);
/// the "+N" badge is only used when the value can't be read.
/// </summary>
static class DiscScan
{
    public static async Task<ScanResult> ScanAsync(byte[] bytes)
    {
        var res = new ScanResult();
        using (var stream = new InMemoryRandomAccessStream())
        {
            await stream.WriteAsync(bytes.AsBuffer()); stream.Seek(0);
            var decoder = await BitmapDecoder.CreateAsync(stream);
            using var bmp = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
            using var outS = new InMemoryRandomAccessStream();
            var enc = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, outS); enc.SetSoftwareBitmap(bmp); await enc.FlushAsync();
            outS.Seek(0); var buf = new byte[outS.Size]; await outS.ReadAsync(buf.AsBuffer(), (uint)outS.Size, InputStreamOptions.None);
            using var ms = new MemoryStream(buf); using var raw = new Bitmap(ms); res.Preview = new Bitmap(raw);
        }
        var engine = OcrEngine.TryCreateFromUserProfileLanguages() ?? OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en-US"));
        if (engine == null) { res.Warnings.Add("Windows has no text recognition language installed (Settings, Time & language, Language & region, add English)."); return res; }
        if (res.Preview.Width > 4000 || res.Preview.Height > 12000) { res.Warnings.Add("That picture is too large; crop it to the six discs."); return res; }

        var src = res.Preview; int W = src.Width, H = src.Height;
        var luma = Luma(src);
        var discs = new Dictionary<int, ScannedDisc>();
        for (int col = 0; col < 2; col++)
        {
            int cx0 = col == 0 ? 0 : W / 2, cx1 = col == 0 ? W / 2 : W, cw = cx1 - cx0;
            // rows are found on the left part of the column (names), where no portrait sits
            var bands = Bands(luma, W, H, cx0 + (int)(cw * 0.07), cx0 + (int)(cw * 0.60));
            var rows = new List<string>();
            foreach (var (y0, y1) in bands)
            {
                int pad = Math.Max(3, (y1 - y0) / 5); int ry = Math.Max(0, y0 - pad), rh = Math.Min(H - ry, y1 - y0 + pad * 2);
                string text = await ReadRegion(engine, src, new Rectangle(cx0, ry, cw, rh), t => LooksUseful(t) && (!IsStatRow(t) || HasValue(t)), luma);
                if (!titleRx.IsMatch(text) && !levelRx.IsMatch(text) && !(IsStatRow(text) && HasValue(text)))
                {
                    // something is missing: the icon may be in the way of the name, or the value may have been dropped, so read the two ends on their own
                    int icon = (int)(cw * 0.09), split = (int)(cw * 0.60);
                    string name = IsStatRow(text) ? text : await ReadRegion(engine, src, new Rectangle(cx0 + icon, ry, split - icon, rh), IsStatRow, luma);
                    string value = "";
                    foreach (double from in new[] { 0.60, 0.78, 0.84, 0.70 })
                    {
                        int sx = (int)(cw * from); value = await ReadRegion(engine, src, new Rectangle(cx0 + sx, ry, cw - sx, rh), HasValue, luma);
                        if (HasValue(value)) break;
                    }
                    string merged = (IsStatRow(name) ? name : text) + " " + value;
                    if (IsStatRow(merged)) text = merged; else if (value.Length > text.Length) text = text + " " + value;
                }
                rows.Add(text); res.Lines.Add($"col{col} y{y0}-{y1}: {text}");
            }
            ParseRows(rows, discs);
        }
        res.Discs.AddRange(discs.Values.OrderBy(d => d.Slot));
        for (int s = 1; s <= 6; s++) if (!discs.ContainsKey(s)) res.Warnings.Add($"disc [{s}] wasn't found in the picture");
        return res;
    }

    static bool LooksUseful(string t) => titleRx.IsMatch(t) || levelRx.IsMatch(t) || IsStatRow(t);

    // ---------- finding the text rows ----------
    static byte[] Luma(Bitmap bmp)
    {
        var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var buf = new byte[Math.Abs(data.Stride) * bmp.Height]; Marshal.Copy(data.Scan0, buf, 0, buf.Length);
            var l = new byte[bmp.Width * bmp.Height];
            for (int y = 0; y < bmp.Height; y++) for (int x = 0; x < bmp.Width; x++) { int i = y * data.Stride + x * 4; l[y * bmp.Width + x] = (byte)((buf[i + 2] * 299 + buf[i + 1] * 587 + buf[i] * 114) / 1000); }
            return l;
        }
        finally { bmp.UnlockBits(data); }
    }

    /// <summary>Horizontal stripes that contain bright text pixels inside [x0, x1): each is one line of text.</summary>
    static List<(int y0, int y1)> Bands(byte[] luma, int W, int H, int x0, int x1)
    {
        var list = new List<(int, int)>(); int start = -1, last = -100, minPix = Math.Max(3, (x1 - x0) / 150);
        for (int y = 0; y < H; y++)
        {
            int c = 0; for (int x = x0; x < x1; x++) if (luma[y * W + x] > 105) c++;
            if (c >= minPix) { if (start < 0) start = y; last = y; }
            else if (start >= 0 && y - last > 5) { if (last - start >= 12) list.Add((start, last)); start = -1; }
        }
        if (start >= 0 && last - start >= 12) list.Add((start, last));
        return list;
    }

    // ---------- reading one region ----------
    /// <summary>Reads a crop of the picture, enlarged and cleaned up a few different ways, until one read satisfies <paramref name="good"/>; otherwise the longest read.</summary>
    static async Task<string> ReadRegion(OcrEngine engine, Bitmap src, Rectangle r, Func<string, bool> good, byte[] luma = null)
    {
        r.Intersect(new Rectangle(0, 0, src.Width, src.Height)); if (r.Width < 10 || r.Height < 6) return "";
        if (luma != null)
        {
            // crop to the bright pixels (the text): a snug crop reads far better than a wide one with dark space around the digits
            int x0 = r.Right, x1 = r.Left, y0 = r.Bottom, y1 = r.Top;
            for (int y = r.Top; y < r.Bottom; y++) for (int x = r.Left; x < r.Right; x++) if (luma[y * src.Width + x] > 105) { if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; }
            if (x1 <= x0 || y1 <= y0) return "";
            int pad = 6; var snug = Rectangle.FromLTRB(Math.Max(r.Left, x0 - pad), Math.Max(r.Top, y0 - pad), Math.Min(r.Right, x1 + pad + 1), Math.Min(r.Bottom, y1 + pad + 1));
            if (snug.Width >= 8 && snug.Height >= 6) r = snug;
        }
        string best = "";
        foreach (var (scale, binarize) in new[] { (3.0, false), (4.0, true), (2.0, false), (5.0, true), (3.0, true) })
        {
            int w = (int)(r.Width * scale), h = (int)(r.Height * scale);
            using var work = new Bitmap(w, h);
            using (var g = Graphics.FromImage(work))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                // dark text on white reads best; the optional extra step turns everything below a brightness threshold white and the rest black
                float c = binarize ? 14f : 1f, off = binarize ? -c * 0.42f : 0f;
                var cm = new ColorMatrix(new[] { new float[] { -c, 0, 0, 0, 0 }, new float[] { 0, -c, 0, 0, 0 }, new float[] { 0, 0, -c, 0, 0 }, new float[] { 0, 0, 0, 1, 0 }, new float[] { c + off + (binarize ? 0.0f : 0f), c + off, c + off, 0, 1 } });
                if (binarize) cm = new ColorMatrix(new[] { new float[] { -c, 0, 0, 0, 0 }, new float[] { 0, -c, 0, 0, 0 }, new float[] { 0, 0, -c, 0, 0 }, new float[] { 0, 0, 0, 1, 0 }, new float[] { 1 + c * 0.42f, 1 + c * 0.42f, 1 + c * 0.42f, 0, 1 } });
                using var ia = new ImageAttributes(); ia.SetColorMatrix(cm);
                g.Clear(Color.White); g.DrawImage(src, new Rectangle((int)(8 * scale), (int)(6 * scale), w - (int)(16 * scale), h - (int)(12 * scale)), r.X, r.Y, r.Width, r.Height, GraphicsUnit.Pixel, ia);
            }
            using var ms = new MemoryStream(); work.Save(ms, ImageFormat.Png);
            using var stream = new InMemoryRandomAccessStream(); await stream.WriteAsync(ms.ToArray().AsBuffer()); stream.Seek(0);
            var decoder = await BitmapDecoder.CreateAsync(stream);
            using var sb = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
            var ocr = await engine.RecognizeAsync(sb);
            string text = Fix(string.Join(" ", ocr.Lines.Select(l => l.Text)).Trim());
            if (good(text)) return text;
            if (text.Length > best.Length) best = text;
        }
        return best;
    }

    /// <summary>The recogniser often reads the % sign as "0/0", "0/6" or "o/o".</summary>
    static string Fix(string t) => Regex.Replace(Regex.Replace(t, @"(?<=\d)\s?[0oO9]\s?[/\|⁄∕／]\s?[0oO6]", "%"), @"(?<=\d)\s?[°º]/?[o0]?", "%");
    static bool IsStatRow(string t) => StatName(t, t.Contains('%')) != null;
    static bool HasValue(string t) => numRx.IsMatch(t);

    // ---------- turning rows into discs ----------
    static readonly Regex titleRx = new(@"[\[\(\|]\s*([1-6])", RegexOptions.Compiled);
    static readonly Regex levelRx = new(@"L[vV]\.?\s*(\d{1,2})", RegexOptions.Compiled);
    static readonly Regex badgeRx = new(@"\+\s*(\d)", RegexOptions.Compiled);
    static readonly Regex numRx = new(@"(?<![\+\d.])(\d+(?:[.,]\d+)?)\s*%?", RegexOptions.Compiled);
    static string Norm(string s) => new string(s.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    public static void ParseRows(List<string> rows, Dictionary<int, ScannedDisc> discs)
    {
        var titles = rows.Select((t, i) => (t, i, m: titleRx.Match(t))).Where(x => x.m.Success && Regex.IsMatch(x.t[..x.m.Index], "[A-Za-z]{3}")).ToList();
        for (int k = 0; k < titles.Count; k++)
        {
            var (ttext, ti, tm) = titles[k]; int end = k + 1 < titles.Count ? titles[k + 1].i : rows.Count;
            int slot = int.Parse(tm.Groups[1].Value);
            var d = new ScannedDisc { Slot = slot };
            string setText = ttext[..tm.Index].Trim();
            var set = CtlData.Disks.FirstOrDefault(kv => Norm(kv.Key) == Norm(setText));
            if (set.Key == null) set = CtlData.Disks.FirstOrDefault(kv => Norm(setText).Length > 3 && (Norm(kv.Key).Contains(Norm(setText)) || Norm(setText).Contains(Norm(kv.Key))));
            if (set.Key != null) { d.SetName = set.Key; d.SetId = set.Value; } else { d.SetName = setText; d.Notes.Add($"set \"{setText}\" isn't in the list"); }

            bool gotLevel = false, gotMain = false; var unnamed = new List<(int at, string text)>();
            for (int i = ti + 1; i < end && d.Subs.Count + unnamed.Count < 4; i++)
            {
                var text = rows[i];
                if (!gotLevel) { var lm = levelRx.Match(text); if (lm.Success) { d.Level = Math.Clamp(int.Parse(lm.Groups[1].Value), 1, 15); gotLevel = true; continue; } }
                bool pct = text.Contains('%');
                var stat = StatName(text, pct);
                if (!gotMain && (gotLevel || stat != null))
                {
                    // the row after "Lv." is the main stat. Slots 1 to 3 are always a flat HP, ATK or DEF; on slots 4 to 6 those three are always percentages
                    // (the % is often lost in the picture)
                    if (slot == 1) stat = "Flat HP"; else if (slot == 2) stat = "Flat ATK"; else if (slot == 3) stat = "Flat DEF";
                    else if (stat == "Flat HP") stat = "HP%"; else if (stat == "Flat ATK") stat = "ATK%"; else if (stat == "Flat DEF") stat = "DEF%";
                    if (stat != null) d.Main = stat;
                    gotMain = true; continue;
                }
                if (stat == null) { if (HasValue(text) && !levelRx.IsMatch(text)) unnamed.Add((d.Subs.Count, text)); continue; }
                if (stat == d.Main && stat.StartsWith("Flat ")) stat = stat[5..] + "%";
                d.Subs.Add((stat, Rolls(stat, text, d)));
            }
            // a row whose name wasn't read but whose value was: it is the one stat of that size the card doesn't already have
            foreach (var (at, text) in unnamed)
            {
                bool pct = text.Contains('%'); var nums = numRx.Matches(text); if (nums.Count == 0) continue;
                if (!double.TryParse(nums[^1].Groups[1].Value.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var val)) continue;
                var taken = d.Subs.Select(x => x.stat).Append(d.Main).ToHashSet();
                var tries = new List<(double v, bool p)> { (val, pct) };
                if (!pct && val >= 10 && val % 10 == 0) tries.Add((val / 10, true)); // "60" for "6%"
                var cands = new List<(string name, double err, double v)>();
                foreach (var (v, p) in tries)
                    foreach (var st in CtlData.Stats.Where(st => st.Sub.HasValue && !taken.Contains(st.Name)))
                    {
                        bool percent = st.Name.EndsWith('%') || st.Name is "Crit DMG" or "Crit Rate"; if (percent != p) continue;
                        double bas = percent ? st.Sub!.Value / 100.0 : st.Sub!.Value, ratio = v / bas;
                        if (ratio >= 0.9 && ratio <= 6.1 && Math.Abs(ratio - Math.Round(ratio)) < 0.07) cands.Add((st.Name, Math.Abs(ratio - Math.Round(ratio)), v));
                    }
                cands = cands.OrderBy(c => c.err).ToList();
                if (cands.Count == 1 || (cands.Count > 1 && cands[0].err < cands[1].err * 0.4))
                {
                    var c = cands[0]; bool percent = c.name.EndsWith('%') || c.name is "Crit DMG" or "Crit Rate";
                    double bas = percent ? CtlData.Find(c.name)!.Sub!.Value / 100.0 : CtlData.Find(c.name)!.Sub!.Value;
                    d.Subs.Insert(Math.Min(at, d.Subs.Count), (c.name, Math.Clamp((int)Math.Round(c.v / bas), 1, 6)));
                }
                else d.Notes.Add($"couldn't tell which stat the row with value {val}{(pct ? "%" : "")} is");
            }
            if (!gotMain) d.Notes.Add("main stat not read");
            if (d.Subs.Count < 4) d.Notes.Add($"only {d.Subs.Count} substat(s) read");
            if (discs.ContainsKey(slot)) d.Notes.Add($"slot {slot} appeared twice");
            discs[slot] = d;
        }
    }

    /// <summary>The stat a row names, or null when it names none.</summary>
    static string StatName(string text, bool pct)
    {
        string t = Regex.Replace(text.ToLowerInvariant(), @"[^a-z% ]", " "); t = Regex.Replace(t, @"\s+", " ").Trim();
        if (t.Length < 2) return null;
        string name = null;
        if (t.Contains("proficiency") || t.Contains("anomaly prof")) name = "Anomaly Proficiency";
        else if (t.Contains("mastery")) name = "Anomaly Mastery";
        else if (t.Contains("crit") && (t.Contains("dmg") || t.Contains("damage"))) name = "Crit DMG";
        else if (t.Contains("crit") && t.Contains("rate")) name = "Crit Rate";
        else if (t.Contains("pen ratio") || (t.Contains("pen") && t.Contains("ratio"))) name = "PEN Ratio";
        else if (Regex.IsMatch(t, @"\bpen\b")) name = "Flat PEN";
        else if (t.Contains("energy")) name = "Energy Regen";
        else if (t.Contains("impact")) name = "Impact";
        else foreach (var el in new[] { "physical", "fire", "ice", "electric", "ether", "wind" }) if (t.Contains(el)) { name = char.ToUpper(el[0]) + el[1..]; break; }
        if (name == null)
        {
            if (Regex.IsMatch(t, @"\bhp\b")) name = pct ? "HP%" : "Flat HP";
            else if (Regex.IsMatch(t, @"\batk\b")) name = pct ? "ATK%" : "Flat ATK";
            else if (Regex.IsMatch(t, @"\bdef\b")) name = pct ? "DEF%" : "Flat DEF";
            else if (t.Contains("dmg")) name = "Crit DMG";
            else if (t.Contains("rate")) name = "Crit Rate";
        }
        return name;
    }

    /// <summary>
    /// The amount to send for a substat: its total rolls, the value over the starting roll (a stat shown as "+1" in game has 2). The game shows
    /// value = starting roll x amount. The "+N" badge (N + 1) is only used when the value can't be read; with neither, 1 (just the starting roll).
    /// </summary>
    static int Rolls(string stat, string text, ScannedDisc d)
    {
        int? badge = badgeRx.Match(text) is { Success: true } bm ? int.Parse(bm.Groups[1].Value) : null;
        var st = CtlData.Find(stat); double? value = null;
        var nums = numRx.Matches(text);
        if (nums.Count > 0) { var s = nums[^1].Groups[1].Value.Replace(',', '.'); if (double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)) value = v; }
        if (st?.Sub is int sub && value is double val)
        {
            bool percent = stat.EndsWith('%') || stat is "Crit DMG" or "Crit Rate";
            double bas = percent ? sub / 100.0 : sub;
            int n = (int)Math.Round(val / bas);
            if (n >= 1 && n <= 6 && Math.Abs(val / bas - n) < 0.2) { if (badge != null && badge + 1 != n) d.Notes.Add($"{stat}: badge +{badge} but value {val} means {n} rolls (used the value)"); return n; }
            d.Notes.Add($"{stat}: value {val} doesn't fit a roll of {bas}");
        }
        return Math.Clamp((badge ?? 0) + 1, 1, 6);
    }
}
