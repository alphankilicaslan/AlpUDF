using System.Drawing.Imaging;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace AlpUDF;

/// <summary>UDF belgesinin RTF'e donusturulmus hali + sayfa bilgisi.</summary>
public sealed class UdfDocument
{
    /// <summary>Akis gorunumu: ust bilgi + govde + alt bilgi tek belgede.</summary>
    public string Rtf = "";
    /// <summary>Sayfa gorunumu / yazdirma: yalnizca govde; ust/alt bilgi her sayfaya ayrica cizilir.</summary>
    public string BodyRtf = "";
    public string? HeaderRtf, FooterRtf;
    public bool PageNumbers;
    public double HeaderOffsetPt = 20, FooterOffsetPt = 20;
    /// <summary>documentproperties.xml: UYAP dogrulama kodu (varsa).</summary>
    public string? VerifyCode;
    /// <summary>sign.sgn (CMS/PKCS#7) ham baytlari (varsa).</summary>
    public byte[]? SignatureData;
    public double PageWidthPt = 595.3, PageHeightPt = 841.9, MarginL = 42.5, MarginR = 42.5, MarginT = 42.5, MarginB = 28.3;
    public bool Signed, Landscape;
    public string? Error;
}

/// <summary>
/// UDF (UYAP Dokuman Formati) okuyucu. UDF = ZIP icinde content.xml (veya bazen ham XML).
/// content.xml: ust seviyede tum metin (CDATA) + paragraflarin offset/length ile biçimlendirilmis parcalari.
/// Akisli XmlReader ile iki geciste RTF uretir; RichTextBox bunu dogrudan gosterir.
/// </summary>
public static class UdfReader
{
    const long MaxBytes = 256L * 1024 * 1024;

    public static UdfDocument Load(string path)
    {
        var doc = new UdfDocument();
        try
        {
            byte[] xml = ReadContentXml(path, doc);
            new Converter(xml, doc).Run();
        }
        catch (Exception ex)
        {
            doc.Error = ex.Message;
            doc.Rtf = doc.BodyRtf = TextRtf("UDF açılamadı", ex.Message, error: true);
        }
        return doc;
    }

    /// <summary>Basit iki satirlik ortalanmis mesaj (karsilama / hata ekrani).</summary>
    public static string TextRtf(string title, string detail, bool error = false)
    {
        var sb = new StringBuilder();
        sb.Append("{\\rtf1\\ansi\\ansicpg1254\\deff0\\uc1{\\fonttbl{\\f0\\fnil\\fcharset162 Segoe UI;}}");
        sb.Append(error ? "{\\colortbl ;\\red190\\green30\\blue30;\\red90\\green90\\blue90;}" : "{\\colortbl ;\\red60\\green60\\blue60;\\red120\\green120\\blue120;}");
        sb.Append("\\pard\\qc\\sb3200\\cf1\\f0\\fs36 ");
        Converter.AppendText(sb, title);
        sb.Append("\\par\\pard\\qc\\sb200\\cf2\\fs22 ");
        Converter.AppendText(sb, detail);
        sb.Append("\\par}");
        return sb.ToString();
    }

    static byte[] ReadEntry(ZipArchiveEntry e)
    {
        var b = new byte[e.Length];
        using var s = e.Open();
        s.ReadExactly(b);
        return b;
    }

    /// <summary>Java properties XML: &lt;entry key="uyapdogrulamakodu"&gt;KOD&lt;/entry&gt;</summary>
    static string? ReadVerifyCode(byte[] xml)
    {
        var st = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
        using var r = XmlReader.Create(new MemoryStream(xml), st);
        while (r.Read())
            if (r.NodeType == XmlNodeType.Element && r.Name == "entry" &&
                string.Equals(r.GetAttribute("key"), "uyapdogrulamakodu", StringComparison.OrdinalIgnoreCase))
            {
                var v = r.ReadElementContentAsString().Trim();
                return v.Length > 0 ? v : null;
            }
        return null;
    }

    static byte[] ReadContentXml(string path, UdfDocument doc)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete, 65536, FileOptions.SequentialScan);
        if (fs.Length > MaxBytes) throw new InvalidDataException("Dosya çok büyük.");

        Span<byte> head = stackalloc byte[2];
        int n = fs.Read(head);
        fs.Position = 0;

        if (n == 2 && head[0] == (byte)'P' && head[1] == (byte)'K')
        {
            using var zip = new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: true);
            ZipArchiveEntry? content = null;
            foreach (var e in zip.Entries)
            {
                if (e.FullName.Equals("content.xml", StringComparison.OrdinalIgnoreCase)) content = e;
                else if (e.Name.Equals("sign.sgn", StringComparison.OrdinalIgnoreCase))
                {
                    doc.Signed = true;
                    if (e.Length is > 0 and < 4 * 1024 * 1024) doc.SignatureData = ReadEntry(e);
                }
                else if (e.Name.Equals("documentproperties.xml", StringComparison.OrdinalIgnoreCase) && e.Length < 1024 * 1024)
                {
                    try { doc.VerifyCode = ReadVerifyCode(ReadEntry(e)); } catch { }
                }
            }
            if (content is null) throw new InvalidDataException("Arşivde content.xml bulunamadı.");
            if (content.Length > MaxBytes) throw new InvalidDataException("İçerik çok büyük.");
            var buf = new byte[content.Length];
            using var s = content.Open();
            s.ReadExactly(buf);
            return buf;
        }
        else
        {
            var buf = new byte[fs.Length];
            fs.ReadExactly(buf);
            return buf;
        }
    }
}

internal sealed class Converter
{
    static readonly XmlReaderSettings Settings = new()
    {
        DtdProcessing = DtdProcessing.Ignore,   // guvenilmeyen dosya: DTD/entity islenmez
        XmlResolver = null,
        CheckCharacters = false,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true,
    };
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly Dictionary<string, string> NoAttrs = new();
    static readonly char[] HexDigits = "0123456789abcdef".ToCharArray();

    readonly byte[] _xml;
    readonly UdfDocument _doc;
    string _text = "";
    readonly Dictionary<string, Dictionary<string, string>> _styles = new(StringComparer.Ordinal);
    readonly List<string> _fonts = new();
    readonly Dictionary<string, int> _fontIdx = new(StringComparer.OrdinalIgnoreCase);
    readonly List<int> _colors = new();
    readonly Dictionary<int, int> _colorIdx = new();
    readonly StringBuilder _body = new(1 << 16), _head = new(), _foot = new();
    StringBuilder _cur;
    double _textWidthTw = 9000;

    public Converter(byte[] xml, UdfDocument doc)
    {
        _xml = xml;
        _doc = doc;
        _cur = _body;
    }

    public void Run()
    {
        Pass1();
        _textWidthTw = Math.Max(2000, (_doc.PageWidthPt - _doc.MarginL - _doc.MarginR) * 20);
        _cur = _body;
        Pass2();
        Assemble();
    }

    // ───────────────────────── Gecis 1: metin, sayfa, stiller ─────────────────────────

    void Pass1()
    {
        using var r = XmlReader.Create(new MemoryStream(_xml, false), Settings);
        r.MoveToContent();
        if (r.NodeType != XmlNodeType.Element || r.Name != "template")
            throw new InvalidDataException("Geçerli bir UDF içeriği değil (template bulunamadı).");
        if (r.IsEmptyElement) return;

        int d = r.Depth;
        r.Read();
        while (r.Depth > d && !r.EOF)
        {
            if (r.NodeType != XmlNodeType.Element) { r.Read(); continue; }
            switch (r.Name)
            {
                case "content": _text = r.ReadElementContentAsString(); break;
                case "properties": Props(r); break;
                case "styles": Styles(r); break;
                default: r.Skip(); break;
            }
        }
    }

    void Props(XmlReader r)
    {
        if (r.IsEmptyElement) { r.Skip(); return; }
        int d = r.Depth;
        r.Read();
        while (r.Depth > d && !r.EOF)
        {
            if (r.NodeType != XmlNodeType.Element) { r.Read(); continue; }
            if (r.Name == "pageFormat")
            {
                var a = Attrs(r);
                _doc.MarginL = D(a, "leftMargin", _doc.MarginL);
                _doc.MarginR = D(a, "rightMargin", _doc.MarginR);
                _doc.MarginT = D(a, "topMargin", _doc.MarginT);
                _doc.MarginB = D(a, "bottomMargin", _doc.MarginB);
                _doc.HeaderOffsetPt = D(a, "headerFOffset", 20);
                _doc.FooterOffsetPt = D(a, "footerFOffset", 20);
                if (D(a, "paperOrientation", 1) == 0) { _doc.PageWidthPt = 841.9; _doc.PageHeightPt = 595.3; _doc.Landscape = true; } // yatay A4
            }
            r.Skip();
        }
    }

    void Styles(XmlReader r)
    {
        if (r.IsEmptyElement) { r.Skip(); return; }
        int d = r.Depth;
        r.Read();
        while (r.Depth > d && !r.EOF)
        {
            if (r.NodeType != XmlNodeType.Element) { r.Read(); continue; }
            if (r.Name == "style")
            {
                var a = Attrs(r);
                if (a.TryGetValue("name", out var n)) _styles[n] = a;
            }
            r.Skip();
        }
    }

    // ───────────────────────── Gecis 2: icerik -> RTF ─────────────────────────

    void Pass2()
    {
        using var r = XmlReader.Create(new MemoryStream(_xml, false), Settings);
        r.MoveToContent();
        if (r.IsEmptyElement) return;
        int d = r.Depth;
        r.Read();
        while (r.Depth > d && !r.EOF)
        {
            if (r.NodeType != XmlNodeType.Element) { r.Read(); continue; }
            if (r.Name == "elements") Blocks(r);
            else r.Skip();
        }
    }

    /// <summary>Mevcut elemanin (elements/header/footer) cocuklarini isler.</summary>
    void Blocks(XmlReader r)
    {
        if (r.IsEmptyElement) { r.Skip(); return; }
        int d = r.Depth;
        r.Read();
        while (r.Depth > d && !r.EOF)
        {
            if (r.NodeType != XmlNodeType.Element) { r.Read(); continue; }
            switch (r.Name)
            {
                case "paragraph":
                    Paragraph(r, false);
                    _cur.Append("\\par\r\n");
                    break;
                case "table": Table(r); break;
                case "header": Region(r, _head); break;
                case "footer":
                    if (r.GetAttribute("pageNumber-spec") is { Length: > 0 }) _doc.PageNumbers = true;
                    Region(r, _foot);
                    break;
                default: r.Skip(); break;
            }
        }
    }

    void Region(XmlReader r, StringBuilder target)
    {
        var prev = _cur;
        _cur = target;
        Blocks(r);
        _cur = prev;
    }

    void Paragraph(XmlReader r, bool inCell)
    {
        var pa = Attrs(r);
        var sb = _cur;
        ParaProps(sb, pa, inCell);
        bool any = false;

        if (r.IsEmptyElement) r.Skip();
        else
        {
            int d = r.Depth;
            r.Read();
            while (r.Depth > d && !r.EOF)
            {
                if (r.NodeType != XmlNodeType.Element) { r.Read(); continue; }
                switch (r.Name)
                {
                    case "content":
                    case "space":
                    case "field":
                    case "tab":
                        {
                            var a = Attrs(r);
                            Run(sb, a, pa, r.Name == "tab");
                            any = true;
                            r.Skip();
                            break;
                        }
                    case "image":
                        {
                            var a = Attrs(r);
                            Image(sb, a);
                            any = true;
                            r.Skip();
                            break;
                        }
                    default: r.Skip(); break;
                }
            }
        }
        // Bos paragrafta paragraf isaretinin yuksekligi icin yazi tipi/boyut bilgisi.
        if (!any) CharFmt(sb, NoAttrs, pa);
    }

    void Run(StringBuilder sb, Dictionary<string, string> a, Dictionary<string, string> pa, bool isTab)
    {
        CharFmt(sb, a, pa);
        if (isTab) { sb.Append("\\tab "); return; }
        int off = I(a, "startOffset", 0), len = I(a, "length", 0);
        if (off < 0 || off >= _text.Length || len <= 0) return;
        if (off + len > _text.Length) len = _text.Length - off;
        var s = _text.AsSpan(off, len);
        // Her paragrafin sonundaki satir sonu karakteri paragraf isaretinin kendisidir.
        if (s.Length > 0 && s[^1] == '\n') s = s[..^1];
        AppendText(sb, s);
    }

    // ───────────────────────── Tablo ─────────────────────────

    void Table(XmlReader r)
    {
        var ta = Attrs(r);
        int cols = I(ta, "columnCount", 0);
        double[] w = Spans(ta);
        bool borders = ta.TryGetValue("border", out var b) && b.Length > 0
                       && !b.Equals("borderNone", StringComparison.OrdinalIgnoreCase);
        int left = Tw(D(ta, "LeftIndent", 0));

        if (r.IsEmptyElement) { r.Skip(); return; }
        int d = r.Depth;
        r.Read();
        while (r.Depth > d && !r.EOF)
        {
            if (r.NodeType != XmlNodeType.Element) { r.Read(); continue; }
            if (r.Name == "row") Row(r, w, cols, borders, left);
            else r.Skip();
        }
    }

    void Row(XmlReader r, double[] w, int cols, bool borders, int left)
    {
        var outer = _cur;
        var tmp = new StringBuilder();
        _cur = tmp;
        int cells = 0;

        if (r.IsEmptyElement) r.Skip();
        else
        {
            int d = r.Depth;
            r.Read();
            while (r.Depth > d && !r.EOF)
            {
                if (r.NodeType != XmlNodeType.Element) { r.Read(); continue; }
                if (r.Name == "cell") { Cell(r); cells++; }
                else r.Skip();
            }
        }
        _cur = outer;
        if (cells == 0) return;

        int colCount = w.Length > 0 ? w.Length : (cols > 0 ? cols : cells);
        int n = Math.Max(colCount, cells);
        var weights = new double[n];
        double avg = w.Length > 0 ? w.Average() : 1;
        for (int i = 0; i < n; i++) weights[i] = i < w.Length ? w[i] : avg;
        double sum = 0;
        for (int i = 0; i < n; i++) sum += weights[i];
        double total = Math.Max(1000, _textWidthTw - left);

        outer.Append("\\trowd\\trgaph60\\trleft").Append(left);
        double cum = 0;
        for (int i = 0; i < cells; i++)
        {
            cum += weights[i];
            int edge = left + (int)(i == cells - 1 && cells < colCount ? total : total * cum / sum);
            if (borders)
                outer.Append("\\clbrdrt\\brdrs\\brdrw10\\clbrdrl\\brdrs\\brdrw10\\clbrdrb\\brdrs\\brdrw10\\clbrdrr\\brdrs\\brdrw10");
            outer.Append("\\cellx").Append(edge);
        }
        outer.Append("\r\n").Append(tmp).Append("\\row\r\n");
    }

    void Cell(XmlReader r)
    {
        var sb = _cur;
        bool first = true;
        if (r.IsEmptyElement) r.Skip();
        else
        {
            int d = r.Depth;
            r.Read();
            while (r.Depth > d && !r.EOF)
            {
                if (r.NodeType != XmlNodeType.Element) { r.Read(); continue; }
                if (r.Name == "paragraph")
                {
                    if (!first) sb.Append("\\par ");
                    first = false;
                    Paragraph(r, true);
                }
                else r.Skip();
            }
        }
        if (first) sb.Append("\\pard\\intbl ");
        sb.Append("\\cell\r\n");
    }

    static double[] Spans(Dictionary<string, string> ta)
    {
        if (!ta.TryGetValue("columnSpans", out var s) || string.IsNullOrWhiteSpace(s)) return Array.Empty<double>();
        var parts = s.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var list = new List<double>(parts.Length);
        foreach (var p in parts)
            if (double.TryParse(p, NumberStyles.Float, Inv, out var v) && v > 0) list.Add(v);
        return list.ToArray();
    }

    // ───────────────────────── Resim ─────────────────────────

    [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern uint GetEnhMetaFileBits(IntPtr h, uint size, byte[]? buf);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern bool DeleteEnhMetaFile(IntPtr h);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);

    /// <summary>
    /// UDF resmi (PNG/JPEG/GIF/BMP) -> EMF -> RTF \emfblip. RichEdit PNG/JPEG blip'lerini cizmez,
    /// EMF'i ise hem ekranda hem yazdirma/PDF'te dogru cizer.
    /// </summary>
    void Image(StringBuilder sb, Dictionary<string, string> a)
    {
        if (!a.TryGetValue("imageData", out var b64) || b64.Length == 0) return;
        byte[] data;
        try { data = Convert.FromBase64String(b64); }
        catch (FormatException) { return; }

        byte[] emf;
        int wpx, hpx;
        try
        {
            using var ms = new MemoryStream(data);
            using var img = System.Drawing.Image.FromStream(ms);
            wpx = img.Width; hpx = img.Height;
            if (wpx <= 0 || hpx <= 0) return;
            IntPtr refDc = GetDC(IntPtr.Zero);
            try
            {
                using var mf = new Metafile(refDc, new System.Drawing.RectangleF(0, 0, wpx, hpx), MetafileFrameUnit.Pixel, EmfType.EmfOnly);
                using (var g = System.Drawing.Graphics.FromImage(mf))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.DrawImage(img, new System.Drawing.Rectangle(0, 0, wpx, hpx));
                }
                IntPtr h = mf.GetHenhmetafile();
                try
                {
                    uint n = GetEnhMetaFileBits(h, 0, null);
                    emf = new byte[n];
                    GetEnhMetaFileBits(h, n, emf);
                }
                finally { DeleteEnhMetaFile(h); }
            }
            finally { ReleaseDC(IntPtr.Zero, refDc); }
        }
        catch { return; }

        double wtw = wpx * 15.0, htw = hpx * 15.0;   // 96 dpi: 1 px = 15 twip
        if (wtw > _textWidthTw) { htw *= _textWidthTw / wtw; wtw = _textWidthTw; }

        sb.Append("{\\pict\\emfblip")
          .Append("\\picw").Append((int)(wtw * 2540 / 1440)).Append("\\pich").Append((int)(htw * 2540 / 1440))
          .Append("\\picwgoal").Append((int)wtw).Append("\\pichgoal").Append((int)htw).Append(' ');
        sb.EnsureCapacity(sb.Length + emf.Length * 2 + 8);
        foreach (byte x in emf) sb.Append(HexDigits[x >> 4]).Append(HexDigits[x & 15]);
        sb.Append('}');
    }

    static bool Sniff(byte[] d, out bool png, out int w, out int h)
    {
        png = false; w = h = 0;
        if (d.Length > 24 && d[0] == 0x89 && d[1] == 0x50 && d[2] == 0x4E && d[3] == 0x47)
        {
            png = true;
            w = (d[16] << 24) | (d[17] << 16) | (d[18] << 8) | d[19];
            h = (d[20] << 24) | (d[21] << 16) | (d[22] << 8) | d[23];
            return true;
        }
        if (d.Length > 4 && d[0] == 0xFF && d[1] == 0xD8)
        {
            int i = 2;
            while (i + 9 < d.Length)
            {
                if (d[i] != 0xFF) { i++; continue; }
                byte m = d[i + 1];
                if (m == 0xFF) { i++; continue; }
                if (m >= 0xC0 && m <= 0xCF && m != 0xC4 && m != 0xC8 && m != 0xCC)
                {
                    h = (d[i + 5] << 8) | d[i + 6];
                    w = (d[i + 7] << 8) | d[i + 8];
                    return true;
                }
                if (m == 0xD8 || (m >= 0xD0 && m <= 0xD7) || m == 0x01) { i += 2; continue; }
                i += 2 + ((d[i + 2] << 8) | d[i + 3]);
            }
        }
        return false;
    }

    // ───────────────────────── Biçim cozumleme ─────────────────────────

    static Dictionary<string, string> Attrs(XmlReader r)
    {
        var d = new Dictionary<string, string>(r.AttributeCount, StringComparer.Ordinal);
        if (r.MoveToFirstAttribute())
        {
            do d[r.Name] = r.Value; while (r.MoveToNextAttribute());
            r.MoveToElement();
        }
        return d;
    }

    /// <summary>Swing kurali: eleman -> kendi resolver stili -> ust paragraf -> default stil.</summary>
    string? Get(Dictionary<string, string> el, Dictionary<string, string>? parent, string key)
    {
        if (el.TryGetValue(key, out var v)) return v;
        if (el.TryGetValue("resolver", out var rs))
        {
            var s = StyleGet(rs, key, 0);
            if (s != null) return s;
        }
        if (parent != null) return Get(parent, null, key);
        return StyleGet("default", key, 0);
    }

    string? StyleGet(string name, string key, int depth)
    {
        if (depth > 6 || !_styles.TryGetValue(name, out var st)) return null;
        if (st.TryGetValue(key, out var v)) return v;
        if (st.TryGetValue("resolver", out var rs) && rs != name) return StyleGet(rs, key, depth + 1);
        return null;
    }

    double GD(Dictionary<string, string> el, Dictionary<string, string>? parent, string key, double def)
        => double.TryParse(Get(el, parent, key), NumberStyles.Float, Inv, out var v) ? v : def;

    static double D(Dictionary<string, string> a, string key, double def)
        => a.TryGetValue(key, out var s) && double.TryParse(s, NumberStyles.Float, Inv, out var v) ? v : def;

    static int I(Dictionary<string, string> a, string key, int def)
        => a.TryGetValue(key, out var s) && int.TryParse(s, NumberStyles.Integer, Inv, out var v) ? v : def;

    static bool IsTrue(string? s) => s != null && s.Equals("true", StringComparison.OrdinalIgnoreCase);
    static int Tw(double pt) => (int)Math.Round(pt * 20);

    void CharFmt(StringBuilder sb, Dictionary<string, string> a, Dictionary<string, string> pa)
    {
        string fam = MapFont(Get(a, pa, "family"));
        int half = (int)Math.Round(GD(a, pa, "size", 12) * 2);
        if (half < 2) half = 24;
        sb.Append("\\plain\\f").Append(FontIndex(fam)).Append("\\fs").Append(half);
        if (IsTrue(Get(a, pa, "bold"))) sb.Append("\\b");
        if (IsTrue(Get(a, pa, "italic"))) sb.Append("\\i");
        if (IsTrue(Get(a, pa, "underline"))) sb.Append("\\ul");
        if (IsTrue(Get(a, pa, "strikethrough"))) sb.Append("\\strike");
        if (IsTrue(Get(a, pa, "subscript"))) sb.Append("\\sub");
        if (IsTrue(Get(a, pa, "superscript"))) sb.Append("\\super");
        if (int.TryParse(Get(a, pa, "foreground"), NumberStyles.Integer, Inv, out int fg) && (fg & 0xFFFFFF) != 0)
            sb.Append("\\cf").Append(ColorIndex(fg));
        if (int.TryParse(Get(a, pa, "background"), NumberStyles.Integer, Inv, out int bg) && (bg & 0xFFFFFF) != 0xFFFFFF)
            sb.Append("\\highlight").Append(ColorIndex(bg));
        sb.Append(' ');
    }

    void ParaProps(StringBuilder sb, Dictionary<string, string> pa, bool inCell)
    {
        sb.Append(inCell ? "\\pard\\intbl" : "\\pard");
        switch ((int)GD(pa, null, "Alignment", 0))
        {
            case 1: sb.Append("\\qc"); break;
            case 2: sb.Append("\\qr"); break;
            case 3: sb.Append("\\qj"); break;
            default: sb.Append("\\ql"); break;
        }
        double li = GD(pa, null, "LeftIndent", 0), ri = GD(pa, null, "RightIndent", 0);
        double fi = GD(pa, null, "FirstLineIndent", 0), hang = GD(pa, null, "Hanging", 0);
        if (hang != 0) { li += hang; fi -= hang; }
        sb.Append("\\li").Append(Tw(li)).Append("\\ri").Append(Tw(ri)).Append("\\fi").Append(Tw(fi));
        sb.Append("\\sb").Append(Tw(GD(pa, null, "SpaceAbove", 0))).Append("\\sa").Append(Tw(GD(pa, null, "SpaceBelow", 0)));
        double ls = GD(pa, null, "LineSpacing", 0);
        if (ls > 0.01) sb.Append("\\sl").Append((int)(240 * (1 + ls))).Append("\\slmult1");

        var ts = Get(pa, null, "TabSet");
        if (!string.IsNullOrEmpty(ts))
        {
            foreach (var tok in ts.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var p = tok.Split(':');
                if (!double.TryParse(p[0], NumberStyles.Float, Inv, out var pos)) continue;
                int al = p.Length > 1 && int.TryParse(p[1], out var x1) ? x1 : 0;
                int ld = p.Length > 2 && int.TryParse(p[2], out var x2) ? x2 : 0;
                sb.Append(al switch { 1 => "\\tqr", 2 => "\\tqc", 3 => "\\tqdec", _ => "" });
                sb.Append(ld switch { 1 => "\\tldot", 2 => "\\tlhyph", 3 => "\\tlul", 4 => "\\tlth", 5 => "\\tleq", _ => "" });
                sb.Append("\\tx").Append(Tw(pos));
            }
        }
        sb.Append(' ');
    }

    static string MapFont(string? f) => f switch
    {
        null or "" or "Serif" => "Times New Roman",
        "Dialog" or "DialogInput" or "SansSerif" => "Arial",
        "Monospaced" => "Courier New",
        _ => f,
    };

    int FontIndex(string name)
    {
        if (_fontIdx.TryGetValue(name, out int i)) return i;
        i = _fonts.Count;
        _fonts.Add(name);
        _fontIdx[name] = i;
        return i;
    }

    int ColorIndex(int argb)
    {
        int rgb = argb & 0xFFFFFF;
        if (_colorIdx.TryGetValue(rgb, out int i)) return i;
        _colors.Add(rgb);
        i = _colors.Count;          // colortbl'da 0 = otomatik, 1'den baslar
        _colorIdx[rgb] = i;
        return i;
    }

    // ───────────────────────── RTF cikti ─────────────────────────

    internal static void AppendText(StringBuilder sb, string s) => AppendText(sb, s.AsSpan());

    internal static void AppendText(StringBuilder sb, ReadOnlySpan<char> s)
    {
        foreach (char c in s)
        {
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '{': sb.Append("\\{"); break;
                case '}': sb.Append("\\}"); break;
                case '\n': sb.Append("\\line "); break;
                case '\t': sb.Append("\\tab "); break;
                case '\u00A0': sb.Append("\\~"); break;
                default:
                    if (c < 0x20) break;
                    if (c < 0x80) sb.Append(c);
                    else sb.Append("\\u").Append((short)c).Append('?');
                    break;
            }
        }
    }

    void Assemble()
    {
        if (_fonts.Count == 0) FontIndex("Times New Roman");
        var h = new StringBuilder(1024);
        h.Append("{\\rtf1\\ansi\\ansicpg1254\\deff0\\uc1\\deflang1055{\\fonttbl");
        for (int i = 0; i < _fonts.Count; i++)
        {
            h.Append("{\\f").Append(i).Append("\\fnil\\fcharset162 ");
            foreach (char c in _fonts[i]) if (c != ';' && c != '{' && c != '}' && c != '\\') h.Append(c);
            h.Append(";}");
        }
        h.Append("}{\\colortbl ;");
        foreach (int c in _colors)
            h.Append("\\red").Append((c >> 16) & 255).Append("\\green").Append((c >> 8) & 255).Append("\\blue").Append(c & 255).Append(';');
        h.Append("}\\viewkind4\r\n");
        string header = h.ToString();

        // Son paragraf isaretini ("\\par") birakmak gereksiz bos satir olusturur; alt/ust bilgide kirp.
        static string Trim(StringBuilder sb)
        {
            var t = sb.ToString().TrimEnd();
            return t.EndsWith("\\par", StringComparison.Ordinal) ? t[..^4] : t;
        }

        const string rule = "\\pard\\plain\\fs8\\brdrb\\brdrs\\brdrw10\\brsp20 \\par\r\n";
        var o = new StringBuilder(_body.Length + _head.Length + _foot.Length + header.Length * 4);
        o.Append(header);
        if (_head.Length > 0) o.Append(_head).Append(rule);
        o.Append(_body);
        if (_foot.Length > 0) o.Append(rule).Append(_foot);
        o.Append("\\pard\\par}");
        _doc.Rtf = o.ToString();

        _doc.BodyRtf = header + _body + "\\pard\\par}";
        _doc.HeaderRtf = _head.Length > 0 ? header + Trim(_head) + "}" : null;
        _doc.FooterRtf = _foot.Length > 0 ? header + Trim(_foot) + "}" : null;
    }
}
