using System; using System.Collections.Generic; using System.IO; using System.IO.Compression; using System.Linq; using System.Text;
// Make the distributable .kpatch from an original and a patched copy of the game ARCs.
// mkpatch.exe <originalRoot> <patchedRoot> <perm.tsv> <out.kpatch> <label> <report.tsv> [previousPatchedRoot ...]
//   <originalRoot>/nativePCx64/... and <patchedRoot>/nativePCx64/... hold the same set of .arc files.
//   Compile together with installer/KoPatch.cs (it supplies the ARC reader, the hashes and the applier used for self-check).
//
// For every entry of every patched ARC one of three modes is chosen:
//   SAME     identical to an original entry                         -> reference only
//   PERMMSD  an MSD that equals the original with perm.tsv applied  -> reference only
//   DELTA    COPY ranges from an original entry + literal DATA       -> only the literal bytes are stored
// so the patch file never carries bytes that can be taken from the user's own game files.
public static class MkPatch {
    const int ChainLimit = 48;

    class Index { public int[] Head; public int[] Next; public int Bits; public int Seed; }
    static uint Hash(byte[] b, int p, int seed, int bits) {
        ulong x = 1469598103934665603UL;
        for (int i = 0; i < seed; i++) { x ^= b[p + i]; x *= 1099511628211UL; }
        return (uint)((x ^ (x >> 29)) & ((1UL << bits) - 1));
    }
    static Index BuildIndex(byte[] b, int seed) {
        if (b == null || b.Length < seed) return null;
        int bits = 12; while ((1 << bits) < b.Length && bits < 24) bits++;
        var ix = new Index { Head = new int[1 << bits], Next = new int[b.Length], Bits = bits, Seed = seed };
        for (int p = 0; p + seed <= b.Length; p++) { uint h = Hash(b, p, seed, bits); ix.Next[p] = ix.Head[h]; ix.Head[h] = p + 1; }
        return ix;
    }
    static int MatchLen(byte[] b, int q, byte[] t, int p) {
        int n = Math.Min(b.Length - q, t.Length - p), i = 0;
        while (i < n && b[q + i] == t[p + i]) i++;
        return i;
    }
    struct Seg { public bool Copy; public int Src, Pos, Len; }
    // First pass: greedy block matching (same offset first, then the hash index).
    static List<Seg> Match(byte[] b, byte[] t) {
        int seed = t.Length >= (1 << 18) ? 16 : 8, min = seed == 16 ? 32 : 12;
        var ix = BuildIndex(b, seed);
        var segs = new List<Seg>();
        int p = 0, litStart = 0, n = t.Length;
        while (p < n) {
            int bestLen = 0, bestSrc = -1;
            if (b != null && p < b.Length) { int l = MatchLen(b, p, t, p); if (l >= min) { bestLen = l; bestSrc = p; } }
            if (bestLen == 0 && ix != null && p + seed <= n) {
                int c = ix.Head[Hash(t, p, seed, ix.Bits)], tries = 0;
                while (c != 0 && tries++ < ChainLimit) {
                    int q = c - 1;
                    if (b[q] == t[p]) { int l = MatchLen(b, q, t, p); if (l > bestLen) { bestLen = l; bestSrc = q; } }
                    c = ix.Next[q];
                }
            }
            if (bestLen >= min) {
                int back = 0;
                while (p - back > litStart && bestSrc - back > 0 && b[bestSrc - back - 1] == t[p - back - 1]) back++;
                p -= back; bestSrc -= back; bestLen += back;
                if (p > litStart) segs.Add(new Seg { Copy = false, Pos = litStart, Len = p - litStart });
                segs.Add(new Seg { Copy = true, Src = bestSrc, Pos = p, Len = bestLen });
                p += bestLen; litStart = p;
            } else p++;
        }
        if (n > litStart) segs.Add(new Seg { Copy = false, Pos = litStart, Len = n - litStart });
        return segs;
    }
    // Second pass: a short literal run left between two copies is usually a piece of the original that the first
    // pass missed (hash chain limit, run shorter than the minimum match). Look for it in the whole base, so that
    // bytes which exist in the user's own file are never stored in the patch. Long literal runs are new content.
    const int ShortRun = 64;
    static List<Seg> Refine(byte[] b, byte[] t, List<Seg> segs) {
        if (b == null || b.Length < 2 || !segs.Any(s => !s.Copy && s.Len <= ShortRun)) return segs;
        var start = new int[65537];
        for (int i = 0; i + 1 < b.Length; i++) start[(b[i] | (b[i + 1] << 8)) + 1]++;
        for (int i = 0; i < 65536; i++) start[i + 1] += start[i];
        var fill = (int[])start.Clone(); var pos = new int[b.Length - 1];
        for (int i = 0; i + 1 < b.Length; i++) pos[fill[b[i] | (b[i + 1] << 8)]++] = i;
        var res = new List<Seg>();
        foreach (var s in segs) {
            if (s.Copy || s.Len > ShortRun) { res.Add(s); continue; }
            int p = s.Pos, end = s.Pos + s.Len, litStart = p;
            while (p < end) {
                int bestLen = 0, bestSrc = -1;
                if (end - p == 1) { int q = Array.IndexOf(b, t[p]); if (q >= 0) { bestLen = 1; bestSrc = q; } }
                else {
                    int key = t[p] | (t[p + 1] << 8);
                    for (int k = start[key]; k < start[key + 1]; k++) {
                        int q = pos[k], l = 2, max = Math.Min(end - p, b.Length - q);
                        while (l < max && b[q + l] == t[p + l]) l++;
                        if (l > bestLen) { bestLen = l; bestSrc = q; if (l == end - p) break; }
                    }
                }
                // take it when it covers the rest of the run, or is at least half a BC3 block
                if (bestLen > 0 && (bestLen == end - p || bestLen >= 8)) {
                    if (p > litStart) res.Add(new Seg { Copy = false, Pos = litStart, Len = p - litStart });
                    res.Add(new Seg { Copy = true, Src = bestSrc, Pos = p, Len = bestLen });
                    p += bestLen; litStart = p;
                } else p++;
            }
            if (end > litStart) res.Add(new Seg { Copy = false, Pos = litStart, Len = end - litStart });
        }
        // merge copies that continue each other in the base
        var merged = new List<Seg>();
        foreach (var s in res) {
            if (merged.Count > 0) {
                var l = merged[merged.Count - 1];
                if (l.Copy == s.Copy && (!s.Copy || l.Src + l.Len == s.Src)) { l.Len += s.Len; merged[merged.Count - 1] = l; continue; }
            }
            merged.Add(s);
        }
        return merged;
    }
    // Returns the op stream; counts ops and copied / literal bytes.
    static byte[] Delta(byte[] b, byte[] t, out int ops, out long copied, out long literal) {
        var segs = Refine(b, t, Match(b, t));
        var o = new MemoryStream(); var w = new BinaryWriter(o);
        long cp = 0, lit = 0; int at = 0;
        foreach (var s in segs) {
            if (s.Pos != at || s.Len <= 0) throw new Exception("delta segments are not contiguous");
            if (s.Copy) { w.Write((byte)0); w.Write((uint)s.Src); w.Write((uint)s.Len); cp += s.Len; }
            else { w.Write((byte)1); w.Write(s.Len); w.Write(t, s.Pos, s.Len); lit += s.Len; }
            at += s.Len;
        }
        if (at != t.Length) throw new Exception("delta does not cover the target");
        w.Flush(); ops = segs.Count; copied = cp; literal = lit;
        return o.ToArray();
    }

    static void WStr(BinaryWriter w, string s) { byte[] b = Encoding.UTF8.GetBytes(s); if (b.Length > 65535) throw new Exception("string too long"); w.Write((ushort)b.Length); w.Write(b); }
    static List<string> Rels(string root) {
        string nat = Path.Combine(root, "nativePCx64");
        return Directory.GetFiles(nat, "*.arc", SearchOption.AllDirectories)
            .Select(f => "nativePCx64/" + f.Substring(nat.Length).TrimStart((char)92, '/').Replace((char)92, '/'))
            .OrderBy(s => s, StringComparer.Ordinal).ToList();
    }
    static string FilePath(string root, string rel) { return Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)); }
    static KArcEntry Find(List<KArcEntry> es, string name, uint type) { return es.FirstOrDefault(e => e.Type == type && e.Name == name); }

    public static int Main(string[] a) {
        if (a.Length < 6) { Console.WriteLine("mkpatch.exe <originalRoot> <patchedRoot> <perm.tsv> <out.kpatch> <label> <report.tsv> [previousPatchedRoot ...]"); return 2; }
        string origRoot = a[0], patRoot = a[1], outPath = a[3], label = a[4], reportPath = a[5];
        var perm = new Dictionary<ushort, ushort>();
        foreach (var l in File.ReadAllLines(a[2])) { if (l.Length == 0 || l[0] == '#') continue; var p = l.Split((char)9); perm[Convert.ToUInt16(p[0], 16)] = Convert.ToUInt16(p[1], 16); }
        var rels = Rels(patRoot);
        if (rels.Count == 0 || rels.Count > 254) throw new Exception("unexpected number of ARCs: " + rels.Count);
        int n = rels.Count;
        var origFile = new byte[n][]; var orig = new List<KArcEntry>[n]; var pat = new List<KArcEntry>[n]; var ver = new ushort[n];
        for (int i = 0; i < n; i++) {
            origFile[i] = File.ReadAllBytes(FilePath(origRoot, rels[i]));
            ushort v0, v1; orig[i] = KoPatch.ReadArc(origFile[i], out v0); pat[i] = KoPatch.ReadArc(File.ReadAllBytes(FilePath(patRoot, rels[i])), out v1);
            if (v0 != v1) throw new Exception("ARC version differs: " + rels[i]);
            ver[i] = v1;
            foreach (var es in new[] { orig[i], pat[i] })
                if (es.Select(e => e.Type.ToString("X8") + "|" + e.Name).Distinct().Count() != es.Count) throw new Exception("duplicate entry name in " + rels[i]);
        }
        var rep = new StringBuilder("arc\tentry\ttype\tmode\tbase_arc\ttarget_bytes\tops\tcopied_bytes\tliteral_bytes\n");
        var ms = new MemoryStream(); var w = new BinaryWriter(ms);
        WStr(w, label);
        w.Write((ushort)perm.Count); foreach (var kv in perm.OrderBy(k => k.Key)) { w.Write(kv.Key); w.Write(kv.Value); }
        w.Write((ushort)n);
        long totLit = 0, totCopy = 0; int nSame = 0, nPerm = 0, nDelta = 0, nNoBase = 0;
        for (int i = 0; i < n; i++) {
            WStr(w, rels[i]); w.Write(KoPatch.Sha(origFile[i])); w.Write(KoPatch.ContentHash(ver[i], pat[i]));
            var prev = new List<byte[]>();
            for (int k = 6; k < a.Length; k++) {
                string pf = FilePath(a[k], rels[i]); if (!File.Exists(pf)) continue;
                ushort pv; byte[] h = KoPatch.ContentHash(0, new List<KArcEntry>());
                var pes = KoPatch.ReadArc(File.ReadAllBytes(pf), out pv); h = KoPatch.ContentHash(pv, pes);
                if (!KoPatch.Same(h, KoPatch.ContentHash(ver[i], pat[i])) && !prev.Any(x => KoPatch.Same(x, h))) prev.Add(h);
            }
            w.Write((byte)prev.Count); foreach (var h in prev) w.Write(h);
            w.Write(ver[i]); w.Write((ushort)pat[i].Count);
            foreach (var e in pat[i]) {
                WStr(w, e.Name); w.Write(e.Type); w.Write(e.Flags); w.Write(KoPatch.Sha(e.Data));
                var same = Find(orig[i], e.Name, e.Type);
                int mode, baseArc = 255; KArcEntry be = null;
                if (same != null && KoPatch.Same(same.Data, e.Data)) { mode = 0; baseArc = i; be = same; }
                else if (same != null && e.Type == KoPatch.MsdType && KoPatch.Same(KoPatch.PermMsd(same.Data, perm), e.Data)) { mode = 1; baseArc = i; be = same; }
                else {
                    mode = 2;
                    if (same != null) { baseArc = i; be = same; }
                    else for (int k = 0; k < n && be == null; k++) { be = Find(orig[k], e.Name, e.Type); if (be != null) baseArc = k; }
                }
                w.Write((byte)mode); w.Write((byte)baseArc); WStr(w, be == null ? "" : be.Name); w.Write(be == null ? 0u : be.Type);
                int ops = 0; long cp = 0, lit = 0;
                if (mode == 2) {
                    byte[] d = Delta(be == null ? null : be.Data, e.Data, out ops, out cp, out lit);
                    w.Write(e.Data.Length); w.Write(ops); w.Write(d);
                    nDelta++; totLit += lit; totCopy += cp; if (be == null) nNoBase++;
                } else if (mode == 0) nSame++; else nPerm++;
                rep.Append(rels[i]).Append('\t').Append(e.Name).Append('\t').Append(e.Type.ToString("X8")).Append('\t')
                   .Append(mode == 0 ? "SAME" : mode == 1 ? "PERMMSD" : "DELTA").Append('\t').Append(baseArc == 255 ? "-" : rels[baseArc]).Append('\t')
                   .Append(e.Data.Length).Append('\t').Append(ops).Append('\t').Append(cp).Append('\t').Append(lit).Append('\n');
            }
            Console.WriteLine(rels[i] + ": " + pat[i].Count + " entries (original " + orig[i].Count + ")");
        }
        w.Flush();
        byte[] raw = ms.ToArray();
        var cms = new MemoryStream();
        using (var ds = new DeflateStream(cms, CompressionLevel.Optimal, true)) ds.Write(raw, 0, raw.Length);
        byte[] comp = cms.ToArray();
        using (var fs = File.Create(outPath)) {
            var fw = new BinaryWriter(fs);
            fw.Write(Encoding.ASCII.GetBytes("UMK3KOP1")); fw.Write(raw.Length); fw.Write(comp.Length); fw.Write(comp); fw.Write(KoPatch.Sha(raw)); fw.Flush();
        }
        File.WriteAllText(reportPath, rep.ToString(), new UTF8Encoding(false));
        Console.WriteLine("entries: SAME " + nSame + ", PERMMSD " + nPerm + ", DELTA " + nDelta + " (no base: " + nNoBase + ")");
        Console.WriteLine("DELTA bytes: copied " + totCopy + ", literal " + totLit);
        Console.WriteLine("payload " + raw.Length + " bytes, file " + new FileInfo(outPath).Length + " bytes");

        // Self-check: load the file that was written, rebuild every ARC from the originals and compare with the patched copy.
        var pfile = KoPatch.Load(outPath);
        for (int i = 0; i < n; i++) {
            var built = KoPatch.BuildArc(pfile, i, orig);
            if (built.Count != pat[i].Count) throw new Exception("self-check: entry count " + rels[i]);
            for (int k = 0; k < built.Count; k++)
                if (built[k].Name != pat[i][k].Name || built[k].Type != pat[i][k].Type || built[k].Flags != pat[i][k].Flags || !KoPatch.Same(built[k].Data, pat[i][k].Data))
                    throw new Exception("self-check: entry differs " + rels[i] + " " + built[k].Name);
            ushort v; var back = KoPatch.ReadArc(KoPatch.WriteArc(ver[i], built), out v);
            if (!KoPatch.Same(KoPatch.ContentHash(v, back), pfile.Arcs[i].ContentHash)) throw new Exception("self-check: ARC round trip " + rels[i]);
        }
        Console.WriteLine("self-check OK: all " + n + " ARCs rebuilt from the originals are identical to the patched copy");
        return 0;
    }
}
