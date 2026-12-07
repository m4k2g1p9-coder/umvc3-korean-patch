using System; using System.IO;
public static class RepackTest {
    public static void Main(string[] a) {
        // a[0]=input arc, a[1]=output arc
        ushort v; var es = Arc.Read(a[0], out v);
        Arc.Write(a[1], v, es);
        ushort v2; var es2 = Arc.Read(a[1], out v2);
        if (v != v2 || es.Count != es2.Count) throw new Exception("count/version");
        for (int i = 0; i < es.Count; i++) {
            if (es[i].Name != es2[i].Name || es[i].Type != es2[i].Type || es[i].Flags != es2[i].Flags) throw new Exception("meta " + i);
            if (es[i].Data.Length != es2[i].Data.Length) throw new Exception("len " + i);
            for (int j = 0; j < es[i].Data.Length; j++) if (es[i].Data[j] != es2[i].Data[j]) throw new Exception("data " + i);
        }
        Console.WriteLine("OK " + es.Count + " entries, " + new FileInfo(a[0]).Length + " -> " + new FileInfo(a[1]).Length);
    }
}
