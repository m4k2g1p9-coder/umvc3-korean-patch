using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;


public class Row { public string File, Prefix, En, Ja, Ko, Kind; public int Index; }

public static class Analyze {
    static string Root;
    static HashSet<int> KoOnly;
    public static void Main(string[] a) {
        Console.OutputEncoding = new UTF8Encoding(false);
        Root = a[0];
        string outDir = Path.Combine(Root, "도구");
        // 1. load arcs, round-trip
        var orig = LoadMsds(Path.Combine(Root, "원본백업"));
        var pat = LoadMsds(Path.Combine(Root, "패치"));
        Console.WriteLine("MSD entries orig=" + orig.Count + " patched=" + pat.Count);
        {
            int pm = 0, cm = 0, chg = 0; var changedNames = new SortedSet<string>();
            foreach (var kv in pat) {
                List<ushort[]> o; if (!orig.TryGetValue(kv.Key, out o)) { Console.WriteLine("patched-only " + kv.Key); continue; }
                if (o.Count != kv.Value.Count) cm++;
                if (!Msd.Write(o).SequenceEqual(Msd.Write(kv.Value))) { chg++; changedNames.Add(kv.Key.Item1 + " " + kv.Key.Item2); }
                for (int i = 0; i < Math.Min(o.Count, kv.Value.Count); i++) if (Msd.Padding(o[i]) != Msd.Padding(kv.Value[i])) pm++;
            }
            Console.WriteLine("orig vs patch: count-mismatch MSDs=" + cm + " padding-mismatch msgs=" + pm + " changed MSDs=" + chg);
            foreach (var s in changedNames) Console.WriteLine("  changed: " + s);
        }

        // 2. rows
        var rows = new List<Row>();
        foreach (var f in Directory.GetFiles(Path.Combine(Root, "검수분권"), "*.md").OrderBy(x => x)) {
            foreach (var line in File.ReadAllLines(f, Encoding.UTF8)) {
                if (!line.StartsWith("| `")) continue;
                var c = Cell.SplitRow(line);
                if (c.Count < 5) continue;
                string id = c[0].Trim('`');
                int k = id.LastIndexOf(':');
                rows.Add(new Row { File = Path.GetFileName(f), Prefix = id.Substring(0, k), Index = int.Parse(id.Substring(k + 1)), En = c[1], Ja = c[2], Ko = c[3], Kind = c[4] });
            }
        }
        Console.WriteLine("rows=" + rows.Count);

        // prefix -> locations
        var map = new StringBuilder();
        map.Append("prefix\tarc\tentry\tmessages\tsame_as_first\n");
        var firstPat = new Dictionary<string, List<ushort[]>>();
        var firstOrigEn = new Dictionary<string, List<ushort[]>>();
        var firstOrigJa = new Dictionary<string, List<ushort[]>>();
        foreach (var pfx in rows.Select(r => r.Prefix).Distinct()) {
            string en = "msg_" + pfx + "_en", ja = "msg_" + pfx + "_ja";
            var hits = pat.Where(kv => kv.Key.Item2.EndsWith("\\" + en)).OrderBy(kv => kv.Key.Item1).ToList();
            if (hits.Count == 0) { Console.WriteLine("NO MSD for prefix " + pfx); continue; }
            byte[] first = Msd.Write(hits[0].Value);
            foreach (var h in hits) {
                bool same = Msd.Write(h.Value).SequenceEqual(first);
                map.Append(pfx + "\t" + h.Key.Item1 + "\t" + h.Key.Item2 + "\t" + h.Value.Count + "\t" + (same ? "yes" : "NO") + "\n");
                if (!same) Console.WriteLine("DUP DIFFERS: " + pfx + " " + h.Key.Item1);
            }
            firstPat[pfx] = hits[0].Value;
            var oe = orig.Where(kv => kv.Key.Item2.EndsWith("\\" + en)).Select(kv => kv.Value).FirstOrDefault();
            var oj = orig.Where(kv => kv.Key.Item2.EndsWith("\\" + ja)).Select(kv => kv.Value).FirstOrDefault();
            if (oe != null) firstOrigEn[pfx] = oe; else Console.WriteLine("no orig en " + pfx);
            if (oj != null) firstOrigJa[pfx] = oj; else Console.WriteLine("no orig ja " + pfx);
            int rc = rows.Count(r => r.Prefix == pfx);
            if (rc != hits[0].Value.Count) Console.WriteLine("COUNT " + pfx + " rows=" + rc + " msgs=" + hits[0].Value.Count);
        }
        File.WriteAllText(Path.Combine(outDir, "msdmap.tsv"), map.ToString(), new UTF8Encoding(false));

        // used codes
        var usedOrig = new HashSet<int>(); var usedPat = new HashSet<int>();
        foreach (var kv in orig) foreach (var m in kv.Value) foreach (var c in m) usedOrig.Add(c);
        foreach (var kv in pat) foreach (var m in kv.Value) foreach (var c in m) usedPat.Add(c);
        KoOnly = new HashSet<int>(usedPat.Where(c => !usedOrig.Contains(c)));

        // 3. votes
        var votes = new Dictionary<int, Dictionary<char, int>>();
        var votesKo = new Dictionary<int, Dictionary<char, int>>();
        int lenMis = 0, rawMis = 0;
        var lenMisSamples = new List<string>();
        foreach (var r in rows) {
            Align(r, "EN", r.En, firstOrigEn, votes, ref lenMis, ref rawMis, lenMisSamples);
            Align(r, "JA", r.Ja, firstOrigJa, votes, ref lenMis, ref rawMis, lenMisSamples);
            Align(r, "KO", r.Ko, firstPat, votesKo, ref lenMis, ref rawMis, lenMisSamples);
        }
        Console.WriteLine("length mismatches=" + lenMis + " raw mismatches=" + rawMis);
        foreach (var s in lenMisSamples.Take(25)) Console.WriteLine("  " + s);

        // merge: original glyph table from EN/JA, Hangul/patch from KO
        var charmap = new SortedDictionary<int, char>();
        int conflicts = 0;
        foreach (var src in new[] { votes, votesKo }) {
            foreach (var kv in src) {
                var best = kv.Value.OrderByDescending(x => x.Value).First();
                if (kv.Value.Count > 1) { conflicts++; if (conflicts < 30) Console.WriteLine("conflict " + kv.Key.ToString("X4") + ": " + string.Join(",", kv.Value.Select(x => "'" + x.Key + "'x" + x.Value))); }
                char prev;
                if (charmap.TryGetValue(kv.Key, out prev)) {
                    if (prev != best.Key) Console.WriteLine("EN/JA vs KO conflict " + kv.Key.ToString("X4") + " '" + prev + "' vs '" + best.Key + "'");
                    continue;
                }
                charmap[kv.Key] = best.Key;
            }
        }
        // reverse uniqueness
        foreach (var g in charmap.GroupBy(kv => kv.Value).Where(g => g.Count() > 1))
            Console.WriteLine("char '" + g.Key + "' has codes " + string.Join(",", g.Select(x => x.Key.ToString("X4"))));

        var patEnOnly = new HashSet<int>();
        foreach (var kv in pat) if (kv.Key.Item2.EndsWith("_en")) foreach (var m in kv.Value) foreach (var c in m) patEnOnly.Add(c);
        var unmappedPat = patEnOnly.Where(c => c < 0xE000 && !charmap.ContainsKey(c)).OrderBy(c => c).ToList();
        Console.WriteLine("codes used orig(all langs)=" + usedOrig.Count + " max<E000=" + usedOrig.Where(c => c < 0xE000).Max().ToString("X4"));
        Console.WriteLine("unmapped codes used in patched _en (<E000): " + unmappedPat.Count + " " + string.Join(" ", unmappedPat.Take(40).Select(c => c.ToString("X4"))));
        var hangul = charmap.Where(kv => kv.Value >= '가' && kv.Value <= '힣').Select(kv => kv.Key).OrderBy(x => x).ToList();
        Console.WriteLine("hangul syllables mapped=" + hangul.Count + " codes " + Ranges(hangul));
        Console.WriteLine("hangul codes also used by original MSDs: " + hangul.Count(c => usedOrig.Contains(c)));
        var newInPatch = usedPat.Where(c => !usedOrig.Contains(c)).OrderBy(c => c).ToList();
        Console.WriteLine("codes in patch not in any orig MSD: " + newInPatch.Count + " ranges " + Ranges(newInPatch));
        var otherNew = newInPatch.Where(c => !charmap.ContainsKey(c) || !(charmap[c] >= '가' && charmap[c] <= '힣')).ToList();
        Console.WriteLine("  non-hangul among them: " + string.Join(" ", otherNew.Select(c => c.ToString("X4") + (charmap.ContainsKey(c) ? "=" + charmap[c] : ""))));
        var origRanges = usedOrig.Where(c => c < 0xE000).OrderBy(c => c).ToList();
        Console.WriteLine("orig used (<E000) ranges: " + Ranges(origRanges));
        var ctrl = usedOrig.Where(c => c >= 0xE000).OrderBy(c => c).ToList();
        Console.WriteLine("orig codes >=E000: " + string.Join(" ", ctrl.Select(c => c.ToString("X4"))));

        int maxPat = usedPat.Where(c => c < 0xE000).Max(), maxOrig = usedOrig.Where(c => c < 0xE000).Max();
        Console.WriteLine("max glyph code orig=" + maxOrig.ToString("X4") + " patched=" + maxPat.ToString("X4"));
        var free = Enumerable.Range(0, maxOrig + 1).Where(c => !usedOrig.Contains(c) && !usedPat.Contains(c)).ToList();
        Console.WriteLine("free codes in 0000-" + maxOrig.ToString("X4") + " (unused by any orig or patched MSD): " + free.Count + " : " + Ranges(free));
        File.WriteAllText(Path.Combine(a[1], "free_codes.txt"), Ranges(free));
        var hangulNew = KoOnly.Where(c => charmap.ContainsKey(c) && charmap[c] >= '가' && charmap[c] <= '힣').ToList();
        Console.WriteLine("hangul codes (patch-added) " + hangulNew.Count + " min=" + hangulNew.Min().ToString("X4") + " max=" + hangulNew.Max().ToString("X4"));

        // usage count in patched _en MSDs, used by Encode to choose among codes of the same char
        var use = new Dictionary<int, int>();
        foreach (var kv in pat) if (kv.Key.Item2.EndsWith("_en")) foreach (var m in kv.Value) foreach (var c in m) { int u; use.TryGetValue(c, out u); use[c] = u + 1; }
        var sbm = new StringBuilder();
        sbm.Append("# code\tchar\tuses_in_patched_en\tsource(orig=original glyph table, patch=added by the first draft of this patch)\n");
        foreach (var kv in charmap) {
            int u; use.TryGetValue(kv.Key, out u);
            sbm.Append(kv.Key.ToString("X4") + "\t" + kv.Value + "\t" + u + "\t" + (KoOnly.Contains(kv.Key) ? "patch" : "orig") + "\n");
        }
        File.WriteAllText(Path.Combine(outDir, "charmap.tsv"), sbm.ToString(), new UTF8Encoding(false));
        Console.WriteLine("charmap entries=" + charmap.Count);

        // 4. decode check patched _en vs KO (all rows)
        int ok = 0, tot = 0, wsOnly = 0; var bad = new List<string>();
        foreach (var r in rows) {
            List<ushort[]> ms; if (!firstPat.TryGetValue(r.Prefix, out ms)) continue;
            tot++;
            string dec = Decode(Msd.Body(ms[r.Index]), charmap);
            string want = Norm(r.Ko);
            if (dec == want) ok++;
            else if (System.Text.RegularExpressions.Regex.Replace(dec, " +", " ").Trim() == System.Text.RegularExpressions.Regex.Replace(want, " +", " ").Trim()) { wsOnly++; bad.Add("[WS-ONLY] " + r.Prefix + ":" + r.Index.ToString("D4") + " KO=" + r.Ko + " || DEC=" + dec); }
            else bad.Add(r.Prefix + ":" + r.Index.ToString("D4") + " [" + r.Kind + "] KO=" + r.Ko + " || DEC=" + dec);
        }
        Console.WriteLine("KO decode exact " + ok + "/" + tot + " whitespace-only diffs " + wsOnly);
        var kinds = bad.Where(b => b.Contains("[")).GroupBy(b => b.Substring(b.IndexOf('[') , b.IndexOf(']') - b.IndexOf('[') + 1)).Select(g => g.Key + "=" + g.Count());
        Console.WriteLine("mismatch by kind: " + string.Join(", ", kinds));
        File.WriteAllLines(Path.Combine(a[1], "ko_mismatch.txt"), bad, new UTF8Encoding(false));
        // EN orig decode check
        int ok2 = 0, tot2 = 0; var bad2 = new List<string>();
        foreach (var r in rows) {
            List<ushort[]> ms; if (!firstOrigEn.TryGetValue(r.Prefix, out ms)) continue;
            tot2++;
            string dec = Decode(Msd.Body(ms[r.Index]), charmap);
            if (dec == Norm(r.En)) ok2++; else bad2.Add(r.Prefix + ":" + r.Index + " EN=" + r.En + " || DEC=" + dec);
        }
        Console.WriteLine("EN orig decode exact " + ok2 + "/" + tot2);

        // 5. Encode round-trip via Charmap loaded from the written tsv
        var cmap = Charmap.Load(Path.Combine(outDir, "charmap.tsv"));
        int eok = 0, etot = 0; var ebad = new List<string>();
        foreach (var r in rows) {
            if (r.Kind.Contains("더미") || r.Kind.Contains("대조")) continue;
            List<ushort[]> ms; if (!firstPat.TryGetValue(r.Prefix, out ms)) continue;
            var body = Msd.Body(ms[r.Index]);
            if (cmap.Decode(body) != Norm(r.Ko)) continue; // whitespace-trimmed credit cells
            etot++;
            var miss = new SortedSet<char>();
            var enc = cmap.Encode(r.Ko, miss);
            if (miss.Count == 0 && enc.SequenceEqual(body)) eok++; else ebad.Add(r.Prefix + ":" + r.Index + " " + r.Ko);
        }
        Console.WriteLine("Encode(KO) == patched codes: " + eok + "/" + etot);
        foreach (var s in ebad.Take(10)) Console.WriteLine("  enc-diff " + s);
        File.WriteAllLines(Path.Combine(a[1], "en_mismatch.txt"), bad2, new UTF8Encoding(false));
    }

    static string Norm(string cell) {
        // canonical form: tokens re-rendered
        var sb = new StringBuilder();
        foreach (var t in Cell.Parse(cell)) {
            if (t.IsRaw) sb.Append(t.Raw == 0xFFFE ? "<br>" : "{" + t.Raw.ToString("X4") + "}");
            else sb.Append(t.Ch);
        }
        return sb.ToString();
    }
    public static string Decode(ushort[] body, IDictionary<int, char> cm) {
        var sb = new StringBuilder();
        foreach (var c in body) {
            char ch;
            if (c == 0xFFFE) sb.Append("<br>");
            else if (cm.TryGetValue(c, out ch)) sb.Append(ch);
            else sb.Append("{" + c.ToString("X4") + "}");
        }
        return sb.ToString();
    }

    static void Align(Row r, string lang, string cell, Dictionary<string, List<ushort[]>> src, Dictionary<int, Dictionary<char, int>> votes, ref int lenMis, ref int rawMis, List<string> samples) {
        List<ushort[]> ms;
        if (!src.TryGetValue(r.Prefix, out ms)) return;
        if (r.Index >= ms.Count) { samples.Add("index OOR " + r.Prefix + ":" + r.Index); return; }
        var body = Msd.Body(ms[r.Index]);
        var toks = Cell.Parse(cell);
        if (toks.Count != body.Length) {
            lenMis++;
            if (samples.Count < 200 && !(lang == "KO" && r.Kind.Contains("대조"))) samples.Add(lang + " " + r.Prefix + ":" + r.Index + " [" + r.Kind + "] toks=" + toks.Count + " codes=" + body.Length + " cell=" + cell);
            return;
        }
        for (int i = 0; i < toks.Count; i++) {
            var t = toks[i]; int c = body[i];
            if (t.IsRaw) { if (t.Raw != c) rawMis++; continue; }
            // KO defines codes the patch added; for other codes EN/JA votes win at merge time
            if (lang == "KO" && (r.Kind.Contains("더미") || r.Kind.Contains("대조"))) continue;
            Dictionary<char, int> d;
            if (!votes.TryGetValue(c, out d)) votes[c] = d = new Dictionary<char, int>();
            int v; d.TryGetValue(t.Ch, out v); d[t.Ch] = v + 1;
        }
    }

    public static string Ranges(List<int> xs) {
        var sb = new StringBuilder(); int i = 0;
        while (i < xs.Count) {
            int j = i; while (j + 1 < xs.Count && xs[j + 1] == xs[j] + 1) j++;
            sb.Append(i == j ? xs[i].ToString("X4") : xs[i].ToString("X4") + "-" + xs[j].ToString("X4")); sb.Append(" ");
            i = j + 1;
        }
        return sb.ToString();
    }

    // key: (arcRel with forward slashes, entry name) -> messages
    static Dictionary<Tuple<string, string>, List<ushort[]>> LoadMsds(string root) {
        var d = new Dictionary<Tuple<string, string>, List<ushort[]>>();
        int rt = 0;
        foreach (var arc in Directory.GetFiles(root, "*.arc", SearchOption.AllDirectories)) {
            ushort v; var es = Arc.Read(arc, out v);
            string rel = arc.Substring(root.Length).TrimStart((char)92, '/').Replace((char)92, '/');
            foreach (var e in es) {
                if (e.Type != 0x5B55F5B1) continue;
                var m = Msd.Read(e.Data);
                if (!Msd.Write(m).SequenceEqual(e.Data)) throw new Exception("round-trip fail " + rel + " " + e.Name);
                rt++;
                d[Tuple.Create(rel, e.Name)] = m;
            }
        }
        Console.WriteLine("round-trip OK: " + rt + " MSDs under " + root);
        return d;
    }
}
