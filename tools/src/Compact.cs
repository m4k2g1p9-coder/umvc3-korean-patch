using System; using System.Collections.Generic; using System.IO; using System.Linq;
// Move glyph cells to new codes (reloc.tsv: OLDHEX<TAB>NEWHEX) in all five fonts, then shrink atlases
// so that only codes < N are kept in the 64px title fonts and acme. nrodinpro keeps its size.
// compact.exe <inDir> <outDir> <reloc.tsv> <N>
public static class Compact {
    static readonly string[] Fonts = { "nrodinpro_BM_HQ_NOMIP", "bada_b_BM_HQ_NOMIP", "bada_BM_NOMIP", "news_BM_NOMIP", "acme_BM_NOMIP" };
    static void CopyCell(byte[] src, int sBW, int sx, int sy, byte[] dst, int dBW, int dx, int dy, int cb) {
        for (int r = 0; r < cb; r++) Array.Copy(src, ((sy + r) * sBW + sx) * 16, dst, ((dy + r) * dBW + dx) * 16, cb * 16);
    }
    public static int Main(string[] a) {
        var reloc = new List<int[]>();
        foreach (var l in File.ReadAllLines(a[2])) { if (l.Length == 0 || l[0] == '#') continue; var p = l.Split('\t'); reloc.Add(new[] { Convert.ToInt32(p[0], 16), Convert.ToInt32(p[1], 16) }); }
        int N = int.Parse(a[3]);
        Directory.CreateDirectory(a[1]);
        foreach (var font in Fonts) {
            var gfd = Gfd.Read(File.ReadAllBytes(Path.Combine(a[0], font + ".1DB58B09")));
            var tex = Tex.Read(File.ReadAllBytes(Path.Combine(a[0], font + ".241F5DEB")));
            int cell = gfd.Cell, cb = cell / 4, cols = tex.Width / cell, bw = tex.Width / 4;
            int moved = 0;
            var snap = (byte[])tex.Data.Clone();
            foreach (var m in reloc) {
                if (m[0] >= gfd.Widths.Length || m[1] >= gfd.Widths.Length) throw new Exception(font + ": code out of range " + m[0].ToString("X") + "->" + m[1].ToString("X"));
                CopyCell(snap, bw, (m[0] % cols) * cb, (m[0] / cols) * cb, tex.Data, bw, (m[1] % cols) * cb, (m[1] / cols) * cb, cb);
                gfd.Widths[m[1]] = gfd.Widths[m[0]];
                moved++;
            }
            if (!font.StartsWith("nrodinpro")) {
                int rows = (N + cols - 1) / cols, H = rows * cell, cap = rows * cols;
                var nd = new byte[tex.Width * H];
                Array.Copy(tex.Data, nd, nd.Length);   // same width: rows are simply truncated
                tex.Height = H; tex.Data = nd;
                gfd.Resize(Math.Min(gfd.Widths.Length, cap));
            }
            File.WriteAllBytes(Path.Combine(a[1], font + ".1DB58B09"), gfd.Write());
            File.WriteAllBytes(Path.Combine(a[1], font + ".241F5DEB"), tex.Write());
            Console.WriteLine(font + ": moved " + moved + ", " + tex.Width + "x" + tex.Height + ", count " + gfd.Widths.Length + ", " + (tex.Data.Length / 1048576.0).ToString("F2") + " MB");
        }
        return 0;
    }
}
