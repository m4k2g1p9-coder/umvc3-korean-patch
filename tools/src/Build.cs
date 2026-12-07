using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

// UMVC3 한국어 패치 재빌드
// 사용법: build.exe <프로젝트루트> <출력루트> [newglyphs.tsv] [글꼴교체폴더]
//  - 입력 ARC: <프로젝트루트>/패치/nativePCx64/... (기존 패치본)
//  - 도구/final_ko.tsv 의 flag==fix 행만 다시 인코딩해 반영 (base/hold 행은 기존 패치 코드 그대로 유지)
//  - en_empty==1(일본어 기준 · 대조용) 및 더미 행은 기존 정책대로 건드리지 않음
//  - newglyphs.tsv: code<TAB>char (새로 배정한 글리프 코드)
//  - 글꼴교체폴더: <entry 경로>.<TYPEHEX> 파일이 있으면 해당 ARC 항목 데이터를 교체 (예: ui/font/nrodinpro_BM_HQ_NOMIP.1DB58B09)
public static class Build {
    static string TsvUnescape(string s) {
        var sb = new StringBuilder();
        for (int i = 0; i < s.Length; i++) {
            if (s[i] == '\\' && i + 1 < s.Length) {
                if (s[i + 1] == 'n') { sb.Append('\n'); i++; continue; }
                if (s[i + 1] == '\\') { sb.Append('\\'); i++; continue; }
            }
            sb.Append(s[i]);
        }
        return sb.ToString();
    }
    static string RawSig(ushort[] b) {
        return string.Join(",", b.Where(c => c >= 0xE000 && c != 0xFFFE).Select(c => c.ToString("X4")).ToArray());
    }
    public static int Main(string[] a) {
        string root = a[0], outRoot = a[1];
        string tools = Path.Combine(root, "도구");
        var cm = Charmap.Load(Path.Combine(tools, "charmap.tsv"));
        if (a.Length > 2 && a[2] != "-") {
            foreach (var line in File.ReadAllLines(a[2], Encoding.UTF8)) {
                if (line.Length == 0 || line[0] == '#') continue;
                var p = line.Split('\t');
                ushort code = Convert.ToUInt16(p[0], 16);
                if (cm.CodeToChar.ContainsKey(code)) throw new Exception("이미 사용 중인 코드 " + p[0]);
                cm.Add(p[1][0], code);
            }
        }
        string overrideDir = (a.Length > 3 && a[3] != "-") ? a[3] : null;
        // a[4]: reloc.tsv (OLD<TAB>NEW 글리프 코드 재배치), a[5]: 입력 ARC 폴더(기본 패치)
        var reloc = new Dictionary<ushort, ushort>();
        if (a.Length > 4 && a[4] != "-") foreach (var rl in File.ReadAllLines(a[4])) { if (rl.Length == 0 || rl[0] == (char)35) continue; var rp = rl.Split((char)9); reloc[Convert.ToUInt16(rp[0], 16)] = Convert.ToUInt16(rp[1], 16); }
        string inDir = a.Length > 5 ? a[5] : Path.Combine(root, "패치");

        // final_ko.tsv
        var rows = new Dictionary<string, Dictionary<int, string[]>>(); // prefix -> index -> cols
        foreach (var line in File.ReadAllLines(Path.Combine(tools, "final_ko.tsv"), Encoding.UTF8).Skip(1)) {
            var p = line.Split('\t');
            int c = p[0].LastIndexOf(':');
            string prefix = p[0].Substring(0, c); int idx = int.Parse(p[0].Substring(c + 1));
            if (!rows.ContainsKey(prefix)) rows[prefix] = new Dictionary<int, string[]>();
            rows[prefix][idx] = p;
        }

        // msdmap.tsv
        var map = File.ReadAllLines(Path.Combine(tools, "msdmap.tsv"), Encoding.UTF8).Skip(1).Select(l => l.Split('\t')).ToList();
        var arcs = new Dictionary<string, List<ArcEntry>>(); var vers = new Dictionary<string, ushort>();
        foreach (var arcRel in map.Select(m => m[1]).Distinct()) {
            ushort v; arcs[arcRel] = Arc.Read(Path.Combine(inDir, arcRel), out v); vers[arcRel] = v;
        }
        if (overrideDir != null && !arcs.ContainsKey("nativePCx64/ui/cmn.arc")) {
            ushort v; arcs["nativePCx64/ui/cmn.arc"] = Arc.Read(Path.Combine(inDir, "nativePCx64/ui/cmn.arc"), out v); vers["nativePCx64/ui/cmn.arc"] = v;
        }

        int applied = 0, unchangedBaseMismatch = 0, skippedEnEmpty = 0, skippedDummy = 0, changedMsgs = 0;
        var missing = new SortedSet<char>();
        var log = new StringBuilder();
        foreach (var m in map) {
            string prefix = m[0], arcRel = m[1], entry = m[2];
            var e = arcs[arcRel].Single(x => x.Name == entry);
            var msgs = Msd.Read(e.Data);
            Dictionary<int, string[]> pr;
            if (!rows.TryGetValue(prefix, out pr)) throw new Exception("final_ko에 없음: " + prefix);
            if (pr.Count != msgs.Count) throw new Exception("행 수 불일치 " + prefix);
            bool first = m[4] == "yes" || !map.Any(x => x[0] == prefix && x != m && map.IndexOf(x) < map.IndexOf(m));
            for (int i = 0; i < msgs.Count; i++) {
                var r = pr[i];
                string flag = r[2], kind = r[3], enEmpty = r[4];
                var oldBody = Msd.Body(msgs[i]);
                if (flag != "fix") {
                    // 검증: base 행 재인코딩이 기존 패치와 일치하는지 (더미·대조용·제작진 공백 차이 제외)
                    if (enEmpty == "0" && kind != "더미") {
                        var tmp = new HashSet<char>();
                        var re = cm.Encode(TsvUnescape(r[1]), tmp);
                        if (tmp.Count == 0 && !re.SequenceEqual(oldBody)) unchangedBaseMismatch++;
                    }
                    continue;
                }
                if (enEmpty == "1") { skippedEnEmpty++; continue; }
                if (kind == "더미") { skippedDummy++; continue; }
                var miss = new SortedSet<char>();
                var nb = cm.Encode(TsvUnescape(r[1]), miss);
                if (miss.Count > 0) { foreach (var ch in miss) missing.Add(ch); continue; }
                if (RawSig(nb).Split(',').OrderBy(x => x).SequenceEqual(RawSig(oldBody).Split(',').OrderBy(x => x)) == false)
                    throw new Exception("제어 코드 불일치 " + r[0] + " old=" + RawSig(oldBody) + " new=" + RawSig(nb));
                if (!nb.SequenceEqual(oldBody)) {
                    msgs[i] = Msd.WithEnd(nb, Msd.Padding(msgs[i]));
                    changedMsgs++;
                    if (m[4] == "yes" || true) log.AppendLine(arcRel + "\t" + r[0] + "\t" + cm.Decode(oldBody) + "\t=>\t" + cm.Decode(nb));
                }
                applied++;
            }
            if (reloc.Count > 0) foreach (var mm in msgs) for (int q = 0; q < mm.Length; q++) { ushort nc; if (reloc.TryGetValue(mm[q], out nc)) mm[q] = nc; }
            e.Data = Msd.Write(msgs);
        }
        if (missing.Count > 0) {
            Console.WriteLine("글리프 없는 글자 " + missing.Count + "개: " + new string(missing.ToArray()));
            File.WriteAllText(Path.Combine(outRoot, "missing_chars.txt"), new string(missing.ToArray()), Encoding.UTF8);
            return 2;
        }

        int overridden = 0;
        if (overrideDir != null) {
            foreach (var kv in arcs) foreach (var e in kv.Value) {
                string f = Path.Combine(overrideDir, e.Name.Replace('\\', Path.DirectorySeparatorChar) + "." + e.Type.ToString("X8"));
                if (File.Exists(f)) { e.Data = File.ReadAllBytes(f); overridden++; Console.WriteLine("교체: " + kv.Key + " :: " + e.Name); }
            }
        }

        foreach (var kv in arcs) {
            string op = Path.Combine(outRoot, kv.Key);
            Directory.CreateDirectory(Path.GetDirectoryName(op));
            Arc.Write(op, vers[kv.Key], kv.Value);
            ushort v; Arc.Read(op, out v); // 재읽기 검증
        }
        File.WriteAllText(Path.Combine(outRoot, "build_log.tsv"), log.ToString(), Encoding.UTF8);
        Console.WriteLine(string.Format("수정 반영 {0}건(메시지 사본 기준 변경 {1}), 대조용 건너뜀 {2}, 더미 건너뜀 {3}, base 재인코딩 불일치 {4}, 글꼴 교체 {5}",
            applied, changedMsgs, skippedEnEmpty, skippedDummy, unchangedBaseMismatch, overridden));
        return 0;
    }
}
