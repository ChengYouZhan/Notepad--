using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace NotepadMM
{
    /// <summary>把包在 exe 裡的 Scintilla／Lexilla 解到資料夾並載入。</summary>
    static class Engine
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr LoadLibrary(string path);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi)]
        static extern IntPtr GetProcAddress(IntPtr h, string name);
        [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Ansi)]
        delegate IntPtr CreateLexerFn(string name);

        static CreateLexerFn createLexer;
        public static readonly Dictionary<string, byte[]> Properties = new Dictionary<string, byte[]>();
        public static string License = "";

        public static void Load(string dataDir)
        {
            if (createLexer != null) return;
            string dir = Path.Combine(dataDir, "engine-5.7.0");
            Directory.CreateDirectory(dir);
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("engine.zip"))
            using (ZipArchive zip = new ZipArchive(s, ZipArchiveMode.Read))
                foreach (ZipArchiveEntry e in zip.Entries)
                {
                    byte[] data;
                    using (Stream es = e.Open())
                    using (MemoryStream ms = new MemoryStream()) { es.CopyTo(ms); data = ms.ToArray(); }
                    if (e.Name.EndsWith(".dll")) Extract(Path.Combine(dir, e.Name), data);
                    else if (e.Name.EndsWith(".properties")) Properties[e.Name] = data;
                    else if (e.Name == "License.txt") License = Encoding.UTF8.GetString(data);
                }
            Open(Path.Combine(dir, "Scintilla.dll"));
            IntPtr fn = GetProcAddress(Open(Path.Combine(dir, "Lexilla.dll")), "CreateLexer");
            if (fn == IntPtr.Zero) throw new InvalidOperationException("Lexilla.dll 沒有 CreateLexer");
            createLexer = (CreateLexerFn)Marshal.GetDelegateForFunctionPointer(fn, typeof(CreateLexerFn));
        }

        /// <summary>內容不同（損壞或被改過）就重寫，確保載入的一定是 exe 裡的版本。</summary>
        static void Extract(string path, byte[] data)
        {
            if (File.Exists(path))
            {
                byte[] old = File.ReadAllBytes(path);
                bool same = old.Length == data.Length;
                for (int i = 0; same && i < data.Length; i++) same = old[i] == data[i];
                if (same) return;
            }
            TextFile.WriteAtomic(path, data);
        }

        static IntPtr Open(string path)
        {
            IntPtr h = LoadLibrary(path);
            if (h == IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "無法載入 " + path);
            return h;
        }

        public static IntPtr CreateLexer(string name) { return createLexer(name); }
    }

    public struct TextStyle
    {
        public int Id;
        public Color Fore;
        public bool Bold, Italic;
    }

    public sealed class Language
    {
        public string Name, Lexer, Sample;
        public string[] Keywords;
        public Dictionary<string, string> Options = new Dictionary<string, string>();
    }

    /// <summary>讀 SciTE 的 .properties：副檔名、關鍵字與顏色。</summary>
    public static class Languages
    {
        sealed class Rule { public string[] Patterns; public string Value; }

        static readonly Dictionary<string, string> props = new Dictionary<string, string>();
        static readonly Dictionary<string, List<Rule>> rules = new Dictionary<string, List<Rule>>();
        static readonly Dictionary<string, Language> cache = new Dictionary<string, Language>();
        /// <summary>選單用：顯示名稱 → 代表副檔名。</summary>
        public static readonly SortedDictionary<string, string> Menu = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        static readonly string[] LightColours = {
            "comment.box", "#008000", "comment.line", "#008000", "comment.doc", "#3F703F", "comment.nested", "#5F8F5F",
            "number", "#098658", "keyword", "#0000E0", "string", "#A31515", "char", "#A31515", "operator", "#444444", "preproc", "#8A5A00" };
        static readonly string[] DarkColours = {
            "comment.box", "#6FA35B", "comment.line", "#6FA35B", "comment.doc", "#7FB06C", "comment.nested", "#7FB06C",
            "number", "#B5CEA8", "keyword", "#6CB2F0", "string", "#D69D85", "char", "#D69D85", "operator", "#C8C8C8", "preproc", "#D0A85C" };

        public static void Load(Dictionary<string, byte[]> files)
        {
            if (props.Count > 0) return;
            List<string> order = new List<string>();        // 鍵的優先順序
            Parse(Resource("extra.properties"), order);
            Dictionary<string, string> mine = new Dictionary<string, string>(props);
            string global = Latin(files["SciTEGlobal.properties"]);
            Parse(global, order);
            string rare;
            props.TryGetValue("imports.exclude", out rare);
            HashSet<string> late = new HashSet<string>((rare ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
            List<string> names = new List<string>(files.Keys);
            names.Sort(StringComparer.Ordinal);
            foreach (bool pass in new[] { false, true })
                foreach (string n in names)
                    if (n != "SciTEGlobal.properties" && late.Contains(Path.GetFileNameWithoutExtension(n)) == pass) Parse(Latin(files[n]), order);
            foreach (KeyValuePair<string, string> p in mine) props[p.Key] = p.Value;

            foreach (string key in order)
            {
                int dot = key.IndexOf('.');
                if (dot < 0) continue;
                string kind = key.Substring(0, dot);
                if (kind == "lexer" || kind.StartsWith("keywords"))
                {
                    List<Rule> l;
                    if (!rules.TryGetValue(kind, out l)) rules[kind] = l = new List<Rule>();
                    l.Add(new Rule { Patterns = Expand(key.Substring(dot + 1), 0).Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries), Value = props[key] });
                }
            }
            foreach (string key in order)
                if (key.StartsWith("*language."))
                {
                    string[] p = props[key].Split('|');
                    if (p.Length > 1 && p[0] != "Text" && For("x." + p[1]) != null) Menu[p[0].Replace("&", "")] = p[1];
                }
            cache.Clear();      // 上面查詢時選單還沒建完，語言名稱要重算
        }

        static string Resource(string name)
        {
            using (StreamReader r = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(name), Encoding.UTF8)) return r.ReadToEnd();
        }

        static string Latin(byte[] b) { return Encoding.GetEncoding(28591).GetString(b); }

        static void Parse(string text, List<string> order)
        {
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            bool active = true;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.TrimStart().StartsWith("#")) continue;
                while (line.EndsWith("\\") && i + 1 < lines.Length) line = line.Substring(0, line.Length - 1) + lines[++i].TrimStart();
                if (line.Trim().Length == 0) continue;
                bool indented = char.IsWhiteSpace(line[0]);
                if (!indented) active = true;
                if (line.StartsWith("if ")) { active = line.Contains("PLAT_WIN"); continue; }
                if (!active) continue;
                line = line.TrimStart();
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line.Substring(0, eq);
                if (!props.ContainsKey(key)) order.Add(key);
                props[key] = line.Substring(eq + 1).Trim();
            }
        }

        static string Expand(string s, int depth)
        {
            int at;
            StringBuilder b = new StringBuilder();
            int pos = 0;
            while ((at = s.IndexOf("$(", pos, StringComparison.Ordinal)) >= 0)
            {
                int end = s.IndexOf(')', at);
                if (end < 0) break;
                b.Append(s, pos, at - pos);
                string v;
                if (depth < 12 && props.TryGetValue(s.Substring(at + 2, end - at - 2), out v)) b.Append(Expand(v, depth + 1));
                pos = end + 1;
            }
            return b.Append(s, pos, s.Length - pos).ToString();
        }

        static string Find(string kind, string file)
        {
            List<Rule> l;
            if (!rules.TryGetValue(kind, out l)) return null;
            foreach (Rule r in l)
                foreach (string p in r.Patterns)
                    if (p.StartsWith("*") ? file.EndsWith(p.Substring(1), StringComparison.OrdinalIgnoreCase) : file.Equals(p, StringComparison.OrdinalIgnoreCase))
                        return Expand(r.Value, 0);
            return null;
        }

        /// <summary>依檔名找語言，沒有就回傳 null（純文字）。</summary>
        public static Language For(string file)
        {
            Language g;
            if (cache.TryGetValue(file, out g)) return g;
            string lexer = Find("lexer", file);
            if (!string.IsNullOrEmpty(lexer) && lexer != "null")
            {
                g = new Language { Lexer = lexer, Sample = file, Keywords = new string[9] };
                for (int i = 0; i < 9; i++) g.Keywords[i] = Find(i == 0 ? "keywords" : "keywords" + (i + 1), file) ?? "";
                foreach (KeyValuePair<string, string> p in props)
                    if (p.Key.StartsWith("lexer." + lexer + ".") || p.Key.StartsWith("fold.")) g.Options[p.Key] = Expand(p.Value, 0);
                g.Options["fold"] = "1";
                g.Options["fold.compact"] = "0";
                g.Options["fold.html"] = "1";
                g.Options["lexer.cpp.track.preprocessor"] = "0";
                g.Name = lexer;
                foreach (KeyValuePair<string, string> m in Menu)
                {
                    string f = "x." + m.Value;
                    if (f != file && (Find("lexer", f) != lexer || (Find("keywords", f) ?? "") != g.Keywords[0])) continue;
                    g.Name = m.Key;
                    break;
                }
            }
            cache[file] = g;
            return g;
        }

        /// <summary>沒有副檔名時看第一行的 #!。</summary>
        public static Language Detect(string file, string firstLine)
        {
            Language g = For(file);
            if (g != null || !firstLine.StartsWith("#!")) return g;
            foreach (string s in new[] { "python|py", "node|js", "perl|pl", "ruby|rb", "php|php", "lua|lua", "sh|sh" })
                if (firstLine.Contains(s.Split('|')[0])) return For("x." + s.Split('|')[1]);
            return null;
        }

        public static List<TextStyle> Styles(Language g, Theme t)
        {
            string[] named = t.Dark ? DarkColours : LightColours;
            for (int i = 0; i < named.Length; i += 2)
                props["colour." + (named[i].StartsWith("comment") ? "code." : "") + named[i]] = "fore:" + named[i + 1];
            props["colour.other.comment"] = props["colour.text.comment"] = props["colour.embedded.comment"] = props["colour.code.comment.line"];

            List<TextStyle> list = new List<TextStyle>();
            for (int id = 0; id < 256; id++)
            {
                string def;
                if ((id >= 32 && id < 40) || !props.TryGetValue("style." + g.Lexer + "." + id, out def)) continue;
                TextStyle s = new TextStyle { Id = id, Fore = t.Fore };
                Color fore = Color.Empty, back = Color.Empty;
                foreach (string raw in Expand(def, 0).Split(','))
                {
                    string part = raw.Trim();
                    if (part.StartsWith("fore:#")) fore = Hex(part.Substring(6));
                    else if (part.StartsWith("back:#")) back = Hex(part.Substring(6));
                    else if (part == "bold") s.Bold = true;
                    else if (part == "italics") s.Italic = true;
                }
                // 粗斜體只留給本來就有意義的標記語言，程式碼維持等寬整齊
                if (g.Lexer != "markdown") s.Bold = s.Italic = false;
                // 原設定是白字配深色底；這裡不用底色，改拿底色當字色
                if (!fore.IsEmpty && !back.IsEmpty && fore.GetBrightness() > 0.8f) fore = back;
                if (!fore.IsEmpty) s.Fore = def.StartsWith("$(colour.") ? fore : Readable(fore, t);
                list.Add(s);
            }
            return list;
        }

        static Color Hex(string s)
        {
            int v;
            return s.Length >= 6 && int.TryParse(s.Substring(0, 6), NumberStyles.HexNumber, null, out v) ? Color.FromArgb(255, v >> 16, (v >> 8) & 255, v & 255) : Color.Empty;
        }

        /// <summary>保留色相，把亮度調到目前背景上看得清楚的範圍。</summary>
        static Color Readable(Color c, Theme t)
        {
            float h = c.GetHue() / 360f, s = c.GetSaturation(), l = c.GetBrightness();
            if (s < 0.1f) return l < 0.35f ? t.Fore : t.Muted;
            if (t.Dark) { l = Math.Max(0.68f, Math.Min(0.8f, l)); s = Math.Min(s, 0.65f); }
            else l = Math.Min(l, 0.38f);
            float q = l < 0.5f ? l * (1 + s) : l + s - l * s, p = 2 * l - q;
            return Color.FromArgb(Channel(p, q, h + 1 / 3f), Channel(p, q, h), Channel(p, q, h - 1 / 3f));
        }

        static int Channel(float p, float q, float h)
        {
            if (h < 0) h += 1;
            if (h > 1) h -= 1;
            float v = h < 1 / 6f ? p + (q - p) * 6 * h : h < 0.5f ? q : h < 2 / 3f ? p + (q - p) * (2 / 3f - h) * 6 : p;
            return Math.Max(0, Math.Min(255, (int)Math.Round(v * 255)));
        }
    }
}
