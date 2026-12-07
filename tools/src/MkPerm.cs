using System; using System.Collections.Generic; using System.IO; using System.Linq; using System.Text;
// The title fonts (bada_b, bada, news, acme) are drawn by the engine with a fixed 16-column atlas whose height is
// limited to 8128 px, so they can only hold glyph codes below 2032 (16 x 127). This tool moves every Hangul glyph
// (and the extra kanji used by the Korean text) that sits at a code >= 2032 below that limit by swapping it with a
// kanji that only the Japanese text uses. The same swap must then be applied to every font and to every MSD.
// mkperm.exe <final_codes_build2.tsv> <reloc_build2.tsv> <usage.tsv> <outDir> [limit=2032]
//   final_codes_build2.tsv : CODE<TAB>CHAR  glyph map after the build-2 relocation
//   reloc_build2.tsv       : OLD<TAB>NEW    build-2 relocation (source ARCs / source fonts use OLD)
//   usage.tsv              : whole-game MSD code usage (msdscan.exe): code, en, ja, fr, de, es, it, other
// Writes: reloc.tsv (source code -> final code, one pass: for Build / Verify), perm.tsv (the swaps in build-2 space:
//         for fonts and for the MSDs of the other languages), final_codes.tsv (CODE<TAB>CHAR after the swap)
public static class MkPerm {
    static bool Keep(string ch) { int o = ch[0]; return (o >= 0xAC00 && o <= 0xD7A3) || o == 0x6C23; }
    static bool Kanji(string ch) { int o = ch[0]; return o >= 0x4E00 && o <= 0x9FFF; }
    public static int Main(string[] a) {
        var map = new SortedDictionary<int, string>();
        foreach (var l in File.ReadAllLines(a[0], Encoding.UTF8)) { if (l.Length == 0) continue; var p = l.Split((char)9); map[Convert.ToInt32(p[0], 16)] = (p.Length > 1 && p[1].Length > 0) ? p[1] : " "; }
        var reloc = new Dictionary<int, int>();
        foreach (var l in File.ReadAllLines(a[1])) { if (l.Length == 0 || l[0] == '#') continue; var p = l.Split((char)9); reloc[Convert.ToInt32(p[0], 16)] = Convert.ToInt32(p[1], 16); }
        var used = new HashSet<int>(); var usedEn = new HashSet<int>();
        foreach (var l in File.ReadAllLines(a[2]).Skip(1)) { var p = l.Split((char)9); int c = Convert.ToInt32(p[0], 16); if (c >= 0xE000) continue; used.Add(c); if (int.Parse(p[1]) > 0) usedEn.Add(c); }
        int limit = a.Length > 4 ? int.Parse(a[4]) : 2032;

        var outside = map.Where(kv => Keep(kv.Value) && kv.Key >= limit).Select(kv => kv.Key).OrderBy(c => c).ToList();
        // victims: kanji below the limit that the Korean (EN slot) text never uses, highest codes first
        var victims = map.Where(kv => kv.Key >= 256 && kv.Key < limit && Kanji(kv.Value) && !Keep(kv.Value) && !usedEn.Contains(kv.Key))
                         .Select(kv => kv.Key).OrderByDescending(c => c).Take(outside.Count).OrderBy(c => c).ToList();
        if (victims.Count != outside.Count) throw new Exception("not enough swap slots: " + victims.Count + " < " + outside.Count);
        var perm = new Dictionary<int, int>();
        for (int i = 0; i < outside.Count; i++) { perm[outside[i]] = victims[i]; perm[victims[i]] = outside[i]; }

        // source (before the build-2 relocation) code -> final code
        var targets = new HashSet<int>(reloc.Values);
        var T = new SortedDictionary<int, int>();
        foreach (var kv in reloc) { int n; T[kv.Key] = perm.TryGetValue(kv.Value, out n) ? n : kv.Value; }
        foreach (var kv in perm) {
            if (targets.Contains(kv.Key)) continue;            // empty cell in the source fonts, unused in the source MSDs
            if (reloc.ContainsKey(kv.Key)) throw new Exception("swapped code is also a relocation source " + kv.Key.ToString("X4"));
            T[kv.Key] = kv.Value;
        }
        // injectivity over every source glyph code
        var src = new HashSet<int>(reloc.Keys);
        foreach (int c in map.Keys) if (!targets.Contains(c)) src.Add(c);
        foreach (int c in used) if (!targets.Contains(c)) src.Add(c);
        var seen = new Dictionary<int, int>();
        foreach (int c in src) { int d; if (!T.TryGetValue(c, out d)) d = c; if (seen.ContainsKey(d)) throw new Exception("collision at " + d.ToString("X4") + " from " + c.ToString("X4") + " and " + seen[d].ToString("X4")); seen[d] = c; }

        Directory.CreateDirectory(a[3]);
        File.WriteAllLines(Path.Combine(a[3], "reloc.tsv"), T.Select(kv => kv.Key.ToString("X4") + (char)9 + kv.Value.ToString("X4")).ToArray());
        File.WriteAllLines(Path.Combine(a[3], "perm.tsv"), perm.OrderBy(kv => kv.Key).Select(kv => kv.Key.ToString("X4") + (char)9 + kv.Value.ToString("X4")).ToArray());
        var fin = new SortedDictionary<int, string>();
        foreach (var kv in map) { int n; fin[perm.TryGetValue(kv.Key, out n) ? n : kv.Key] = kv.Value; }
        File.WriteAllLines(Path.Combine(a[3], "final_codes.tsv"), fin.Select(kv => kv.Key.ToString("X4") + (char)9 + kv.Value).ToArray(), new UTF8Encoding(false));
        int maxKeep = fin.Where(kv => Keep(kv.Value)).Max(kv => kv.Key);
        Console.WriteLine("swaps " + outside.Count + " (victim codes " + victims.First().ToString("X4") + ".." + victims.Last().ToString("X4") + "); reloc lines " + T.Count + "; highest Hangul code now " + maxKeep + " (limit " + limit + ")");
        Console.WriteLine("victims: " + string.Join("", victims.Select(c => map[c]).ToArray()));
        return maxKeep < limit ? 0 : 1;
    }
}
