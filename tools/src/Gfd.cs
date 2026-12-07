using System;
using System.IO;

// UMVC3 font definition (ARC type 0x1DB58B09, magic "FSD\0").
// Layout: "FSD\0", u32 version 0x10061200, u32 count, u32 x4 (cell size, e.g. 0x20 or 0x40: cellW, cellH, ?, ?),
// then u32 width[count] (advance width in pixels for code 0..count-1).
// The glyph for code c lives in atlas cell c, row-major, cols = texWidth / cellW.
public class Gfd {
    public uint Version; public uint[] Hdr = new uint[4]; public uint[] Widths;
    public int Cell { get { return (int)Hdr[0]; } }

    public static Gfd Read(byte[] b) {
        if (b[0] != 'F' || b[1] != 'S' || b[2] != 'D' || b[3] != 0) throw new Exception("not FSD");
        var g = new Gfd();
        g.Version = BitConverter.ToUInt32(b, 4);
        int n = (int)BitConverter.ToUInt32(b, 8);
        for (int i = 0; i < 4; i++) g.Hdr[i] = BitConverter.ToUInt32(b, 12 + 4 * i);
        if (b.Length != 28 + 4 * n) throw new Exception("FSD size mismatch");
        g.Widths = new uint[n];
        for (int i = 0; i < n; i++) g.Widths[i] = BitConverter.ToUInt32(b, 28 + 4 * i);
        return g;
    }

    public byte[] Write() {
        var o = new MemoryStream(); var w = new BinaryWriter(o);
        w.Write(new byte[] { (byte)'F', (byte)'S', (byte)'D', 0 });
        w.Write(Version); w.Write((uint)Widths.Length);
        foreach (uint h in Hdr) w.Write(h);
        foreach (uint x in Widths) w.Write(x);
        w.Flush(); return o.ToArray();
    }

    public void Resize(int n) { var nw = new uint[n]; Array.Copy(Widths, nw, Math.Min(n, Widths.Length)); Widths = nw; }
}
