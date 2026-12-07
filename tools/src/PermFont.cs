using System; using System.Collections.Generic; using System.IO; using System.Linq;
// Swap glyph cells (and advance widths) in every font of a folder. The atlas layout is taken as cols = width / cell.
// permfont.exe <inDir> <outDir> <perm.tsv>      perm.tsv: A<TAB>B lines, symmetric (both A->B and B->A are listed)
public static class PermFont {
    public static int Main(string[] a) {
        var perm = new Dictionary<int, int>();
        foreach (var l in File.ReadAllLines(a[2])) { if (l.Length == 0 || l[0] == '#') continue; var p = l.Split((char)9); perm[Convert.ToInt32(p[0], 16)] = Convert.ToInt32(p[1], 16); }
        foreach (var kv in perm) if (!perm.ContainsKey(kv.Value) || perm[kv.Value] != kv.Key) throw new Exception("perm is not symmetric at " + kv.Key.ToString("X4"));
        Directory.CreateDirectory(a[1]);
        foreach (var f in Directory.GetFiles(a[0], "*.1DB58B09")) {
            string font = Path.GetFileNameWithoutExtension(f);
            var gfd = Gfd.Read(File.ReadAllBytes(f));
            var tex = Tex.Read(File.ReadAllBytes(Path.Combine(a[0], font + ".241F5DEB")));
            int cell = gfd.Cell, cb = cell / 4, cols = tex.Width / cell, rows = tex.Height / cell, bw = tex.Width / 4;
            var snap = (byte[])tex.Data.Clone(); var w0 = (uint[])gfd.Widths.Clone();
            int moved = 0;
            foreach (var kv in perm) {
                int s = kv.Key, d = kv.Value;
                if (s >= cols * rows || d >= cols * rows || s >= w0.Length || d >= w0.Length) throw new Exception(font + ": code out of range " + s.ToString("X4") + "->" + d.ToString("X4"));
                int sx = (s % cols) * cb, sy = (s / cols) * cb, dx = (d % cols) * cb, dy = (d / cols) * cb;
                for (int r = 0; r < cb; r++) Array.Copy(snap, ((sy + r) * bw + sx) * 16, tex.Data, ((dy + r) * bw + dx) * 16, cb * 16);
                gfd.Widths[d] = w0[s];
                moved++;
            }
            File.WriteAllBytes(Path.Combine(a[1], font + ".1DB58B09"), gfd.Write());
            File.WriteAllBytes(Path.Combine(a[1], font + ".241F5DEB"), tex.Write());
            Console.WriteLine(font + ": " + tex.Width + "x" + tex.Height + " cols " + cols + ", cells moved " + moved);
        }
        return 0;
    }
}
