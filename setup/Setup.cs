using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Notepad-- 安裝程式")]
[assembly: AssemblyProduct("Notepad--")]
[assembly: AssemblyVersion("1.2.0.0")]

namespace NotepadMM
{
    /// <summary>
    /// 只安裝給目前使用者，不需要系統管理員。
    /// 參數：/quiet 不顯示畫面；/uninstall 解除安裝；/test 資料夾：全部寫到測試用的位置。
    /// </summary>
    static class Setup
    {
        const string App = "Notepad--", Exe = "Notepad--.exe", Uninstaller = "uninstall.exe", ProgId = "NotepadMM.Text";
        static readonly string[] Extensions = {
            ".txt", ".log", ".ini", ".cfg", ".conf", ".md", ".csv", ".json", ".xml", ".yaml", ".yml", ".toml", ".sql", ".cs", ".c", ".cpp", ".h",
            ".hpp", ".java", ".py", ".js", ".ts", ".css", ".go", ".rs", ".kt", ".php", ".rb", ".lua", ".sh", ".properties" };

        [DllImport("shell32.dll")]
        static extern void SHChangeNotify(int ev, int flags, IntPtr a, IntPtr b);

        static string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", App);
        static string startMenu = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        static string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        static string software = "Software\\";
        static bool quiet;

        static string ExePath { get { return Path.Combine(dir, Exe); } }
        static string Command { get { return "\"" + ExePath + "\" \"%1\""; } }
        static string ShellKey { get { return software + @"Classes\*\shell\Notepad--"; } }
        static string AppKey { get { return software + @"Classes\Applications\" + Exe; } }
        static string ProgKey { get { return software + @"Classes\" + ProgId; } }
        static string UninstallKey { get { return software + @"Microsoft\Windows\CurrentVersion\Uninstall\" + App; } }
        static string StartLink { get { return Path.Combine(startMenu, App + ".lnk"); } }
        static string DesktopLink { get { return Path.Combine(desktop, App + ".lnk"); } }

        [STAThread]
        static int Main(string[] args)
        {
            bool uninstall = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "/uninstall") uninstall = true;
                else if (args[i] == "/quiet") quiet = true;
                else if (args[i] == "/test" && i + 1 < args.Length)
                {
                    string root = Path.GetFullPath(args[++i]);
                    dir = Path.Combine(root, "app");
                    startMenu = Path.Combine(root, "start");
                    desktop = Path.Combine(root, "desktop");
                    software = "Software\\NotepadMM-SetupTest\\";
                    Directory.CreateDirectory(startMenu);
                    Directory.CreateDirectory(desktop);
                }
            }
            Application.EnableVisualStyles();
            try
            {
                if (uninstall) return Uninstall() ? 0 : 1;
                if (quiet) { Install(true, true, false); return 0; }
                Application.Run(new SetupForm());
                return 0;
            }
            catch (Exception ex)
            {
                if (quiet) Console.Error.WriteLine(ex); else Fail(ex);
                return 1;
            }
        }

        static void Fail(Exception ex) { MessageBox.Show(ex.Message, App, MessageBoxButtons.OK, MessageBoxIcon.Error); }

        /// <summary>程式開著就不能覆寫。只請使用者關閉，不強制結束。</summary>
        static bool WaitClosed()
        {
            while (true)
            {
                if (!File.Exists(ExePath)) return true;
                try { using (new FileStream(ExePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) return true; }
                catch (IOException)
                {
                    if (quiet) throw new IOException("Notepad-- 還開著，請先關閉。");
                    if (MessageBox.Show("Notepad-- 還開著，請先關閉再按「重試」。\n\n未儲存的內容會自動保留。", App, MessageBoxButtons.RetryCancel, MessageBoxIcon.Information) != DialogResult.Retry) return false;
                }
            }
        }

        public static bool Install(bool context, bool start, bool desk)
        {
            if (!WaitClosed()) return false;
            Directory.CreateDirectory(dir);
            byte[] data;
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(Exe))
            using (MemoryStream ms = new MemoryStream()) { s.CopyTo(ms); data = ms.ToArray(); }
            File.WriteAllBytes(ExePath, data);
            string self = Assembly.GetExecutingAssembly().Location, un = Path.Combine(dir, Uninstaller);
            if (!string.Equals(self, un, StringComparison.OrdinalIgnoreCase)) File.Copy(self, un, true);

            if (context)
            {
                Set(ShellKey, "", "用 Notepad-- 編輯");
                Set(ShellKey, "Icon", "\"" + ExePath + "\"");
                Set(ShellKey + @"\command", "", Command);
            }
            else RemoveShell();

            // 讓「開啟檔案」清單和 Windows 預設應用程式設定找得到它；不會改掉目前的預設程式
            Set(AppKey, "FriendlyAppName", App);
            Set(AppKey + @"\shell\open\command", "", Command);
            Set(ProgKey, "", "文字文件");
            Set(ProgKey + @"\DefaultIcon", "", "\"" + ExePath + "\",0");
            Set(ProgKey + @"\shell\open\command", "", Command);
            Set(software + @"NotepadMM\Capabilities", "ApplicationName", App);
            Set(software + @"NotepadMM\Capabilities", "ApplicationDescription", "不連網、不更新的文字編輯器");
            foreach (string e in Extensions)
            {
                Set(AppKey + @"\SupportedTypes", e, "");
                Set(software + @"Classes\" + e + @"\OpenWithProgids", ProgId, "");
                Set(software + @"NotepadMM\Capabilities\FileAssociations", e, ProgId);
            }
            Set(software + "RegisteredApplications", App, software + @"NotepadMM\Capabilities");

            Set(UninstallKey, "DisplayName", App);
            Set(UninstallKey, "DisplayVersion", Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
            Set(UninstallKey, "DisplayIcon", ExePath);
            Set(UninstallKey, "InstallLocation", dir);
            Set(UninstallKey, "UninstallString", "\"" + un + "\" /uninstall");
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                k.SetValue("NoModify", 1);
                k.SetValue("NoRepair", 1);
                k.SetValue("EstimatedSize", (int)((data.Length + new FileInfo(un).Length) / 1024));
            }

            Link(StartLink, start);
            Link(DesktopLink, desk);
            SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
            return true;
        }

        static void Set(string key, string name, string value)
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(key)) k.SetValue(name, value);
        }

        static void Link(string path, bool wanted)
        {
            if (!wanted) { if (File.Exists(path)) File.Delete(path); return; }
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            object shell = Activator.CreateInstance(t);
            object link = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { path });
            link.GetType().InvokeMember("TargetPath", BindingFlags.SetProperty, null, link, new object[] { ExePath });
            link.GetType().InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, link, new object[] { dir });
            link.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
        }

        static void RemoveShell() { Registry.CurrentUser.DeleteSubKeyTree(ShellKey, false); }

        static bool Uninstall()
        {
            if (!quiet && MessageBox.Show("要解除安裝 Notepad-- 嗎？\n\n設定和未儲存的內容會保留在：\n%APPDATA%\\Notepad--", App, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return false;
            if (!WaitClosed()) return false;

            // 右鍵選單如果已改指向別處的 Notepad--.exe（在程式裡勾選的），就不要刪
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(ShellKey + @"\command"))
                if (k != null && !string.Equals(k.GetValue("") as string, Command, StringComparison.OrdinalIgnoreCase)) goto skip;
            RemoveShell();
        skip:
            Registry.CurrentUser.DeleteSubKeyTree(AppKey, false);
            Registry.CurrentUser.DeleteSubKeyTree(ProgKey, false);
            Registry.CurrentUser.DeleteSubKeyTree(software + "NotepadMM", false);
            foreach (string e in Extensions)
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(software + @"Classes\" + e + @"\OpenWithProgids", true))
                    if (k != null) k.DeleteValue(ProgId, false);
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(software + "RegisteredApplications", true))
                if (k != null) k.DeleteValue(App, false);
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
            Link(StartLink, false);
            Link(DesktopLink, false);
            if (File.Exists(ExePath)) File.Delete(ExePath);
            SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
            if (!quiet) MessageBox.Show("已解除安裝。", App, MessageBoxButtons.OK, MessageBoxIcon.Information);

            // 執行中的自己刪不掉，結束後再刪；rd 不加 /s，資料夾裡有別的東西就會留下
            string un = Path.Combine(dir, Uninstaller);
            if (string.Equals(Assembly.GetExecutingAssembly().Location, un, StringComparison.OrdinalIgnoreCase))
                Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                    "/d /c \"ping -n 3 127.0.0.1 >nul & del \"" + un + "\" & rd \"" + dir + "\"\"")
                    { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Environment.SystemDirectory });
            return true;
        }

        sealed class SetupForm : Form
        {
            public SetupForm()
            {
                Text = "安裝 Notepad--";
                Font = SystemFonts.MessageBoxFont;
                FormBorderStyle = FormBorderStyle.FixedDialog;
                MaximizeBox = MinimizeBox = false;
                StartPosition = FormStartPosition.CenterScreen;
                try { Icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location); } catch (Exception) { }
                int h = Font.Height, x = h + 4, y = h, w = h * 27;
                bool upgrade = File.Exists(ExePath);

                Label title = new Label { Text = upgrade ? "更新已安裝的 Notepad--" : "安裝 Notepad--", AutoSize = true, Location = new Point(x, y), Font = new Font(Font.FontFamily, Font.Size * 1.5f) };
                Controls.Add(title);
                y += h * 2 + 8;
                Controls.Add(new Label { Text = "只安裝給目前的使用者，不需要系統管理員權限。\n位置：" + dir, Location = new Point(x, y), Size = new Size(w, h * 3 + 4) });
                y += h * 3 + 10;
                CheckBox context = Box("加入滑鼠右鍵選單「用 Notepad-- 編輯」", true, x, ref y);
                CheckBox start = Box("加入開始功能表", true, x, ref y);
                CheckBox desk = Box("在桌面建立捷徑", File.Exists(DesktopLink), x, ref y);
                y += h / 2;
                Button cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel };
                Button ok = new Button { Text = upgrade ? "更新" : "安裝" };
                cancel.SetBounds(x + w - h * 5, y, h * 5, h + 14);
                ok.SetBounds(cancel.Left - h * 5 - 8, y, h * 5, h + 14);
                Controls.Add(ok);
                Controls.Add(cancel);
                cancel.Click += delegate { Close(); };
                AcceptButton = ok;
                CancelButton = cancel;
                ClientSize = new Size(w + x * 2, ok.Bottom + h);
                ok.Click += delegate
                {
                    try
                    {
                        Enabled = false;
                        if (!Install(context.Checked, start.Checked, desk.Checked)) return;
                        string tip = context.Checked ? "\n\n在檔案上按右鍵就能看到「用 Notepad-- 編輯」。\nWindows 11 要先按「顯示其他選項」（或按 Shift + 右鍵）。" : "";
                        if (MessageBox.Show(this, "安裝完成。" + tip + "\n\n要現在開啟 Notepad-- 嗎？", App, MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes) Process.Start(ExePath);
                        Close();
                    }
                    catch (Exception ex) { Fail(ex); }
                    finally { Enabled = true; }
                };
            }

            CheckBox Box(string text, bool on, int x, ref int y)
            {
                CheckBox c = new CheckBox { Text = text, Checked = on, AutoSize = true, Location = new Point(x, y) };
                Controls.Add(c);
                y += Font.Height + 12;
                return c;
            }
        }
    }
}
