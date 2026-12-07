using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

// 검수분권/*.md 와 전체_번역대조.md 의 한국어 열(4번째 칸)을 final_ko.tsv 의 fix 행으로 갱신
// 사용법: sync.exe <프로젝트루트>
public static class Sync {
    static string TsvToCell(string s) {
        var sb = new StringBuilder();
        for (int i = 0; i < s.Length; i++) {
            if (s[i] == (char)92 && i + 1 < s.Length) {
                if (s[i + 1] == 'n') { sb.Append("<br>"); i++; continue; }
                if (s[i + 1] == (char)92) { sb.Append((char)92); i++; continue; }
            }
            sb.Append(s[i]);
        }
        return sb.ToString();
    }
    // 이스케이프되지 않은 '|' 위치 목록
    static List<int> Pipes(string line) {
        var r = new List<int>();
        for (int i = 0; i < line.Length; i++) {
            if (line[i] == (char)92 && i + 1 < line.Length) { i++; continue; }
            if (line[i] == '|') r.Add(i);
        }
        return r;
    }
    static int SyncFile(string path, Dictionary<string, string> fix, HashSet<string> seen) {
        string text = File.ReadAllText(path, new UTF8Encoding(false));
        var lines = text.Split('\n');
        int n = 0;
        for (int li = 0; li < lines.Length; li++) {
            string l = lines[li];
            if (!l.StartsWith("| `")) continue;
            int e = l.IndexOf('`', 3); if (e < 0) continue;
            string id = l.Substring(3, e - 3);
            string ko; if (!fix.TryGetValue(id, out ko)) continue;
            var p = Pipes(l);
            if (p.Count != 6) throw new Exception("칸 수 이상 " + path + ":" + (li + 1) + " (" + p.Count + ")");
            // 칸: [0]ID [1]EN [2]JA [3]KO [4]구분
            string before = l.Substring(0, p[3] + 1), after = l.Substring(p[4]);
            string nl = before + " " + ko + " " + after;
            if (nl != l) { lines[li] = nl; n++; }
            seen.Add(id);
        }
        if (n > 0) File.WriteAllText(path, string.Join("\n", lines), new UTF8Encoding(false));
        return n;
    }
    public static int Main(string[] a) {
        string root = a[0];
        var fix = new Dictionary<string, string>();
        foreach (var line in File.ReadAllLines(Path.Combine(root, "도구", "final_ko.tsv"), Encoding.UTF8).Skip(1)) {
            var p = line.Split('\t');
            if (p[2] == "fix") fix[p[0]] = TsvToCell(p[1]);
        }
        var seen1 = new HashSet<string>(); int c1 = 0;
        foreach (var f in Directory.GetFiles(Path.Combine(root, "검수분권"), "*.md").OrderBy(x => x)) c1 += SyncFile(f, fix, seen1);
        var seen2 = new HashSet<string>();
        int c2 = SyncFile(Path.Combine(root, "전체_번역대조.md"), fix, seen2);
        Console.WriteLine("fix " + fix.Count + " | 검수분권 갱신 " + c1 + " (발견 " + seen1.Count + ") | 전체_번역대조 갱신 " + c2 + " (발견 " + seen2.Count + ")");
        return (seen1.Count == fix.Count && seen2.Count == fix.Count) ? 0 : 1;
    }
}
