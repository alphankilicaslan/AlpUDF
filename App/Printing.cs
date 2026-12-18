using System.Drawing.Printing;

namespace AlpUDF;

/// <summary>Yazdirma ve PDF'e aktarma. RichEdit EM_FORMATRANGE dogrudan yazici DC'sine cizer (tam kalite).</summary>
static class Printing
{
    public const string PdfPrinter = "Microsoft Print to PDF";

    public static PrintDocument CreateDocument(DocBoxes boxes, string title, int totalPages)
    {
        var doc = boxes.Doc;
        var rtb = boxes.Body;
        var pd = new PrintDocument { DocumentName = title, PrintController = new StandardPrintController() };
        ApplyPaper(pd, doc);

        int cp = 0, len = 0, page = 0;
        pd.BeginPrint += (_, _) => { cp = 0; page = 0; len = Native.TextLength(rtb.Handle); };
        pd.EndPrint += (_, _) => Native.FormatRangeDone(rtb.Handle);
        pd.PrintPage += (_, e) =>
        {
            var ps = pd.PrinterSettings;
            int from = ps.PrintRange == PrintRange.SomePages ? Math.Max(1, ps.FromPage) : 1;
            int to = ps.PrintRange == PrintRange.SomePages ? Math.Max(from, ps.ToPage) : int.MaxValue;
            var g = e.Graphics!;

            int ox, oy;
            Native.RECT pageRc;
            PageRects rects;
            IntPtr hdc = g.GetHdc();
            try
            {
                double dx = Native.GetDeviceCaps(hdc, Native.LOGPIXELSX), dy = Native.GetDeviceCaps(hdc, Native.LOGPIXELSY);
                int pageW = (int)(Native.GetDeviceCaps(hdc, Native.PHYSICALWIDTH) * 1440 / dx);
                int pageH = (int)(Native.GetDeviceCaps(hdc, Native.PHYSICALHEIGHT) * 1440 / dy);
                ox = (int)(Native.GetDeviceCaps(hdc, Native.PHYSICALOFFSETX) * 1440 / dx);
                oy = (int)(Native.GetDeviceCaps(hdc, Native.PHYSICALOFFSETY) * 1440 / dy);
                rects = PageRects.Compute(boxes, hdc, pageW, pageH);
                pageRc = PageRects.Offset(rects.Page, -ox, -oy);
                var body = PageRects.Offset(rects.Body, -ox, -oy);

                // Aralik disi bastaki sayfalari sadece olcerek atla.
                while (page + 1 < from && cp < len)
                {
                    int skip = Native.FormatRange(rtb.Handle, hdc, hdc, body, pageRc, cp, -1, render: false);
                    if (skip <= cp) { cp = len; break; }
                    cp = skip;
                    page++;
                }

                if (rects.Head is { } hr) PageRects.DrawRegion(boxes.Head, hdc, hdc, PageRects.Offset(hr, -ox, -oy), pageRc);
                if (rects.Foot is { } fr) PageRects.DrawRegion(boxes.Foot, hdc, hdc, PageRects.Offset(fr, -ox, -oy), pageRc);
                int next = Native.FormatRange(rtb.Handle, hdc, hdc, body, pageRc, cp, -1, render: true);
                Native.FormatRangeDone(rtb.Handle);
                page++;
                e.HasMorePages = next > cp && next < len && page < to;
                cp = next;
            }
            finally { g.ReleaseHdc(hdc); }

            if (rects.Number is { } nr)
            {
                // e.Graphics birimi 1/100 inc, orijin yazdirilabilir alanin kosesi.
                var r = new RectangleF((nr.Left - ox) / 14.4f, (nr.Top - oy) / 14.4f, (nr.Right - nr.Left) / 14.4f, (nr.Bottom - nr.Top) / 14.4f);
                g.PageUnit = GraphicsUnit.Display;
                PageNumber.Draw(g, r, page, Math.Max(page, totalPages), 9f, GraphicsUnit.Point);
            }
        };
        return pd;
    }

    static void ApplyPaper(PrintDocument pd, UdfDocument doc)
    {
        try
        {
            foreach (PaperSize p in pd.PrinterSettings.PaperSizes)
                if (p.Kind == PaperKind.A4) { pd.DefaultPageSettings.PaperSize = p; break; }
            pd.DefaultPageSettings.Landscape = doc.Landscape;
        }
        catch { /* yazici yoksa varsayilan kalir */ }
    }

    public static bool PdfPrinterAvailable()
    {
        foreach (string p in PrinterSettings.InstalledPrinters)
            if (p.Equals(PdfPrinter, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>Windows'un yerlesik PDF yazicisiyla, pencere acmadan dosyaya aktarir.</summary>
    public static void ExportPdf(DocBoxes boxes, string title, string outPath, int totalPages)
    {
        if (!PdfPrinterAvailable())
            throw new InvalidOperationException("Windows'ta \"Microsoft Print to PDF\" yazıcısı bulunamadı. Windows Özellikleri'nden etkinleştirebilirsiniz.");
        if (File.Exists(outPath)) File.Delete(outPath);
        using var pd = CreateDocument(boxes, title, totalPages);
        pd.PrinterSettings.PrinterName = PdfPrinter;
        pd.PrinterSettings.PrintToFile = true;
        pd.PrinterSettings.PrintFileName = outPath;
        ApplyPaper(pd, boxes.Doc);
        pd.Print();
    }
}
