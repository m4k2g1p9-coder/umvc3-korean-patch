using System; using System.IO;
public static class Dump {
    public static void Main(string[] a) {
        // a[0]=arc root, a[1]=out dir
        foreach (var arc in Directory.GetFiles(a[0], "*.arc", SearchOption.AllDirectories)) {
            ushort v; var es = Arc.Read(arc, out v);
            string rel = arc.Substring(a[0].Length).TrimStart((char)92,'/');
            Console.WriteLine("== " + rel + " v" + v + " n=" + es.Count);
            foreach (var e in es) {
                Console.WriteLine(string.Format("  {0} type={1:X8} comp={2} raw={3} flags={4:X8} off={5:X}", e.Name, e.Type, e.CompSize, e.RawSize, e.Flags, e.Offset));
                string op = Path.Combine(a[1], rel.Replace(".arc",""), e.Name + "." + e.Type.ToString("X8"));
                Directory.CreateDirectory(Path.GetDirectoryName(op)); File.WriteAllBytes(op, e.Data);
            }
        }
    }
}
