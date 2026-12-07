using System;
using System.Collections.Generic;
using System.IO;

// UMVC3 PC MSD (ARC type 0x5B55F5B1)
// "MSD\0", u32 count, then count x { u32 len; u16 code[len] }.
// len includes the 0xFFFF terminator. 0xFFFE = newline. Other codes index the font glyph table
// (ASCII 0x20..0x7E -> code = ascii - 0x20, so space = 0x0000).
public static class Msd {
    public const ushort End = 0xFFFF;
    public const ushort NewLine = 0xFFFE;

    // Returns raw messages INCLUDING the terminator, so Write(Read(x)) == x.
    public static List<ushort[]> Read(byte[] f) {
        if (f.Length < 8 || f[0] != 'M' || f[1] != 'S' || f[2] != 'D' || f[3] != 0) throw new Exception("not MSD");
        int n = BitConverter.ToInt32(f, 4);
        var list = new List<ushort[]>(n);
        int p = 8;
        for (int i = 0; i < n; i++) {
            int len = BitConverter.ToInt32(f, p); p += 4;
            var m = new ushort[len];
            for (int j = 0; j < len; j++) { m[j] = BitConverter.ToUInt16(f, p); p += 2; }
            list.Add(m);
        }
        if (p != f.Length) throw new Exception("trailing bytes in MSD: " + (f.Length - p));
        return list;
    }

    public static byte[] Write(List<ushort[]> msgs) {
        var o = new MemoryStream();
        var w = new BinaryWriter(o);
        w.Write(new byte[] { (byte)'M', (byte)'S', (byte)'D', 0 });
        w.Write(msgs.Count);
        foreach (var m in msgs) { w.Write(m.Length); foreach (var c in m) w.Write(c); }
        w.Flush();
        return o.ToArray();
    }

    // Body without the terminator and without trailing 0xFFFF padding.
    // Messages with runtime placeholders ({EB10}, {EAFD}, ...) carry extra 0xFFFF words after the
    // terminator as substitution buffer space; Padding() returns how many 0xFFFF words follow the body
    // (terminator included). The previous patch preserved this count per message.
    public static ushort[] Body(ushort[] m) {
        int n = m.Length;
        while (n > 0 && m[n - 1] == End) n--;
        var b = new ushort[n]; Array.Copy(m, b, n); return b;
    }
    public static int Padding(ushort[] m) {
        int n = m.Length, k = 0;
        while (n > 0 && m[n - 1] == End) { n--; k++; }
        return k;
    }
    // Rebuild a message: body + `padding` x 0xFFFF (padding >= 1; pass the original message's Padding()).
    public static ushort[] WithEnd(ushort[] body, int padding) {
        if (padding < 1) padding = 1;
        var m = new ushort[body.Length + padding]; Array.Copy(body, m, body.Length);
        for (int i = body.Length; i < m.Length; i++) m[i] = End;
        return m;
    }
    public static ushort[] WithEnd(ushort[] body) { return WithEnd(body, 1); }
}
