using System;
using System.IO;
using System.Text;

namespace NotepadMM
{
    /// <summary>檔案編碼：編碼本身加上是否寫入 BOM。</summary>
    public sealed class FileEncoding
    {
        public readonly string Id;
        public readonly string Name;
        public readonly bool Bom;
        readonly Encoding strict;

        FileEncoding(string id, string name, Encoding strict, bool bom)
        {
            Id = id; Name = name; this.strict = strict; Bom = bom;
        }

        static Encoding Page(int codePage)
        {
            return Encoding.GetEncoding(codePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        }

        public static readonly FileEncoding Utf8 = new FileEncoding("utf-8", "UTF-8", new UTF8Encoding(false, true), false);
        public static readonly FileEncoding Utf8Bom = new FileEncoding("utf-8-bom", "UTF-8 (BOM)", new UTF8Encoding(true, true), true);
        public static readonly FileEncoding Utf16Le = new FileEncoding("utf-16le", "UTF-16 LE", new UnicodeEncoding(false, true, true), true);
        public static readonly FileEncoding Utf16Be = new FileEncoding("utf-16be", "UTF-16 BE", new UnicodeEncoding(true, true, true), true);
        public static readonly FileEncoding Big5 = new FileEncoding("big5", "Big5 (繁體中文)", Page(950), false);
        public static readonly FileEncoding Gbk = new FileEncoding("gbk", "GBK (簡體中文)", Page(936), false);
        public static readonly FileEncoding ShiftJis = new FileEncoding("sjis", "Shift-JIS (日文)", Page(932), false);
        public static readonly FileEncoding Latin1 = new FileEncoding("latin1", "Latin-1 (西歐)", Page(28591), false);

        public static readonly FileEncoding[] All = { Utf8, Utf8Bom, Utf16Le, Utf16Be, Big5, Gbk, ShiftJis, Latin1 };

        public static FileEncoding ById(string id)
        {
            foreach (FileEncoding e in All) if (e.Id == id) return e;
            return Utf8;
        }

        /// <summary>遇到無法表示的字元會丟 EncoderFallbackException，不會默默變成問號。</summary>
        public byte[] Encode(string text)
        {
            byte[] body = strict.GetBytes(text);
            if (!Bom) return body;
            byte[] bom = strict.GetPreamble();
            byte[] all = new byte[bom.Length + body.Length];
            Buffer.BlockCopy(bom, 0, all, 0, bom.Length);
            Buffer.BlockCopy(body, 0, all, bom.Length, body.Length);
            return all;
        }

        /// <summary>解碼。exact 為 false 代表內容無法原樣寫回。</summary>
        public string Decode(byte[] data, out bool exact)
        {
            byte[] bom = strict.GetPreamble();
            int skip = StartsWith(data, bom) ? bom.Length : 0;
            try
            {
                string text = strict.GetString(data, skip, data.Length - skip);
                byte[] back = strict.GetBytes(text);
                exact = back.Length == data.Length - skip;
                for (int i = 0; exact && i < back.Length; i++)
                    if (back[i] != data[i + skip]) exact = false;
                return text;
            }
            catch (ArgumentException)   // Decoder/EncoderFallbackException
            {
                exact = false;
                Encoding loose = Encoding.GetEncoding(strict.CodePage);
                return loose.GetString(data, skip, data.Length - skip);
            }
        }

        static bool StartsWith(byte[] data, byte[] prefix)
        {
            if (prefix.Length == 0 || data.Length < prefix.Length) return false;
            for (int i = 0; i < prefix.Length; i++) if (data[i] != prefix[i]) return false;
            return true;
        }

        public static FileEncoding Detect(byte[] data)
        {
            foreach (FileEncoding e in new[] { Utf8Bom, Utf16Le, Utf16Be })
                if (StartsWith(data, e.strict.GetPreamble())) return e;

            if (CanDecode(Utf8, data)) return Utf8;

            // 非 UTF-8：先試系統 ANSI 編碼，再試 Big5
            int ansi = Encoding.Default.CodePage;
            foreach (FileEncoding e in All)
                if (e.strict.CodePage == ansi && e != Utf8 && e != Utf8Bom && CanDecode(e, data)) return e;
            if (CanDecode(Big5, data)) return Big5;
            return Latin1;
        }

        static bool CanDecode(FileEncoding e, byte[] data)
        {
            try { e.strict.GetCharCount(data); return true; }
            catch (ArgumentException) { return false; }
        }
    }

    /// <summary>從磁碟讀到的內容。Text 的換行一律是 \n。</summary>
    public sealed class LoadedText
    {
        public string Text;
        public FileEncoding Encoding;
        public string Eol;
        public bool MixedEol;
        public bool Exact;
    }

    public static class TextFile
    {
        public static LoadedText Read(string path, FileEncoding forced)
        {
            byte[] data;
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (MemoryStream ms = new MemoryStream())
            {
                fs.CopyTo(ms);
                data = ms.ToArray();
            }
            return Parse(data, forced);
        }

        public static LoadedText Parse(byte[] data, FileEncoding forced)
        {
            LoadedText r = new LoadedText();
            r.Encoding = forced ?? FileEncoding.Detect(data);
            string raw = r.Encoding.Decode(data, out r.Exact);
            int crlf = 0, lf = 0, cr = 0;
            for (int i = 0; i < raw.Length; i++)
            {
                if (raw[i] == '\n') lf++;
                else if (raw[i] == '\r')
                {
                    if (i + 1 < raw.Length && raw[i + 1] == '\n') { crlf++; i++; }
                    else cr++;
                }
            }
            if (lf > crlf && lf >= cr) r.Eol = "\n";
            else if (cr > crlf) r.Eol = "\r";
            else r.Eol = "\r\n";
            r.MixedEol = (crlf > 0 ? 1 : 0) + (lf > 0 ? 1 : 0) + (cr > 0 ? 1 : 0) > 1;
            r.Text = Normalize(raw);
            return r;
        }

        public static string Normalize(string s)
        {
            return s.Replace("\r\n", "\n").Replace('\r', '\n');
        }

        public static byte[] ToBytes(string text, FileEncoding enc, string eol)
        {
            return enc.Encode(eol == "\n" ? text : text.Replace("\n", eol));
        }

        /// <summary>就地覆寫，保留原檔的權限、屬性與連結。</summary>
        public static void Write(string path, byte[] data)
        {
            using (FileStream fs = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read))
            {
                fs.Write(data, 0, data.Length);
                fs.SetLength(data.Length);
                fs.Flush(true);
            }
        }

        /// <summary>先寫暫存檔再替換，用於自己的工作階段資料。</summary>
        public static void WriteAtomic(string path, byte[] data)
        {
            string tmp = path + ".tmp";
            Write(tmp, data);
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }
    }
}
