using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

// MT Framework TEX v0x9D (UMVC3 PC), single mip, single image, BC3/DXT5 data (format 0x17 and 0x2A).
// Header: "TEX\0", d1 = 0x2000A09D, d2 = mips(6) | width(13)<<6 | height(13)<<19, d3 = imgs(8) | fmt(8)<<8 | 0x10000,
// then u64 mip offset table (one entry = 0x18), then pixel data.
public class Tex {
    public uint D1, D3; public int Width, Height, Format;
    public byte[] Data; // BC3 blocks

    public static Tex Read(byte[] b) {
        if (b[0] != 'T' || b[1] != 'E' || b[2] != 'X' || b[3] != 0) throw new Exception("not TEX");
        var t = new Tex();
        t.D1 = BitConverter.ToUInt32(b, 4);
        uint d2 = BitConverter.ToUInt32(b, 8);
        t.D3 = BitConverter.ToUInt32(b, 12);
        if ((d2 & 0x3F) != 1 || (t.D3 & 0xFF) != 1) throw new Exception("only 1 mip / 1 image supported");
        t.Width = (int)((d2 >> 6) & 0x1FFF); t.Height = (int)((d2 >> 19) & 0x1FFF);
        t.Format = (int)((t.D3 >> 8) & 0xFF);
        if (t.Format != 0x17 && t.Format != 0x2A) throw new Exception("unsupported format " + t.Format.ToString("X"));
        long off = BitConverter.ToInt64(b, 16);
        int size = t.Width * t.Height; // BC3: 1 byte per pixel
        t.Data = new byte[size];
        Array.Copy(b, (int)off, t.Data, 0, size);
        return t;
    }

    public byte[] Write() {
        var o = new MemoryStream(); var w = new BinaryWriter(o);
        w.Write(new byte[] { (byte)'T', (byte)'E', (byte)'X', 0 });
        w.Write(D1);
        w.Write((uint)(1 | (Width << 6) | (Height << 19)));
        w.Write((uint)((D3 & 0xFFFF00FF) | ((uint)Format << 8)));
        w.Write((long)0x18);
        w.Write(Data);
        w.Flush(); return o.ToArray();
    }

    // ---- BC3 decode of a rectangular region into ARGB32 array (row-major, w*h)
    public uint[] DecodeRegion(int x0, int y0, int w, int h) {
        var px = new uint[w * h];
        int bw = Width / 4;
        for (int by = y0 / 4; by < (y0 + h + 3) / 4; by++)
            for (int bx = x0 / 4; bx < (x0 + w + 3) / 4; bx++) {
                uint[] blk = DecodeBlock(Data, (by * bw + bx) * 16);
                for (int i = 0; i < 16; i++) {
                    int x = bx * 4 + (i & 3) - x0, y = by * 4 + (i >> 2) - y0;
                    if (x >= 0 && y >= 0 && x < w && y < h) px[y * w + x] = blk[i];
                }
            }
        return px;
    }

    public static uint[] DecodeBlock(byte[] d, int p) {
        var a = new byte[8]; a[0] = d[p]; a[1] = d[p + 1];
        if (a[0] > a[1]) for (int i = 1; i < 7; i++) a[i + 1] = (byte)(((7 - i) * a[0] + i * a[1]) / 7);
        else { for (int i = 1; i < 5; i++) a[i + 1] = (byte)(((5 - i) * a[0] + i * a[1]) / 5); a[6] = 0; a[7] = 255; }
        ulong ai = 0; for (int i = 0; i < 6; i++) ai |= (ulong)d[p + 2 + i] << (8 * i);
        ushort c0 = BitConverter.ToUInt16(d, p + 8), c1 = BitConverter.ToUInt16(d, p + 10);
        var c = new uint[4]; c[0] = Rgb(c0); c[1] = Rgb(c1);
        c[2] = Mix(c[0], c[1], 2, 1); c[3] = Mix(c[0], c[1], 1, 2); // BC3 always 4-colour mode
        uint ci = BitConverter.ToUInt32(d, p + 12);
        var r = new uint[16];
        for (int i = 0; i < 16; i++) {
            uint al = a[(int)((ai >> (3 * i)) & 7)];
            r[i] = (al << 24) | (c[(ci >> (2 * i)) & 3] & 0xFFFFFF);
        }
        return r;
    }
    static uint Rgb(ushort v) {
        uint r = (uint)(v >> 11) & 31, g = (uint)(v >> 5) & 63, b = (uint)v & 31;
        r = (r << 3) | (r >> 2); g = (g << 2) | (g >> 4); b = (b << 3) | (b >> 2);
        return (r << 16) | (g << 8) | b;
    }
    static uint Mix(uint x, uint y, int wx, int wy) {
        uint res = 0;
        for (int s = 0; s < 24; s += 8) res |= (uint)(((((x >> s) & 255) * wx + ((y >> s) & 255) * wy) / (wx + wy)) << s);
        return res;
    }

    // ---- BC3 encode of a region (x0,y0 multiples of 4) from ARGB32 pixels
    public void EncodeRegion(int x0, int y0, int w, int h, uint[] px) {
        int bw = Width / 4;
        for (int by = 0; by < h / 4; by++)
            for (int bx = 0; bx < w / 4; bx++) {
                var blk = new uint[16];
                for (int i = 0; i < 16; i++) blk[i] = px[(by * 4 + (i >> 2)) * w + bx * 4 + (i & 3)];
                EncodeBlock(blk, Data, (((y0 / 4) + by) * bw + (x0 / 4) + bx) * 16);
            }
    }

    public static void EncodeBlock(uint[] blk, byte[] d, int p) {
        // alpha: 8-value mode between min and max
        int amin = 255, amax = 0;
        foreach (uint v in blk) { int al = (int)(v >> 24); if (al < amin) amin = al; if (al > amax) amax = al; }
        ulong ai = 0;
        if (amin == amax) { d[p] = (byte)amax; d[p + 1] = (byte)amin; }
        else {
            d[p] = (byte)amax; d[p + 1] = (byte)amin; // a0 > a1 -> 8 interpolated values
            var pal = new int[8]; pal[0] = amax; pal[1] = amin;
            for (int i = 1; i < 7; i++) pal[i + 1] = ((7 - i) * amax + i * amin) / 7;
            for (int i = 0; i < 16; i++) {
                int al = (int)(blk[i] >> 24), best = 0, bd = 999;
                for (int k = 0; k < 8; k++) { int dd = Math.Abs(pal[k] - al); if (dd < bd) { bd = dd; best = k; } }
                ai |= (ulong)best << (3 * i);
            }
        }
        for (int i = 0; i < 6; i++) d[p + 2 + i] = (byte)(ai >> (8 * i));
        // colour: endpoints from min/max luminance over all pixels (fmt 0x2A keeps an outline in G even where alpha is 0)
        int lmin = 1 << 30, lmax = -1; uint cmin = 0, cmax = 0;
        foreach (uint v in blk) {
            int l = (int)(((v >> 16) & 255) * 3 + ((v >> 8) & 255) * 6 + (v & 255));
            if (l < lmin) { lmin = l; cmin = v; } if (l > lmax) { lmax = l; cmax = v; }
        }
        ushort c0 = To565(cmax), c1 = To565(cmin);
        uint ci = 0;
        if (c0 != c1) {
            if (c0 < c1) { ushort tt = c0; c0 = c1; c1 = tt; }
            var c = new uint[4]; c[0] = Rgb(c0); c[1] = Rgb(c1); c[2] = Mix(c[0], c[1], 2, 1); c[3] = Mix(c[0], c[1], 1, 2);
            for (int i = 0; i < 16; i++) {
                int best = 0, bd = int.MaxValue;
                for (int k = 0; k < 4; k++) {
                    int dr = (int)((blk[i] >> 16) & 255) - (int)((c[k] >> 16) & 255);
                    int dg = (int)((blk[i] >> 8) & 255) - (int)((c[k] >> 8) & 255);
                    int db = (int)(blk[i] & 255) - (int)(c[k] & 255);
                    int dd = dr * dr + dg * dg + db * db; if (dd < bd) { bd = dd; best = k; }
                }
                ci |= (uint)best << (2 * i);
            }
        }
        d[p + 8] = (byte)c0; d[p + 9] = (byte)(c0 >> 8); d[p + 10] = (byte)c1; d[p + 11] = (byte)(c1 >> 8);
        d[p + 12] = (byte)ci; d[p + 13] = (byte)(ci >> 8); d[p + 14] = (byte)(ci >> 16); d[p + 15] = (byte)(ci >> 24);
    }
    static ushort To565(uint v) {
        return (ushort)(((((v >> 16) & 255) * 31 + 127) / 255) << 11 | ((((v >> 8) & 255) * 63 + 127) / 255) << 5 | (((v & 255) * 31 + 127) / 255));
    }

    public static Bitmap ToBitmap(uint[] px, int w, int h, bool onBlack) {
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        var bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        var arr = new int[w * h];
        for (int i = 0; i < arr.Length; i++) {
            uint v = px[i];
            if (onBlack) {
                uint al = v >> 24;
                uint r = ((v >> 16) & 255) * al / 255, g = ((v >> 8) & 255) * al / 255, b = (v & 255) * al / 255;
                v = 0xFF000000 | (r << 16) | (g << 8) | b;
            }
            arr[i] = (int)v;
        }
        Marshal.Copy(arr, 0, bd.Scan0, arr.Length); bmp.UnlockBits(bd);
        return bmp;
    }
}
