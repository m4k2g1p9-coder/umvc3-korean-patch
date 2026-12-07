using System; using System.Collections.Generic; using System.Drawing; using System.Drawing.Imaging; using System.IO; using System.Linq; using System.Text;
// Audit what a .kpatch actually carries: which bytes are stored in the patch (literal) and which are only
// references to the user's own game files (copy). Used to check that no original game asset is redistributed.
// kpaudit.exe <file.kpatch> <originalRoot> <final_codes.tsv> <outDir>
//   Compile with installer/KoPatch.cs and Tex.cs (needs System.Drawing).
//   Fonts : per glyph cell, how many bytes come from the patch; cells of non-Hangul characters that carry
//           patch bytes are listed in <outDir>/font_cells.tsv and drawn (patched | original at the same place)
//           in <outDir>/<font>_cells.png.
//   MSD   : literal code units by character class, and the longest literal runs of Latin / kana / kanji
//           characters in <outDir>/msd_runs.tsv.
public static class KpAudit {
    const uint TexType = 0x241F5DEB, FsdType = 0x1DB58B09;

    static bool[] Mask(KPatchEntry e, byte[] b, out byte[] target) {
        var t = new byte[e.TargetLen]; var m = new bool[e.TargetLen]; int pos = 0;
        var r = new BinaryReader(new MemoryStream(e.Ops));
        for (int q = 0; q < e.OpCount; q++) {
            if (r.ReadByte() == 0) { int so = (int)r.ReadUInt32(), len = (int)r.ReadUInt32(); Buffer.BlockCopy(b, so, t, pos, len); pos += len; }
            else { int len = r.ReadInt32(); byte[] d = r.ReadBytes(len); Buffer.BlockCopy(d, 0, t, pos, len); for (int i = 0; i < len; i++) m[pos + i] = true; pos += len; }
        }
        target = t; return m;
    }
    static string Cls(string ch) {
        if (ch == null || ch.Length == 0) return "unmapped";
        int c = char.ConvertToUtf32(ch, 0);
        if (c >= 0xAC00 && c <= 0xD7A3) return "hangul";
        if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= 0xC0 && c <= 0x24F) || (c >= 0xFF21 && c <= 0xFF5A)) return "latin";
        if (c >= 0x3040 && c <= 0x30FF) return "kana";
        if ((c >= 0x4E00 && c <= 0x9FFF) || (c >= 0x3400 && c <= 0x4DBF)) return "kanji";
        if (c >= '0' && c <= '9') return "digit";
        return "symbol";
    }
    static void DrawCell(Bitmap bmp, int dx, int dy, Tex t, int x0, int y0, int cell, int scale) {
        if (y0 + cell > t.Height || x0 + cell > t.Width) return;
        uint[] px = t.DecodeRegion(x0, y0, cell, cell);
        for (int y = 0; y < cell; y += scale) for (int x = 0; x < cell; x += scale) {
            int a = (int)(px[y * cell + x] >> 24);
            bmp.SetPixel(dx + x / scale, dy + y / scale, Color.FromArgb(a, a, a));
        }
    }

    public static int Main(string[] a) {
        var pf = KoPatch.Load(a[0]); string origRoot = a[1], outDir = a[3];
        Directory.CreateDirectory(outDir);
        var chars = new Dictionary<int, string>();
        foreach (var l in File.ReadAllLines(a[2], Encoding.UTF8)) { if (l.Length == 0 || l[0] == '#') continue; var p = l.Split((char)9); chars[Convert.ToInt32(p[0], 16)] = p.Length > 1 ? p[1] : ""; }
        int n = pf.Arcs.Count; var orig = new List<KArcEntry>[n];
        for (int i = 0; i < n; i++) { ushort v; orig[i] = KoPatch.ReadArc(File.ReadAllBytes(Path.Combine(origRoot, pf.Arcs[i].Rel.Replace('/', Path.DirectorySeparatorChar))), out v); }

        var cells = new StringBuilder("font\tcode\tchar\tclass\tliteral_bytes\tcell_bytes\tink_in_patched\tink_in_original_same_place\n");
        var msdCls = new Dictionary<string, long>(); var runs = new List<Tuple<int, string, string, string>>();
        long otherLit = 0;
        for (int i = 0; i < n; i++) foreach (var pe in pf.Arcs[i].Entries) {
            if (pe.Mode != 2) continue;
            byte[] b = pe.BaseArc == 255 ? null : orig[pe.BaseArc].First(x => x.Type == pe.BaseType && x.Name == pe.BaseName).Data;
            byte[] t; bool[] m = Mask(pe, b, out t);
            long lit = m.Count(x => x);
            if (pe.Type == TexType) {
                Tex tt = Tex.Read(t), bt = Tex.Read(b);
                string font = pe.Name.Substring(pe.Name.LastIndexOf((char)92) + 1);
                int cols = font.StartsWith("nrodinpro") ? 32 : 16, cell = tt.Width / cols, bpc = cell / 4, bw = tt.Width / 4;
                int hdr = t.Length - tt.Width * tt.Height, total = cols * (tt.Height / cell);
                var flagged = new List<int>(); var sum = new Dictionary<string, int[]>();
                long hdrLit = 0; for (int k = 0; k < hdr; k++) if (m[k]) hdrLit++;
                for (int c = 0; c < total; c++) {
                    int cx = (c % cols) * bpc, cy = (c / cols) * bpc, l = 0; bool ink = false, inkB = false;
                    for (int by = 0; by < bpc; by++) for (int bx = 0; bx < bpc; bx++) {
                        int off = hdr + ((cy + by) * bw + cx + bx) * 16;
                        for (int k = 0; k < 16; k++) if (m[off + k]) l++;
                        if (t[off] != 0 || t[off + 1] != 0) ink = true;
                        int boff = (bt.Width == tt.Width && (cy + by) * 4 < bt.Height) ? ((cy + by) * bw + cx + bx) * 16 : -1;
                        if (boff >= 0 && (bt.Data[boff] != 0 || bt.Data[boff + 1] != 0)) inkB = true;
                    }
                    string ch; chars.TryGetValue(c, out ch); string cl = Cls(ch);
                    string key = cl + (ink ? "" : " (blank)");
                    if (!sum.ContainsKey(key)) sum[key] = new int[3];
                    sum[key][0]++; if (l > 0) { sum[key][1]++; sum[key][2] += l; }
                    if (l > 0 && cl != "hangul" && ink) {
                        flagged.Add(c);
                        cells.Append(font).Append('\t').Append(c.ToString("X4")).Append('\t').Append(ch ?? "").Append('\t').Append(cl).Append('\t').Append(l).Append('\t').Append(bpc * bpc * 16).Append('\t').Append(ink ? 1 : 0).Append('\t').Append(inkB ? 1 : 0).Append('\n');
                    }
                }
                Console.WriteLine("FONT " + font + "  " + tt.Width + "x" + tt.Height + " (original " + bt.Width + "x" + bt.Height + "), cell " + cell + ", literal " + lit + " of " + t.Length + " bytes, header literal " + hdrLit);
                foreach (var kv in sum.OrderBy(k => k.Key)) Console.WriteLine("   " + kv.Key.PadRight(18) + " cells " + kv.Value[0].ToString().PadLeft(5) + "   with patch bytes " + kv.Value[1].ToString().PadLeft(5) + "   patch bytes " + kv.Value[2]);
                if (flagged.Count > 0) {
                    int scale = cell / 32, s = cell / scale, perRow = 16, rows = (flagged.Count + perRow - 1) / perRow;
                    using (var bmp = new Bitmap(perRow * (2 * s + 6), rows * (s + 4), PixelFormat.Format24bppRgb)) {
                        using (var g = Graphics.FromImage(bmp)) g.Clear(Color.FromArgb(40, 0, 60));
                        for (int k = 0; k < flagged.Count; k++) {
                            int c = flagged[k], dx = (k % perRow) * (2 * s + 6), dy = (k / perRow) * (s + 4);
                            DrawCell(bmp, dx, dy, tt, (c % cols) * cell, (c / cols) * cell, cell, scale);
                            if (bt.Width == tt.Width) DrawCell(bmp, dx + s + 1, dy, bt, (c % cols) * cell, (c / cols) * cell, cell, scale);
                        }
                        bmp.Save(Path.Combine(outDir, font + "_cells.png"), ImageFormat.Png);
                    }
                }
            } else if (pe.Type == KoPatch.MsdType) {
                // literal code units by class; runs of consecutive letter-like literal units
                int cnt = BitConverter.ToInt32(t, 4), p = 8;
                for (int k = 0; k < cnt; k++) {
                    int len = BitConverter.ToInt32(t, p); p += 4;
                    var run = new StringBuilder(); string runCls = null;
                    for (int j = 0; j <= len; j++, p += 2) {
                        string cl = null, ch = null;
                        if (j < len && m[p] && m[p + 1]) {
                            ushort code = BitConverter.ToUInt16(t, p);
                            if (code >= 0xE000) cl = "control"; else { chars.TryGetValue(code, out ch); cl = Cls(ch); }
                            long v; msdCls.TryGetValue(cl, out v); msdCls[cl] = v + 1;
                        } else if (j < len) { long v; msdCls.TryGetValue("(copied)", out v); msdCls["(copied)"] = v + 1; }
                        bool letter = cl == "latin" || cl == "kana" || cl == "kanji";
                        bool joiner = run.Length > 0 && (cl == "symbol" || cl == "digit") && ch != null;
                        if (letter || joiner) { run.Append(ch); if (letter) runCls = runCls == null || runCls == cl ? cl : "mixed"; }
                        else { if (run.Length >= 6) runs.Add(Tuple.Create(run.Length, runCls ?? "-", pe.Name + "#" + k, run.ToString())); run.Clear(); runCls = null; }
                        if (j == len) p -= 2;
                    }
                }
            } else if (pe.Type == FsdType) {
                Console.WriteLine("FSD  " + pe.Name + "  literal " + lit + " of " + t.Length + " bytes (glyph advance table)");
            } else { otherLit += lit; Console.WriteLine("OTHER " + pe.Name + " type " + pe.Type.ToString("X8") + " literal " + lit); }
        }
        File.WriteAllText(Path.Combine(outDir, "font_cells.tsv"), cells.ToString(), new UTF8Encoding(false));
        var rs = new StringBuilder("length\tclass\tentry#message\ttext\n");
        foreach (var r in runs.OrderByDescending(x => x.Item1)) rs.Append(r.Item1).Append('\t').Append(r.Item2).Append('\t').Append(r.Item3).Append('\t').Append(r.Item4.Replace("\n", " ")).Append('\n');
        File.WriteAllText(Path.Combine(outDir, "msd_runs.tsv"), rs.ToString(), new UTF8Encoding(false));
        Console.WriteLine("MSD code units in the patched EN slot:");
        foreach (var kv in msdCls.OrderByDescending(k => k.Value)) Console.WriteLine("   " + kv.Key.PadRight(10) + kv.Value);
        Console.WriteLine("MSD literal runs of 6+ Latin/kana/kanji characters: " + runs.Count + " (by class: " + string.Join(", ", runs.GroupBy(x => x.Item2).Select(g => g.Key + " " + g.Count()).ToArray()) + ")");
        Console.WriteLine("other entry types with literal bytes: " + otherLit);
        return 0;
    }
}
