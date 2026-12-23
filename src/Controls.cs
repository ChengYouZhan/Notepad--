using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace NotepadMM
{
    static class Native
    {
        [DllImport("user32.dll")]
        public static extern bool AllowSetForegroundWindow(int pid);
        [DllImport("dwmapi.dll")]
        public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        public static extern int SetWindowTheme(IntPtr h, string app, string ids);
    }

    public sealed class Theme
    {
        public Color Back, Fore, Bar, BarFore, Muted, Hover, Border, Accent;
        public bool Dark;

        public static readonly Theme Light = new Theme
        {
            Back = Color.White, Fore = Color.FromArgb(30, 30, 30), Bar = Color.FromArgb(240, 240, 240),
            BarFore = Color.FromArgb(40, 40, 40), Muted = Color.FromArgb(120, 120, 120),
            Hover = Color.FromArgb(218, 226, 236), Border = Color.FromArgb(208, 208, 208), Accent = Color.FromArgb(0, 103, 192)
        };
        public static readonly Theme DarkTheme = new Theme
        {
            Dark = true,
            Back = Color.FromArgb(30, 30, 30), Fore = Color.FromArgb(220, 220, 220), Bar = Color.FromArgb(45, 45, 45),
            BarFore = Color.FromArgb(225, 225, 225), Muted = Color.FromArgb(150, 150, 150),
            Hover = Color.FromArgb(70, 70, 74), Border = Color.FromArgb(66, 66, 66), Accent = Color.FromArgb(96, 175, 255)
        };
    }

    sealed class ThemeColors : ProfessionalColorTable
    {
        readonly Theme t;
        public ThemeColors(Theme t) { this.t = t; UseSystemColors = false; }
        public override Color MenuStripGradientBegin { get { return t.Bar; } }
        public override Color MenuStripGradientEnd { get { return t.Bar; } }
        public override Color StatusStripGradientBegin { get { return t.Bar; } }
        public override Color StatusStripGradientEnd { get { return t.Bar; } }
        public override Color ToolStripDropDownBackground { get { return t.Bar; } }
        public override Color ImageMarginGradientBegin { get { return t.Bar; } }
        public override Color ImageMarginGradientMiddle { get { return t.Bar; } }
        public override Color ImageMarginGradientEnd { get { return t.Bar; } }
        public override Color MenuItemSelected { get { return t.Hover; } }
        public override Color MenuItemBorder { get { return t.Hover; } }
        public override Color MenuItemSelectedGradientBegin { get { return t.Hover; } }
        public override Color MenuItemSelectedGradientEnd { get { return t.Hover; } }
        public override Color MenuItemPressedGradientBegin { get { return t.Hover; } }
        public override Color MenuItemPressedGradientMiddle { get { return t.Hover; } }
        public override Color MenuItemPressedGradientEnd { get { return t.Hover; } }
        public override Color ButtonSelectedGradientBegin { get { return t.Hover; } }
        public override Color ButtonSelectedGradientMiddle { get { return t.Hover; } }
        public override Color ButtonSelectedGradientEnd { get { return t.Hover; } }
        public override Color ButtonSelectedBorder { get { return t.Hover; } }
        public override Color MenuBorder { get { return t.Border; } }
        public override Color SeparatorDark { get { return t.Border; } }
        public override Color SeparatorLight { get { return t.Bar; } }
        public override Color CheckBackground { get { return t.Hover; } }
        public override Color CheckSelectedBackground { get { return t.Hover; } }
    }

    sealed class ThemeRenderer : ToolStripProfessionalRenderer
    {
        readonly Theme t;
        public ThemeRenderer(Theme t) : base(new ThemeColors(t)) { this.t = t; RoundedEdges = false; }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? t.BarFore : t.Muted;
            base.OnRenderItemText(e);
        }
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = t.BarFore;
            base.OnRenderArrow(e);
        }
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            TextRenderer.DrawText(e.Graphics, "✓", e.Item.Font, e.ImageRectangle, t.Accent,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            if (e.ToolStrip is ToolStripDropDown) base.OnRenderToolStripBorder(e);
        }
    }

    /// <summary>一個分頁：編輯區與檔案狀態。</summary>
    public sealed class Doc : Panel
    {
        public readonly Editor Ed = new Editor();
        public string FilePath;
        public string Untitled;
        public string BackupId = Guid.NewGuid().ToString("N");
        public FileEncoding Enc = FileEncoding.Utf8;
        public string LangExt;          // 手動指定的語言（代表副檔名），"" 是純文字，null 是自動
        public string Eol = "\r\n";
        public bool MixedEol;
        public bool Protected;          // 內容無法原樣寫回，禁止直接覆寫原檔
        public string Stamp;            // 上次讀寫時檔案的時間與大小
        public bool Dirty;
        public bool ForceDirty;         // 編碼、換行改變，或原檔消失
        public bool BackupStale = true;
        public string SavedText = "";
        public bool Loading;

        public Doc()
        {
            Dock = DockStyle.Fill;
            Controls.Add(Ed);
        }

        public string Title { get { return FilePath == null ? Untitled : Path.GetFileName(FilePath); } }

        public static string StampOf(string path)
        {
            FileInfo fi = new FileInfo(path);
            return fi.Exists ? fi.LastWriteTimeUtc.Ticks + ":" + fi.Length : null;
        }

        public void SetText(string text)
        {
            Loading = true;
            try
            {
                Ed.ReadOnly = false;
                Ed.Text = text;
                Ed.ClearUndo();
                Ed.Select(0, 0);
            }
            finally { Loading = false; }
        }

        public bool RecalcDirty()
        {
            bool now = ForceDirty || Ed.TextLength != SavedText.Length || Ed.Text != SavedText;
            bool changed = now != Dirty;
            Dirty = now;
            return changed;
        }

        public void MarkSaved(string text)
        {
            SavedText = text;
            ForceDirty = false;
            Dirty = false;
            BackupStale = true;
        }
    }

    public sealed class TabBar : Control
    {
        public readonly List<Doc> Docs = new List<Doc>();
        public Doc Active;
        public Theme Theme = Theme.Light;
        public event Action<Doc> Selected, CloseRequested;
        public event Action<Doc, Point> MenuRequested;
        public event Action NewRequested;

        readonly ToolTip tip = new ToolTip();
        int offset;
        Doc pressed, hover;
        bool hoverClose;

        public TabBar()
        {
            Dock = DockStyle.Top;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Height = Font.Height + 14;
        }

        int CloseW { get { return Font.Height + 6; } }

        int TabWidth(Doc d)
        {
            int w = TextRenderer.MeasureText(Label(d), Font).Width + CloseW + 14;
            return Math.Max(Font.Height * 5, Math.Min(Font.Height * 16, w));
        }

        static string Label(Doc d) { return (d.Dirty ? "● " : "") + d.Title; }

        Rectangle TabRect(Doc doc)
        {
            int x = -offset;
            foreach (Doc d in Docs)
            {
                int w = TabWidth(d);
                if (d == doc) return new Rectangle(x, 0, w, Height);
                x += w;
            }
            return new Rectangle(x, 0, Height, Height);     // 「+」按鈕
        }

        Rectangle CloseRect(Rectangle tab) { return new Rectangle(tab.Right - CloseW - 4, (Height - CloseW) / 2, CloseW, CloseW); }

        Doc HitTest(Point p)
        {
            foreach (Doc d in Docs) if (TabRect(d).Contains(p)) return d;
            return null;
        }

        void ClampOffset()
        {
            int total = TabRect(null).Right + offset;
            offset = Math.Max(0, Math.Min(offset, total - Width));
        }

        public void ShowActive()
        {
            ClampOffset();
            Rectangle r = TabRect(Active);
            if (r.Left < 0) offset += r.Left;
            else if (r.Right > Width) offset += r.Right - Width;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Theme.Bar);
            using (Pen border = new Pen(Theme.Border))
            using (SolidBrush back = new SolidBrush(Theme.Back), hot = new SolidBrush(Theme.Hover), accent = new SolidBrush(Theme.Accent))
            {
                foreach (Doc d in Docs)
                {
                    Rectangle r = TabRect(d);
                    if (r.Right < 0 || r.Left > Width) continue;
                    if (d == Active)
                    {
                        g.FillRectangle(back, r);
                        g.FillRectangle(accent, r.X, 0, r.Width, 2);
                    }
                    else if (d == hover) g.FillRectangle(hot, r);
                    g.DrawLine(border, r.Right - 1, 4, r.Right - 1, Height - 5);
                    Rectangle c = CloseRect(r);
                    Rectangle t = new Rectangle(r.X + 8, 0, c.Left - r.X - 8, Height);
                    TextRenderer.DrawText(g, Label(d), Font, t, d == Active ? Theme.Fore : Theme.Muted,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                    if (d == Active || d == hover)
                    {
                        if (d == hover && hoverClose) g.FillRectangle(d == Active ? hot : back, c);
                        TextRenderer.DrawText(g, "×", Font, c, Theme.BarFore, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                    }
                }
                TextRenderer.DrawText(g, "+", Font, TabRect(null), Theme.BarFore, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Doc d = HitTest(e.Location);
            if (d == null)
            {
                if (e.Button == MouseButtons.Left && (TabRect(null).Contains(e.Location) || e.Clicks == 2) && NewRequested != null) NewRequested();
                return;
            }
            if (e.Button == MouseButtons.Middle) { CloseRequested(d); return; }
            if (e.Button == MouseButtons.Left && CloseRect(TabRect(d)).Contains(e.Location)) { CloseRequested(d); return; }
            Selected(d);
            if (e.Button == MouseButtons.Left) pressed = d;
            else if (e.Button == MouseButtons.Right) MenuRequested(d, e.Location);
        }

        protected override void OnMouseUp(MouseEventArgs e) { pressed = null; }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            Doc d = HitTest(e.Location);
            if (pressed != null && d != null && d != pressed)
            {
                // 拖曳排序：游標越過目標分頁中線才交換，避免寬度不同時來回跳
                int from = Docs.IndexOf(pressed), to = Docs.IndexOf(d);
                Rectangle r = TabRect(d);
                int mid = r.X + r.Width / 2;
                if (from >= 0 && (to > from ? e.X > mid : e.X < mid))
                {
                    Docs.RemoveAt(from);
                    Docs.Insert(to, pressed);
                }
            }
            bool c = d != null && CloseRect(TabRect(d)).Contains(e.Location);
            if (d != hover)
            {
                tip.SetToolTip(this, d == null ? null : d.FilePath ?? d.Title);
                hover = d;
            }
            hoverClose = c;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e) { hover = null; hoverClose = false; Invalidate(); }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            offset -= e.Delta;
            ClampOffset();
            Invalidate();
        }
    }
}
