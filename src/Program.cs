using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Notepad--")]
[assembly: AssemblyProduct("Notepad--")]
[assembly: AssemblyVersion("1.2.0.0")]

namespace NotepadMM
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Notepad--");
            List<string> files = new List<string>();
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--data" && i + 1 < args.Length) data = Path.GetFullPath(args[++i]);
                else
                {
                    try { files.Add(Path.GetFullPath(args[i])); }
                    catch (Exception) { files.Add(args[i]); }
                }
            }

            string name = "NotepadMM-" + Process.GetCurrentProcess().SessionId + "-" + Convert.ToBase64String(Encoding.UTF8.GetBytes(data.ToLowerInvariant())).Replace('/', '_');
            if (name.Length > 200) name = name.Substring(0, 24) + data.ToLowerInvariant().GetHashCode();
            bool first;
            using (Mutex mutex = new Mutex(true, @"Local\" + name, out first))
            {
                if (!first && Forward(name, files)) return;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                // 聯絡不上已開啟的視窗時仍可使用，但不碰它的工作階段檔
                MainForm form;
                try { form = new MainForm(data, first); }
                catch (Exception ex)
                {
                    MessageBox.Show("Notepad-- 無法啟動：\n\n" + ex.Message, "Notepad--", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                if (first) form.Load += delegate { Listen(name, form); };
                form.Shown += delegate { foreach (string f in files) form.OpenFile(f); };
                Application.Run(form);
                GC.KeepAlive(mutex);
            }
        }

        static bool Forward(string name, List<string> files)
        {
            try
            {
                Native.AllowSetForegroundWindow(-1);
                using (NamedPipeClientStream p = new NamedPipeClientStream(".", name, PipeDirection.Out))
                {
                    p.Connect(3000);
                    byte[] b = Encoding.UTF8.GetBytes(string.Join("\n", files.ToArray()));
                    p.Write(b, 0, b.Length);
                }
                return true;
            }
            catch (Exception) { return false; }
        }

        static void Listen(string name, MainForm form)
        {
            Thread t = new Thread(delegate()
            {
                while (true)
                {
                    try
                    {
                        using (NamedPipeServerStream p = new NamedPipeServerStream(name, PipeDirection.In, 1))
                        {
                            p.WaitForConnection();
                            string s;
                            using (StreamReader r = new StreamReader(p, Encoding.UTF8)) s = r.ReadToEnd();
                            string[] files = s.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
                            form.BeginInvoke((Action)delegate { form.OpenFromOther(files); });
                        }
                    }
                    catch (InvalidOperationException) { return; }   // 視窗已關閉
                    catch (Exception) { Thread.Sleep(200); }
                }
            });
            t.IsBackground = true;
            t.Start();
        }
    }
}
