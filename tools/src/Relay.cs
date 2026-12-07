using System; using System.IO; using System.Linq;
// Re-lay out a font atlas with an explicit column count and cell size.
// relay.exe <inDir> <outDir> <font> <srcCols> <dstCols> <dstCell> <dstWidth> <maxHeight> [h0,h1,h2,h3] [keepCount]
//   Source atlas: cell number c at (c % srcCols, c / srcCols). Destination: (c % dstCols, c / dstCols), cell size dstCell.
//   If dstCell is half the source cell, glyphs are downscaled 2x (box filter) and advances are halved.
//   Rows that do not fit in maxHeight are dropped; the FSD count is clamped to the cells kept unless keepCount is given.
public static class Relay {
    public static int Main(string[] a) {
        string font = a[2];
        int srcCols = int.Parse(a[3]), dstCols = int.Parse(a[4]), dstCell = int.Parse(a[5]), W = int.Parse(a[6]), maxH = int.Parse(a[7]);
        uint[] hdr = (a.Length > 8 && a[8] != "-") ? a[8].Split(',').Select(uint.Parse).ToArray() : null;
        bool keepCount = a.Length > 9 && a[9] == "keepCount";
        var gfd = Gfd.Read(File.ReadAllBytes(Path.Combine(a[0], font + ".1DB58B09")));
        var tex = Tex.Read(File.ReadAllBytes(Path.Combine(a[0], font + ".241F5DEB")));
        int srcCell = gfd.Cell, count = gfd.Widths.Length;
        if (dstCols * dstCell > W) throw new Exception("columns do not fit the width");
        int rows = (count + dstCols - 1) / dstCols;
        if (rows * dstCell > maxH) rows = maxH / dstCell;
        int H = rows * dstCell, kept = Math.Min(count, rows * dstCols);
        int srcRows = tex.Height / srcCell;
        // filler: the block pattern of the last source cell (empty)
        var src = tex.Data; int sBW = tex.Width / 4;
        var nd = new byte[W * H]; int dBW = W / 4;
        int fb = ((srcRows * srcCell / 4 - 1) * sBW + (tex.Width / 4 - 1)) * 16;
        for (int i = 0; i < nd.Length; i += 16) Array.Copy(src, fb, nd, i, 16);
        var dst = new Tex { D1 = tex.D1, D3 = tex.D3, Width = W, Height = H, Format = tex.Format, Data = nd };
        int scb = srcCell / 4;
        for (int c = 0; c < kept; c++) {
            int sx = (c % srcCols) * srcCell, sy = (c / srcCols) * srcCell;
            if (sy + srcCell > tex.Height) continue;
            int dx = (c % dstCols) * dstCell, dy = (c / dstCols) * dstCell;
            if (dstCell == srcCell) {
                for (int r = 0; r < scb; r++) Array.Copy(src, ((sy / 4 + r) * sBW + sx / 4) * 16, nd, ((dy / 4 + r) * dBW + dx / 4) * 16, scb * 16);
            } else if (dstCell * 2 == srcCell) {
                uint[] px = tex.DecodeRegion(sx, sy, srcCell, srcCell);
                var o = new uint[dstCell * dstCell];
                for (int y = 0; y < dstCell; y++) for (int x = 0; x < dstCell; x++) {
                    uint r4 = 0, g4 = 0, b4 = 0, a4 = 0;
                    for (int k = 0; k < 4; k++) { uint p = px[(y * 2 + (k >> 1)) * srcCell + x * 2 + (k & 1)]; a4 += p >> 24; r4 += (p >> 16) & 255; g4 += (p >> 8) & 255; b4 += p & 255; }
                    o[y * dstCell + x] = ((a4 + 2) / 4) << 24 | ((r4 + 2) / 4) << 16 | ((g4 + 2) / 4) << 8 | ((b4 + 2) / 4);
                }
                dst.EncodeRegion(dx, dy, dstCell, dstCell, o);
            } else throw new Exception("unsupported cell change");
        }
        if (dstCell != srcCell) for (int i = 0; i < gfd.Widths.Length; i++) gfd.Widths[i] = (uint)((gfd.Widths[i] * dstCell + srcCell - 1) / srcCell);
        for (int i = 0; i < 4; i++) gfd.Hdr[i] = hdr != null ? hdr[i] : (uint)dstCell;
        if (!keepCount && kept != count) gfd.Resize(kept);
        Directory.CreateDirectory(a[1]);
        File.WriteAllBytes(Path.Combine(a[1], font + ".1DB58B09"), gfd.Write());
        File.WriteAllBytes(Path.Combine(a[1], font + ".241F5DEB"), dst.Write());
        Console.WriteLine(font + ": " + W + "x" + H + " cell " + dstCell + " cols " + dstCols + " rows " + rows + " count " + gfd.Widths.Length + " (" + (nd.Length / 1048576.0).ToString("F2") + " MiB)");
        return 0;
    }
}
