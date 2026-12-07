using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

public class ArcEntry {
    public string Name; public uint Type; public uint CompSize; public uint RawSize; public uint Flags; public uint Offset;
    public byte[] Data; // decompressed
}

public static class Arc {
    public static List<ArcEntry> Read(string path, out ushort version) {
        byte[] f = File.ReadAllBytes(path);
        if (f[0] != 'A' || f[1] != 'R' || f[2] != 'C' || f[3] != 0) throw new Exception("not ARC: " + path);
        version = BitConverter.ToUInt16(f, 4);
        int n = BitConverter.ToUInt16(f, 6);
        var list = new List<ArcEntry>();
        for (int i = 0; i < n; i++) {
            int p = 8 + i * 80;
            var e = new ArcEntry();
            int z = 0; while (z < 64 && f[p + z] != 0) z++;
            e.Name = Encoding.ASCII.GetString(f, p, z);
            e.Type = BitConverter.ToUInt32(f, p + 64);
            e.CompSize = BitConverter.ToUInt32(f, p + 68);
            uint s = BitConverter.ToUInt32(f, p + 72);
            e.RawSize = s & 0x1FFFFFFF; e.Flags = s & 0xE0000000;
            e.Offset = BitConverter.ToUInt32(f, p + 76);
            e.Data = Inflate(f, (int)e.Offset, (int)e.CompSize);
            if (e.Data.Length != e.RawSize) throw new Exception("size mismatch " + e.Name);
            list.Add(e);
        }
        return list;
    }
    public static byte[] Inflate(byte[] buf, int off, int len) {
        using (var ms = new MemoryStream(buf, off + 2, len - 2))
        using (var ds = new DeflateStream(ms, CompressionMode.Decompress))
        using (var o = new MemoryStream()) { ds.CopyTo(o); return o.ToArray(); }
    }
    public static byte[] Deflate(byte[] data) {
        var o = new MemoryStream();
        o.WriteByte(0x78); o.WriteByte(0xDA);
        using (var ds = new DeflateStream(o, CompressionLevel.Optimal, true)) ds.Write(data, 0, data.Length);
        uint a = 1, b = 0;
        foreach (byte x in data) { a = (a + x) % 65521; b = (b + a) % 65521; }
        uint ad = (b << 16) | a;
        o.WriteByte((byte)(ad >> 24)); o.WriteByte((byte)(ad >> 16)); o.WriteByte((byte)(ad >> 8)); o.WriteByte((byte)ad);
        return o.ToArray();
    }
    public static void Write(string path, ushort version, List<ArcEntry> entries) {
        int headerEnd = 8 + entries.Count * 80;
        int dataStart = 0x8000; while (dataStart < headerEnd) dataStart += 0x8000;
        var o = new MemoryStream();
        var bw = new BinaryWriter(o);
        bw.Write(new byte[] { (byte)'A', (byte)'R', (byte)'C', 0 }); bw.Write(version); bw.Write((ushort)entries.Count);
        var comp = new List<byte[]>();
        uint off = (uint)dataStart;
        foreach (var e in entries) {
            byte[] c = Deflate(e.Data); comp.Add(c);
            byte[] nm = new byte[64]; byte[] nb = Encoding.ASCII.GetBytes(e.Name); Array.Copy(nb, nm, nb.Length);
            bw.Write(nm); bw.Write(e.Type); bw.Write((uint)c.Length); bw.Write((uint)e.Data.Length | e.Flags); bw.Write(off);
            off += (uint)c.Length;
        }
        while (o.Length < dataStart) o.WriteByte(0);
        foreach (var c in comp) bw.Write(c);
        bw.Flush();
        File.WriteAllBytes(path, o.ToArray());
    }
}
