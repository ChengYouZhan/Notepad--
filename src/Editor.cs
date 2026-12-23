using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace NotepadMM
{
    /// <summary>
    /// Scintilla 編輯元件。對外的位置一律是 .NET 字串的字元位置，換行一律是 \n；
    /// Scintilla 內部用 UTF-8 位元組位置，由這裡換算。
    /// </summary>
    public sealed class Editor : Control
    {
        const int WM_NOTIFY_REFLECT = 0x204E, WM_CHAR = 0x102;
        const int SCN_UPDATEUI = 2007, SCN_MODIFIED = 2008, SCN_ZOOM = 2018;
        const int UTF16 = 2;    // SC_LINECHARACTERINDEX_UTF16

        [StructLayout(LayoutKind.Sequential)]
        struct Notification
        {
            public IntPtr From; public IntPtr Id; public uint Code;
            public IntPtr Position; public int Ch, Modifiers, ModificationType;
        }

        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

        [DllImport("ole32.dll")]
        static extern int RevokeDragDrop(IntPtr h);

        bool wrap, readOnly, numbers = true;
        float baseSize = 11f;
        int digits;
        string kept;
        Font look = new Font("Consolas", 11f);
        Theme theme = Theme.Light;
        Language language;

        public event EventHandler SelectionChanged, ZoomChanged;

        public Editor()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.StandardClick | ControlStyles.StandardDoubleClick, false);
            SetStyle(ControlStyles.Selectable, true);
            Dock = DockStyle.Fill;
            TabStop = true;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams p = base.CreateParams;
                p.ClassName = "Scintilla";
                p.Caption = null;
                return p;
            }
        }

        long S(int msg, long w = 0, long l = 0) { return (long)SendMessage(Handle, msg, (IntPtr)w, (IntPtr)l); }

        long S(int msg, long w, string s) { return S(msg, w, Bytes(s + "\0")); }

        long S(int msg, long w, byte[] b)
        {
            GCHandle g = GCHandle.Alloc(b, GCHandleType.Pinned);
            try { return S(msg, w, (long)g.AddrOfPinnedObject()); } finally { g.Free(); }
        }

        static byte[] Bytes(string s) { return Encoding.UTF8.GetBytes(s); }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            S(2037, 65001);             // SETCODEPAGE
            S(2630, 1);                 // SETTECHNOLOGY DirectWrite：emoji 與各國文字可正常顯示
            S(2611, 3);                 // SETFONTQUALITY ClearType
            S(2711, UTF16);             // ALLOCATELINECHARACTERINDEX
            S(2031, 2);                 // SETEOLMODE LF
            S(2371, 0);                 // USEPOPUP：用自己的右鍵選單
            S(2036, 4);                 // SETTABWIDTH
            S(2359, 1 | 2);             // SETMODEVENTMASK 插入、刪除
            // 不要開 SETIDLESTYLING：純文字檔沒有解析器，閒置工作永遠做不完，會卡住並佔滿 CPU
            S(2274, 1);                 // SETSCROLLWIDTH + TRACKING：水平捲軸依實際行寬
            S(2516, 1);
            S(2663, 1 | 2 | 4);         // SETAUTOMATICFOLD
            S(2240, 0, 1);              // 邊欄 0：行號
            S(2240, 1, 0);              // 邊欄 1：摺疊
            S(2244, 1, 0xFE000000L);
            S(2246, 1, 1);
            int[] marks = { 25, 13, 26, 15, 27, 11, 28, 10, 29, 9, 30, 12, 31, 14 };
            for (int i = 0; i < marks.Length; i += 2) S(2040, marks[i], marks[i + 1]);
            // Scintilla 建立時已註冊自己的拖放，SETDRAGDROPENABLED(0) 不會把它撤掉；
            // 不先撤銷，WinForms 的註冊會默默失敗，檔案就拖不進來
            S(2819, 0);
            RevokeDragDrop(Handle);
            AllowDrop = true;

            if (kept != null) { SetTextClean(kept); kept = null; }
            S(2268, wrap ? 1 : 0);
            ApplyLook();
            S(2171, readOnly ? 1 : 0);
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (RecreatingHandle) kept = Text;      // 視窗重建時內容不能遺失
            base.OnHandleDestroyed(e);
        }

        // ───────────── 外觀 ─────────────

        public void SetLook(Font f, Theme t, Language g)
        {
            look = f; baseSize = f.SizeInPoints; theme = t; language = g;
            if (IsHandleCreated) ApplyLook();
        }

        public Language Language { get { return language; } }

        static long Rgb(Color c) { return c.R | (c.G << 8) | (c.B << 16); }

        void ApplyLook()
        {
            S(2056, 32, look.Name);                             // STYLE_DEFAULT
            S(2061, 32, (long)Math.Round(baseSize * 100));
            S(2053, 32, 0);
            S(2054, 32, 0);
            S(2051, 32, Rgb(theme.Fore));
            S(2052, 32, Rgb(theme.Back));
            S(2050);                                            // STYLECLEARALL
            S(2051, 33, Rgb(theme.Muted));
            S(2052, 33, Rgb(theme.Bar));
            S(2051, 36, Rgb(theme.Muted));

            S(4033, 0, language == null ? 0 : (long)Engine.CreateLexer(language.Lexer));
            if (language != null)
            {
                foreach (System.Collections.Generic.KeyValuePair<string, string> o in language.Options) SetProperty(o.Key, o.Value);
                for (int i = 0; i < language.Keywords.Length; i++) S(4005, i, language.Keywords[i]);
                foreach (TextStyle s in Languages.Styles(language, theme))
                {
                    S(2051, s.Id, Rgb(s.Fore));
                    S(2053, s.Id, s.Bold ? 1 : 0);
                    S(2054, s.Id, s.Italic ? 1 : 0);
                }
            }
            else S(2005);                                       // CLEARDOCUMENTSTYLE

            S(2069, Rgb(theme.Fore));
            long sel = 0xFF000000L | Rgb(theme.Dark ? Color.FromArgb(38, 79, 120) : Color.FromArgb(173, 214, 255));
            S(2753, 11, sel);
            S(2753, 17, sel);                                   // 失焦時同色，尋找時才看得到
            S(2290, 1, Rgb(theme.Bar));
            S(2291, 1, Rgb(theme.Bar));
            for (int m = 25; m <= 31; m++) { S(2041, m, Rgb(theme.Bar)); S(2042, m, Rgb(theme.Muted)); }
            S(2242, 1, language == null ? 0 : look.Height);
            S(2155, 0, 4);
            digits = 0;
            UpdateNumberWidth();
            Native.SetWindowTheme(Handle, theme.Dark ? "DarkMode_Explorer" : null, null);
        }

        void SetProperty(string key, string value)
        {
            GCHandle k = GCHandle.Alloc(Bytes(key + "\0"), GCHandleType.Pinned);
            try { S(4004, (long)k.AddrOfPinnedObject(), value); } finally { k.Free(); }
        }

        void UpdateNumberWidth()
        {
            int n = Math.Max(3, LogicalLineCount.ToString().Length);
            if (n == digits) return;
            digits = n;
            S(2242, 0, numbers ? S(2276, 33, new string('9', n)) + 14 : 0);
        }

        public bool ShowLineNumbers
        {
            get { return numbers; }
            set { numbers = value; if (IsHandleCreated) { digits = 0; UpdateNumberWidth(); } }
        }

        public bool Wrap
        {
            get { return wrap; }
            set { wrap = value; if (IsHandleCreated) S(2268, wrap ? 1 : 0); }
        }

        /// <summary>縮放倍率。Scintilla 以整數點數縮放，所以是近似值。</summary>
        public float ZoomFactor
        {
            get { return 1f + S(2374) / baseSize; }
            set { S(2373, (long)Math.Round(baseSize * (value - 1f))); }
        }

        // ───────────── 內容 ─────────────

        public override string Text
        {
            get
            {
                if (!IsHandleCreated) return kept ?? "";
                int n = (int)S(2006);
                return n == 0 ? "" : Read(S(2520), n);
            }
            set { if (IsHandleCreated) SetTextClean(value ?? ""); else kept = value; }
        }

        static string Read(long pointer, int length)
        {
            byte[] b = new byte[length];
            Marshal.Copy((IntPtr)pointer, b, 0, length);
            return Encoding.UTF8.GetString(b);
        }

        void SetTextClean(string s)
        {
            S(2171, 0);
            S(2012, 0);                 // 載入內容不進復原紀錄
            ReplaceRange(0, S(2006), s);
            S(2012, 1);
            S(2175);
            S(2160, 0, 0);
            S(2171, readOnly ? 1 : 0);
        }

        void ReplaceRange(long from, long to, string s)
        {
            byte[] b = Bytes(s);
            S(2686, from, to);
            S(2194, b.Length, b.Length == 0 ? new byte[1] : b);     // 以長度計，內容可含 NUL
        }

        public void ClearUndo() { S(2175); }
        public int TextLength { get { return CharOf(S(2006)); } }

        public bool ReadOnly
        {
            get { return readOnly; }
            set { readOnly = value; if (IsHandleCreated) S(2171, value ? 1 : 0); }
        }

        int CharOf(long pos)
        {
            long line = S(2166, pos);
            return (int)(S(2714, line, UTF16) + S(2715, S(2167, line), pos));
        }

        long PosOf(int ch)
        {
            long line = S(2713, ch, UTF16);
            long start = S(2167, line);
            long rest = ch - S(2714, line, UTF16);
            return rest == 0 ? start : S(2716, start, rest);
        }

        public int SelectionStart { get { return CharOf(S(2143)); } }
        public int SelectionLength { get { return (int)S(2715, S(2143), S(2145)); } }

        public string SelectedText
        {
            get
            {
                long a = S(2143), b = S(2145);
                return a == b ? "" : Read(S(2520) + a, (int)(b - a));
            }
        }

        public string TextRange(int start, int length)
        {
            long a = PosOf(start), b = PosOf(start + length);
            return a == b ? "" : Read(S(2520) + a, (int)(b - a));
        }

        public void Select(int start, int length)
        {
            S(2160, PosOf(start), PosOf(start + length));
        }

        /// <summary>取代選取範圍，一次復原。</summary>
        public void ReplaceSelection(string s)
        {
            s = TextFile.Normalize(s);
            S(2078);
            if (S(2143) != S(2145)) S(2180);
            long at = S(2143);
            ReplaceRange(at, at, s);
            long end = at + Encoding.UTF8.GetByteCount(s);
            S(2160, end, end);
            S(2079);
        }

        public void Undo() { S(2176); }
        public void Redo() { S(2011); }
        public void Cut() { S(2177); }
        public void Copy() { S(2178); }
        public void PasteText() { S(2179); }
        public void SelectAll() { S(2013); }

        public void ScrollToCaret()
        {
            S(2234, S(2166, S(2143)));      // 被摺疊的行先展開
            S(2169);
        }

        /// <summary>字元位置所在的行（0 起算）與該行開頭。</summary>
        public int LogicalLine(int pos, out int start)
        {
            long line = S(2713, pos, UTF16);
            start = (int)S(2714, line, UTF16);
            return (int)line;
        }

        public int LogicalLineCount { get { return (int)S(2154); } }
        public int LogicalLineStart(int line) { return (int)S(2714, line, UTF16); }

        /// <summary>測試用：立即上色並回傳某字元的樣式編號。</summary>
        public int StyleAt(int ch)
        {
            S(4003, 0, -1);
            return (int)S(2010, PosOf(ch));
        }

        // ───────────── 訊息 ─────────────

        protected override bool IsInputKey(Keys k)
        {
            switch (k & Keys.KeyCode)
            {
                case Keys.Tab: case Keys.Enter: case Keys.Left: case Keys.Right: case Keys.Up: case Keys.Down:
                case Keys.Home: case Keys.End: case Keys.PageUp: case Keys.PageDown:
                    return (k & Keys.Alt) == 0 || (k & Keys.Shift) != 0;
            }
            return base.IsInputKey(k);
        }

        protected override void WndProc(ref Message m)
        {
            // Ctrl+字母沒有對應功能時，不要插入控制字元（Enter、Tab、Backspace 已由 WM_KEYDOWN 處理）
            if (m.Msg == WM_CHAR && (long)m.WParam < 32) return;
            if (m.Msg == WM_NOTIFY_REFLECT)
            {
                Notification n = (Notification)Marshal.PtrToStructure(m.LParam, typeof(Notification));
                if (n.Code == SCN_MODIFIED && (n.ModificationType & 3) != 0)
                {
                    UpdateNumberWidth();
                    OnTextChanged(EventArgs.Empty);
                }
                else if (n.Code == SCN_UPDATEUI && SelectionChanged != null) SelectionChanged(this, EventArgs.Empty);
                else if (n.Code == SCN_ZOOM)
                {
                    digits = 0;
                    UpdateNumberWidth();
                    if (ZoomChanged != null) ZoomChanged(this, EventArgs.Empty);
                }
            }
            base.WndProc(ref m);
        }
    }
}
