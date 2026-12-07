using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

// 새 빌드(a[1])와 기존 패치(a[0]) ARC 비교 + 최종 문장 디코드 검증
// 사용법: verify.exe <기존 패치 루트(패치)> <새 빌드 루트> <charmap.tsv> <newglyphs.tsv> <final_ko.tsv> <msdmap.tsv>
public static class Verify {
    public static int Main(string[] a) {
        var cm = Charmap.Load(a[2]); Dictionary<ushort, ushort> rel0 = null;
        foreach (var l in File.ReadAllLines(a[3], Encoding.UTF8)) { var p = l.Split('\t'); cm.Add(p[1][0], Convert.ToUInt16(p[0], 16)); }
        int bad = 0;
        foreach (var arc in Directory.GetFiles(Path.Combine(a[1], "nativePCx64"), "*.arc", SearchOption.AllDirectories)) {
            string rel = arc.Substring(a[1].Length).TrimStart((char)92, '/');
            ushort v1, v2; var o = Arc.Read(Path.Combine(a[0], rel), out v1); var n = Arc.Read(arc, out v2);
            if (o.Count != n.Count || v1 != v2) { Console.WriteLine("항목 수 불일치 " + rel); bad++; continue; }
            int changed = 0; var names = new List<string>();
            for (int i = 0; i < o.Count; i++) {
                if (o[i].Name != n[i].Name || o[i].Type != n[i].Type || o[i].Flags != n[i].Flags) { Console.WriteLine("메타 불일치 " + rel + " " + i); bad++; }
                if (!o[i].Data.SequenceEqual(n[i].Data)) { changed++; names.Add(n[i].Name.Substring(n[i].Name.LastIndexOf((char)92) + 1)); }
            }
            Console.WriteLine(rel + ": 항목 " + n.Count + ", 변경 " + changed + " [" + string.Join(" ", names.ToArray()) + "]");
        }
        // 디코드 검증: fix 행(게임 반영 대상)이 최종 문장과 정확히 일치하는지
        var rows = File.ReadAllLines(a[4], Encoding.UTF8).Skip(1).Select(l => l.Split('\t')).ToList();
        var map = File.ReadAllLines(a[5], Encoding.UTF8).Skip(1).Select(l => l.Split('\t')).ToList();
        var cache = new Dictionary<string, List<ArcEntry>>();
        int ok = 0, mism = 0;
        foreach (var m in map) {
            List<ArcEntry> es; if (!cache.TryGetValue(m[1], out es)) { ushort v; es = Arc.Read(Path.Combine(a[1], m[1]), out v); cache[m[1]] = es; }
            var msgs = Msd.Read(es.Single(x => x.Name == m[2]).Data);
            foreach (var r in rows.Where(r => r[0].StartsWith(m[0] + ":") && r[0].LastIndexOf(':') == m[0].Length && r[2] == "fix" && r[4] == "0" && r[3] != "더미")) {
                int idx = int.Parse(r[0].Substring(m[0].Length + 1));
                var sb = new StringBuilder(); string s = r[1];
                for (int k = 0; k < s.Length; k++) {
                    if (s[k] == (char)92 && k + 1 < s.Length && (s[k + 1] == 'n' || s[k + 1] == (char)92)) { sb.Append(s[k + 1] == 'n' ? '\n' : (char)92); k++; }
                    else sb.Append(s[k]);
                }
                var want = cm.Encode(sb.ToString());
                if (a.Length > 6) { if (rel0 == null) { rel0 = new Dictionary<ushort, ushort>(); foreach (var rl in File.ReadAllLines(a[6])) { var rp = rl.Split((char)9); rel0[Convert.ToUInt16(rp[0], 16)] = Convert.ToUInt16(rp[1], 16); } } for (int q = 0; q < want.Length; q++) { ushort nc; if (rel0.TryGetValue(want[q], out nc)) want[q] = nc; } }
                if (Msd.Body(msgs[idx]).SequenceEqual(want)) ok++; else { mism++; if (mism < 10) Console.WriteLine("불일치 " + r[0] + " @" + m[1]); }
            }
        }
        Console.WriteLine("fix 행 검증: 일치 " + ok + ", 불일치 " + mism + ", 구조 오류 " + bad);
        return (mism == 0 && bad == 0) ? 0 : 1;
    }
}
