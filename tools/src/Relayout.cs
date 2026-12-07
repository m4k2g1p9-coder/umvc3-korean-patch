using System; using System.IO;
// Re-lay out a font atlas to a new texture size (cells are copied as raw BC3 blocks, lossless).
// relayout.exe <inDir> <outDir> <font> <newWidth> <newHeight>
// Codes that do not fit in the new atlas are dropped (GFD count is clamped).
public static class Relayout {
    public static int Main(string[] a) {
        string font = a[2]; int W = int.Parse(a[3]), H = int.Parse(a[4]);
        var gfd = Gfd.Read(File.ReadAllBytes(Path.Combine(a[0], font + ".1DB58B09")));
        var tex = Tex.Read(File.ReadAllBytes(Path.Combine(a[0], font + ".241F5DEB")));
        int cell = gfd.Cell, cb = cell / 4;
        int oldCols = tex.Width / cell, oldRows = tex.Height / cell, newCols = W / cell, cap = newCols * (H / cell);
        int oldBW = tex.Width / 4, newBW = W / 4;
        var nd = new byte[W * H];
        // fill with the block pattern of the last (empty) cell of the old atlas
        int ex = (oldCols - 1) * cb, ey = (oldRows - 1) * cb;
        for (int by = 0; by < H / 4; by++) for (int bx = 0; bx < newBW; bx++)
            Array.Copy(tex.Data, ((ey + by % cb) * oldBW + ex + bx % cb) * 16, nd, (by * newBW + bx) * 16, 16);
        int n = Math.Min(gfd.Widths.Length, cap), oldCap = oldCols * oldRows;
        for (int c = 0; c < n && c < oldCap; c++) {
            int ox = (c % oldCols) * cb, oy = (c / oldCols) * cb, nx = (c % newCols) * cb, ny = (c / newCols) * cb;
            for (int r = 0; r < cb; r++) Array.Copy(tex.Data, ((oy + r) * oldBW + ox) * 16, nd, ((ny + r) * newBW + nx) * 16, cb * 16);
        }
        int dropped = gfd.Widths.Length - n;
        tex.Width = W; tex.Height = H; tex.Data = nd;
        if (gfd.Widths.Length != n) gfd.Resize(n);
        Directory.CreateDirectory(a[1]);
        File.WriteAllBytes(Path.Combine(a[1], font + ".1DB58B09"), gfd.Write());
        File.WriteAllBytes(Path.Combine(a[1], font + ".241F5DEB"), tex.Write());
        Console.WriteLine(font + " -> " + W + "x" + H + " cell=" + cell + " cap=" + cap + " count=" + n + " dropped=" + dropped);
        return 0;
    }
}
