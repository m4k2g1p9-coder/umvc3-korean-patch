using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Text;

// Adds Hangul glyphs to the five UMVC3 fonts (GFD + TEX pairs, as extracted from ui/cmn.arc).
//
//   AddGlyphs add     <inDir> <outDir> <mapFile> [--fonts <dir>] [--force] [--report <file>]
//   AddGlyphs preview <fontDir> <outPng> <hexCode,hexCode,...|@mapFile>
//   AddGlyphs free    <fontDir>
//
// inDir/outDir hold <font>.1DB58B09 (GFD) and <font>.241F5DEB (TEX).
// mapFile: UTF-8, one "XXXX<tab or space>글" per line (hex code, one character).
// Glyph style (size, weight, horizontal scale, position, outline radius, fill alpha) is calibrated
// automatically per font against Hangul glyphs already in the atlas (reference codes below), so new
// glyphs line up with the 1,066 glyphs of this project's first draft.
// --fonts must hold NotoSansKR-Regular.ttf (and optionally NotoSansKR-Medium.ttf), BlackHanSans-Regular.ttf,
// Gaegu-Regular.ttf and Gaegu-Bold.ttf; bada_b and the fallback use the Noto Sans KR variable font installed with Windows.
public static class AddGlyphs {
    public static readonly string[] Fonts = { "nrodinpro_BM_HQ_NOMIP", "bada_b_BM_HQ_NOMIP", "bada_BM_NOMIP", "news_BM_NOMIP", "acme_BM_NOMIP" };

    // Existing glyphs of the first draft, used as calibration references (code -> char).
    public static Dictionary<int, char> Refs = new Dictionary<int, char> {
        { 0x25B, '가' }, { 0x25E, '각' }, { 0x25F, '간' }, { 0x262, '갈' }, { 0x263, '감' }, { 0x26B, '강' }
    };

    class Cand { public string Path; public FontStyle Style; public string Label; }
    public class Style {
        public string Font; public string Path; public FontStyle FStyle; public FontFamily Family;
        public float Size, ScaleX = 1, Shear, Embolden, Dx, Dy, Outline; public int AMax = 255, Advance;
        public double Cost; public Style Fallback; // used for characters missing from Path (calibrated separately)
    }

    static PrivateFontCollection pfc = new PrivateFontCollection();
    static Dictionary<string, FontFamily> famCache = new Dictionary<string, FontFamily>();
    static FontFamily Family(string path) {
        FontFamily f;
        if (famCache.TryGetValue(path, out f)) return f;
        var before = pfc.Families.Select(x => x.Name).ToList();
        string load = path, wantName = null;
        // Windows 11 installs the Noto Sans KR variable font, whose named instances use the same family names as the
        // static files ("Noto Sans KR", "Noto Sans KR Medium"). GDI+ then draws with the installed variable font
        // (its thinnest default instance) instead of the static file it was given. A temporary copy with a unique
        // family name avoids that. The copy is only used for drawing and is deleted when the program ends.
        if (!path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), StringComparison.OrdinalIgnoreCase)) {
            string token = "KoTmp" + ((uint)Path.GetFileName(path).GetHashCode()).ToString("X7").Substring(0, 7); // 12 chars, as "Noto Sans KR"
            byte[] b = File.ReadAllBytes(path);
            if (RenameFamily(b, "Noto Sans KR", token)) {
                load = Path.Combine(Path.GetTempPath(), token + ".ttf");
                File.WriteAllBytes(load, b); tempFonts.Add(load); wantName = token;
            }
        }
        pfc.AddFontFile(load);
        f = pfc.Families.FirstOrDefault(x => !before.Contains(x.Name)) ?? pfc.Families.Last();
        if (wantName != null && !f.Name.StartsWith(wantName)) throw new Exception("could not load " + path + " under a unique family name (got " + f.Name + ")");
        famCache[path] = f; return f;
    }
    static List<string> tempFonts = new List<string>();
    static void DeleteTempFonts() { pfc.Dispose(); foreach (var t in tempFonts) { try { File.Delete(t); } catch (Exception) { } } }

    // Replace every occurrence of `from` in the UTF-16BE (Windows / Unicode platform) strings of the 'name' table
    // with `to` (same length), then fix the table checksum and head.checkSumAdjustment.
    static bool RenameFamily(byte[] b, string from, string to) {
        if (from.Length != to.Length) throw new ArgumentException("same length only");
        Func<int, uint> u32 = p => (uint)(b[p] << 24 | b[p + 1] << 16 | b[p + 2] << 8 | b[p + 3]);
        Func<int, int> u16 = p => b[p] << 8 | b[p + 1];
        Action<int, uint> w32 = (p, v) => { b[p] = (byte)(v >> 24); b[p + 1] = (byte)(v >> 16); b[p + 2] = (byte)(v >> 8); b[p + 3] = (byte)v; };
        int nt = u16(4), nameDir = -1, headDir = -1;
        for (int i = 0; i < nt; i++) { int r = 12 + i * 16; string tag = Encoding.ASCII.GetString(b, r, 4); if (tag == "name") nameDir = r; if (tag == "head") headDir = r; }
        if (nameDir < 0 || headDir < 0) return false;
        int no = (int)u32(nameDir + 8), nlen = (int)u32(nameDir + 12), cnt = u16(no + 2), so = no + u16(no + 4), changed = 0;
        byte[] fb = Encoding.BigEndianUnicode.GetBytes(from), tb = Encoding.BigEndianUnicode.GetBytes(to);
        for (int i = 0; i < cnt; i++) {
            int r = no + 6 + i * 12, pid = u16(r); if (pid != 0 && pid != 3) continue;
            int len = u16(r + 8), off = so + u16(r + 10);
            for (int p = off; p + fb.Length <= off + len; p += 2) {
                int k = 0; while (k < fb.Length && b[p + k] == fb[k]) k++;
                if (k == fb.Length) { Array.Copy(tb, 0, b, p, tb.Length); changed++; }
            }
        }
        if (changed == 0) return false;
        Func<int, int, uint> sum = (off, len) => { uint s = 0; for (int p = off; p < off + len; p += 4) { uint v = 0; for (int k = 0; k < 4; k++) v = (v << 8) | (uint)(p + k < off + len ? b[p + k] : 0); s += v; } return s; };
        w32(nameDir + 4, sum(no, nlen));
        int ho = (int)u32(headDir + 8); w32(ho + 8, 0);
        w32(ho + 8, 0xB1B0AFBA - sum(0, b.Length));
        return true;
    }

    // Only fonts under the SIL Open Font License 1.1 are used (texts in licenses/):
    //   nrodinpro : Noto Sans KR Regular / Medium, static TTF from Google Fonts (version 2.004), taken from --fonts
    //   bada_b    : Noto Sans KR variable font as installed by Windows (GDI+ only exposes its default instance;
    //               the weight is synthesised by stroking, see Embolden)
    //   bada, news: Black Han Sans          acme: Gaegu Regular / Bold        (all from --fonts)
    static List<Cand> Candidates(string font, string fontsDir) {
        string notoVf = @"C:\Windows\Fonts\NotoSansKR-VF.ttf";
        var l = new List<Cand>();
        Action<string, FontStyle> add = (p, s) => { if (File.Exists(p)) l.Add(new Cand { Path = p, Style = s, Label = Path.GetFileName(p) + (s == FontStyle.Bold ? "+bold" : "") }); };
        string fd = fontsDir ?? "";
        if (font.StartsWith("bada_BM") || font.StartsWith("news")) add(Path.Combine(fd, "BlackHanSans-Regular.ttf"), FontStyle.Regular);
        if (font.StartsWith("acme")) { add(Path.Combine(fd, "Gaegu-Regular.ttf"), FontStyle.Regular); add(Path.Combine(fd, "Gaegu-Bold.ttf"), FontStyle.Regular); }
        if (font.StartsWith("nrodinpro")) { add(Path.Combine(fd, "NotoSansKR-Regular.ttf"), FontStyle.Regular); add(Path.Combine(fd, "NotoSansKR-Medium.ttf"), FontStyle.Regular); }
        if (font.StartsWith("bada_b")) add(notoVf, FontStyle.Regular);
        if (l.Count == 0) throw new Exception(font + ": none of its fonts was found. Put the fonts listed in tools/README.md in the --fonts folder.");
        return l;
    }

    // ---------------- rendering
    // returns fill and outline coverage (0..1), cell x cell
    public static void Render(Style st, char ch, int cell, out float[] fill, out float[] outl) {
        if (!Cmap.Has(st.Path, ch)) {
            if (st.Fallback == null) throw new Exception(Path.GetFileName(st.Path) + " has no glyph for " + ch);
            float keep = st.Fallback.Outline; st.Fallback.Outline = st.Outline;
            Render(st.Fallback, ch, cell, out fill, out outl); st.Fallback.Outline = keep; return;
        }
        int ss = 4, W = cell * ss;
        using (var bmp = new Bitmap(W, W, PixelFormat.Format32bppArgb))
        using (var g = Graphics.FromImage(bmp))
        using (var path = new GraphicsPath()) {
            path.AddString(ch.ToString(), st.Family, (int)st.FStyle, st.Size, new PointF(0, 0), StringFormat.GenericTypographic);
            var m = new Matrix(); m.Scale(ss, ss); m.Translate(st.Dx, st.Dy); m.Shear(st.Shear, 0); m.Scale(st.ScaleX, 1); path.Transform(m);
            g.SmoothingMode = SmoothingMode.None; g.PixelOffsetMode = PixelOffsetMode.Half;
            fill = Draw(bmp, g, path, st.Embolden * ss, cell, ss);
            outl = st.Outline > 0 ? Draw(bmp, g, path, (st.Embolden + 2 * st.Outline) * ss, cell, ss) : null;
        }
    }
    static float[] Draw(Bitmap bmp, Graphics g, GraphicsPath path, float pen, int cell, int ss) {
        g.Clear(Color.Transparent);
        g.FillPath(Brushes.White, path);
        if (pen > 0.01f) using (var p = new Pen(Color.White, pen) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawPath(p, path);
        var bd = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var raw = new int[bmp.Width * bmp.Height];
        System.Runtime.InteropServices.Marshal.Copy(bd.Scan0, raw, 0, raw.Length); bmp.UnlockBits(bd);
        var r = new float[cell * cell];
        for (int y = 0; y < cell * ss; y++) for (int x = 0; x < cell * ss; x++) if ((raw[y * bmp.Width + x] >> 24 & 255) > 127) r[(y / ss) * cell + x / ss] += 1f / (ss * ss);
        return r;
    }

    // ---------------- calibration
    static float[] Chan(uint[] px, int shift, float maxv) { var r = new float[px.Length]; for (int i = 0; i < px.Length; i++) r[i] = ((px[i] >> shift) & 255) / maxv; return r; }
    static void Box(float[] a, int cell, out float x0, out float y0, out float x1, out float y1) {
        x0 = y0 = 1e9f; x1 = y1 = -1;
        for (int y = 0; y < cell; y++) for (int x = 0; x < cell; x++) if (a[y * cell + x] > 0.25f) { x0 = Math.Min(x0, x); y0 = Math.Min(y0, y); x1 = Math.Max(x1, x + 1); y1 = Math.Max(y1, y + 1); }
    }
    static void Centroid(float[] a, int cell, out float cx, out float cy) {
        double s = 0, sx = 0, sy = 0;
        for (int y = 0; y < cell; y++) for (int x = 0; x < cell; x++) { float v = a[y * cell + x]; s += v; sx += v * x; sy += v * y; }
        cx = (float)(sx / Math.Max(s, 1e-6)); cy = (float)(sy / Math.Max(s, 1e-6));
    }
    static double L1(float[] a, float[] b) { double d = 0; for (int i = 0; i < a.Length; i++) d += Math.Abs(a[i] - b[i]); return d; }

    public static Style Calibrate(string font, Gfd gfd, Tex tex, string fontsDir, StringBuilder log) {
        int cell = gfd.Cell, cols = tex.Width / cell;
        bool twoCh = tex.Format == 0x2A;
        var refs = Refs.Where(r => r.Key < gfd.Widths.Length).ToList();
        var exFill = new List<float[]>(); var exOut = new List<float[]>(); int amax = 0;
        foreach (var r in refs) {
            uint[] px = tex.DecodeRegion((r.Key % cols) * cell, (r.Key / cols) * cell, cell, cell);
            foreach (uint v in px) amax = Math.Max(amax, (int)(v >> 24));
            exFill.Add(null); exOut.Add(twoCh ? Chan(px, 8, 255f) : null);
        }
        for (int i = 0; i < refs.Count; i++) {
            uint[] px = tex.DecodeRegion((refs[i].Key % cols) * cell, (refs[i].Key / cols) * cell, cell, cell);
            exFill[i] = Chan(px, 24, amax);
        }
        int advance = (int)gfd.Widths[refs[0].Key];
        Style best = Search(font, Candidates(font, fontsDir), refs, exFill, cell, amax, advance, log);
        if (twoCh) {
            double bc = double.MaxValue; float br = 0;
            for (float r = 0; r <= cell / 8f; r += cell / 128f) {
                best.Outline = r; double cost = 0;
                for (int i = 0; i < refs.Count; i++) { float[] f, o; Render(best, refs[i].Value, cell, out f, out o); cost += L1(o ?? f, exOut[i]); }
                if (cost < bc) { bc = cost; br = r; }
            }
            best.Outline = br;
            log.AppendLine(string.Format("  outline radius={0:F2} cost={1:F1}", br, bc / refs.Count));
        }
        Log(log, font, best, exFill[0].Sum());
        // fallback for characters missing from the title fonts (Black Han Sans / Gaegu cover KS X 1001 only):
        // Noto Sans KR calibrated on the same reference glyphs, as the earlier patch did.
        string noto = @"C:\Windows\Fonts\NotoSansKR-VF.ttf";
        if (best.Path != noto && File.Exists(noto)) {
            var fc = new List<Cand> { new Cand { Path = noto, Style = FontStyle.Regular, Label = "NotoSansKR-VF.ttf (fallback)" } };
            best.Fallback = Search(font, fc, refs, exFill, cell, amax, advance, log);
            Log(log, font + " fallback", best.Fallback, exFill[0].Sum());
        }
        return best;
    }
    static void Log(StringBuilder log, string font, Style b, float ink) {
        log.AppendLine(string.Format("{0}: font={1} size={2:F2} scaleX={3:F3} shear={4:F3} embolden={5:F2} dx={6:F2} dy={7:F2} amax={8} advance={9} outline={10:F2} cost/glyph={11:F1} (ref ink {12:F0})",
            font, Path.GetFileName(b.Path), b.Size, b.ScaleX, b.Shear, b.Embolden, b.Dx, b.Dy, b.AMax, b.Advance, b.Outline, b.Cost, ink));
    }
    // per-row x-centroid slope (dx/dy), mass weighted
    static double Slope(float[] a, int cell) {
        double sw = 0, sy = 0, sx = 0, syy = 0, sxy = 0;
        for (int y = 0; y < cell; y++) {
            double m = 0, mx = 0; for (int x = 0; x < cell; x++) { m += a[y * cell + x]; mx += a[y * cell + x] * x; }
            if (m < 0.5) continue; double cx = mx / m;
            sw += m; sy += m * y; sx += m * cx; syy += m * y * y; sxy += m * y * cx;
        }
        double den = sw * syy - sy * sy; return den == 0 ? 0 : (sw * sxy - sy * sx) / den;
    }

    // True when a drawn reference glyph is empty, or touches a cell edge that the existing glyph does not touch,
    // i.e. part of it fell outside the cell.
    static bool Clipped(float[] f, float[] ex, int cell) {
        float x0, y0, x1, y1, a0, b0, a1, b1; Box(f, cell, out x0, out y0, out x1, out y1); Box(ex, cell, out a0, out b0, out a1, out b1);
        return x1 < 0 || (x0 <= 0 && a0 > 0) || (y0 <= 0 && b0 > 0) || (x1 >= cell && a1 < cell) || (y1 >= cell && b1 < cell);
    }
    // Moves the reference glyphs' outline boxes to the middle of the cell. Fonts with tall line metrics (Noto Sans KR)
    // start partly below a small cell (nrodinpro, 32 px); measuring clipped glyphs would make the size solve diverge.
    static void Recenter(Style st, List<KeyValuePair<int, char>> refs, int cell) {
        double cx = 0, cy = 0;
        foreach (var r in refs) using (var path = new GraphicsPath()) {
            path.AddString(r.Value.ToString(), st.Family, (int)st.FStyle, st.Size, new PointF(0, 0), StringFormat.GenericTypographic);
            var m = new Matrix(); m.Shear(st.Shear, 0); m.Scale(st.ScaleX, 1); path.Transform(m);
            var b = path.GetBounds(); cx += b.X + b.Width / 2; cy += b.Y + b.Height / 2;
        }
        st.Dx = (float)(cell / 2.0 - cx / refs.Count); st.Dy = (float)(cell / 2.0 - cy / refs.Count);
    }

    static Style Search(string font, List<Cand> cands, List<KeyValuePair<int, char>> refs, List<float[]> exFill, int cell, int amax, int advance, StringBuilder log) {
        Style best = null;
        foreach (var c in cands) {
            var fam = Family(c.Path);
            for (float e = 0; e <= cell / 10f; e += cell / 128f) {
                float emb = e;
                Func<Style> start = () => new Style { Font = font, Path = c.Path, FStyle = c.Style, Family = fam, Size = cell * 0.8f, Embolden = emb, AMax = amax, Advance = advance };
                var st = start(); Fit(st, refs, exFill, cell, false);
                // A first guess drawn partly outside a small cell (Noto Sans KR in the 32 px nrodinpro) makes the size solve
                // diverge. Only then is the fit repeated with the glyphs moved back into the cell, so fonts that fit
                // without it keep exactly the same result.
                if (st.Size > cell * 2 || st.Size < cell * 0.25f) { st = start(); Fit(st, refs, exFill, cell, true); }
                if (best == null || st.Cost < best.Cost) { best = st; best.Path = c.Path; }
            }
            log.AppendLine(string.Format("  candidate {0}: best so far cost={1:F1}", c.Label, best.Cost));
        }
        return best;
    }
    static void Fit(Style st, List<KeyValuePair<int, char>> refs, List<float[]> exFill, int cell, bool recenter) {
        float[] f, o;
        // solve size, horizontal scale and slant from bboxes / row centroids (averaged over refs)
        for (int it = 0; it < 5; it++) {
            double hr = 0, wr = 0, sl = 0;
            if (recenter) {
                bool clipped = false;
                for (int i = 0; i < refs.Count && !clipped; i++) { Render(st, refs[i].Value, cell, out f, out o); clipped = Clipped(f, exFill[i], cell); }
                if (clipped) Recenter(st, refs, cell);
            }
            for (int i = 0; i < refs.Count; i++) {
                Render(st, refs[i].Value, cell, out f, out o);
                float a0, b0, a1, b1, c0, d0, c1, d1; Box(exFill[i], cell, out a0, out b0, out a1, out b1); Box(f, cell, out c0, out d0, out c1, out d1);
                hr += (b1 - b0) / Math.Max(1, d1 - d0); wr += (a1 - a0) / Math.Max(1, c1 - c0);
                sl += Slope(exFill[i], cell) - Slope(f, cell);
            }
            hr /= refs.Count; wr /= refs.Count; sl /= refs.Count;
            st.Size *= (float)hr; st.ScaleX *= (float)(wr / hr);
            if (st.ScaleX > 0.97f && st.ScaleX < 1.03f) st.ScaleX = 1; // keep proportional fonts proportional
            st.Shear += (float)sl;
            if (Math.Abs(st.Shear) < 0.04f) st.Shear = 0;
        }
        // position from centroids
        for (int it = 0; it < 2; it++) {
            float dx = 0, dy = 0;
            for (int i = 0; i < refs.Count; i++) {
                Render(st, refs[i].Value, cell, out f, out o);
                float ex, ey, rx, ry; Centroid(exFill[i], cell, out ex, out ey); Centroid(f, cell, out rx, out ry);
                dx += ex - rx; dy += ey - ry;
            }
            st.Dx += dx / refs.Count; st.Dy += dy / refs.Count;
        }
        double cost = 0;
        for (int i = 0; i < refs.Count; i++) { Render(st, refs[i].Value, cell, out f, out o); cost += L1(f, exFill[i]); }
        st.Cost = cost / refs.Count;
    }

    // ---------------- atlas helpers
    public static bool CellEmpty(Tex t, int cols, int cell, int code) {
        foreach (uint v in t.DecodeRegion((code % cols) * cell, (code / cols) * cell, cell, cell)) {
            if ((v >> 24) > 16) return false;
            if (t.Format == 0x2A && ((v >> 8) & 255) > 16) return false;
        }
        return true;
    }
    public static void Main(string[] a) {
        try {
            if (a.Length < 1) { Usage(); return; }
            Console.OutputEncoding = Encoding.UTF8;
            if (a[0] == "add") Add(a); else if (a[0] == "preview") Preview(a); else if (a[0] == "free") Free(a); else Usage();
        } catch (Exception e) { Console.Error.WriteLine("ERROR: " + e.Message); DeleteTempFonts(); Environment.Exit(1); }
        DeleteTempFonts();
    }
    static void Usage() { Console.WriteLine("AddGlyphs add <inDir> <outDir> <mapFile> [--fonts dir] [--force] [--report file]\nAddGlyphs preview <fontDir> <outPng> <codes|@mapFile>\nAddGlyphs free <fontDir>"); }

    static List<KeyValuePair<int, char>> ReadMap(string file) {
        var l = new List<KeyValuePair<int, char>>();
        foreach (var line in File.ReadAllLines(file, Encoding.UTF8)) {
            var s = line.Trim(); if (s.Length == 0 || s.StartsWith("#")) continue;
            var parts = s.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || parts[1].Length != 1) throw new Exception("bad map line: " + line);
            l.Add(new KeyValuePair<int, char>(Convert.ToInt32(parts[0], 16), parts[1][0]));
        }
        return l;
    }
    static string Opt(string[] a, string k) { int i = Array.IndexOf(a, k); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }

    static void Add(string[] a) {
        string inDir = a[1], outDir = a[2]; var map = ReadMap(a[3]);
        string fontsDir = Opt(a, "--fonts"); bool force = a.Contains("--force");
        foreach (string font in Fonts) // validate every font first so a failure leaves no partial output
            if (!File.Exists(Path.Combine(inDir, font + ".1DB58B09")) || !File.Exists(Path.Combine(inDir, font + ".241F5DEB"))) throw new Exception("missing " + font + " in " + inDir);
        if (map.Max(m => m.Key) >= 0x1000) throw new Exception("codes must be below 0x1000 (atlas grid limit)");
        var log = new StringBuilder();
        Directory.CreateDirectory(outDir);
        foreach (string font in Fonts) {
            var gfd = Gfd.Read(File.ReadAllBytes(Path.Combine(inDir, font + ".1DB58B09")));
            var tex = Tex.Read(File.ReadAllBytes(Path.Combine(inDir, font + ".241F5DEB")));
            int cell = gfd.Cell;
            var st = Calibrate(font, gfd, tex, fontsDir, log);
            int maxCode = map.Max(m => m.Key);
            // 64px fonts are already 4096x4096 (64x64 = 4096 cells) and TEX dimensions are 13-bit, so codes must stay below 0x1000.
            if (maxCode >= (tex.Width / cell) * (tex.Height / cell))
                throw new Exception(font + ": code " + maxCode.ToString("X") + " outside atlas grid (" + (tex.Width / cell) * (tex.Height / cell) + " cells); reuse a free or unused cell below 0x1000");
            int cols = tex.Width / cell;
            if (maxCode >= gfd.Widths.Length) {
                int old = gfd.Widths.Length; gfd.Resize(maxCode + 1);
                for (int c = old; c < gfd.Widths.Length; c++) gfd.Widths[c] = (uint)cell; // filler width used by the earlier patch
            }
            int added = 0, replaced = 0;
            foreach (var m in map) {
                if (!CellEmpty(tex, cols, cell, m.Key)) {
                    if (!force) throw new Exception(string.Format("{0}: cell {1:X} already has a glyph (use --force to overwrite)", font, m.Key));
                    replaced++;
                }
                float[] f, o; Render(st, m.Value, cell, out f, out o); if (o == null) o = f; // outline radius 0: the outline channel equals the fill
                var px = new uint[cell * cell];
                for (int i = 0; i < px.Length; i++) {
                    uint al = (uint)Math.Round(Math.Min(1f, f[i]) * st.AMax);
                    px[i] = tex.Format == 0x2A ? (al << 24) | (123u << 16) | ((uint)Math.Round(Math.Min(1f, o[i]) * 255) << 8) | 123u
                                               : (al << 24) | 0xFFFFFFu;
                }
                tex.EncodeRegion((m.Key % cols) * cell, (m.Key / cols) * cell, cell, cell, px);
                gfd.Widths[m.Key] = (uint)st.Advance; added++;
            }
            File.WriteAllBytes(Path.Combine(outDir, font + ".1DB58B09"), gfd.Write());
            File.WriteAllBytes(Path.Combine(outDir, font + ".241F5DEB"), tex.Write());
            int free = 0; for (int c = 0; c < cols * (tex.Height / cell); c++) if (c > 0x20 && CellEmpty(tex, cols, cell, c)) free++;
            log.AppendLine(string.Format("  {0}: added {1} (overwrote {2}), count={3:X}, tex {4}x{5}, empty cells left={6}", font, added, replaced, gfd.Widths.Length, tex.Width, tex.Height, free));
        }
        Console.Write(log.ToString());
        string rep = Opt(a, "--report"); if (rep != null) File.WriteAllText(rep, log.ToString(), Encoding.UTF8);
    }

    static void Free(string[] a) {
        foreach (string font in Fonts) {
            var gfd = Gfd.Read(File.ReadAllBytes(Path.Combine(a[1], font + ".1DB58B09")));
            var tex = Tex.Read(File.ReadAllBytes(Path.Combine(a[1], font + ".241F5DEB")));
            int cell = gfd.Cell, cols = tex.Width / cell, n = cols * (tex.Height / cell);
            var free = new List<int>(); for (int c = 0x21; c < n; c++) if (CellEmpty(tex, cols, cell, c)) free.Add(c);
            Console.WriteLine(string.Format("{0}: grid {1} cells, count {2:X}, empty cells (code>=0x21) {3}", font, n, gfd.Widths.Length, free.Count));
        }
    }

    static void Preview(string[] a) {
        string dir = a[1], outPng = a[2];
        List<int> codes = a[3].StartsWith("@") ? ReadMap(a[3].Substring(1)).Select(m => m.Key).ToList() : a[3].Split(',').Select(s => Convert.ToInt32(s, 16)).ToList();
        int scale = 64, rowsH = 0; var rows = new List<Bitmap>();
        foreach (string font in Fonts) {
            var gfd = Gfd.Read(File.ReadAllBytes(Path.Combine(dir, font + ".1DB58B09")));
            var tex = Tex.Read(File.ReadAllBytes(Path.Combine(dir, font + ".241F5DEB")));
            int cell = gfd.Cell, cols = tex.Width / cell;
            var px = new uint[codes.Count * cell * cell]; int W = codes.Count * cell;
            for (int k = 0; k < codes.Count; k++) {
                if (codes[k] >= cols * (tex.Height / cell)) continue;
                var c = tex.DecodeRegion((codes[k] % cols) * cell, (codes[k] / cols) * cell, cell, cell);
                for (int y = 0; y < cell; y++) for (int x = 0; x < cell; x++) {
                    uint v = c[y * cell + x], al = v >> 24, ol = tex.Format == 0x2A ? (v >> 8) & 255 : 0;
                    uint bg = (x == 0 || y == 0) ? 60u : 0u; // cell grid line
                    uint ob = Math.Max(bg, ol * 90 / 255); // outline as grey
                    uint lum = Math.Min(255, ob + (255 - ob) * al / 255);
                    // advance marker: red tick
                    if (codes[k] < gfd.Widths.Length && x == Math.Min(cell - 1, (int)gfd.Widths[codes[k]]) && y > cell - 4) { px[y * W + k * cell + x] = 0xFFFF4040; continue; }
                    px[y * W + k * cell + x] = 0xFF000000 | lum * 0x010101;
                }
            }
            var b = Tex.ToBitmap(px, W, cell, false);
            var big = new Bitmap(W * scale / cell, scale);
            using (var g = Graphics.FromImage(big)) { g.InterpolationMode = InterpolationMode.NearestNeighbor; g.PixelOffsetMode = PixelOffsetMode.Half; g.DrawImage(b, 0, 0, big.Width, big.Height); }
            rows.Add(big); rowsH += scale;
        }
        var outBmp = new Bitmap(rows.Max(r => r.Width), rowsH);
        using (var g = Graphics.FromImage(outBmp)) { int y = 0; foreach (var r in rows) { g.DrawImage(r, 0, y); y += r.Height; } }
        outBmp.Save(outPng, ImageFormat.Png);
        Console.WriteLine("rows: " + string.Join(", ", Fonts));
    }
}

// Minimal TrueType cmap reader (formats 4 and 12) to detect missing characters.
public static class Cmap {
    static Dictionary<string, HashSet<int>> cache = new Dictionary<string, HashSet<int>>();
    public static bool Has(string path, char ch) {
        HashSet<int> s;
        if (!cache.TryGetValue(path, out s)) { s = Load(path); cache[path] = s; }
        return s.Contains(ch);
    }
    static uint U32(byte[] b, int p) { return (uint)(b[p] << 24 | b[p + 1] << 16 | b[p + 2] << 8 | b[p + 3]); }
    static int U16(byte[] b, int p) { return b[p] << 8 | b[p + 1]; }
    static HashSet<int> Load(string path) {
        var set = new HashSet<int>(); byte[] b = File.ReadAllBytes(path);
        int n = U16(b, 4), cmap = -1;
        for (int i = 0; i < n; i++) { int p = 12 + 16 * i; if (Encoding.ASCII.GetString(b, p, 4) == "cmap") cmap = (int)U32(b, p + 8); }
        if (cmap < 0) return set;
        int nt = U16(b, cmap + 2);
        for (int i = 0; i < nt; i++) {
            int pid = U16(b, cmap + 4 + 8 * i), eid = U16(b, cmap + 6 + 8 * i), off = cmap + (int)U32(b, cmap + 8 + 8 * i);
            if (pid != 3 && pid != 0) continue;
            int fmt = U16(b, off);
            if (fmt == 4) {
                int segX2 = U16(b, off + 6), ends = off + 14, starts = ends + segX2 + 2, deltas = starts + segX2, ros = deltas + segX2;
                for (int sg = 0; sg < segX2 / 2; sg++) {
                    int end = U16(b, ends + 2 * sg), start = U16(b, starts + 2 * sg), delta = U16(b, deltas + 2 * sg), ro = U16(b, ros + 2 * sg);
                    for (int c = start; c <= end && c != 0xFFFF; c++) {
                        int gid;
                        if (ro == 0) gid = (c + delta) & 0xFFFF;
                        else { int gp = ros + 2 * sg + ro + 2 * (c - start); gid = U16(b, gp); if (gid != 0) gid = (gid + delta) & 0xFFFF; }
                        if (gid != 0) set.Add(c);
                    }
                }
            } else if (fmt == 12) {
                uint ng = U32(b, off + 12);
                for (uint g = 0; g < ng; g++) { int p = off + 16 + (int)g * 12; uint s0 = U32(b, p), e0 = U32(b, p + 4); for (uint c = s0; c <= e0 && c < 0x10000; c++) set.Add((int)c); }
            }
        }
        return set;
    }
}
