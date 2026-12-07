using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

// Replaces the 97 body-font (nrodinpro) glyphs added after the first draft (newglyphs.tsv) with ones drawn from Noto Sans KR Regular, and returns the
// body-font cells that no text uses but that still differ from the original game font to the original pixels/widths.
//
// fixbody.exe <build3Root> <originalRoot> <newFontDir> <oldFontDir> <newglyphs.tsv> <reloc.tsv> <final_codes.tsv> <perm.tsv> <outCmnArc>
//   build3Root / originalRoot : folders holding nativePCx64\... (all ARCs of the patch / the original game files)
//   newFontDir : AddGlyphs output with the glyphs drawn from Noto Sans KR (source codes, before relocation)
//   oldFontDir : AddGlyphs output of the tool that made build 3 (used only to check the code mapping)
public static class FixBody {
    const string Font = "nrodinpro_BM_HQ_NOMIP";
    const uint TEX = 0x241F5DEB, FSD = 0x1DB58B09, MSD = 0x5B55F5B1;

    static Dictionary<int, string> ReadTsv(string f) {
        var d = new Dictionary<int, string>();
        foreach (var line in File.ReadAllLines(f, Encoding.UTF8)) {
            if (line.Length == 0 || line.StartsWith("#")) continue;
            var p = line.Split('\t'); d[Convert.ToInt32(p[0], 16)] = p.Length > 1 ? p[1] : "";
        }
        return d;
    }
    static ArcEntry Find(List<ArcEntry> l, uint type) {
        var e = l.Where(x => x.Type == type && x.Name.Replace('/', '\\').EndsWith("\\" + Font)).ToList();
        if (e.Count != 1) throw new Exception("expected one " + Font + " entry of type " + type.ToString("X8") + ", found " + e.Count);
        return e[0];
    }
    // raw BC3 blocks of one cell
    static byte[] Cell(Tex t, int cell, int code) {
        int cb = cell / 4, cols = t.Width / cell, bw = t.Width / 4, ox = (code % cols) * cb, oy = (code / cols) * cb;
        var r = new byte[cb * cb * 16];
        for (int y = 0; y < cb; y++) Array.Copy(t.Data, ((oy + y) * bw + ox) * 16, r, y * cb * 16, cb * 16);
        return r;
    }
    static void SetCell(Tex t, int cell, int code, byte[] blocks) {
        int cb = cell / 4, cols = t.Width / cell, bw = t.Width / 4, ox = (code % cols) * cb, oy = (code / cols) * cb;
        for (int y = 0; y < cb; y++) Array.Copy(blocks, y * cb * 16, t.Data, ((oy + y) * bw + ox) * 16, cb * 16);
    }
    static bool Same(byte[] a, byte[] b) { return a.Length == b.Length && a.SequenceEqual(b); }
    static int Cap(Tex t, int cell) { return (t.Width / cell) * (t.Height / cell); }

    public static int Main(string[] a) {
        try {
            Console.OutputEncoding = Encoding.UTF8;
            string b3 = a[0], orig = a[1], newDir = a[2], oldDir = a[3], outArc = a[8];
            var newg = ReadTsv(a[4]); var reloc = ReadTsv(a[5]); var final = ReadTsv(a[6]); var perm = ReadTsv(a[7]);
            string rel = Path.Combine("nativePCx64", "ui", "cmn.arc");
            ushort ver; var b3e = Arc.Read(Path.Combine(b3, rel), out ver);
            ushort over; var oe = Arc.Read(Path.Combine(orig, rel), out over);
            ArcEntry bTex = Find(b3e, TEX), bFsd = Find(b3e, FSD), oTex = Find(oe, TEX), oFsd = Find(oe, FSD);
            Tex bt = Tex.Read(bTex.Data), ot = Tex.Read(oTex.Data);
            Gfd bg = Gfd.Read(bFsd.Data), og = Gfd.Read(oFsd.Data);
            Tex nt = Tex.Read(File.ReadAllBytes(Path.Combine(newDir, Font + ".241F5DEB"))), mt = Tex.Read(File.ReadAllBytes(Path.Combine(oldDir, Font + ".241F5DEB")));
            Gfd ng = Gfd.Read(File.ReadAllBytes(Path.Combine(newDir, Font + ".1DB58B09")));
            int cell = bg.Cell;
            if (og.Cell != cell || ng.Cell != cell) throw new Exception("cell size mismatch");
            if (bt.Format != ot.Format || bt.Format != nt.Format || bt.Format != mt.Format) throw new Exception("texture format mismatch");
            Console.WriteLine("build 3 {0}: {1}x{2} count={3:X}; original {4}x{5} count={6:X}; cell={7}", Font, bt.Width, bt.Height, bg.Widths.Length, ot.Width, ot.Height, og.Widths.Length, cell);

            // 1. the 97 glyphs: source code -> final code, check the mapping against build 3, then replace
            var placed = new HashSet<int>();
            foreach (var kv in newg.OrderBy(k => k.Key)) {
                int src = kv.Key; string ch = kv.Value;
                if (!reloc.ContainsKey(src)) throw new Exception("no relocation for " + src.ToString("X4"));
                int dst = Convert.ToInt32(reloc[src], 16);
                if (!final.ContainsKey(dst) || final[dst] != ch) throw new Exception(string.Format("{0:X4} -> {1:X4}: final code holds '{2}', expected '{3}'", src, dst, final.ContainsKey(dst) ? final[dst] : "", ch));
                if (!Same(Cell(bt, cell, dst), Cell(mt, cell, src))) throw new Exception(string.Format("{0:X4} '{1}': build 3 cell differs from the glyph the old tool drew", dst, ch));
                if (bg.Widths[dst] != ng.Widths[src]) throw new Exception(string.Format("{0:X4} '{1}': width {2} in build 3, {3} new", dst, ch, bg.Widths[dst], ng.Widths[src]));
                SetCell(bt, cell, dst, Cell(nt, cell, src));
                if (!placed.Add(dst)) throw new Exception("two glyphs map to " + dst.ToString("X4"));
            }
            Console.WriteLine("replaced {0} glyphs with the Noto Sans KR drawings", placed.Count);

            // 2. cells no text uses (not in final_codes) that differ from the original font
            var used = new HashSet<int>(final.Keys);
            int ocap = Math.Min(og.Widths.Length, Cap(ot, cell)), bcap = Math.Min(bg.Widths.Length, Cap(bt, cell));
            var left = new List<int>();
            for (int c = 0; c < bcap; c++) {
                if (used.Contains(c)) continue;
                bool differs = c >= ocap ? true : !Same(Cell(bt, cell, c), Cell(ot, cell, c)) || bg.Widths[c] != og.Widths[c];
                if (differs) left.Add(c);
            }
            var beyond = left.Where(c => c >= ocap).ToList();
            Console.WriteLine("unused cells that differ from the original: {0} ({1} beyond the original table)", left.Count, beyond.Count);
            foreach (var g in Ranges(left)) Console.WriteLine("  " + g);
            if (beyond.Count > 0) throw new Exception("cells beyond the original table: decide how to blank them first");
            var permHit = left.Where(c => perm.ContainsKey(c) || perm.Values.Any(v => Convert.ToInt32(v, 16) == c)).ToList();
            if (permHit.Count > 0) throw new Exception("leftover cells in the swap table: " + string.Join(",", permHit.Select(c => c.ToString("X4"))));

            // 3. no message of any language in any ARC of build 3 may use them
            var set = new HashSet<int>(left); int msds = 0; long hits = 0;
            foreach (var f in Directory.GetFiles(Path.Combine(b3, "nativePCx64"), "*.arc", SearchOption.AllDirectories)) {
                ushort v; foreach (var e in Arc.Read(f, out v)) {
                    if (e.Type != MSD) continue; msds++;
                    foreach (var m in Msd.Read(e.Data)) foreach (var u in m) if (u < 0xE000 && set.Contains(u)) { hits++; if (hits <= 10) Console.WriteLine("  used: {0:X4} in {1} {2}", u, Path.GetFileName(f), e.Name); }
                }
            }
            Console.WriteLine("scanned {0} MSD entries: {1} uses of those cells", msds, hits);
            if (hits > 0) throw new Exception("leftover cells are in use; not reverting");

            // 4. revert them
            foreach (int c in left) {
                var oc = Cell(ot, cell, c);
                SetCell(bt, cell, c, oc); bg.Widths[c] = og.Widths[c];
            }
            Console.WriteLine("returned {0} cells to the original pixels and widths", left.Count);

            // 5. write
            bTex.Data = bt.Write(); bFsd.Data = bg.Write();
            Arc.Write(outArc, ver, b3e);
            ushort cv; var chk = Arc.Read(outArc, out cv);
            Tex ct = Tex.Read(Find(chk, TEX).Data); Gfd cg = Gfd.Read(Find(chk, FSD).Data);
            foreach (var kv in newg) { int src = kv.Key, dst = Convert.ToInt32(reloc[src], 16); if (!Same(Cell(ct, cell, dst), Cell(nt, cell, src))) throw new Exception("check failed at " + dst.ToString("X4")); }
            foreach (int c in left) if (!Same(Cell(ct, cell, c), Cell(ot, cell, c)) || cg.Widths[c] != og.Widths[c]) throw new Exception("check failed at " + c.ToString("X4"));
            for (int i = 0; i < chk.Count; i++) if (chk[i] != null && !ReferenceEquals(chk[i], null) && chk[i].Name != b3e[i].Name) throw new Exception("entry order changed");
            Console.WriteLine("wrote {0} ({1} entries, {2} bytes uncompressed)", outArc, chk.Count, chk.Sum(e => (long)e.Data.Length));
            return 0;
        } catch (Exception e) { Console.Error.WriteLine("ERROR: " + e.Message); return 1; }
    }
    static IEnumerable<string> Ranges(List<int> l) {
        int i = 0;
        while (i < l.Count) { int j = i; while (j + 1 < l.Count && l[j + 1] == l[j] + 1) j++; yield return string.Format("{0:X4}-{1:X4} ({2})", l[i], l[j], j - i + 1); i = j + 1; }
    }
}
