using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

// Text <-> MSD code conversion for the UMVC3 Korean patch.
// Text syntax (same as 검수분권/검수결과 table cells):
//   <br> or "\n"  -> 0xFFFE (newline)
//   {XXXX}        -> raw u16 code (control/placeholder codes such as {FF09}, {EB10}, {005F}, {0E21})
//   \| \[ \] \_ \* -> literal punctuation (markdown escapes); &amp; &lt; &gt; &quot; &#124; entities
//   ∅ (whole cell)-> empty message
public static class Cell {
    public struct Tok { public int Raw; public char Ch; public bool IsRaw; }

    public static List<Tok> Parse(string cell) {
        var r = new List<Tok>();
        if (cell == "∅") return r;
        string s = cell.Replace("<code>", "").Replace("</code>", "").Replace("\r\n", "\n");
        for (int i = 0; i < s.Length; ) {
            if (string.CompareOrdinal(s, i, "<br>", 0, 4) == 0) { r.Add(new Tok { IsRaw = true, Raw = 0xFFFE }); i += 4; continue; }
            if (s[i] == '\n') { r.Add(new Tok { IsRaw = true, Raw = 0xFFFE }); i++; continue; }
            if (s[i] == '{' && i + 5 < s.Length && s[i + 5] == '}' && IsHex(s, i + 1, 4)) {
                r.Add(new Tok { IsRaw = true, Raw = Convert.ToInt32(s.Substring(i + 1, 4), 16) }); i += 6; continue;
            }
            if (s[i] == '\\' && i + 1 < s.Length && s[i + 1] < 128 && (char.IsPunctuation(s[i + 1]) || char.IsSymbol(s[i + 1]))) {
                r.Add(new Tok { Ch = s[i + 1] }); i += 2; continue;
            }
            if (s[i] == '&') {
                string[] ents = { "&lt;", "&gt;", "&amp;", "&quot;", "&#124;" }; char[] vals = { '<', '>', '&', '"', '|' };
                bool hit = false;
                for (int k = 0; k < ents.Length; k++) if (string.CompareOrdinal(s, i, ents[k], 0, ents[k].Length) == 0) { r.Add(new Tok { Ch = vals[k] }); i += ents[k].Length; hit = true; break; }
                if (hit) continue;
            }
            r.Add(new Tok { Ch = s[i] }); i++;
        }
        return r;
    }
    static bool IsHex(string s, int p, int n) {
        for (int i = 0; i < n; i++) { char c = s[p + i]; if (!((c >= '0' && c <= '9') || (c >= 'A' && c <= 'F'))) return false; }
        return true;
    }
    // Split a markdown table row "| a | b | ... |" into cells (unescaped '|' only), trimming one space each side.
    public static List<string> SplitRow(string line) {
        var cells = new List<string>(); var sb = new StringBuilder();
        for (int i = 1; i < line.Length; i++) {
            char c = line[i];
            if (c == '\\' && i + 1 < line.Length && line[i + 1] == '|') { sb.Append("\\|"); i++; continue; }
            if (c == '|') { cells.Add(Trim1(sb.ToString())); sb.Clear(); continue; }
            sb.Append(c);
        }
        return cells;
    }
    static string Trim1(string s) {
        if (s.StartsWith(" ")) s = s.Substring(1);
        if (s.EndsWith(" ")) s = s.Substring(0, s.Length - 1);
        return s;
    }
}

public class Charmap {
    public Dictionary<int, char> CodeToChar = new Dictionary<int, char>();
    public Dictionary<char, ushort> CharToCode = new Dictionary<char, ushort>();

    // charmap.tsv: code<TAB>char<TAB>uses<TAB>source ; '#' lines are comments.
    // When a char has several codes, the one used most in the patched _en MSDs wins (ties: lower code).
    public static Charmap Load(string path) {
        var cm = new Charmap();
        var best = new Dictionary<char, Tuple<int, int>>();
        foreach (var line in File.ReadAllLines(path, Encoding.UTF8)) {
            if (line.Length == 0 || line[0] == '#') continue;
            var p = line.Split('\t');
            int code = Convert.ToInt32(p[0], 16);
            char ch = p[1].Length > 0 ? p[1][0] : ' ';
            int uses = p.Length > 2 ? int.Parse(p[2]) : 0;
            cm.CodeToChar[code] = ch;
            Tuple<int, int> b;
            if (!best.TryGetValue(ch, out b) || uses > b.Item2 || (uses == b.Item2 && code < b.Item1)) best[ch] = Tuple.Create(code, uses);
        }
        foreach (var kv in best) cm.CharToCode[kv.Key] = (ushort)kv.Value.Item1;
        return cm;
    }

    // Add a newly allocated glyph code for a character (e.g. new Hangul syllable).
    public void Add(char ch, ushort code) { CodeToChar[code] = ch; CharToCode[ch] = code; }

    // Encode text to message body (no terminator). Throws listing every unmapped char.
    public ushort[] Encode(string text) {
        var missing = new SortedSet<char>();
        var r = Encode(text, missing);
        if (missing.Count > 0) throw new MissingGlyphException(missing);
        return r;
    }
    // Encode collecting unmapped chars instead of throwing (unmapped chars are emitted as 0x0000).
    public ushort[] Encode(string text, ISet<char> missing) {
        var o = new List<ushort>();
        foreach (var t in Cell.Parse(text)) {
            if (t.IsRaw) { o.Add((ushort)t.Raw); continue; }
            ushort c;
            if (CharToCode.TryGetValue(t.Ch, out c)) o.Add(c);
            else { missing.Add(t.Ch); o.Add(0); }
        }
        return o.ToArray();
    }

    public string Decode(ushort[] body) {
        var sb = new StringBuilder();
        foreach (var c in body) {
            char ch;
            if (c == 0xFFFE) sb.Append("<br>");
            else if (c == 0xFFFF) break;
            else if (CodeToChar.TryGetValue(c, out ch)) sb.Append(ch);
            else sb.Append("{" + c.ToString("X4") + "}");
        }
        return sb.ToString();
    }
}

public class MissingGlyphException : Exception {
    public SortedSet<char> Missing;
    public MissingGlyphException(SortedSet<char> m) : base("unmapped chars: " + new string(m.ToArray())) { Missing = m; }
}
