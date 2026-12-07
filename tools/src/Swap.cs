using System; using System.IO; using System.Linq;
// Replace selected entries of an ARC with files from a folder.
// swap.exe <inArc> <outArc> <dir> <name1,name2,...>
//   dir holds <shortname>.<TYPEHEX> files (shortname = entry name after the last backslash)
//   names: short entry names to replace (all types found in dir), or "name.TYPEHEX" for a single type
public static class Swap {
    public static int Main(string[] a) {
        ushort v; var es = Arc.Read(a[0], out v);
        var want = a[3].Split(',').Where(x => x.Length > 0).ToArray();
        int n = 0;
        foreach (var e in es) {
            string sn = e.Name.Substring(e.Name.LastIndexOf((char)92) + 1);
            string withType = sn + "." + e.Type.ToString("X8");
            if (!want.Contains(sn) && !want.Contains(withType)) continue;
            string f = Path.Combine(a[2], withType);
            if (!File.Exists(f)) continue;
            e.Data = File.ReadAllBytes(f); n++;
            Console.WriteLine("swap " + withType + " " + e.Data.Length);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(a[1]));
        Arc.Write(a[1], v, es);
        Console.WriteLine("replaced " + n);
        return n > 0 ? 0 : 1;
    }
}
