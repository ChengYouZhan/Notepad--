using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace NotepadMM
{
    public sealed class TabState
    {
        public string Path, Untitled, Backup, Encoding, Eol, Stamp, Lang;
        public bool ForceDirty, Dirty;
        public int Caret;
    }

    public sealed class Session
    {
        public List<TabState> Tabs = new List<TabState>();
        public List<string> Recent = new List<string>();
        public int Active;
        public int X, Y, W, H;
        public bool Maximized, Wrap, Dark, TopMost, HideLineNumbers;
        public string FontName;
        public float FontSize, Zoom = 1f;
    }

    public sealed class MainForm : Form
    {
        const string AppName = "Notepad--";
        const long BigFile = 100L * 1024 * 1024;
        const int NoColourAbove = 30 * 1024 * 1024;

        readonly string dataDir, backupDir, sessionFile;
        readonly bool keepSession;
        readonly TabBar tabs = new TabBar();
        readonly Panel host = new Panel { Dock = DockStyle.Fill };
        readonly MenuStrip menu = new MenuStrip();
        readonly StatusStrip status = new StatusStrip { SizingGrip = true, RenderMode = ToolStripRenderMode.ManagerRenderMode, ShowItemToolTips = true };
        readonly ToolStripStatusLabel stInfo = new ToolStripStatusLabel { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
        readonly ToolStripStatusLabel stPos = new ToolStripStatusLabel(), stZoom = new ToolStripStatusLabel();
        readonly ToolStripDropDownButton stEol = new ToolStripDropDownButton(), stEnc = new ToolStripDropDownButton(), stLang = new ToolStripDropDownButton();
        readonly Timer timer = new Timer { Interval = 3000 };
        readonly List<string> closed = new List<string>();
        readonly Session cfg;
        ToolStripMenuItem recentMenu, wrapItem, darkItem, topItem, lineItem, shellItem;
        Font editFont;
        Theme theme;
        bool sessionStale = true, checkingDisk;

        Panel findBar;
        TextBox findBox, replBox;
        CheckBox optCase, optWord, optRegex;
        Label findMsg;

        Doc Cur { get { return tabs.Active; } }

        public MainForm(string dataDir, bool keepSession)
        {
            this.dataDir = dataDir;
            this.keepSession = keepSession;
            backupDir = Path.Combine(dataDir, "backup");
            sessionFile = Path.Combine(dataDir, "session.json");

            Text = AppName;
            Font = SystemFonts.MessageBoxFont;
            KeyPreview = true;
            AllowDrop = true;
            try { Icon = Icon.ExtractAssociatedIcon(typeof(MainForm).Assembly.Location); } catch (Exception) { }

            Engine.Load(dataDir);
            Languages.Load(Engine.Properties);
            bool damaged;
            cfg = LoadSession(out damaged);
            editFont = new Font(cfg.FontName ?? "Consolas", cfg.FontSize > 0 ? cfg.FontSize : 11f);

            BuildMenu();
            BuildFindBar();
            status.Items.AddRange(new ToolStripItem[] { stInfo, stPos, stZoom, stLang, stEol, stEnc });
            tabs.Font = Font;
            tabs.Height = Font.Height + 14;
            Controls.Add(host);
            Controls.Add(findBar);
            Controls.Add(tabs);
            Controls.Add(menu);
            Controls.Add(status);
            MainMenuStrip = menu;

            tabs.Selected += Activate;
            tabs.CloseRequested += delegate(Doc d) { CloseDoc(d); };
            tabs.NewRequested += delegate { NewDoc(); };
            tabs.MenuRequested += ShowTabMenu;
            DragEnter += OnFileDragEnter;
            DragDrop += OnFileDrop;

            StartPosition = FormStartPosition.WindowsDefaultLocation;
            Size = new Size(1000, 700);
            if (cfg.W > 200 && cfg.H > 150)
            {
                Rectangle r = new Rectangle(cfg.X, cfg.Y, cfg.W, cfg.H);
                foreach (Screen s in Screen.AllScreens)
                    if (Rectangle.Intersect(s.WorkingArea, r).Width > 100 && Rectangle.Intersect(s.WorkingArea, r).Height > 50)
                    {
                        StartPosition = FormStartPosition.Manual;
                        Bounds = r;
                        break;
                    }
            }
            if (cfg.Maximized) WindowState = FormWindowState.Maximized;
            TopMost = cfg.TopMost;

            ApplyTheme();
            RestoreTabs(damaged);
            timer.Tick += delegate { TrySaveSession(false); };
            timer.Start();
        }

        // ───────────── 選單 ─────────────

        static ToolStripMenuItem Item(string text, Keys keys, Action act)
        {
            ToolStripMenuItem i = new ToolStripMenuItem(text);
            if (keys != Keys.None) i.ShortcutKeys = keys;
            i.Click += delegate { act(); };
            return i;
        }

        static ToolStripMenuItem Hint(string text, string hint, Action act)
        {
            ToolStripMenuItem i = Item(text, Keys.None, act);
            i.ShortcutKeyDisplayString = hint;
            return i;
        }

        void BuildMenu()
        {
            const Keys C = Keys.Control, S = Keys.Shift;
            ToolStripMenuItem file = new ToolStripMenuItem("檔案(&F)");
            recentMenu = new ToolStripMenuItem("最近開啟的檔案(&R)");
            file.DropDownItems.AddRange(new ToolStripItem[] {
                Item("新增分頁(&N)", C | Keys.N, delegate { NewDoc(); }),
                Item("開啟(&O)...", C | Keys.O, OpenDialog),
                recentMenu,
                Item("重新開啟剛關閉的檔案", C | S | Keys.T, ReopenClosed),
                Item("從磁碟重新載入", Keys.None, delegate { ReloadCurrent(null); }),
                new ToolStripSeparator(),
                Item("儲存(&S)", C | Keys.S, delegate { Save(Cur); }),
                Item("另存新檔(&A)...", C | S | Keys.S, delegate { SaveAs(Cur); }),
                Item("全部儲存", C | Keys.Alt | Keys.S, SaveAll),
                new ToolStripSeparator(),
                Item("關閉分頁(&W)", C | Keys.W, delegate { CloseDoc(Cur); }),
                Item("結束(&X)", Keys.None, Close) });
            recentMenu.DropDownItems.Add("(無)");
            recentMenu.DropDownOpening += delegate { FillRecent(); };

            ToolStripMenuItem edit = new ToolStripMenuItem("編輯(&E)");
            edit.DropDownItems.AddRange(new ToolStripItem[] {
                Hint("復原(&U)", "Ctrl+Z", delegate { Cur.Ed.Undo(); }),
                Hint("取消復原(&R)", "Ctrl+Y", delegate { Cur.Ed.Redo(); }),
                new ToolStripSeparator(),
                Hint("剪下(&T)", "Ctrl+X", delegate { Cur.Ed.Cut(); }),
                Hint("複製(&C)", "Ctrl+C", delegate { Cur.Ed.Copy(); }),
                Hint("貼上(&P)", "Ctrl+V", delegate { Cur.Ed.PasteText(); }),
                Hint("全選(&A)", "Ctrl+A", delegate { Cur.Ed.SelectAll(); }),
                new ToolStripSeparator(),
                Item("尋找(&F)...", C | Keys.F, delegate { ShowFind(findBox); }),
                Item("取代(&H)...", C | Keys.H, delegate { ShowFind(replBox); }),
                Item("找下一個", Keys.F3, delegate { Find(true); }),
                Item("找上一個", S | Keys.F3, delegate { Find(false); }),
                Item("移至行(&G)...", C | Keys.G, GoToLine),
                new ToolStripSeparator(),
                Item("插入日期時間(&D)", Keys.F5, delegate { if (!Cur.Ed.ReadOnly) Cur.Ed.ReplaceSelection(DateTime.Now.ToString("yyyy/MM/dd HH:mm")); }) });

            ToolStripMenuItem format = new ToolStripMenuItem("格式(&O)");
            wrapItem = Item("自動換行(&W)", Keys.Alt | Keys.Z, delegate
            {
                cfg.Wrap = !cfg.Wrap;
                foreach (Doc d in tabs.Docs) Unmodified(d, delegate { d.Ed.Wrap = cfg.Wrap; });
                SettingsChanged();
            });
            ToolStripMenuItem reopen = new ToolStripMenuItem("用其他編碼重新開啟");
            foreach (FileEncoding e in FileEncoding.All)
            {
                FileEncoding enc = e;
                reopen.DropDownItems.Add(Item(e.Name, Keys.None, delegate { ReloadCurrent(enc); }));
            }
            format.DropDownItems.AddRange(new ToolStripItem[] { wrapItem, Item("字型(&F)...", Keys.None, ChooseFont), new ToolStripSeparator(), reopen });

            ToolStripMenuItem view = new ToolStripMenuItem("檢視(&V)");
            lineItem = Item("行號(&L)", Keys.None, delegate
            {
                cfg.HideLineNumbers = !cfg.HideLineNumbers;
                foreach (Doc d in tabs.Docs) d.Ed.ShowLineNumbers = !cfg.HideLineNumbers;
                SettingsChanged();
            });
            darkItem = Item("深色模式(&D)", Keys.None, delegate { cfg.Dark = !cfg.Dark; ApplyTheme(); SettingsChanged(); });
            topItem = Item("永遠在最上層(&T)", Keys.None, delegate { cfg.TopMost = !cfg.TopMost; TopMost = cfg.TopMost; SettingsChanged(); });
            view.DropDownItems.AddRange(new ToolStripItem[] {
                Hint("放大", "Ctrl++", delegate { Zoom(0.1f); }),
                Hint("縮小", "Ctrl+-", delegate { Zoom(-0.1f); }),
                Hint("還原縮放", "Ctrl+0", delegate { Zoom(0); }),
                new ToolStripSeparator(), lineItem, darkItem, topItem });

            ToolStripMenuItem tools = new ToolStripMenuItem("設定(&T)");
            shellItem = Item("加入檔案右鍵選單", Keys.None, ToggleShell);
            tools.DropDownItems.AddRange(new ToolStripItem[] {
                shellItem,
                Item("設為預設文字編輯器...", Keys.None, delegate
                {
                    Info("Windows 只允許使用者自己指定預設程式：\n\n在任一 .txt 檔按右鍵 → 開啟檔案 → 選擇其他應用程式 → 選 Notepad--.exe → 按「一律」。");
                }),
                Item("開啟暫存備份資料夾", Keys.None, delegate { Directory.CreateDirectory(dataDir); Process.Start("explorer.exe", "\"" + dataDir + "\""); }),
                new ToolStripSeparator(),
                Item("編輯核心授權 (Scintilla)", Keys.None, delegate { Info(Engine.License); }) });
            tools.DropDownOpening += delegate { shellItem.Checked = ShellInstalled(); };

            ToolStripMenuItem lang = new ToolStripMenuItem("語言(&L)");
            FillLanguages(lang.DropDownItems);
            FillLanguages(stLang.DropDownItems);
            stLang.ToolTipText = "語法上色的語言";
            menu.Items.AddRange(new ToolStripItem[] { file, edit, format, view, lang, tools });

            foreach (FileEncoding e in FileEncoding.All)
            {
                FileEncoding enc = e;
                stEnc.DropDownItems.Add(Item("轉換為 " + e.Name, Keys.None, delegate { SetFormat(enc, Cur.Eol); }));
            }
            stEnc.ToolTipText = "存檔使用的編碼";
            stEol.DropDownItems.Add(Item("Windows (CRLF)", Keys.None, delegate { SetFormat(Cur.Enc, "\r\n"); }));
            stEol.DropDownItems.Add(Item("Unix (LF)", Keys.None, delegate { SetFormat(Cur.Enc, "\n"); }));
            stEol.DropDownItems.Add(Item("舊版 Mac (CR)", Keys.None, delegate { SetFormat(Cur.Enc, "\r"); }));
            stEol.ToolTipText = "換行格式";
            SettingsChanged();
        }

        void SettingsChanged()
        {
            wrapItem.Checked = cfg.Wrap;
            darkItem.Checked = cfg.Dark;
            topItem.Checked = cfg.TopMost;
            lineItem.Checked = !cfg.HideLineNumbers;
            sessionStale = true;
        }

        protected override bool ProcessCmdKey(ref Message m, Keys k)
        {
            switch (k)
            {
                case Keys.Control | Keys.T: NewDoc(); return true;
                case Keys.Control | Keys.Tab: case Keys.Control | Keys.PageDown: Cycle(1); return true;
                case Keys.Control | Keys.Shift | Keys.Tab: case Keys.Control | Keys.PageUp: Cycle(-1); return true;
                case Keys.Control | Keys.Oemplus: case Keys.Control | Keys.Shift | Keys.Oemplus: case Keys.Control | Keys.Add: Zoom(0.1f); return true;
                case Keys.Control | Keys.OemMinus: case Keys.Control | Keys.Subtract: Zoom(-0.1f); return true;
                case Keys.Control | Keys.D0: case Keys.Control | Keys.NumPad0: Zoom(0); return true;
                case Keys.Escape: if (findBar.Visible) { findBar.Hide(); Cur.Ed.Focus(); return true; } break;
            }
            return base.ProcessCmdKey(ref m, k);
        }

        void Cycle(int step)
        {
            int n = tabs.Docs.Count;
            Activate(tabs.Docs[(tabs.Docs.IndexOf(Cur) + step + n) % n]);
        }

        // ───────────── 外觀 ─────────────

        void ApplyTheme()
        {
            theme = cfg.Dark ? Theme.DarkTheme : Theme.Light;
            BackColor = theme.Bar;
            host.BackColor = theme.Back;
            ToolStripManager.Renderer = new ThemeRenderer(theme);
            tabs.Theme = theme;
            tabs.Invalidate();
            findBar.BackColor = theme.Bar;
            findBar.ForeColor = theme.BarFore;
            foreach (Control c in findBar.Controls)
            {
                c.ForeColor = theme.BarFore;
                if (c is TextBox) c.BackColor = theme.Back;
                Button b = c as Button;
                if (b != null) b.FlatAppearance.BorderColor = theme.Border;
            }
            foreach (Doc d in tabs.Docs) StyleDoc(d);
            if (IsHandleCreated) DarkTitle();
        }

        void DarkTitle()
        {
            int on = cfg.Dark ? 1 : 0;
            Native.DwmSetWindowAttribute(Handle, 20, ref on, 4);
        }

        void StyleDoc(Doc d)
        {
            d.Ed.SetLook(editFont, theme, LanguageOf(d));
            d.Ed.ShowLineNumbers = !cfg.HideLineNumbers;
        }

        static Language LanguageOf(Doc d)
        {
            if (d.LangExt == "" || d.Ed.TextLength > NoColourAbove) return null;
            if (d.LangExt != null) return Languages.For("x." + d.LangExt);
            if (d.FilePath == null) return null;
            int end = d.Ed.LogicalLineCount > 1 ? d.Ed.LogicalLineStart(1) : d.Ed.TextLength;
            return Languages.Detect(Path.GetFileName(d.FilePath), d.Ed.TextRange(0, Math.Min(end, 200)));
        }

        /// <summary>檔名或手動選擇改變後，語言不同才重新上色。</summary>
        void RefreshLanguage(Doc d)
        {
            if (LanguageOf(d) != d.Ed.Language) StyleDoc(d);
            if (d == Cur) UpdateStatus();
        }

        void SetLanguage(string ext)
        {
            Cur.LangExt = ext;
            sessionStale = true;
            RefreshLanguage(Cur);
        }

        void FillLanguages(ToolStripItemCollection items)
        {
            items.Add(Item("依檔名自動判斷", Keys.None, delegate { SetLanguage(null); }));
            items.Add(Item("純文字", Keys.None, delegate { SetLanguage(""); }));
            items.Add(new ToolStripSeparator());
            ToolStripMenuItem group = null;
            foreach (KeyValuePair<string, string> l in Languages.Menu)
            {
                string ext = l.Value, letter = l.Key.Substring(0, 1).ToUpperInvariant();
                if (group == null || group.Text != letter) items.Add(group = new ToolStripMenuItem(letter));
                group.DropDownItems.Add(Item(l.Key, Keys.None, delegate { SetLanguage(ext); }));
            }
        }

        /// <summary>改外觀也會觸發 TextChanged，這段期間不算修改。</summary>
        static void Unmodified(Doc d, Action act)
        {
            bool old = d.Loading;
            d.Loading = true;
            try { act(); } finally { d.Loading = old; }
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle(); }

        void ChooseFont()
        {
            using (FontDialog dlg = new FontDialog { Font = editFont, ShowEffects = false, AllowVerticalFonts = false })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                editFont = new Font(dlg.Font.FontFamily, dlg.Font.SizeInPoints);
                cfg.FontName = editFont.Name;
                cfg.FontSize = editFont.Size;
                foreach (Doc d in tabs.Docs) StyleDoc(d);
                sessionStale = true;
            }
        }

        void Zoom(float delta)
        {
            float z = delta == 0 ? 1f : Cur.Ed.ZoomFactor + delta;
            cfg.Zoom = Math.Max(0.3f, Math.Min(5f, z));
            foreach (Doc d in tabs.Docs) SetZoom(d);
            sessionStale = true;
            UpdateStatus();
        }

        void SetZoom(Doc d)
        {
            Unmodified(d, delegate { d.Ed.ZoomFactor = cfg.Zoom; });
        }

        void UpdateTitle()
        {
            if (Cur == null) return;
            Text = (Cur.Dirty ? "● " : "") + (Cur.FilePath ?? Cur.Title) + " - " + AppName;
            tabs.Invalidate();
        }

        void UpdateStatus()
        {
            Doc d = Cur;
            if (d == null) return;
            int start;
            int line = d.Ed.LogicalLine(d.Ed.SelectionStart, out start);
            int sel = d.Ed.SelectionLength;
            stPos.Text = string.Format("第 {0} 行，第 {1} 欄{2}    共 {3:N0} 字元", line + 1, d.Ed.SelectionStart - start + 1,
                sel > 0 ? "（選取 " + sel + "）" : "", d.Ed.TextLength);
            stZoom.Text = Math.Round(d.Ed.ZoomFactor * 100) + "%";
            stEnc.Text = d.Enc.Name;
            stLang.Text = d.Ed.Language == null ? "純文字" : d.Ed.Language.Name.Replace("&", "&&");
            stEol.Text = (d.Eol == "\n" ? "LF" : d.Eol == "\r" ? "CR" : "CRLF") + (d.MixedEol ? "（混合，存檔時統一）" : "");
            stInfo.Text = d.Protected ? "唯讀保護：內容無法原樣寫回，可換編碼重新開啟或另存新檔" : "";
        }

        // ───────────── 分頁 ─────────────

        Doc AddDoc()
        {
            Doc d = new Doc();
            d.Ed.Wrap = cfg.Wrap;
            StyleDoc(d);
            SetZoom(d);
            d.Ed.TextChanged += delegate
            {
                if (d.Loading) return;
                d.BackupStale = true;
                sessionStale = true;
                if (d.RecalcDirty()) UpdateTitle();
                UpdateStatus();
            };
            d.Ed.SelectionChanged += delegate { if (d == Cur && !d.Loading) UpdateStatus(); };
            d.Ed.ZoomChanged += delegate
            {
                if (d.Loading) return;
                cfg.Zoom = d.Ed.ZoomFactor;     // Ctrl+滾輪
                sessionStale = true;
                UpdateStatus();
            };
            d.Ed.DragEnter += OnFileDragEnter;
            d.Ed.DragDrop += OnFileDrop;
            ContextMenuStrip cm = new ContextMenuStrip();
            cm.Items.AddRange(new ToolStripItem[] {
                Item("復原", Keys.None, delegate { d.Ed.Undo(); }), new ToolStripSeparator(),
                Item("剪下", Keys.None, delegate { d.Ed.Cut(); }), Item("複製", Keys.None, delegate { d.Ed.Copy(); }),
                Item("貼上", Keys.None, delegate { d.Ed.PasteText(); }), new ToolStripSeparator(),
                Item("全選", Keys.None, delegate { d.Ed.SelectAll(); }) });
            d.Ed.ContextMenuStrip = cm;
            tabs.Docs.Add(d);
            sessionStale = true;
            return d;
        }

        public Doc NewDoc()
        {
            Doc d = AddDoc();
            int n = 1;
            while (tabs.Docs.Exists(delegate(Doc x) { return x.Untitled == "未命名 " + n; })) n++;
            d.Untitled = "未命名 " + n;
            Activate(d);
            return d;
        }

        void Activate(Doc d)
        {
            if (Cur != d)
            {
                Doc old = Cur;
                tabs.Active = d;
                host.Controls.Add(d);
                if (old != null) host.Controls.Remove(old);
                sessionStale = true;
            }
            tabs.ShowActive();
            UpdateTitle();
            UpdateStatus();
            d.Ed.Focus();
            if (IsHandleCreated && Visible) BeginInvoke((Action)CheckDisk);
        }

        void ShowTabMenu(Doc d, Point p)
        {
            ContextMenuStrip cm = new ContextMenuStrip();
            cm.Items.Add(Item("關閉", Keys.None, delegate { CloseDoc(d); }));
            cm.Items.Add(Item("關閉其他分頁", Keys.None, delegate
            {
                foreach (Doc x in tabs.Docs.ToArray()) if (x != d && !CloseDoc(x)) return;
            }));
            if (d.FilePath != null)
            {
                cm.Items.Add(new ToolStripSeparator());
                cm.Items.Add(Item("複製完整路徑", Keys.None, delegate { Clipboard.SetText(d.FilePath); }));
                cm.Items.Add(Item("開啟所在資料夾", Keys.None, delegate { Process.Start("explorer.exe", "/select,\"" + d.FilePath + "\""); }));
            }
            cm.Show(tabs, p);
        }

        bool CloseDoc(Doc d)
        {
            if (d.Dirty && !(d.FilePath == null && d.Ed.TextLength == 0))
            {
                Activate(d);
                DialogResult r = MessageBox.Show(this, "要儲存「" + d.Title + "」的變更嗎？", AppName, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (r == DialogResult.Cancel || (r == DialogResult.Yes && !Save(d))) return false;
            }
            int i = tabs.Docs.IndexOf(d);
            tabs.Docs.Remove(d);
            if (d.FilePath != null) closed.Add(d.FilePath);
            if (tabs.Docs.Count == 0) NewDoc();
            else if (Cur == d) Activate(tabs.Docs[Math.Min(i, tabs.Docs.Count - 1)]);
            else tabs.ShowActive();
            d.Dispose();
            sessionStale = true;
            return true;
        }

        void ReopenClosed()
        {
            if (closed.Count == 0) return;
            string p = closed[closed.Count - 1];
            closed.RemoveAt(closed.Count - 1);
            OpenFile(p);
        }

        // ───────────── 開檔 ─────────────

        void OpenDialog()
        {
            using (OpenFileDialog dlg = new OpenFileDialog { Multiselect = true, Filter = "所有檔案 (*.*)|*.*|文字檔 (*.txt)|*.txt" })
            {
                if (Cur.FilePath != null) dlg.InitialDirectory = Path.GetDirectoryName(Cur.FilePath);
                if (dlg.ShowDialog(this) == DialogResult.OK) foreach (string f in dlg.FileNames) OpenFile(f);
            }
        }

        public void OpenFile(string path)
        {
            try { path = Path.GetFullPath(path); }
            catch (Exception ex) { Error("無法開啟 " + path, ex); return; }
            foreach (Doc x in tabs.Docs)
                if (string.Equals(x.FilePath, path, StringComparison.OrdinalIgnoreCase)) { Activate(x); return; }
            if (Directory.Exists(path)) { Info("這是資料夾，不是檔案：\n" + path); return; }

            Doc blank = Cur != null && Cur.FilePath == null && !Cur.Dirty && Cur.Ed.TextLength == 0 ? Cur : null;
            if (!File.Exists(path))
            {
                if (MessageBox.Show(this, "找不到檔案：\n" + path + "\n\n要建立新檔嗎？", AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                Doc n = AddDoc();
                n.FilePath = path;
                n.ForceDirty = n.Dirty = true;
                Activate(n);
            }
            else
            {
                Doc d = AddDoc();
                if (!LoadFile(d, path, null))
                {
                    tabs.Docs.Remove(d);
                    d.Dispose();
                    return;
                }
                Activate(d);
                Remember(path);
            }
            if (blank != null) CloseDoc(blank);
        }

        bool LoadFile(Doc d, string path, FileEncoding enc)
        {
            try
            {
                if (new FileInfo(path).Length > BigFile &&
                    MessageBox.Show(this, "檔案超過 100 MB，開啟會很慢，要繼續嗎？", AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return false;
                Cursor = Cursors.WaitCursor;
                string stamp = Doc.StampOf(path);
                LoadedText t = TextFile.Read(path, enc);
                d.SetText(t.Text);
                d.FilePath = path;
                d.Enc = t.Encoding;
                d.Eol = t.Eol;
                d.MixedEol = t.MixedEol;
                d.Stamp = stamp;
                // 編輯元件可能改寫特殊控制字元（例如 NUL），比對後不一致就保護原檔
                string shown = d.Ed.Text;
                d.Protected = !t.Exact || shown != t.Text;
                d.Ed.ReadOnly = d.Protected;
                d.MarkSaved(shown);
                RefreshLanguage(d);
                return true;
            }
            catch (Exception ex) { Error("無法開啟 " + path, ex); return false; }
            finally { Cursor = Cursors.Default; }
        }

        void ReloadCurrent(FileEncoding enc)
        {
            Doc d = Cur;
            if (d.FilePath == null || !File.Exists(d.FilePath)) { Info("這個分頁還沒有對應的檔案。"); return; }
            if (d.Dirty && MessageBox.Show(this, "重新載入會放棄未儲存的變更，要繼續嗎？", AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            Reload(d, enc);
        }

        void Reload(Doc d, FileEncoding enc)
        {
            int caret = d.Ed.SelectionStart;
            if (!LoadFile(d, d.FilePath, enc)) return;
            d.Ed.Select(Math.Min(caret, d.Ed.TextLength), 0);
            d.Ed.ScrollToCaret();
            sessionStale = true;
            UpdateTitle();
            UpdateStatus();
        }

        void Remember(string path)
        {
            cfg.Recent.RemoveAll(delegate(string s) { return string.Equals(s, path, StringComparison.OrdinalIgnoreCase); });
            cfg.Recent.Insert(0, path);
            if (cfg.Recent.Count > 15) cfg.Recent.RemoveRange(15, cfg.Recent.Count - 15);
            sessionStale = true;
        }

        void FillRecent()
        {
            recentMenu.DropDownItems.Clear();
            foreach (string s in cfg.Recent)
            {
                string p = s;
                recentMenu.DropDownItems.Add(Item(p.Replace("&", "&&"), Keys.None, delegate { OpenFile(p); }));
            }
            if (cfg.Recent.Count == 0) recentMenu.DropDownItems.Add(new ToolStripMenuItem("(無)") { Enabled = false });
        }

        static void OnFileDragEnter(object s, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
        }

        void OnFileDrop(object s, DragEventArgs e)
        {
            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null) return;
            e.Effect = DragDropEffects.None;    // 不讓編輯元件再把檔案當物件插入
            BeginInvoke((Action)delegate { foreach (string f in files) OpenFile(f); });
        }

        /// <summary>由第二個執行個體轉來的檔案。</summary>
        public void OpenFromOther(string[] files)
        {
            if (WindowState == FormWindowState.Minimized) WindowState = cfg.Maximized ? FormWindowState.Maximized : FormWindowState.Normal;
            Activate();
            foreach (string f in files) OpenFile(f);
        }

        // ───────────── 存檔 ─────────────

        bool Save(Doc d)
        {
            if (d.FilePath == null) return SaveAs(d);
            if (d.Protected) { Info("這個檔案的內容無法用目前的編碼原樣寫回，為避免損壞已停用儲存。\n\n請用「格式 → 用其他編碼重新開啟」，或另存成新檔。"); return false; }
            string now = Doc.StampOf(d.FilePath);
            if (now != null && now != d.Stamp &&
                MessageBox.Show(this, "「" + d.Title + "」已被其他程式修改，要覆蓋嗎？", AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return false;
            return WriteDoc(d, d.FilePath);
        }

        bool SaveAs(Doc d)
        {
            using (SaveFileDialog dlg = new SaveFileDialog { Filter = "文字檔 (*.txt)|*.txt|所有檔案 (*.*)|*.*", FilterIndex = d.FilePath == null ? 1 : 2 })
            {
                dlg.FileName = d.FilePath == null ? d.Untitled + ".txt" : Path.GetFileName(d.FilePath);
                if (d.FilePath != null) dlg.InitialDirectory = Path.GetDirectoryName(d.FilePath);
                if (dlg.ShowDialog(this) != DialogResult.OK) return false;
                if (d.Protected && string.Equals(dlg.FileName, d.FilePath, StringComparison.OrdinalIgnoreCase)) { Info("為避免損壞原檔，請換一個檔名。"); return false; }
                foreach (Doc x in tabs.Docs)
                    if (x != d && string.Equals(x.FilePath, dlg.FileName, StringComparison.OrdinalIgnoreCase)) { Info("這個檔案已在另一個分頁開啟，請先關閉該分頁。"); return false; }
                return WriteDoc(d, dlg.FileName);
            }
        }

        public bool WriteDoc(Doc d, string path)
        {
            string text = d.Ed.Text;
            FileEncoding enc = d.Enc;
            byte[] data;
            try
            {
                try { data = TextFile.ToBytes(text, enc, d.Eol); }
                catch (EncoderFallbackException)
                {
                    if (MessageBox.Show(this, "內容含有 " + enc.Name + " 無法表示的字元。\n要改用 UTF-8 儲存嗎？", AppName, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return false;
                    enc = FileEncoding.Utf8;
                    data = TextFile.ToBytes(text, enc, d.Eol);
                }
                if (keepSession) TrySaveSession(false);     // 寫到一半斷電時仍有備份
                TextFile.Write(path, data);
            }
            catch (Exception ex) { Error("無法儲存 " + path, ex); return false; }

            d.FilePath = path;
            d.Untitled = null;
            d.Enc = enc;
            d.MixedEol = false;
            d.Protected = false;
            d.Ed.ReadOnly = false;
            d.Stamp = Doc.StampOf(path);
            d.MarkSaved(text);
            RefreshLanguage(d);
            Remember(path);
            tabs.ShowActive();
            UpdateTitle();
            UpdateStatus();
            return true;
        }

        void SaveAll()
        {
            foreach (Doc d in tabs.Docs.ToArray())
                if (d.Dirty) { Activate(d); if (!Save(d)) return; }
        }

        void SetFormat(FileEncoding enc, string eol)
        {
            Doc d = Cur;
            if (d.Protected) { Info("請先用正確的編碼重新開啟，或另存新檔。"); return; }
            if (d.Enc == enc && d.Eol == eol && !d.MixedEol) return;
            d.Enc = enc;
            d.Eol = eol;
            d.MixedEol = false;
            if (d.FilePath != null) d.ForceDirty = true;
            d.RecalcDirty();
            d.BackupStale = sessionStale = true;
            UpdateTitle();
            UpdateStatus();
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            if (IsHandleCreated) BeginInvoke((Action)CheckDisk);
        }

        /// <summary>檢查目前分頁的檔案是否被其他程式改過。</summary>
        void CheckDisk()
        {
            Doc d = Cur;
            if (checkingDisk || d == null || d.FilePath == null || d.Stamp == null) return;
            checkingDisk = true;
            try
            {
                string now = Doc.StampOf(d.FilePath);
                if (now == d.Stamp) return;
                if (now == null)
                {
                    d.Stamp = null;
                    d.ForceDirty = d.Dirty = d.BackupStale = sessionStale = true;
                    UpdateTitle();
                    Info("「" + d.Title + "」已從磁碟移除或改名，內容仍保留在此分頁。");
                    return;
                }
                string q = "「" + d.Title + "」已被其他程式修改，要重新載入嗎？" + (d.Dirty ? "\n\n注意：你在這裡未儲存的變更會消失。" : "");
                if (MessageBox.Show(this, q, AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) Reload(d, null);
                else { d.Stamp = now; d.ForceDirty = d.Dirty = d.BackupStale = sessionStale = true; UpdateTitle(); }
            }
            finally { checkingDisk = false; }
        }

        // ───────────── 尋找與取代 ─────────────

        void BuildFindBar()
        {
            findBar = new Panel { Dock = DockStyle.Bottom, Visible = false };
            findBox = new TextBox { BorderStyle = BorderStyle.FixedSingle };
            replBox = new TextBox { BorderStyle = BorderStyle.FixedSingle };
            optCase = new CheckBox { Text = "區分大小寫", AutoSize = true };
            optWord = new CheckBox { Text = "全字拼寫", AutoSize = true };
            optRegex = new CheckBox { Text = "正規表示式", AutoSize = true };
            findMsg = new Label { AutoSize = true };
            int h = Font.Height, row = h + 14, y2 = row + 4, box = h * 18, x = h * 4;
            Label l1 = new Label { Text = "尋找", AutoSize = true, Location = new Point(8, 9) };
            Label l2 = new Label { Text = "取代為", AutoSize = true, Location = new Point(8, y2 + 5) };
            findBox.SetBounds(x, 6, box, h + 6);
            replBox.SetBounds(x, y2 + 2, box, h + 6);
            findBar.Controls.AddRange(new Control[] { l1, findBox, l2, replBox });
            int bx = x + box + 8;
            Button prev = Btn("上一個", bx, 5, delegate { Find(false); });
            Button next = Btn("下一個", prev.Right + 4, 5, delegate { Find(true); });
            Btn("取代", bx, y2 + 1, ReplaceOne);
            Btn("全部取代", next.Left, y2 + 1, ReplaceAll);
            int ox = next.Right + 12;
            optCase.Location = new Point(ox, 7);
            optWord.Location = new Point(ox + h * 7, 7);
            optRegex.Location = new Point(ox + h * 13, 7);
            findMsg.Location = new Point(ox, y2 + 5);
            findBar.Controls.AddRange(new Control[] { optCase, optWord, optRegex, findMsg });
            findBar.Height = row * 2 + 6;

            KeyEventHandler keys = delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode != Keys.Enter) return;
                e.SuppressKeyPress = true;
                if (s == replBox) ReplaceOne(); else Find(!e.Shift);
            };
            findBox.KeyDown += keys;
            replBox.KeyDown += keys;
        }

        Button Btn(string text, int x, int y, Action act)
        {
            Button b = new Button { Text = text, FlatStyle = FlatStyle.Flat };
            b.SetBounds(x, y, Font.Height * 5, Font.Height + 9);
            b.Click += delegate { act(); };
            findBar.Controls.Add(b);
            return b;
        }

        void ShowFind(TextBox focus)
        {
            string sel = Cur.Ed.SelectedText;
            if (sel.Length > 0 && sel.IndexOf('\n') < 0) findBox.Text = optRegex.Checked ? Regex.Escape(sel) : sel;
            findMsg.Text = "";
            findBar.Show();
            TextBox target = findBox.TextLength == 0 ? findBox : focus;
            target.Focus();
            target.SelectAll();
        }

        Regex Pattern()
        {
            if (findBox.TextLength == 0) { if (!findBar.Visible) ShowFind(findBox); return null; }
            string p = optRegex.Checked ? findBox.Text : Regex.Escape(findBox.Text);
            if (optWord.Checked) p = @"(?<!\w)(?:" + p + @")(?!\w)";
            RegexOptions o = RegexOptions.Multiline | (optCase.Checked ? 0 : RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            try { return new Regex(p, o, TimeSpan.FromSeconds(5)); }
            catch (ArgumentException ex) { findMsg.Text = "正規表示式錯誤：" + ex.Message; return null; }
        }

        public bool Find(bool forward)
        {
            Regex re = Pattern();
            if (re == null) return false;
            Editor ed = Cur.Ed;
            string t = ed.Text;
            int from = ed.SelectionStart, to = from + ed.SelectionLength;
            try
            {
                Match hit = null;
                bool wrapped = false;
                if (forward)
                {
                    hit = re.Match(t, to);
                    // 長度 0 的符合（例如 ^）停在原地時往前推一格
                    if (hit.Success && hit.Length == 0 && hit.Index == from && ed.SelectionLength == 0)
                        hit = to < t.Length ? re.Match(t, to + 1) : Match.Empty;
                    if (!hit.Success) { hit = re.Match(t); wrapped = true; }
                }
                else
                {
                    Match last = null;
                    for (Match m = re.Match(t); m.Success; m = m.NextMatch())
                    {
                        if (m.Index < from) hit = m;
                        last = m;
                        if (m.Index >= from && hit != null) break;
                    }
                    if (hit == null) { hit = last ?? Match.Empty; wrapped = true; }
                }
                if (!hit.Success) { findMsg.Text = "找不到「" + findBox.Text + "」"; return false; }
                ed.Select(hit.Index, hit.Length);
                ed.ScrollToCaret();
                findMsg.Text = wrapped ? (forward ? "已從頭繼續找" : "已從結尾繼續找") : "";
                return true;
            }
            catch (RegexMatchTimeoutException) { findMsg.Text = "正規表示式太複雜，已中止"; return false; }
        }

        string Expand(Match m)
        {
            if (!optRegex.Checked) return replBox.Text;
            return m.Result(replBox.Text.Replace("\\n", "\n").Replace("\\t", "\t"));
        }

        public void ReplaceOne()
        {
            Regex re = Pattern();
            if (re == null || Cur.Ed.ReadOnly) return;
            Editor ed = Cur.Ed;
            try
            {
                Match m = re.Match(ed.Text, ed.SelectionStart);
                if (m.Success && m.Index == ed.SelectionStart && m.Length == ed.SelectionLength && m.Length > 0) ed.ReplaceSelection(Expand(m));
            }
            catch (RegexMatchTimeoutException) { findMsg.Text = "正規表示式太複雜，已中止"; return; }
            Find(true);
        }

        public void ReplaceAll()
        {
            Regex re = Pattern();
            if (re == null || Cur.Ed.ReadOnly) return;
            Editor ed = Cur.Ed;
            int n = 0;
            string r;
            try { r = re.Replace(ed.Text, delegate(Match m) { n++; return Expand(m); }); }
            catch (RegexMatchTimeoutException) { findMsg.Text = "正規表示式太複雜，已中止"; return; }
            if (n > 0)
            {
                int caret = ed.SelectionStart;
                ed.SelectAll();
                ed.ReplaceSelection(r);
                ed.Select(Math.Min(caret, ed.TextLength), 0);
                ed.ScrollToCaret();
            }
            findMsg.Text = "已取代 " + n + " 處";
        }

        void GoToLine()
        {
            Editor ed = Cur.Ed;
            int max = ed.LogicalLineCount, start;
            using (Form f = new Form { Text = "移至行 (1 - " + max + ")", FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, StartPosition = FormStartPosition.CenterParent, Font = Font, ShowInTaskbar = false })
            {
                NumericUpDown num = new NumericUpDown { Minimum = 1, Maximum = max, Value = ed.LogicalLine(ed.SelectionStart, out start) + 1 };
                int h = Font.Height;
                num.SetBounds(12, 14, h * 8, h + 8);
                Button ok = new Button { Text = "移至", DialogResult = DialogResult.OK };
                ok.SetBounds(num.Right + 10, 12, h * 5, h + 12);
                Button cancel = new Button { DialogResult = DialogResult.Cancel };
                cancel.SetBounds(-100, 0, 10, 10);
                f.Controls.AddRange(new Control[] { num, ok, cancel });
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                f.ClientSize = new Size(ok.Right + 12, ok.Bottom + 14);
                num.Select(0, 20);
                if (f.ShowDialog(this) != DialogResult.OK) return;
                ed.Select(ed.LogicalLineStart((int)num.Value - 1), 0);
                ed.ScrollToCaret();
                ed.Focus();
            }
        }

        // ───────────── 工作階段 ─────────────

        Session LoadSession(out bool damaged)
        {
            damaged = false;
            if (!keepSession || !File.Exists(sessionFile)) { damaged = keepSession && Directory.Exists(backupDir); return new Session(); }
            try
            {
                Session s = new JavaScriptSerializer().Deserialize<Session>(File.ReadAllText(sessionFile, Encoding.UTF8));
                if (s != null && s.Tabs != null && s.Recent != null) return s;
            }
            catch (Exception) { }
            damaged = true;
            return new Session();
        }

        string BackupPath(string id) { return Path.Combine(backupDir, id + ".txt"); }

        void RestoreTabs(bool damaged)
        {
            List<string> failed = new List<string>();
            Doc active = null;
            for (int i = 0; i < cfg.Tabs.Count; i++)
            {
                TabState t = cfg.Tabs[i];
                bool backup = t.Backup != null && File.Exists(BackupPath(t.Backup));
                if (!backup && (t.Path == null || !File.Exists(t.Path))) continue;
                Doc d = AddDoc();
                if (!backup)
                {
                    try
                    {
                        // 讀不到（例如網路磁碟離線）時不跳出一堆視窗，最後一次說明
                        using (new FileStream(t.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { }
                    }
                    catch (Exception) { failed.Add(t.Path); tabs.Docs.Remove(d); d.Dispose(); continue; }
                    FileEncoding enc = Doc.StampOf(t.Path) == t.Stamp ? FileEncoding.ById(t.Encoding) : null;
                    if (!LoadFile(d, t.Path, enc)) { tabs.Docs.Remove(d); d.Dispose(); continue; }
                }
                else
                {
                    d.FilePath = t.Path;
                    d.Untitled = t.Untitled;
                    d.BackupId = t.Backup;
                    d.Enc = FileEncoding.ById(t.Encoding);
                    d.Eol = t.Eol ?? "\r\n";
                    d.Stamp = t.Stamp;
                    string text = File.ReadAllText(BackupPath(t.Backup), Encoding.UTF8);
                    d.SetText(text);
                    d.ForceDirty = t.ForceDirty;
                    // 原檔沒變就重新讀出原文，復原到原狀時才會顯示為未修改
                    if (t.Path != null)
                    {
                        d.ForceDirty = true;
                        try
                        {
                            if (!t.ForceDirty && Doc.StampOf(t.Path) == t.Stamp && t.Stamp != null)
                            {
                                d.SavedText = TextFile.Read(t.Path, d.Enc).Text;
                                d.ForceDirty = false;
                            }
                        }
                        catch (Exception) { }
                    }
                    d.RecalcDirty();
                    d.BackupStale = false;
                }
                d.LangExt = t.Lang;
                RefreshLanguage(d);
                d.Ed.Select(Math.Max(0, Math.Min(t.Caret, d.Ed.TextLength)), 0);
                if (i == cfg.Active) active = d;
            }
            if (damaged && Directory.Exists(backupDir))
            {
                // 工作階段檔損毀，把所有備份當成未命名分頁救回來
                int n = 1;
                foreach (string f in Directory.GetFiles(backupDir, "*.txt"))
                {
                    Doc d = AddDoc();
                    d.Untitled = "救回 " + n++;
                    d.BackupId = Path.GetFileNameWithoutExtension(f);
                    d.SetText(File.ReadAllText(f, Encoding.UTF8));
                    d.RecalcDirty();
                }
            }
            if (tabs.Docs.Count == 0) NewDoc();
            else Activate(active ?? tabs.Docs[0]);
            if (failed.Count > 0) Shown += delegate { Info("上次開啟的檔案目前無法讀取：\n\n" + string.Join("\n", failed.ToArray())); };
        }

        public bool TrySaveSession(bool force)
        {
            if (!keepSession || (!sessionStale && !force)) return true;
            try { SaveSession(); sessionStale = false; return true; }
            catch (Exception ex)
            {
                stInfo.Text = "無法寫入自動備份：" + ex.Message;
                if (force) stInfo.Tag = ex;
                return false;
            }
        }

        void SaveSession()
        {
            Directory.CreateDirectory(backupDir);
            HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            cfg.Tabs.Clear();
            foreach (Doc d in tabs.Docs)
            {
                TabState t = new TabState { Path = d.FilePath, Untitled = d.Untitled, Encoding = d.Enc.Id, Eol = d.Eol, Stamp = d.Stamp, ForceDirty = d.ForceDirty, Dirty = d.Dirty, Lang = d.LangExt, Caret = d.Ed.SelectionStart };
                if (d.Dirty)
                {
                    string p = BackupPath(d.BackupId);
                    if (d.BackupStale || !File.Exists(p)) TextFile.WriteAtomic(p, new UTF8Encoding(false).GetBytes(d.Ed.Text));
                    d.BackupStale = false;
                    t.Backup = d.BackupId;
                    used.Add(p);
                }
                else if (d.FilePath == null) continue;
                if (d == Cur) cfg.Active = cfg.Tabs.Count;
                cfg.Tabs.Add(t);
            }
            Rectangle r = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            cfg.X = r.X; cfg.Y = r.Y; cfg.W = r.Width; cfg.H = r.Height;
            if (WindowState != FormWindowState.Minimized) cfg.Maximized = WindowState == FormWindowState.Maximized;
            TextFile.WriteAtomic(sessionFile, Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(cfg)));
            foreach (string f in Directory.GetFiles(backupDir, "*.txt")) if (!used.Contains(f)) File.Delete(f);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // 未儲存的內容留在備份，下次開啟自動還原，所以關閉時不詢問
            if (!TrySaveSession(true))
            {
                bool dirty = tabs.Docs.Exists(delegate(Doc d) { return d.Dirty; });
                if (dirty && MessageBox.Show(this, "無法備份未儲存的內容，現在關閉會遺失。\n仍要關閉嗎？\n\n" + ((Exception)stInfo.Tag).Message, AppName,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) e.Cancel = true;
            }
            else if (!keepSession)
            {
                foreach (Doc d in tabs.Docs.ToArray()) if (!CloseDoc(d)) { e.Cancel = true; break; }
            }
            base.OnFormClosing(e);
        }

        // ───────────── 檔案總管整合（只寫目前使用者） ─────────────

        const string ShellKey = @"Software\Classes\*\shell\Notepad--";

        static bool ShellInstalled()
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(ShellKey)) return k != null;
        }

        void ToggleShell()
        {
            try
            {
                if (ShellInstalled()) { Registry.CurrentUser.DeleteSubKeyTree(ShellKey); return; }
                string exe = Application.ExecutablePath;
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(ShellKey))
                {
                    k.SetValue("", "用 Notepad-- 編輯");
                    k.SetValue("Icon", "\"" + exe + "\"");
                    using (RegistryKey c = k.CreateSubKey("command")) c.SetValue("", "\"" + exe + "\" \"%1\"");
                }
                Info("已加入右鍵選單「用 Notepad-- 編輯」。\nWindows 11 可能放在「顯示其他選項」裡。\n\n之後若搬移程式，請取消再重新勾選一次。");
            }
            catch (Exception ex) { Error("無法修改右鍵選單", ex); }
        }

        void Info(string s) { MessageBox.Show(this, s, AppName, MessageBoxButtons.OK, MessageBoxIcon.Information); }
        void Error(string s, Exception ex) { MessageBox.Show(this, s + "\n\n" + ex.Message, AppName, MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }
}
