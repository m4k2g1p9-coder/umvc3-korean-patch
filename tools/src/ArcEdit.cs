using System; using System.IO; using System.Linq;
// Add / delete / replace ARC entries.
// arcedit.exe <inArc> <outArc> <op>...
//   del:<entry/name>:<TYPEHEX>
//   add:<entry/name>:<TYPEHEX>:<file>     (appended; replaces data if the entry already exists)
// Entry names are written with forward slashes on the command line.
public static class ArcEdit {
    public static int Main(string[] a) {
        ushort v; var es = Arc.Read(a[0], out v);
        for (int i = 2; i < a.Length; i++) {
            var p = a[i].Split(new[] { ':' }, 4);
            string name = p[1].Replace('/', (char)92); uint type = Convert.ToUInt32(p[2], 16);
            var hit = es.FirstOrDefault(e => e.Name == name && e.Type == type);
            if (p[0] == "del") {
                if (hit == null) throw new Exception("no entry " + a[i]);
                es.Remove(hit);
            } else if (p[0] == "add") {
                byte[] d = File.ReadAllBytes(p[3]);
                if (hit != null) hit.Data = d;
                else es.Add(new ArcEntry { Name = name, Type = type, Flags = 0x40000000, Data = d });
            } else throw new Exception("bad op " + a[i]);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(a[1]));
        Arc.Write(a[1], v, es);
        long raw = es.Sum(e => (long)e.Data.Length);
        Console.WriteLine(Path.GetFileName(a[1]) + ": entries " + es.Count + ", raw total " + (raw / 1048576.0).ToString("F2") + " MB");
        return 0;
    }
}
