using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

// 검수분권 + 검수결과 → final_ko.tsv, msgfiles.tsv, new_chars.txt
public static class ParseFixes {
    class Row { public string Id, En, Ja, Ko, Kind, File; }

    static List<string> SplitCells(string line) {
        // split markdown row on unescaped |
        var cells = new List<string>(); var sb = new StringBuilder();
        string s = line.Trim();
        if (s.StartsWith("|")) s = s.Substring(1);
        if (s.EndsWith("|") && !s.EndsWith("\\|")) s = s.Substring(0, s.Length - 1);
        for (int i = 0; i < s.Length; i++) {
            if (s[i] == '\\' && i + 1 < s.Length && s[i + 1] == '|') { sb.Append('|'); i++; continue; }
            if (s[i] == '|') { cells.Add(sb.ToString()); sb.Clear(); continue; }
            sb.Append(s[i]);
        }
        cells.Add(sb.ToString());
        return cells;
    }
    static string Cell(string c) {
        // strip exactly one leading/trailing space (markdown padding), keep inner trailing spaces
        if (c.StartsWith(" ")) c = c.Substring(1);
        if (c.EndsWith(" ")) c = c.Substring(0, c.Length - 1);
        return c.Replace("<br>", "\n");
    }
    static string Id(string c) { return c.Trim().Trim('`'); }
    static string Codes(string s) { return string.Join(",", Regex.Matches(s ?? "", @"\{[0-9A-Fa-f]{4}\}").Cast<Match>().Select(m => m.Value.ToUpper())); }

    public static void Main(string[] a) {
        Console.OutputEncoding = new UTF8Encoding(false); string root = a[0];
        var enc = new UTF8Encoding(false);
        var rows = new List<Row>(); var byId = new Dictionary<string, Row>();
        var msgfiles = new StringBuilder();
        foreach (var f in Directory.GetFiles(Path.Combine(root, "검수분권"), "*.md").OrderBy(x => x)) {
            string fn = Path.GetFileName(f);
            var lines = File.ReadAllLines(f, Encoding.UTF8);
            bool inGame = false;
            foreach (var l in lines) {
                if (l.StartsWith("## ")) { inGame = l.StartsWith("## 게임 파일"); continue; }
                if (inGame && l.StartsWith("- ")) msgfiles.Append(fn + "\t" + l.Substring(2).Replace("`", "") + "\n");
                if (!l.StartsWith("| `")) continue;
                var c = SplitCells(l);
                if (c.Count != 5) throw new Exception("cols " + c.Count + " in " + fn + ": " + l);
                var r = new Row { Id = Id(c[0]), En = Cell(c[1]), Ja = Cell(c[2]), Ko = Cell(c[3]), Kind = c[4].Trim(), File = fn };
                if (byId.ContainsKey(r.Id)) throw new Exception("dup id " + r.Id);
                byId[r.Id] = r; rows.Add(r);
            }
        }
        Console.WriteLine("baseline rows: " + rows.Count);

        var fix = new Dictionary<string, string>(); var hold = new Dictionary<string, string>();
        var fixFile = new Dictionary<string, string>();
        foreach (var f in Directory.GetFiles(Path.Combine(root, "검수결과"), "*_검수결과.md").OrderBy(x => x)) {
            string fn = Path.GetFileName(f);
            if (fn.StartsWith("00_")) continue;
            string cur = null;
            foreach (var l in File.ReadAllLines(f, Encoding.UTF8)) {
                if (l.StartsWith("## ")) { cur = l.Substring(3).Trim(); continue; }
                if (!l.StartsWith("| `")) continue;
                var c = SplitCells(l);
                if (c.Count < 5) continue;
                string v = c[1].Trim();
                if (v != "수정" && v != "보류") continue;
                if (c.Count != 5) throw new Exception("fix cols " + c.Count + " " + fn + ": " + l);
                string id = Id(c[0]); string txt = Cell(c[3]);
                if (!byId.ContainsKey(id)) throw new Exception("unknown id " + id + " in " + fn);
                var d = v == "수정" ? fix : hold;
                if (d.ContainsKey(id) || (v == "수정" ? hold : fix).ContainsKey(id)) throw new Exception("dup fix " + id);
                d[id] = txt; fixFile[id] = cur;
                if (cur != byId[id].File) Console.WriteLine("WARN section mismatch " + id + " " + cur + " vs " + byId[id].File);
            }
        }
        Console.WriteLine("수정: " + fix.Count + "  보류: " + hold.Count);

        // control-code validation
        int mism = 0;
        foreach (var kv in fix) {
            var r = byId[kv.Key];
            string want = Codes(r.Ko); string src = "ko";
            if (want == "" && (r.Ko == "∅" || r.Ko == "")) { want = Codes(r.En == "∅" ? r.Ja : r.En); src = "src"; }
            string got = Codes(kv.Value);
            if (want != got) { mism++; Console.WriteLine("CODE MISMATCH " + kv.Key + " [" + src + ":" + want + "] fix:[" + got + "]"); }
        }
        Console.WriteLine("code mismatches: " + mism);

        // final tsv
        var sb = new StringBuilder();
        sb.Append("id\tko\tflag\tkind\ten_empty\n");
        foreach (var r in rows) {
            string flag = fix.ContainsKey(r.Id) ? "fix" : hold.ContainsKey(r.Id) ? "hold" : "base";
            string ko = flag == "fix" ? fix[r.Id] : r.Ko;
            if (ko.Contains("\t")) throw new Exception("tab in " + r.Id);
            sb.Append(r.Id + "\t" + ko.Replace("\\", "\\\\").Replace("\n", "\\n") + "\t" + flag + "\t" + r.Kind + "\t" + (r.En == "∅" ? "1" : "0") + "\n");
        }
        File.WriteAllText(Path.Combine(root, "도구", "final_ko.tsv"), sb.ToString(), enc);
        File.WriteAllText(Path.Combine(root, "도구", "msgfiles.tsv"), msgfiles.ToString(), enc);

        // char sets
        Func<IEnumerable<string>, HashSet<char>> chars = ss => { var h = new HashSet<char>(); foreach (var s in ss) foreach (char ch in Regex.Replace(s, @"\{[0-9A-Fa-f]{4}\}", "")) if (ch > 127 && ch != '∅') h.Add(ch); return h; };
        Func<Row, string> fin = r => fix.ContainsKey(r.Id) ? fix[r.Id] : r.Ko;
        var game = rows.Where(r => r.En != "∅").ToList();
        var baseGame = chars(game.Select(r => r.Ko));
        var finGame = chars(game.Select(fin));
        var baseAll = chars(rows.Select(r => r.Ko));
        var finAll = chars(rows.Select(fin));
        Func<HashSet<char>, int> hang = h => h.Count(ch => ch >= 0xAC00 && ch <= 0xD7A3);
        Console.WriteLine(string.Format("game rows {0}: baseline chars {1} (hangul {2}), final chars {3} (hangul {4})", game.Count, baseGame.Count, hang(baseGame), finGame.Count, hang(finGame)));
        Console.WriteLine(string.Format("all rows: baseline chars {0} (hangul {1}), final chars {2} (hangul {3})", baseAll.Count, hang(baseAll), finAll.Count, hang(finAll)));
        var newGame = finGame.Where(ch => !baseGame.Contains(ch)).OrderBy(ch => ch).ToList();
        var newAll = finAll.Where(ch => !baseAll.Contains(ch)).OrderBy(ch => ch).ToList();
        var nc = new StringBuilder();
        nc.Append("# final(game rows, 영어판≠∅) - baseline(game rows): " + newGame.Count + "\n");
        foreach (var ch in newGame) {
            var ex = game.First(r => fin(r).IndexOf(ch) >= 0);
            nc.Append(ch + "\tU+" + ((int)ch).ToString("X4") + "\t" + ex.Id + "\n");
        }
        File.WriteAllText(Path.Combine(root, "도구", "new_chars.txt"), nc.ToString(), enc);
        Console.WriteLine("new chars (game rows): " + newGame.Count + " -> " + new string(newGame.ToArray()));
        Console.WriteLine("new chars (all rows): " + newAll.Count);
        Console.WriteLine("non-hangul final game chars: " + new string(finGame.Where(ch => ch < 0xAC00 || ch > 0xD7A3).OrderBy(ch => ch).ToArray()));
        // fixes landing on EN-empty slots
        Console.WriteLine("fix rows on EN-empty slots: " + fix.Keys.Count(k => byId[k].En == "∅") + " ; 일본어 기준·대조용 rows: " + rows.Count(r => r.Kind.Contains("대조용")));
        Console.WriteLine("fix rows on 더미/빈 슬롯/글꼴 시험: " + string.Join(",", fix.Keys.Where(k => byId[k].Kind == "더미" || byId[k].Kind == "빈 슬롯" || byId[k].Kind == "글꼴 시험")));
    }
}
