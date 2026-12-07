using System; using System.Collections.Generic; using System.IO; using System.IO.Compression; using System.Linq; using System.Text;
// msdscan.exe <gameNativeDir> <outDir>
// Header-only ARC walk; inflates only MSD entries (type 5B55F5B1). Writes usage per glyph code by language suffix and the MSD list.
public static class MsdScan {
    static string[] L = { "en", "ja", "fr", "de", "es", "it", "xx" };
    public static int Main(string[] a) {
        string root = a[0]; Directory.CreateDirectory(a[1]);
        var use = new int[7, 0x10000];
        var list = new StringBuilder(); int nArc = 0, nMsd = 0, bad = 0;
        foreach (var arc in Directory.GetFiles(root, "*.arc", SearchOption.AllDirectories)) {
            nArc++;
            try {
                using (var fs = File.OpenRead(arc)) using (var br = new BinaryReader(fs)) {
                    if (br.ReadUInt32() != 0x00435241) continue;
                    br.ReadUInt16(); int n = br.ReadUInt16();
                    var hdr = br.ReadBytes(n * 80);
                    for (int i = 0; i < n; i++) {
                        int o = i * 80;
                        uint type = BitConverter.ToUInt32(hdr, o + 64);
                        if (type != 0x5B55F5B1) continue;
                        int z = Array.IndexOf(hdr, (byte)0, o, 64); if (z < 0) z = o + 64;
                        string name = Encoding.ASCII.GetString(hdr, o, z - o);
                        uint comp = BitConverter.ToUInt32(hdr, o + 68), raw = BitConverter.ToUInt32(hdr, o + 72) & 0x1FFFFFFF, off = BitConverter.ToUInt32(hdr, o + 76);
                        fs.Position = off + 2; var cb = br.ReadBytes((int)comp - 2);
                        var d = new byte[raw];
                        using (var ds = new DeflateStream(new MemoryStream(cb), CompressionMode.Decompress)) { int p = 0, r; while (p < d.Length && (r = ds.Read(d, p, d.Length - p)) > 0) p += r; }
                        if (d.Length < 8 || d[0] != 'M' || d[1] != 'S' || d[2] != 'D') { bad++; continue; }
                        int li = 6; string suf = name.Length > 3 && name[name.Length - 3] == '_' ? name.Substring(name.Length - 2) : "";
                        for (int k = 0; k < 6; k++) if (L[k] == suf) li = k;
                        int cnt = BitConverter.ToInt32(d, 4), q = 8, hi = 0, ctl = 0;
                        for (int m = 0; m < cnt && q + 4 <= d.Length; m++) {
                            int len = BitConverter.ToInt32(d, q); q += 4;
                            for (int c = 0; c < len && q + 2 <= d.Length; c++, q += 2) { ushort v = BitConverter.ToUInt16(d, q); use[li, v]++; if (v >= 256 && v < 0xE000) hi++; if (v >= 0xE000 && v < 0xFFFE) ctl++; }
                        }
                        nMsd++;
                        list.Append(arc.Substring(root.Length).TrimStart((char)92, '/').Replace((char)92, '/')).Append('\t').Append(name).Append('\t').Append(L[li]).Append('\t').Append(cnt).Append('\t').Append(hi).Append('\t').Append(ctl).Append('\n');
                    }
                }
            } catch (Exception e) { bad++; list.Append("ERR\t" + arc + "\t" + e.Message + "\n"); }
        }
        var sb = new StringBuilder("code\ten\tja\tfr\tde\tes\tit\txx\n");
        for (int c = 0; c < 0x10000; c++) {
            int t = 0; for (int k = 0; k < 7; k++) t += use[k, c]; if (t == 0) continue;
            sb.Append(c.ToString("X4")); for (int k = 0; k < 7; k++) sb.Append('\t').Append(use[k, c]); sb.Append('\n');
        }
        File.WriteAllText(Path.Combine(a[1], "usage.tsv"), sb.ToString());
        File.WriteAllText(Path.Combine(a[1], "msdlist.tsv"), list.ToString());
        Console.WriteLine("arcs " + nArc + ", msd " + nMsd + ", bad " + bad);
        return 0;
    }
}
