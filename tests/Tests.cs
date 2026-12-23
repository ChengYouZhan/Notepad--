using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

namespace NotepadMM
{
    /// <summary>用真正的視窗與檔案測試。參數：暫存資料夾。</summary>
    static class Tests
    {
        static int failed;
        static readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        static void Check(string name, bool ok) { Console.WriteLine((clock.ElapsedMilliseconds + "ms").PadLeft(8) + "  " + (ok ? "PASS  " : "FAIL  ") + name); if (!ok) failed++; }

        static T Get<T>(object o, string f) { return (T)o.GetType().GetField(f, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(o); }
        static void Invoke(object o, string m, params object[] a) { o.GetType().GetMethod(m, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(o, a); }

        static void Shot(Form f, string path)
        {
            f.Refresh();
            Application.DoEvents();
            using (Bitmap b = new Bitmap(f.Width, f.Height))
            {
                using (Graphics g = Graphics.FromImage(b)) { IntPtr h = g.GetHdc(); PrintWindow(f.Handle, h, 2); g.ReleaseHdc(h); }
                b.Save(path);
            }
        }
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool PrintWindow(IntPtr h, IntPtr dc, int flags);

        // 直接呼叫視窗上註冊的 OLE IDropTarget，和從檔案總管拖進來走同一條路
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern IntPtr GetProp(IntPtr h, string name);
        delegate int DropCall(IntPtr self, IntPtr data, int keys, long point, ref int effect);

        static int Drop(Control c, params string[] files)
        {
            IntPtr target = GetProp(c.Handle, "OleDropTargetInterface");
            if (target == IntPtr.Zero) return -1;
            IntPtr vt = System.Runtime.InteropServices.Marshal.ReadIntPtr(target);
            Func<int, DropCall> slot = i => (DropCall)System.Runtime.InteropServices.Marshal.GetDelegateForFunctionPointer(
                System.Runtime.InteropServices.Marshal.ReadIntPtr(vt, i * IntPtr.Size), typeof(DropCall));
            DataObject o = new DataObject(DataFormats.FileDrop, files);
            IntPtr data = System.Runtime.InteropServices.Marshal.GetComInterfaceForObject(o, typeof(System.Runtime.InteropServices.ComTypes.IDataObject));
            int effect = 1, accepted;
            slot(3)(target, data, 1, 0, ref effect);
            accepted = effect;
            effect = 1;
            slot(6)(target, data, 0, 0, ref effect);
            Application.DoEvents();
            return accepted;
        }

        static MainForm Open(string data)
        {
            MainForm f = new MainForm(data, true);
            f.Show();
            Application.DoEvents();
            return f;
        }

        [STAThread]
        static int Main(string[] a)
        {
            Console.OutputEncoding = Encoding.UTF8;
            Application.EnableVisualStyles();
            string dir = Path.Combine(a[0], "t" + DateTime.Now.Ticks);
            Directory.CreateDirectory(dir);
            string data = Path.Combine(dir, "data");
            string zh = "第一行 繁體中文\r\nsecond\tline\r\n\r\n結尾";

            // 編碼偵測與原樣存回
            MainForm f = Open(data);
            TabBar tabs = Get<TabBar>(f, "tabs");
            foreach (FileEncoding e in new[] { FileEncoding.Utf8, FileEncoding.Utf8Bom, FileEncoding.Utf16Le, FileEncoding.Utf16Be, FileEncoding.Big5 })
                foreach (string eol in new[] { "\r\n", "\n", "\r" })
                {
                    string p = Path.Combine(dir, e.Id + "-" + ((int)eol[0]) + eol.Length + ".txt");
                    byte[] src = e.Encode(zh.Replace("\r\n", eol));
                    File.WriteAllBytes(p, src);
                    f.OpenFile(p);
                    Doc d = tabs.Active;
                    bool ok = d.Enc == e && d.Eol == eol && !d.Dirty && !d.Protected && d.FilePath == p;
                    f.WriteDoc(d, p);
                    Check("原樣存回 " + Path.GetFileName(p), ok && File.ReadAllBytes(p).SequenceEqual(src));
                }

            // 特殊字元：要嘛原樣保留，要嘛進入唯讀保護
            foreach (string s in new[] { "a\0b", "a\vb", "a\fb", "a\u2028b", "emoji 😀 é", "{\\rtf1 hi}", "", "\r\n", "x\r\n", "a\u00a0b\u200bc", "a\x01\x1b[0m" })
            {
                string p = Path.Combine(dir, "sp" + Guid.NewGuid().ToString("N") + ".txt");
                byte[] src = new UTF8Encoding(false).GetBytes(s);
                File.WriteAllBytes(p, src);
                f.OpenFile(p);
                Doc d = tabs.Active;
                bool same = TextFile.ToBytes(d.Ed.Text, d.Enc, d.Eol).SequenceEqual(src);
                Check("特殊內容 " + string.Join(" ", src.Select(b => b.ToString("x2"))) + (d.Protected ? " (唯讀保護)" : ""), same != d.Protected && !d.Dirty);
            }
            Check("Latin-1 後備", TextFile.Parse(new byte[] { 0x61, 0xff, 0xff }, null).Exact);
            LoadedText wrong = TextFile.Parse(new byte[] { 0x61, 0xff, 0x62 }, FileEncoding.Utf8);
            Check("錯誤編碼會標記為不可寫回", !wrong.Exact);

            // 編輯、復原、修改狀態
            string edit = Path.Combine(dir, "edit.txt");
            File.WriteAllText(edit, "foo bar foo\nFoo food\nend");
            f.OpenFile(edit);
            Doc ed = tabs.Active;
            ed.Ed.Select(0, 0);
            ed.Ed.ReplaceSelection("甲\r\n乙\n");
            Check("插入多行", ed.Ed.Text.StartsWith("甲\n乙\nfoo") && ed.Dirty);
            ed.Ed.Undo();
            Check("復原後回到未修改", !ed.Dirty && ed.Ed.Text.StartsWith("foo"));
            ed.Ed.Redo();
            Check("取消復原", ed.Dirty);
            ed.Ed.Undo();

            Doc uni = f.NewDoc();
            uni.Ed.ReplaceSelection("中😀a\n é文b\0c");
            string ut = uni.Ed.Text;
            bool map = ut == "中😀a\n é文b\0c" && uni.Ed.TextLength == ut.Length;
            foreach (int k in new[] { 0, 1, 3, 4, 5, 6, 7, 8, 9, 10, 11 })
            {
                uni.Ed.Select(k, 0);
                map &= uni.Ed.SelectionStart == k;
            }
            uni.Ed.Select(3, 5);
            Check("中文與 emoji 的位置換算", map && uni.Ed.SelectedText == ut.Substring(3, 5) && uni.Ed.SelectionLength == 5);
            uni.Ed.Select(0, ut.Length); uni.Ed.ReplaceSelection("");
            Invoke(f, "CloseDoc", uni);
            Invoke(f, "Activate", ed);

            // 拖放檔案
            string d1 = Path.Combine(dir, "拖放 1.txt"), d2 = Path.Combine(dir, "drop2.cs"), d3 = Path.Combine(dir, "drop3.txt");
            foreach (string p in new[] { d1, d2, d3 }) File.WriteAllText(p, "drop");
            int accept = Drop(ed.Ed, d1, d2);
            Check("拖兩個檔案到編輯區", accept == 1 && tabs.Docs.Any(d => d.FilePath == d1) && tabs.Active.FilePath == d2 && ed.Ed.Text.StartsWith("foo") && !ed.Dirty);
            accept = Drop(f, d3);
            Check("拖檔案到分頁列等其他區域", accept == 1 && tabs.Active.FilePath == d3);
            foreach (string p in new[] { d1, d2, d3 }) Invoke(f, "CloseDoc", tabs.Docs.First(d => d.FilePath == p));
            Invoke(f, "Activate", ed);

            // 尋找與取代
            TextBox find = Get<TextBox>(f, "findBox"), repl = Get<TextBox>(f, "replBox");
            find.Text = "foo";
            f.Find(true); int p1 = ed.Ed.SelectionStart;
            f.Find(true); int p2 = ed.Ed.SelectionStart;
            f.Find(false); int p3 = ed.Ed.SelectionStart;
            Check("尋找前後", p1 == 0 && p2 == 8 && p3 == 0);
            Get<CheckBox>(f, "optWord").Checked = true;
            Get<CheckBox>(f, "optCase").Checked = true;
            repl.Text = "$1";
            f.ReplaceAll();
            Check("全字、區分大小寫、取代字串不解讀 $", ed.Ed.Text == "$1 bar $1\nFoo food\nend");
            ed.Ed.Undo();
            Check("全部取代可一次復原", !ed.Dirty);
            Get<CheckBox>(f, "optWord").Checked = false;
            Get<CheckBox>(f, "optRegex").Checked = true;
            find.Text = "^(\\w+) "; repl.Text = "[$1]\\n";
            f.ReplaceAll();
            Check("正規表示式取代", ed.Ed.Text == "[foo]\nbar foo\n[Foo]\nfood\nend");
            find.Text = "^"; ed.Ed.Select(0, 0);
            f.Find(true); int z1 = ed.Ed.SelectionStart; f.Find(true); int z2 = ed.Ed.SelectionStart;
            Check("長度 0 的符合會前進", z1 == 6 && z2 == 14);

            // 行號（換行模式與一般模式一致）
            int st;
            int l1 = ed.Ed.LogicalLine(ed.Ed.TextLength, out st);
            Invoke(f, "Zoom", 0.5f);
            Check("縮放不算修改內容", ed.Ed.Text.EndsWith("end") && Math.Abs(ed.Ed.ZoomFactor - 1.5f) < 0.06);
            Invoke(f, "Zoom", 0f);
            Doc wrap = f.NewDoc();
            wrap.Ed.ReplaceSelection(new string('字', 400) + "\n二\n三");
            wrap.Ed.Wrap = true;
            Check("切換自動換行不會動到內容", wrap.Ed.Text == new string('字', 400) + "\n二\n三");
            Check("自動換行時的實際行號", l1 == 4 && wrap.Ed.LogicalLine(wrap.Ed.TextLength, out st) == 2 && wrap.Ed.LogicalLineCount == 3);
            Shot(f, Path.Combine(a[0], "wrap.png"));
            string unsaved = wrap.Ed.Text;

            // 剪貼簿以外的外觀切換不影響修改狀態
            Doc clean = tabs.Docs.First(d => d.FilePath != null && d.FilePath.EndsWith("big5-132.txt"));
            Invoke(f, "Activate", clean);
            Get<Session>(f, "cfg").Dark = true;
            Invoke(f, "ApplyTheme");
            Check("切換深色不算修改", !clean.Dirty && Get<Session>(f, "cfg").Dark);
            Invoke(f, "ShowFind", find);
            Shot(f, Path.Combine(a[0], "dark.png"));

            // 語法上色：關鍵字、字串、註解的顏色都不同於一般文字
            string[,] code = {
                { "a.cs", "class A { string s = \"中文\"; } // 註解", "class", "\"中文", "// 註解" },
                { "a.py", "def f():\n    return 'x'  # 註解", "def", "'x'", "# 註解" },
                { "a.ts", "interface A { b: string } // c", "interface", null, "// c" },
                { "a.go", "package main // c", "package", null, "// c" },
                { "a.rs", "fn main() { let s = \"x\"; } // c", "fn", "\"x\"", "// c" },
                { "a.kt", "fun main() { val s = \"x\" } // c", "fun", "\"x\"", "// c" },
                { "a.json", "{\"k\": \"v\", \"b\": true}", "true", "\"v\"", null },
                { "a.yaml", "key: true # c", "key", null, "# c" },
                { "a.sql", "select 'x' -- c", "select", "'x'", "-- c" },
                { "a.ps1", "function F { 'x' } # c", "function", "'x'", "# c" },
                { "a.sh", "if true; then echo 'x'; fi # c", "if", "'x'", "# c" },
                { "a.html", "<p class=\"x\">hi</p><!-- c -->", "<p", "\"x\"", "<!-- c" },
                { "a.css", "a { color: red } /* c */", "color", null, "/* c" },
                { "a.xml", "<a b=\"x\"/><!-- c -->", "<a", "\"x\"", "<!-- c" },
                { "a.md", "# 標題\ntext", "# ", null, null },
                { "a.bat", "rem c\nif exist x echo y", "if", null, "rem" },
                { "a.java", "public class A { String s = \"x\"; } // c", "public", "\"x\"", "// c" },
                { "a.cpp", "int main() { return \"x\"; } // c", "int", "\"x\"", "// c" },
                { "a.ini", "[sec]\nk=v\n; c", "[sec]", null, "; c" },
                { "Dockerfile", "FROM x # c", "FROM", null, "# c" },
                { "script", "#!/usr/bin/env python3\nimport os", "import", null, "#!" } };
            string codeDir = Path.Combine(dir, "code");
            Directory.CreateDirectory(codeDir);
            for (int i = 0; i < code.GetLength(0); i++)
            {
                string p = Path.Combine(codeDir, code[i, 0]);
                File.WriteAllText(p, code[i, 1]);
                f.OpenFile(p);
                Doc d = tabs.Active;
                bool ok = d.Ed.Language != null && !d.Dirty;
                string seen = "";
                for (int k = 2; ok && k < 5; k++)
                {
                    if (code[i, k] == null) continue;
                    int id = d.Ed.StyleAt(code[i, 1].IndexOf(code[i, k]));
                    foreach (Theme t in new[] { Theme.Light, Theme.DarkTheme })
                    {
                        TextStyle st2 = Languages.Styles(d.Ed.Language, t).FirstOrDefault(x => x.Id == id);
                        ok &= !st2.Fore.IsEmpty && st2.Fore != t.Fore;
                    }
                    seen += " " + id;
                }
                Check("上色 " + code[i, 0] + " → " + (d.Ed.Language == null ? "無" : d.Ed.Language.Name) + seen, ok);
                Invoke(f, "CloseDoc", d);
            }
            Check(".txt 維持純文字", clean.Ed.Language == null);
            int broken = Languages.Menu.Count(m => Engine.CreateLexer(Languages.For("x." + m.Value).Lexer) == IntPtr.Zero);
            Check("選單 " + Languages.Menu.Count + " 種語言都有對應的解析器", broken == 0 && Languages.Menu.Count > 70);
            Invoke(f, "Activate", wrap);
            Invoke(f, "SetLanguage", "py");
            Check("手動指定語言", wrap.Ed.Language.Name == "Python");
            foreach (bool dark in new[] { false, true })
            {
                Get<Session>(f, "cfg").Dark = dark;
                Invoke(f, "ApplyTheme");
                f.OpenFile(Path.Combine(a[1], "src", "MainForm.cs"));
                tabs.Active.Ed.Select(tabs.Active.Ed.Text.IndexOf("void BuildMenu"), 0);
                tabs.Active.Ed.ScrollToCaret();
                Shot(f, Path.Combine(a[0], dark ? "code-dark.png" : "code-light.png"));
                string mix = Path.Combine(codeDir, "mix.html");
                File.WriteAllText(mix, "<!DOCTYPE html>\n<html>\n<!-- 註解 😀 한국어 -->\n<style>\n  body { color: red; }\n</style>\n<script>\n  // hello\n  const x = \"字串\" + 42;\n  if (x) { return null; }\n</script>\n<p class=\"a\">繁體中文 &amp; text</p>\n</html>\n");
                f.OpenFile(mix);
                Shot(f, Path.Combine(a[0], dark ? "mix-dark.png" : "mix-light.png"));
                Invoke(f, "CloseDoc", tabs.Active);
                Invoke(f, "CloseDoc", tabs.Active);
            }
            Invoke(f, "Activate", clean);

            // 關閉再開：未存內容、分頁、設定都回來
            string editText = ed.Ed.Text;
            int count = tabs.Docs.Count;
            f.Close();
            f = Open(data);
            tabs = Get<TabBar>(f, "tabs");
            Check("還原分頁數 " + tabs.Docs.Count + "/" + count, tabs.Docs.Count == count);
            Check("還原使用中的分頁", tabs.Active.FilePath == clean.FilePath);
            Check("還原未命名內容", tabs.Docs.Any(d => d.FilePath == null && d.Ed.Text == unsaved && d.Dirty));
            Doc re = tabs.Docs.First(d => d.FilePath == edit);
            Check("還原未儲存的修改，原檔未動", re.Ed.Text == editText && re.Dirty && File.ReadAllText(edit) == "foo bar foo\nFoo food\nend");
            Check("還原手動指定的語言", tabs.Docs.First(d => d.FilePath == null).Ed.Language.Name == "Python");
            Check("還原深色設定", Get<Session>(f, "cfg").Dark);

            // 工作階段檔損毀時救回備份
            f.Close();
            File.WriteAllText(Path.Combine(data, "session.json"), "{broken");
            f = Open(data);
            tabs = Get<TabBar>(f, "tabs");
            Check("設定檔損毀仍救回未存內容", tabs.Docs.Any(d => d.Ed.Text == unsaved) && tabs.Docs.Any(d => d.Ed.Text == editText));
            f.Close();

            // 效能
            string big = Path.Combine(dir, "big.txt");
            File.WriteAllText(big, string.Concat(Enumerable.Range(0, 200000).Select(i => "line " + i + " 這是一行測試文字 abcdefghijklmnop\r\n")));
            f = Open(Path.Combine(dir, "data2"));
            tabs = Get<TabBar>(f, "tabs");
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            f.OpenFile(big);
            Application.DoEvents();
            long openMs = sw.ElapsedMilliseconds;
            tabs.Active.Ed.Select(tabs.Active.Ed.TextLength, 0);
            sw.Restart();
            for (int i = 0; i < 20; i++) { tabs.Active.Ed.ReplaceSelection("x"); Application.DoEvents(); }
            Console.WriteLine("INFO  " + new FileInfo(big).Length / 1048576 + " MB / 20 萬行：開啟 " + openMs + " ms，每次按鍵 " + sw.ElapsedMilliseconds / 20 + " ms");
            Shot(f, Path.Combine(a[0], "big.png"));
            string bigCs = Path.Combine(dir, "big.cs");
            File.WriteAllText(bigCs, string.Concat(Enumerable.Range(0, 100000).Select(i => "    if (x == " + i + ") { return \"字串\"; } // 註解 abcdefghijklmnop\n")));
            sw.Restart();
            f.OpenFile(bigCs);
            Application.DoEvents();
            openMs = sw.ElapsedMilliseconds;
            sw.Restart();
            tabs.Active.Ed.Select(tabs.Active.Ed.TextLength, 0);
            tabs.Active.Ed.ScrollToCaret();
            f.Refresh();
            Application.DoEvents();
            Console.WriteLine("INFO  " + new FileInfo(bigCs).Length / 1048576 + " MB / 10 萬行 C#：開啟 " + openMs + " ms，跳到檔尾並上色 " + sw.ElapsedMilliseconds + " ms");
            System.Threading.Thread.Sleep(300);
            Application.DoEvents();
            TimeSpan cpu = System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime;
            sw.Restart();
            while (sw.ElapsedMilliseconds < 1500) { Application.DoEvents(); System.Threading.Thread.Sleep(10); }
            double used = (System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalMilliseconds / 15;
            Check("閒置時不佔 CPU（" + used.ToString("0") + "%）", used < 20);
            f.Close();

            Console.WriteLine(failed == 0 ? "全部通過" : failed + " 項失敗");
            return failed;
        }
    }
}
