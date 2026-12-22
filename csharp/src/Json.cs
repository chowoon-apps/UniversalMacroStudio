using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace UMS
{
    /// <summary>키 순서를 유지하는 JSON 객체. 모르는 키도 그대로 보존해 Python 버전과 파일을 주고받을 수 있게 합니다.</summary>
    public sealed class JObj
    {
        readonly List<string> keys = new List<string>();
        readonly Dictionary<string, object> map = new Dictionary<string, object>(StringComparer.Ordinal);

        public int Count { get { return keys.Count; } }
        public IList<string> Keys { get { return keys.AsReadOnly(); } }
        public bool Has(string k) { return map.ContainsKey(k); }
        public object this[string k]
        {
            get { object v; return map.TryGetValue(k, out v) ? v : null; }
            set { if (!map.ContainsKey(k)) keys.Add(k); map[k] = Json.Norm(value); }
        }
        public JObj Set(string k, object v) { this[k] = v; return this; }
        public bool Remove(string k) { if (!map.Remove(k)) return false; keys.Remove(k); return true; }
        public void Clear() { keys.Clear(); map.Clear(); }

        public JObj Obj(string k) { return this[k] as JObj; }
        public List<object> Arr(string k) { return this[k] as List<object>; }
        public string Str(string k, string def = "") { return Has(k) && this[k] != null ? Py.Str(this[k]) : def; }
        public bool Bool(string k, bool def = false) { return Has(k) ? Py.Truth(this[k]) : def; }
        public int Int(string k, int def = 0) { return Has(k) ? Py.Int(this[k]) : def; }
        public double Dbl(string k, double def = 0) { return Has(k) ? Py.Float(this[k]) : def; }

        public JObj Clone()
        {
            var o = new JObj();
            foreach (var k in keys) o[k] = Json.Clone(map[k]);
            return o;
        }
        public static JObj Of(params object[] kv)
        {
            var o = new JObj();
            for (int i = 0; i < kv.Length; i += 2) o[(string)kv[i]] = Json.Norm(kv[i + 1]);
            return o;
        }
    }

    /// <summary>Python 버전과 같은 값 변환 규칙.</summary>
    public static class Py
    {
        public static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        public static string Str(object v)
        {
            if (v == null) return "None";
            if (v is bool) return (bool)v ? "True" : "False";
            if (v is double) return Json.Num((double)v);
            return Convert.ToString(v, Inv);
        }
        public static bool Truth(object v)
        {
            if (v == null) return false;
            if (v is bool) return (bool)v;
            if (v is long) return (long)v != 0;
            if (v is double) return (double)v != 0;
            if (v is string) return ((string)v).Length > 0;
            if (v is JObj) return ((JObj)v).Count > 0;
            if (v is List<object>) return ((List<object>)v).Count > 0;
            return true;
        }
        public static int Int(object v)
        {
            if (v is long) return checked((int)(long)v);
            if (v is double)
            {
                double d = (double)v;
                if (double.IsNaN(d) || double.IsInfinity(d)) throw new UserError("숫자 값이 올바르지 않습니다.");
                return checked((int)Math.Truncate(d));
            }
            if (v is bool) return (bool)v ? 1 : 0;
            int r;
            if (v is string && int.TryParse(((string)v).Trim(), NumberStyles.AllowLeadingSign, Inv, out r)) return r;
            throw new UserError("정수가 필요합니다: " + Str(v));
        }
        public static double Float(object v)
        {
            if (v is long) return (long)v;
            if (v is double) return (double)v;
            if (v is bool) return (bool)v ? 1 : 0;
            double r;
            if (v is string && double.TryParse(((string)v).Trim(), NumberStyles.Float, Inv, out r)) return r;
            throw new UserError("숫자가 필요합니다: " + Str(v));
        }
        /// <summary>좌표 4개처럼 정수로만 된 배열.</summary>
        public static int[] Ints(object v)
        {
            var l = v as List<object>;
            if (l == null) return null;
            var r = new int[l.Count];
            for (int i = 0; i < r.Length; i++) r[i] = Int(l[i]);
            return r;
        }
        public static List<object> List(params int[] v)
        {
            var l = new List<object>();
            foreach (var i in v) l.Add((long)i);
            return l;
        }
    }

    /// <summary>사용자에게 그대로 보여 줄 수 있는 오류.</summary>
    public class UserError : Exception
    {
        public UserError(string m) : base(m) { }
        public UserError(string m, Exception inner) : base(m, inner) { }
    }

    public static class Json
    {
        public static object Norm(object v)
        {
            if (v is int) return (long)(int)v;
            if (v is float) return (double)(float)v;
            if (v is int[]) return Py.List((int[])v);
            return v;
        }
        public static object Clone(object v)
        {
            var o = v as JObj;
            if (o != null) return o.Clone();
            var l = v as List<object>;
            if (l != null)
            {
                var r = new List<object>(l.Count);
                foreach (var x in l) r.Add(Clone(x));
                return r;
            }
            return v; // 문자열(이미지 포함)은 바뀌지 않으므로 공유 → 되돌리기 기록이 메모리를 적게 씀
        }
        public static bool Same(object a, object b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null) return false;
            var oa = a as JObj; var ob = b as JObj;
            if (oa != null || ob != null)
            {
                if (oa == null || ob == null || oa.Count != ob.Count) return false;
                foreach (var k in oa.Keys) if (!ob.Has(k) || !Same(oa[k], ob[k])) return false;
                return true;
            }
            var la = a as List<object>; var lb = b as List<object>;
            if (la != null || lb != null)
            {
                if (la == null || lb == null || la.Count != lb.Count) return false;
                for (int i = 0; i < la.Count; i++) if (!Same(la[i], lb[i])) return false;
                return true;
            }
            if ((a is long || a is double) && (b is long || b is double)) return Py.Float(a) == Py.Float(b);
            return a.Equals(b);
        }

        public static string Num(double d)
        {
            if (double.IsNaN(d)) return "NaN";
            if (double.IsInfinity(d)) return d > 0 ? "Infinity" : "-Infinity";
            string s = d.ToString("G15", Py.Inv);
            if (double.Parse(s, Py.Inv) != d) { s = d.ToString("G16", Py.Inv); if (double.Parse(s, Py.Inv) != d) s = d.ToString("G17", Py.Inv); }
            if (s.IndexOfAny(new[] { '.', 'E', 'e' }) < 0) s += ".0";
            return s.Replace('E', 'e');
        }

        // ── 쓰기 (Python json.dumps(ensure_ascii=False)와 같은 모양) ──
        public static string Write(object v, bool indent = true)
        {
            var sb = new StringBuilder();
            W(sb, v, indent ? 0 : -1);
            return sb.ToString();
        }
        static void NL(StringBuilder sb, int d) { sb.Append('\n').Append(' ', d * 2); }
        static void W(StringBuilder sb, object v, int depth)
        {
            v = Norm(v);
            var o = v as JObj; var l = v as List<object>; var s = v as string;
            int inner = depth < 0 ? -1 : depth + 1;
            if (v == null) sb.Append("null");
            else if (s != null) Q(sb, s);
            else if (v is bool) sb.Append((bool)v ? "true" : "false");
            else if (v is double) sb.Append(Num((double)v));
            else if (o != null)
            {
                if (o.Count == 0) { sb.Append("{}"); return; }
                sb.Append('{'); bool first = true;
                foreach (var k in o.Keys)
                {
                    if (!first) sb.Append(depth < 0 ? ", " : ",");
                    first = false; if (depth >= 0) NL(sb, inner);
                    Q(sb, k); sb.Append(": "); W(sb, o[k], inner);
                }
                if (depth >= 0) NL(sb, depth);
                sb.Append('}');
            }
            else if (l != null)
            {
                if (l.Count == 0) { sb.Append("[]"); return; }
                sb.Append('['); bool first = true;
                foreach (var x in l)
                {
                    if (!first) sb.Append(depth < 0 ? ", " : ",");
                    first = false; if (depth >= 0) NL(sb, inner);
                    W(sb, x, inner);
                }
                if (depth >= 0) NL(sb, depth);
                sb.Append(']');
            }
            else sb.Append(Convert.ToString(v, Py.Inv));
        }
        static void Q(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    default: if (c < 32) sb.Append("\\u").Append(((int)c).ToString("x4")); else sb.Append(c); break;
                }
            sb.Append('"');
        }

        // ── 읽기 ──
        public static object Parse(string text)
        {
            int i = 0;
            if (text.Length > 0 && text[0] == '\uFEFF') i = 1;
            object v = R(text, ref i, 0); Ws(text, ref i);
            if (i != text.Length) throw Bad(i);
            return v;
        }
        public static JObj ParseObj(string text)
        {
            var o = Parse(text) as JObj;
            if (o == null) throw new UserError("JSON 객체가 아닙니다.");
            return o;
        }
        public static JObj Load(string path) { return ParseObj(File.ReadAllText(path, Encoding.UTF8)); }
        /// <summary>임시 파일에 다 쓴 뒤 바꿔치기합니다. 도중에 꺼져도 기존 파일이 깨지지 않습니다.</summary>
        public static void Save(string path, object v)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            string tmp = path + ".tmp";
            using (var f = new FileStream(tmp, FileMode.Create, FileAccess.Write))
            {
                var b = new UTF8Encoding(false).GetBytes(Write(v)); f.Write(b, 0, b.Length); f.Flush(true);
            }
            if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
        }
        static UserError Bad(int i) { return new UserError("JSON 형식 오류 (위치 " + i + ")"); }
        static void Ws(string t, ref int i) { while (i < t.Length && (t[i] == ' ' || t[i] == '\n' || t[i] == '\r' || t[i] == '\t')) i++; }
        static bool Lit(string t, ref int i, string w)
        {
            if (string.CompareOrdinal(t, i, w, 0, w.Length) != 0) return false;
            i += w.Length; return true;
        }
        static object R(string t, ref int i, int depth)
        {
            if (depth > 200) throw Bad(i);
            Ws(t, ref i); if (i >= t.Length) throw Bad(i);
            char c = t[i];
            if (c == '"') return S(t, ref i);
            if (c == '{')
            {
                var o = new JObj(); i++; Ws(t, ref i);
                if (i < t.Length && t[i] == '}') { i++; return o; }
                while (true)
                {
                    Ws(t, ref i); if (i >= t.Length || t[i] != '"') throw Bad(i);
                    string k = S(t, ref i); Ws(t, ref i);
                    if (i >= t.Length || t[i++] != ':') throw Bad(i);
                    o[k] = R(t, ref i, depth + 1); Ws(t, ref i);
                    if (i >= t.Length) throw Bad(i);
                    char e = t[i++]; if (e == '}') return o; if (e != ',') throw Bad(i);
                }
            }
            if (c == '[')
            {
                var l = new List<object>(); i++; Ws(t, ref i);
                if (i < t.Length && t[i] == ']') { i++; return l; }
                while (true)
                {
                    l.Add(R(t, ref i, depth + 1)); Ws(t, ref i);
                    if (i >= t.Length) throw Bad(i);
                    char e = t[i++]; if (e == ']') return l; if (e != ',') throw Bad(i);
                }
            }
            if (Lit(t, ref i, "true")) return true;
            if (Lit(t, ref i, "false")) return false;
            if (Lit(t, ref i, "null")) return null;
            if (Lit(t, ref i, "NaN")) return double.NaN;
            if (Lit(t, ref i, "Infinity")) return double.PositiveInfinity;
            if (Lit(t, ref i, "-Infinity")) return double.NegativeInfinity;
            int s = i; bool real = false;
            while (i < t.Length && (char.IsDigit(t[i]) || "+-.eE".IndexOf(t[i]) >= 0)) { if (".eE".IndexOf(t[i]) >= 0) real = true; i++; }
            string n = t.Substring(s, i - s); long lv; double dv;
            if (!real && long.TryParse(n, NumberStyles.AllowLeadingSign, Py.Inv, out lv)) return lv;
            if (n.Length > 0 && double.TryParse(n, NumberStyles.Float, Py.Inv, out dv)) return dv;
            throw Bad(s);
        }
        static string S(string t, ref int i)
        {
            int s = ++i;
            while (i < t.Length && t[i] != '"' && t[i] != '\\') i++;
            if (i >= t.Length) throw Bad(i);
            if (t[i] == '"') { i++; return t.Substring(s, i - 1 - s); }
            var sb = new StringBuilder(t, s, i - s, Math.Max(16, i - s + 16));
            while (true)
            {
                if (i >= t.Length) throw Bad(i);
                char c = t[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= t.Length) throw Bad(i);
                c = t[i++];
                switch (c)
                {
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u':
                        int u; if (i + 4 > t.Length || !int.TryParse(t.Substring(i, 4), NumberStyles.HexNumber, Py.Inv, out u)) throw Bad(i);
                        sb.Append((char)u); i += 4; break;
                    case '"': case '\\': case '/': sb.Append(c); break;
                    default: throw Bad(i);
                }
            }
        }
    }
}
