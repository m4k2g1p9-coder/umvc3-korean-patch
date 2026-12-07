using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

// ULTIMATE MARVEL VS. CAPCOM 3 (Steam) 한국어 패치 적용기.
//
// 이 파일과 .kpatch 파일에는 게임 원본 데이터가 들어 있지 않습니다. 사용자의 원본 ARC를 읽어 항목별로 풀고,
// .kpatch에 적힌 차분(원본에서 복사할 구간 + 새로 넣을 바이트)을 적용해 패치된 ARC를 다시 만듭니다.
// install.ps1이 실행할 때 컴파일하므로 C# 5 문법만 씁니다.
//
// .kpatch 형식 (리틀 엔디언)
//   "UMK3KOP1", u32 rawLen, u32 compLen, deflate(payload), sha256(payload)
//   payload:
//     str label
//     u16 permCount, permCount x { u16 from, u16 to }      다른 언어 MSD에 적용하는 글리프 코드 교환표
//     u16 arcCount, arcCount x {
//       str relPath, byte[32] originalFileSha256, byte[32] patchedContentHash,
//       u8 prevCount, prevCount x byte[32]                 이 패치의 이전 빌드 내용 해시 (업그레이드용)
//       u16 version, u16 entryCount,
//       entryCount x {
//         str name, u32 type, u32 flags, byte[32] sha256(target), u8 mode (0 SAME / 1 PERMMSD / 2 DELTA),
//         u8 baseArc (255 = 없음), str baseName, u32 baseType,
//         mode 2: u32 targetLen, u32 opCount, opCount x { u8 kind; 0 COPY: u32 srcOff, u32 len; 1 DATA: u32 len, bytes }
//       }
//     }
//   str = u16 길이 + UTF-8
public class KArcEntry { public string Name; public uint Type; public uint Flags; public byte[] Data; }

public class KPatchEntry {
    public string Name; public uint Type; public uint Flags; public byte[] Sha; public int Mode;
    public int BaseArc = 255; public string BaseName; public uint BaseType; public int TargetLen; public int OpCount; public byte[] Ops;
}
public class KPatchArc {
    public string Rel; public byte[] OriginalSha; public byte[] ContentHash; public List<byte[]> Previous = new List<byte[]>();
    public ushort Version; public List<KPatchEntry> Entries = new List<KPatchEntry>();
}
public class KPatchFile { public string Label; public Dictionary<ushort, ushort> Perm = new Dictionary<ushort, ushort>(); public List<KPatchArc> Arcs = new List<KPatchArc>(); }
// State: original | patched | oldpatch (이 패치의 이전 빌드) | other (이 패치가 모르는 파일) | missing
public class KFileState { public string Rel; public string State; public bool Backup; }

public static class KoPatch {
    public const uint MsdType = 0x5B55F5B1;
    public const string BackupDirName = "_korean_patch_backup";
    public static Action<string> Log;
    static readonly byte[] Magic = Encoding.ASCII.GetBytes("UMK3KOP1");
    static void Say(string s) { if (Log != null) Log(s); }

    // ---------------------------------------------------------------- 해시
    static HashAlgorithm NewSha() {
        try { return SHA256.Create(); }
        catch (Exception) {
            // FIPS 정책이 켜진 구형 .NET Framework에서는 기본 구현이 막혀 있어 시스템 구현을 이름으로 찾습니다.
            return (HashAlgorithm)CryptoConfig.CreateFromName("System.Security.Cryptography.SHA256CryptoServiceProvider");
        }
    }
    public static byte[] Sha(byte[] d) { using (var h = NewSha()) return h.ComputeHash(d); }
    public static string Hex(byte[] b) { var sb = new StringBuilder(); foreach (byte x in b) sb.Append(x.ToString("x2")); return sb.ToString(); }
    public static bool Same(byte[] a, byte[] b) {
        if (a == null || b == null || a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
        return true;
    }
    // 압축 결과와 무관하게 ARC의 내용만으로 계산하는 해시 (항목 순서, 이름, 종류, 플래그, 데이터).
    // 같은 내용을 다시 압축하면 .NET 버전에 따라 파일 바이트가 달라질 수 있어서, 패치된 파일은 이 해시로 알아봅니다.
    public static byte[] ContentHash(ushort version, List<KArcEntry> es) {
        var ms = new MemoryStream(); var w = new BinaryWriter(ms);
        w.Write(version); w.Write(es.Count);
        foreach (var e in es) { byte[] n = Encoding.ASCII.GetBytes(e.Name); w.Write(n.Length); w.Write(n); w.Write(e.Type); w.Write(e.Flags); w.Write(Sha(e.Data)); }
        w.Flush(); return Sha(ms.ToArray());
    }

    // ---------------------------------------------------------------- ARC (MT Framework v7)
    //   "ARC\0", u16 version, u16 count, count x { char name[64], u32 type, u32 compSize, u32 rawSize | flags, u32 offset }, zlib 데이터
    public static List<KArcEntry> ReadArc(byte[] f, out ushort version) {
        if (f.Length < 8 || f[0] != 'A' || f[1] != 'R' || f[2] != 'C' || f[3] != 0) throw new Exception("ARC 파일이 아닙니다.");
        version = BitConverter.ToUInt16(f, 4);
        int n = BitConverter.ToUInt16(f, 6);
        if (8 + n * 80 > f.Length) throw new Exception("ARC 머리말이 잘렸습니다.");
        var list = new List<KArcEntry>(n);
        for (int i = 0; i < n; i++) {
            int p = 8 + i * 80;
            var e = new KArcEntry();
            int z = 0; while (z < 64 && f[p + z] != 0) z++;
            e.Name = Encoding.ASCII.GetString(f, p, z);
            e.Type = BitConverter.ToUInt32(f, p + 64);
            uint comp = BitConverter.ToUInt32(f, p + 68);
            uint s = BitConverter.ToUInt32(f, p + 72);
            uint raw = s & 0x1FFFFFFF; e.Flags = s & 0xE0000000;
            uint off = BitConverter.ToUInt32(f, p + 76);
            if ((long)off + comp > f.Length || comp < 6) throw new Exception("ARC 항목 범위 오류: " + e.Name);
            e.Data = Inflate(f, (int)off, (int)comp, (int)raw);
            if (e.Data.Length != raw) throw new Exception("ARC 항목 크기 불일치: " + e.Name);
            list.Add(e);
        }
        return list;
    }
    static byte[] Inflate(byte[] buf, int off, int len, int rawHint) {
        using (var ms = new MemoryStream(buf, off + 2, len - 2))
        using (var ds = new DeflateStream(ms, CompressionMode.Decompress))
        using (var o = new MemoryStream(rawHint > 0 ? rawHint : 16)) { ds.CopyTo(o); return o.ToArray(); }
    }
    static byte[] Deflate(byte[] data) {
        var o = new MemoryStream();
        o.WriteByte(0x78); o.WriteByte(0xDA);
        using (var ds = new DeflateStream(o, CompressionLevel.Optimal, true)) ds.Write(data, 0, data.Length);
        uint a = 1, b = 0;
        foreach (byte x in data) { a = (a + x) % 65521; b = (b + a) % 65521; }
        uint ad = (b << 16) | a;
        o.WriteByte((byte)(ad >> 24)); o.WriteByte((byte)(ad >> 16)); o.WriteByte((byte)(ad >> 8)); o.WriteByte((byte)ad);
        return o.ToArray();
    }
    public static byte[] WriteArc(ushort version, List<KArcEntry> entries) {
        int headerEnd = 8 + entries.Count * 80;
        int dataStart = 0x8000; while (dataStart < headerEnd) dataStart += 0x8000;
        var o = new MemoryStream(); var bw = new BinaryWriter(o);
        bw.Write(new byte[] { (byte)'A', (byte)'R', (byte)'C', 0 }); bw.Write(version); bw.Write((ushort)entries.Count);
        var comp = new List<byte[]>();
        uint off = (uint)dataStart;
        foreach (var e in entries) {
            byte[] c = Deflate(e.Data); comp.Add(c);
            byte[] nm = new byte[64]; byte[] nb = Encoding.ASCII.GetBytes(e.Name);
            if (nb.Length > 63) throw new Exception("항목 이름이 너무 깁니다: " + e.Name);
            Array.Copy(nb, nm, nb.Length);
            bw.Write(nm); bw.Write(e.Type); bw.Write((uint)c.Length); bw.Write((uint)e.Data.Length | e.Flags); bw.Write(off);
            off += (uint)c.Length;
        }
        bw.Flush();
        while (o.Length < dataStart) o.WriteByte(0);
        foreach (var c in comp) o.Write(c, 0, c.Length);
        return o.ToArray();
    }

    // ---------------------------------------------------------------- .kpatch 읽기
    static string RStr(BinaryReader r) { int n = r.ReadUInt16(); return Encoding.UTF8.GetString(r.ReadBytes(n)); }
    // 패치 내용과 만들 항목 하나의 크기 상한 (실제 값은 각각 약 15MB, 8MB)
    const int MaxLen = 256 << 20;
    public static KPatchFile Load(string path) {
        try { return LoadChecked(path); }
        catch (EndOfStreamException) { throw new Exception("패치 파일이 손상되었습니다 (구조 오류). 다시 내려받아 주세요."); }
    }
    static KPatchFile LoadChecked(string path) {
        byte[] f = File.ReadAllBytes(path);
        if (f.Length < 48) throw new Exception("패치 파일이 손상되었습니다 (너무 짧음). 다시 내려받아 주세요.");
        for (int i = 0; i < 8; i++) if (f[i] != Magic[i]) throw new Exception("패치 파일 형식이 아닙니다.");
        int rawLen = BitConverter.ToInt32(f, 8), compLen = BitConverter.ToInt32(f, 12);
        if (rawLen <= 0 || rawLen > MaxLen || compLen <= 0 || 16 + (long)compLen + 32 != f.Length) throw new Exception("패치 파일이 손상되었습니다 (길이 불일치). 다시 내려받아 주세요.");
        byte[] raw = new byte[rawLen];
        try {
            using (var ms = new MemoryStream(f, 16, compLen))
            using (var ds = new DeflateStream(ms, CompressionMode.Decompress)) {
                int p = 0, n;
                while (p < rawLen && (n = ds.Read(raw, p, rawLen - p)) > 0) p += n;
                if (p != rawLen) throw new Exception("short");
            }
        } catch (Exception) { throw new Exception("패치 파일이 손상되었습니다 (압축 해제 실패). 다시 내려받아 주세요."); }
        byte[] want = new byte[32]; Array.Copy(f, 16 + compLen, want, 0, 32);
        if (!Same(Sha(raw), want)) throw new Exception("패치 파일이 손상되었습니다 (해시 불일치). 다시 내려받아 주세요.");
        var pf = new KPatchFile();
        var r = new BinaryReader(new MemoryStream(raw));
        pf.Label = RStr(r);
        int pc = r.ReadUInt16();
        for (int i = 0; i < pc; i++) { ushort a = r.ReadUInt16(), b = r.ReadUInt16(); pf.Perm[a] = b; }
        int ac = r.ReadUInt16();
        if (ac == 0) throw new Exception("패치 파일에 바꿀 파일이 없습니다.");
        for (int i = 0; i < ac; i++) {
            var pa = new KPatchArc();
            pa.Rel = RStr(r); pa.OriginalSha = r.ReadBytes(32); pa.ContentHash = r.ReadBytes(32);
            int pv = r.ReadByte(); for (int k = 0; k < pv; k++) pa.Previous.Add(r.ReadBytes(32));
            pa.Version = r.ReadUInt16();
            int ec = r.ReadUInt16();
            for (int k = 0; k < ec; k++) {
                var e = new KPatchEntry();
                e.Name = RStr(r); e.Type = r.ReadUInt32(); e.Flags = r.ReadUInt32(); e.Sha = r.ReadBytes(32); e.Mode = r.ReadByte();
                e.BaseArc = r.ReadByte(); e.BaseName = RStr(r); e.BaseType = r.ReadUInt32();
                if (e.Mode == 2) {
                    e.TargetLen = r.ReadInt32(); e.OpCount = r.ReadInt32();
                    if (e.TargetLen < 0 || e.TargetLen > MaxLen || e.OpCount < 0) throw new Exception("패치 파일에 잘못된 길이가 있습니다.");
                    long start = r.BaseStream.Position;
                    for (int q = 0; q < e.OpCount; q++) {
                        int kind = r.ReadByte();
                        if (kind == 0) { r.ReadUInt32(); r.ReadUInt32(); }
                        else if (kind == 1) {
                            int len = r.ReadInt32();
                            if (len < 0 || r.BaseStream.Position + len > raw.Length) throw new Exception("패치 파일에 잘못된 길이가 있습니다.");
                            r.BaseStream.Position += len;
                        }
                        else throw new Exception("패치 파일에 알 수 없는 명령이 있습니다.");
                    }
                    long end = r.BaseStream.Position;
                    e.Ops = new byte[end - start]; Array.Copy(raw, start, e.Ops, 0, e.Ops.Length);
                } else if (e.Mode != 0 && e.Mode != 1) throw new Exception("패치 파일에 알 수 없는 방식이 있습니다.");
                pa.Entries.Add(e);
            }
            CheckRel(pa.Rel);
            pf.Arcs.Add(pa);
        }
        if (r.BaseStream.Position != raw.Length) throw new Exception("패치 파일 끝에 남는 데이터가 있습니다.");
        return pf;
    }
    public static string Label(string patchPath) { return Load(patchPath).Label; }

    // ---------------------------------------------------------------- 차분 적용
    static byte[] ApplyDelta(KPatchEntry e, byte[] b) {
        byte[] t = new byte[e.TargetLen]; int pos = 0;
        var r = new BinaryReader(new MemoryStream(e.Ops));
        for (int q = 0; q < e.OpCount; q++) {
            int kind = r.ReadByte();
            if (kind == 0) {
                long so = r.ReadUInt32(), len = r.ReadUInt32();
                if (b == null || so + len > b.Length || pos + len > t.Length) throw new Exception("차분 범위 오류: " + e.Name);
                Buffer.BlockCopy(b, (int)so, t, pos, (int)len); pos += (int)len;
            } else {
                int len = r.ReadInt32();
                if (pos + (long)len > t.Length) throw new Exception("차분 범위 오류: " + e.Name);
                byte[] d = r.ReadBytes(len); Buffer.BlockCopy(d, 0, t, pos, len); pos += len;
            }
        }
        if (pos != t.Length) throw new Exception("차분 길이 오류: " + e.Name);
        return t;
    }
    // MSD: "MSD\0", u32 count, count x { u32 len, u16 code[len] }. 0xE000 이상은 제어 코드이므로 건드리지 않습니다.
    public static byte[] PermMsd(byte[] b, Dictionary<ushort, ushort> perm) {
        if (b.Length < 8 || b[0] != 'M' || b[1] != 'S' || b[2] != 'D' || b[3] != 0) throw new Exception("MSD가 아닙니다.");
        byte[] t = (byte[])b.Clone();
        int n = BitConverter.ToInt32(b, 4), p = 8;
        for (int i = 0; i < n; i++) {
            if (p + 4 > b.Length) throw new Exception("MSD 범위 오류");
            int len = BitConverter.ToInt32(b, p); p += 4;
            if (len < 0 || p + (long)len * 2 > b.Length) throw new Exception("MSD 범위 오류");
            for (int j = 0; j < len; j++, p += 2) {
                ushort c = BitConverter.ToUInt16(b, p), m;
                if (c < 0xE000 && perm.TryGetValue(c, out m)) { t[p] = (byte)m; t[p + 1] = (byte)(m >> 8); }
            }
        }
        if (p != b.Length) throw new Exception("MSD 끝에 남는 데이터가 있습니다.");
        return t;
    }
    static KArcEntry Find(List<KArcEntry> es, string name, uint type) {
        foreach (var e in es) if (e.Type == type && e.Name == name) return e;
        return null;
    }
    // originals[i] = 패치 파일의 i번째 ARC에 해당하는 원본 ARC의 항목들 (필요 없는 ARC는 null)
    public static List<KArcEntry> BuildArc(KPatchFile pf, int arcIndex, List<KArcEntry>[] originals) {
        var pa = pf.Arcs[arcIndex]; var outp = new List<KArcEntry>(pa.Entries.Count);
        foreach (var pe in pa.Entries) {
            byte[] b = null;
            if (pe.BaseArc != 255) {
                if (pe.BaseArc >= originals.Length || originals[pe.BaseArc] == null) throw new Exception("원본 ARC가 준비되지 않았습니다: " + pe.Name);
                var be = Find(originals[pe.BaseArc], pe.BaseName, pe.BaseType);
                if (be == null) throw new Exception("원본에서 항목을 찾지 못했습니다: " + pe.BaseName);
                b = be.Data;
            }
            byte[] t;
            if (pe.Mode == 0) { if (b == null) throw new Exception("기준 항목 없음: " + pe.Name); t = b; }
            else if (pe.Mode == 1) { if (b == null) throw new Exception("기준 항목 없음: " + pe.Name); t = PermMsd(b, pf.Perm); }
            else t = ApplyDelta(pe, b);
            if (!Same(Sha(t), pe.Sha)) throw new Exception("만든 항목이 패치와 다릅니다: " + pe.Name);
            outp.Add(new KArcEntry { Name = pe.Name, Type = pe.Type, Flags = pe.Flags, Data = t });
        }
        if (!Same(ContentHash(pa.Version, outp), pa.ContentHash)) throw new Exception("만든 ARC가 패치와 다릅니다: " + pa.Rel);
        return outp;
    }

    // ---------------------------------------------------------------- 설치 / 복원 / 상태
    static string GamePath(string root, string rel) { return Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)); }
    static string BackupPath(string root, string rel) { return Path.Combine(Path.Combine(root, BackupDirName), rel.Replace('/', Path.DirectorySeparatorChar)); }
    static void CheckRel(string rel) {
        if (!rel.StartsWith("nativePCx64/") || !rel.EndsWith(".arc")) throw new Exception("패치 파일에 예상 밖 경로가 있습니다: " + rel);
        foreach (char c in rel)
            if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '/' || c == '.'))
                throw new Exception("패치 파일에 예상 밖 경로가 있습니다: " + rel);
        if (rel.Contains("..") || rel.Contains("//")) throw new Exception("패치 파일에 예상 밖 경로가 있습니다: " + rel);
    }
    static string StateOf(KPatchArc pa, byte[] file) {
        if (file == null) return "missing";
        if (Same(Sha(file), pa.OriginalSha)) return "original";
        try {
            ushort v; var es = ReadArc(file, out v); byte[] h = ContentHash(v, es);
            if (Same(h, pa.ContentHash)) return "patched";
            foreach (byte[] pv in pa.Previous) if (Same(h, pv)) return "oldpatch";
        } catch (Exception) { }
        return "other";
    }
    static byte[] ReadOrNull(string p) {
        if (!File.Exists(p)) return null;
        try { return File.ReadAllBytes(p); }
        catch (IOException ex) { throw new Exception("파일을 읽지 못했습니다: " + p + "\n게임이나 다른 프로그램이 이 파일을 쓰고 있으면 종료하고 다시 시도해 주세요." + Why(ex)); }
        catch (UnauthorizedAccessException ex) { throw new Exception("파일을 읽지 못했습니다: " + p + "\n파일을 읽을 권한이 없습니다. 백신 프로그램이 막았을 수 있으니 차단 기록을 확인해 주세요." + Why(ex)); }
    }
    // 정전 같은 비정상 종료에도 내용이 남도록 디스크에 끝까지 쓴 뒤에 돌아옵니다.
    static void WriteDurable(string path, byte[] data) {
        if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal);
        using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough)) {
            fs.Write(data, 0, data.Length);
            fs.Flush(true);
        }
    }
    static byte[] BackupOrNull(KPatchArc pa, string root) {
        byte[] b = ReadOrNull(BackupPath(root, pa.Rel));
        return (b != null && Same(Sha(b), pa.OriginalSha)) ? b : null;
    }
    const string VerifyHint = "\nSteam 라이브러리에서 게임을 우클릭 → 속성 → 설치된 파일 → '게임 파일 무결성 검사'를 실행하면 원본으로 돌아갑니다.";
    const string AccessHint = "\n파일을 쓸 권한이 없습니다. 게임 폴더나 파일이 읽기 전용이거나, 백신 프로그램이 막았을 수 있습니다." +
        "\n백신의 차단 기록을 확인하거나 install.bat 을 마우스 오른쪽 단추 → '관리자 권한으로 실행'으로 다시 실행해 보세요.";
    static string Why(Exception ex) { return "\n(" + ex.Message + ")"; }
    static string WhyWrite(Exception ex) { return (ex is UnauthorizedAccessException ? AccessHint : "") + Why(ex); }
    static string MissingMessage(string rel) { return "게임 파일이 없습니다: " + rel + "\n게임 설치 폴더가 맞는지 확인해 주세요." + VerifyHint; }

    public static List<KFileState> Check(string gameRoot, string patchPath) {
        var pf = Load(patchPath); var res = new List<KFileState>();
        foreach (var pa in pf.Arcs)
            res.Add(new KFileState { Rel = pa.Rel, State = StateOf(pa, ReadOrNull(GamePath(gameRoot, pa.Rel))), Backup = BackupOrNull(pa, gameRoot) != null });
        return res;
    }

    // ---------------------------------------------------------------- 임시 파일
    // 교체 중에 쓰는 이름: <파일>.<8자리>.kotmp (새 내용), .koprev (바꾸기 전 파일), .konew (되돌릴 때 치운 새 파일)
    static bool TryDelete(string f) {
        try { if (File.Exists(f)) { File.SetAttributes(f, FileAttributes.Normal); File.Delete(f); } return true; }
        catch (Exception) { return false; }
    }
    static List<string> StaleFiles(string root, KPatchArc pa) {
        string dst = GamePath(root, pa.Rel), dir = Path.GetDirectoryName(dst), name = Path.GetFileName(dst);
        var l = new List<string>();
        if (!Directory.Exists(dir)) return l;
        var re = new System.Text.RegularExpressions.Regex("^" + System.Text.RegularExpressions.Regex.Escape(name) + @"\.[0-9a-f]{8}\.(kotmp|konew|koprev)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        foreach (string f in Directory.GetFiles(dir, name + ".*")) if (re.IsMatch(Path.GetFileName(f))) l.Add(f);
        l.Sort(StringComparer.OrdinalIgnoreCase);
        return l;
    }
    public static int StaleCount(string gameRoot, string patchPath) {
        int c = 0; foreach (var pa in Load(patchPath).Arcs) c += StaleFiles(gameRoot, pa).Count; return c;
    }
    // 이전 실행이 중간에 끊겨 남은 임시 파일을 정리합니다. 원본을 잃지 않도록:
    //  - 게임 파일이 없고 .koprev가 있으면 그 파일을 제자리로 돌려놓습니다 (끊기기 전 상태).
    //  - .koprev가 원본인데 검증된 백업이 없으면 먼저 백업으로 저장합니다.
    //  - 게임 파일이 이 패치가 모르는 내용인데 .koprev가 아는 파일(원본·패치)이면 .koprev를 제자리로 돌려놓고,
    //    그 자리에 있던 파일은 지우지 않고 <파일>.<8자리>.koother 로 옆에 둡니다.
    static void CleanStale(KPatchFile pf, string root) {
        foreach (var pa in pf.Arcs) {
            string dst = GamePath(root, pa.Rel);
            foreach (string f in StaleFiles(root, pa)) {
                if (f.EndsWith(".koprev", StringComparison.OrdinalIgnoreCase)) {
                    if (!File.Exists(dst)) {
                        try { File.Move(f, dst); Say("중간에 끊긴 이전 실행에서 옮겨 둔 파일을 제자리로 돌려놓았습니다: " + pa.Rel); continue; }
                        catch (Exception ex) { throw new Exception("중간에 끊긴 이전 실행의 파일을 제자리로 돌려놓지 못했습니다: " + f + WhyWrite(ex)); }
                    }
                    byte[] b = ReadOrNull(f);
                    string ps = StateOf(pa, b);
                    if (ps == "original" && BackupOrNull(pa, root) == null) { SaveBackup(pa, root, b); Say("이전 실행이 남긴 원본을 백업 폴더에 저장했습니다: " + pa.Rel); }
                    if (ps != "other" && StateOf(pa, ReadOrNull(dst)) == "other") {
                        string keep = f.Substring(0, f.Length - ".koprev".Length) + ".koother";
                        try { File.Move(dst, keep); }
                        catch (Exception ex) { throw new Exception("중간에 끊긴 이전 실행의 파일을 제자리로 돌려놓지 못했습니다: " + f + WhyWrite(ex)); }
                        try { File.Move(f, dst); }
                        catch (Exception ex) {
                            try { File.Move(keep, dst); } catch (Exception) { }
                            throw new Exception("중간에 끊긴 이전 실행의 파일을 제자리로 돌려놓지 못했습니다: " + f + WhyWrite(ex));
                        }
                        Say("게임 파일이 이 패치가 모르는 내용이라, 이전 실행에서 옮겨 둔 파일을 제자리로 돌려놓았습니다: " + pa.Rel +
                            "\n  그 자리에 있던 파일은 지우지 않고 옮겨 두었습니다: " + keep);
                        continue;
                    }
                }
                if (TryDelete(f)) Say("이전 실행이 남긴 임시 파일을 지웠습니다: " + Path.GetFileName(f));
                else Say("임시 파일을 지우지 못했습니다 (다음 실행 때 다시 시도합니다): " + f);
            }
        }
    }
    static void SaveBackup(KPatchArc pa, string root, byte[] data) {
        string bp = BackupPath(root, pa.Rel);
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(bp));
            WriteDurable(bp, data);
        } catch (Exception ex) { throw new Exception("원본을 백업하지 못했습니다: " + bp + WhyWrite(ex)); }
        if (!Same(Sha(File.ReadAllBytes(bp)), pa.OriginalSha)) throw new Exception("백업 검증 실패: " + bp);
    }

    // 새 내용을 모두 임시 파일에 쓴 다음 이름만 바꿉니다. 도중에 실패하면 이미 바꾼 파일을 되돌립니다.
    // 게임 파일이 없던 자리(datas만 있음)는 새로 만들고, 되돌릴 때는 다시 지웁니다.
    static void ReplaceAll(List<string> dsts, List<byte[]> datas) {
        string stamp = Guid.NewGuid().ToString("N").Substring(0, 8);
        var tmps = new List<string>(); var prevs = new string[dsts.Count]; int done = 0;
        var stuck = new List<string>(); string at = null;
        try {
            for (int i = 0; i < dsts.Count; i++) {
                string t = dsts[i] + "." + stamp + ".kotmp"; tmps.Add(t);
                at = t; WriteDurable(t, datas[i]);
            }
            for (int i = 0; i < dsts.Count; i++) {
                at = dsts[i];
                if (File.Exists(dsts[i])) { string pv = dsts[i] + "." + stamp + ".koprev"; File.Move(dsts[i], pv); prevs[i] = pv; }
                try { File.Move(tmps[i], dsts[i]); }
                catch (Exception) {
                    if (prevs[i] != null) {
                        try { File.Move(prevs[i], dsts[i]); }
                        catch (Exception) { stuck.Add(dsts[i] + "  (원래 파일: " + prevs[i] + ")"); }
                    }
                    throw;
                }
                done++;
            }
        } catch (Exception ex) {
            for (int i = done - 1; i >= 0; i--) {
                // 새 파일을 먼저 옆으로 치우고 원래 파일을 제자리로 옮깁니다. 실패하면 새 파일을 다시 제자리에 둡니다.
                string aside = dsts[i] + "." + stamp + ".konew";
                try { File.Move(dsts[i], aside); }
                catch (Exception) { stuck.Add(dsts[i] + "  (새 파일이 그대로 남음" + (prevs[i] != null ? ", 원래 파일: " + prevs[i] : "") + ")"); continue; }
                if (prevs[i] == null) { TryDelete(aside); continue; }
                try { File.Move(prevs[i], dsts[i]); TryDelete(aside); }
                catch (Exception) {
                    try { File.Move(aside, dsts[i]); stuck.Add(dsts[i] + "  (새 파일이 그대로 남음, 원래 파일: " + prevs[i] + ")"); }
                    catch (Exception) { stuck.Add(dsts[i] + "  (파일 없음, 원래 파일: " + prevs[i] + ")"); }
                }
            }
            foreach (string t in tmps) TryDelete(t);
            string where = at != null ? "\n실패한 파일: " + at : "";
            if (stuck.Count == 0)
                throw new Exception("게임 파일을 바꾸지 못했습니다. 게임이 실행 중이면 종료하고 다시 시도해 주세요. 바꾼 파일은 모두 되돌렸습니다." + where + WhyWrite(ex));
            throw new Exception("게임 파일을 바꾸지 못했고, 다음 파일은 되돌리지 못했습니다:\n  " + string.Join("\n  ", stuck) + where +
                "\n게임과 백신 프로그램을 끈 뒤 restore.bat 을 실행하면 원본으로 되돌립니다." + VerifyHint + WhyWrite(ex));
        }
        foreach (string pv in prevs)
            if (pv != null && !TryDelete(pv)) Say("바꾸기 전 파일을 지우지 못했습니다 (다음 실행 때 다시 시도합니다): " + pv);
    }

    // 게임 폴더가 맞는지 한 번 더 봅니다. 게임을 지운 뒤 백업만 남은 폴더에 원본을 되살리지 않도록,
    // 바꿀 파일이 하나도 없거나 빠진 파일이 들어갈 폴더가 없으면 아무것도 바꾸지 않고 멈춥니다.
    static void CheckMissing(KPatchFile pf, string root, string[] states) {
        if (Array.TrueForAll(states, s => s == "missing")) throw new Exception(NoGameMessage(root));
        for (int i = 0; i < states.Length; i++)
            if (states[i] == "missing" && !Directory.Exists(Path.GetDirectoryName(GamePath(root, pf.Arcs[i].Rel))))
                throw new Exception(MissingMessage(pf.Arcs[i].Rel));
    }
    static string NoGameMessage(string root) {
        return "이 폴더에는 바꿀 게임 파일이 하나도 없습니다: " + root +
            "\n게임이 설치된 폴더가 맞는지 확인해 주세요. 게임을 지웠다면 다시 설치한 뒤 실행해 주세요.";
    }

    public static string Install(string gameRoot, string patchPath) {
        var pf = Load(patchPath); int n = pf.Arcs.Count;
        CleanStale(pf, gameRoot);
        var cur = new byte[n][]; var state = new string[n];
        Say("게임 파일 확인 중...");
        int todo = 0;
        for (int i = 0; i < n; i++) { cur[i] = ReadOrNull(GamePath(gameRoot, pf.Arcs[i].Rel)); state[i] = StateOf(pf.Arcs[i], cur[i]); }
        CheckMissing(pf, gameRoot, state);
        for (int i = 0; i < n; i++) {
            var pa = pf.Arcs[i];
            // 파일이 없어도 검증된 원본 백업이 있으면 (설치가 중간에 끊긴 경우) 백업으로 다시 만듭니다.
            if (state[i] == "missing" && BackupOrNull(pa, gameRoot) == null) throw new Exception(MissingMessage(pa.Rel));
            if (state[i] == "other")
                throw new Exception("이 패치가 모르는 파일입니다: " + pa.Rel +
                    "\n게임 버전이 다르거나 다른 패치·모드가 적용된 파일이라 건드리지 않았습니다." + VerifyHint + "\n그 뒤에 다시 설치해 주세요.");
            if (state[i] != "patched") todo++;
        }
        if (todo == 0) return "이미 한국어 패치(" + pf.Label + ")가 설치되어 있습니다. 바꾼 파일이 없습니다.";
        // 다시 만들 ARC와 그 ARC가 기준으로 삼는 ARC의 원본만 있으면 됩니다.
        var need = new bool[n];
        for (int i = 0; i < n; i++) {
            if (state[i] == "patched") continue;
            need[i] = true;
            foreach (var pe in pf.Arcs[i].Entries) if (pe.BaseArc != 255) { if (pe.BaseArc >= n) throw new Exception("패치 파일 오류: 기준 ARC 번호"); need[pe.BaseArc] = true; }
        }
        var orig = new byte[n][]; var origEntries = new List<KArcEntry>[n];
        for (int i = 0; i < n; i++) {
            if (!need[i]) continue;
            orig[i] = state[i] == "original" ? cur[i] : BackupOrNull(pf.Arcs[i], gameRoot);
            if (orig[i] == null)
                throw new Exception("원본 파일이 필요한데 찾지 못했습니다: " + pf.Arcs[i].Rel +
                    "\n이 파일은 이미 패치되어 있고 원본 백업(" + BackupDirName + ")이 없습니다." + VerifyHint + "\n그 뒤에 다시 설치해 주세요.");
            ushort v; origEntries[i] = ReadArc(orig[i], out v);
        }
        // 전부 메모리에서 만들고 검증한 뒤에만 게임 파일을 건드립니다.
        var dsts = new List<string>(); var datas = new List<byte[]>();
        for (int i = 0; i < n; i++) {
            if (state[i] == "patched") continue;
            Say("패치 만드는 중: " + pf.Arcs[i].Rel);
            var es = BuildArc(pf, i, origEntries);
            byte[] arc = WriteArc(pf.Arcs[i].Version, es);
            ushort v2; var back = ReadArc(arc, out v2);
            if (!Same(ContentHash(v2, back), pf.Arcs[i].ContentHash)) throw new Exception("다시 읽은 ARC가 패치와 다릅니다: " + pf.Arcs[i].Rel);
            dsts.Add(GamePath(gameRoot, pf.Arcs[i].Rel)); datas.Add(arc);
        }
        // 원본 백업 (이미 올바른 백업이 있으면 그대로 둡니다)
        int backed = 0;
        for (int i = 0; i < n; i++) {
            if (orig[i] == null || BackupOrNull(pf.Arcs[i], gameRoot) != null) continue;
            SaveBackup(pf.Arcs[i], gameRoot, orig[i]);
            backed++;
        }
        Say("게임 파일 교체 중...");
        ReplaceAll(dsts, datas);
        Say("설치 결과 확인 중...");
        for (int i = 0; i < n; i++)
            if (StateOf(pf.Arcs[i], ReadOrNull(GamePath(gameRoot, pf.Arcs[i].Rel))) != "patched") throw new Exception("설치 후 검증 실패: " + pf.Arcs[i].Rel);
        return "설치 완료 (" + pf.Label + "). 파일 " + dsts.Count + "개 교체, 원본 " + backed + "개 백업.\n원본 백업 위치: " + Path.Combine(gameRoot, BackupDirName);
    }

    public static string Restore(string gameRoot, string patchPath) {
        var pf = Load(patchPath);
        CleanStale(pf, gameRoot);
        var dsts = new List<string>(); var datas = new List<byte[]>();
        Say("게임 파일 확인 중...");
        // 모든 파일을 먼저 확인하고, 하나라도 되돌릴 수 없으면 아무 파일도 바꾸지 않습니다.
        var states = new string[pf.Arcs.Count];
        for (int i = 0; i < states.Length; i++) states[i] = StateOf(pf.Arcs[i], ReadOrNull(GamePath(gameRoot, pf.Arcs[i].Rel)));
        CheckMissing(pf, gameRoot, states);
        for (int i = 0; i < states.Length; i++) {
            var pa = pf.Arcs[i]; string st = states[i];
            if (st == "original") continue;
            byte[] b = BackupOrNull(pa, gameRoot);
            if (st == "missing" && b == null) throw new Exception(MissingMessage(pa.Rel));
            if (st == "other") throw new Exception("이 패치가 모르는 파일이라 건드리지 않았습니다: " + pa.Rel + VerifyHint);
            if (b == null) throw new Exception("원본 백업이 없어 복원하지 않았습니다: " + pa.Rel + VerifyHint);
            dsts.Add(GamePath(gameRoot, pa.Rel)); datas.Add(b);
        }
        if (dsts.Count == 0) return "이미 원본 상태입니다. 바꾼 파일이 없습니다.";
        Say("원본으로 되돌리는 중...");
        ReplaceAll(dsts, datas);
        foreach (var pa in pf.Arcs)
            if (StateOf(pa, ReadOrNull(GamePath(gameRoot, pa.Rel))) != "original") throw new Exception("복원 후 검증 실패: " + pa.Rel);
        return "원본 복원 완료. 파일 " + dsts.Count + "개를 되돌렸습니다.\n원본 백업은 " + Path.Combine(gameRoot, BackupDirName) + " 에 그대로 있습니다. 필요 없으면 지워도 됩니다.";
    }
}
