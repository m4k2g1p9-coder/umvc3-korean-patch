using System; using System.Collections.Generic; using System.IO; using System.Linq; using System.Text;
// Apply the glyph-code swap to the MSDs that Build does not touch (every language except the EN slot), so that
// Japanese and the other languages keep showing the same glyphs after the font cells were swapped.
// permmsd.exe <buildRoot> <perm.tsv> <msdmap.tsv> <final_codes_before.tsv> <final_codes_after.tsv>
//   Rewrites the ARCs under <buildRoot>/nativePCx64 in place. EN-slot entries (listed in msdmap.tsv) are skipped:
//   Build already wrote them with final codes. Every rewritten message is checked: it must decode to the same text.
public static class PermMsd {
    static Dictionary<int, string> Load(string f) {
        var m = new Dictionary<int, string>();
        foreach (var l in File.ReadAllLines(f, Encoding.UTF8)) { if (l.Length == 0) continue; var p = l.Split((char)9); m[Convert.ToInt32(p[0], 16)] = (p.Length > 1 && p[1].Length > 0) ? p[1] : " "; }
        return m;
    }
    public static int Main(string[] a) {
        var perm = new Dictionary<ushort, ushort>();
        foreach (var l in File.ReadAllLines(a[1])) { if (l.Length == 0 || l[0] == '#') continue; var p = l.Split((char)9); perm[Convert.ToUInt16(p[0], 16)] = Convert.ToUInt16(p[1], 16); }
        var en = new HashSet<string>(File.ReadAllLines(a[2], Encoding.UTF8).Skip(1).Select(l => l.Split((char)9)).Select(p => p[1] + "|" + p[2]));
        var before = Load(a[3]); var after = Load(a[4]);
        int nMsd = 0, nChanged = 0, nCodes = 0, bad = 0;
        foreach (var arc in Directory.GetFiles(Path.Combine(a[0], "nativePCx64"), "*.arc", SearchOption.AllDirectories)) {
            string rel = arc.Substring(a[0].Length).TrimStart((char)92, '/').Replace((char)92, '/');
            ushort v; var es = Arc.Read(arc, out v); bool dirty = false;
            foreach (var e in es) {
                if (e.Type != 0x5B55F5B1 || en.Contains(rel + "|" + e.Name)) continue;
                var msgs = Msd.Read(e.Data);
                if (!Msd.Write(msgs).SequenceEqual(e.Data)) throw new Exception("MSD does not round-trip: " + rel + " " + e.Name);
                nMsd++; int ch = 0;
                foreach (var m in msgs) for (int q = 0; q < m.Length; q++) {
                    ushort o = m[q], n;
                    if (o >= 0xE000 || !perm.TryGetValue(o, out n)) continue;
                    string s0, s1;
                    if (before.TryGetValue(o, out s0) && (!after.TryGetValue(n, out s1) || s0 != s1)) { bad++; if (bad < 10) Console.WriteLine("glyph mismatch " + o.ToString("X4") + "->" + n.ToString("X4") + " in " + e.Name); }
                    m[q] = n; ch++;
                }
                if (ch > 0) { e.Data = Msd.Write(msgs); dirty = true; nChanged++; nCodes += ch; }
            }
            if (dirty) { Arc.Write(arc, v, es); ushort v2; Arc.Read(arc, out v2); }
            Console.WriteLine(rel + (dirty ? ": rewritten" : ": unchanged"));
        }
        Console.WriteLine("non-EN MSDs " + nMsd + ", rewritten " + nChanged + ", codes changed " + nCodes + ", glyph mismatches " + bad);
        return bad == 0 ? 0 : 1;
    }
}
