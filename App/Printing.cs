using System.Drawing.Printing;

namespace AlpUDF;

/// <summary>Yazdirma ve PDF'e aktarma. RichEdit EM_FORMATRANGE dogrudan yazici DC'sine cizer (tam kalite).</summary>
static class Printing
{
    public const string PdfPrinter = "Microsoft Print to PDF";

    public static PrintDocument CreateDocument(RichTextBox rtb, UdfDocument doc, string title)
    {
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

            IntPtr hdc = e.Graphics!.GetHdc();
            try
            {
                double dx = Native.GetDeviceCaps(hdc, Native.LOGPIXELSX), dy = Native.GetDeviceCaps(hdc, Native.LOGPIXELSY);
                int pageW = (int)(Native.GetDeviceCaps(hdc, Native.PHYSICALWIDTH) * 1440 / dx);
                int pageH = (int)(Native.GetDeviceCaps(hdc, Native.PHYSICALHEIGHT) * 1440 / dy);
                int ox = (int)(Native.GetDeviceCaps(hdc, Native.PHYSICALOFFSETX) * 1440 / dx);
                int oy = (int)(Native.GetDeviceCaps(hdc, Native.PHYSICALOFFSETY) * 1440 / dy);

                var pageRc = new Native.RECT { Left = -ox, Top = -oy, Right = pageW - ox, Bottom = pageH - oy };
                var rc = new Native.RECT
                {
                    Left = (int)(doc.MarginL * 20) - ox,
                    Top = (int)(doc.MarginT * 20) - oy,
                    Right = pageW - (int)(doc.MarginR * 20) - ox,
                    Bottom = pageH - (int)(Math.Max(doc.MarginB, 20) * 20) - oy,
                };

                // Aralik disi bastaki sayfalari sadece olcerek atla.
                while (page + 1 < from && cp < len)
                {
                    int skip = Native.FormatRange(rtb.Handle, hdc, hdc, rc, pageRc, cp, -1, render: false);
                    if (skip <= cp) { cp = len; break; }
                    cp = skip;
                    page++;
                }

                int next = Native.FormatRange(rtb.Handle, hdc, hdc, rc, pageRc, cp, -1, render: true);
                page++;
                e.HasMorePages = next > cp && next < len && page < to;
                cp = next;
            }
            finally { e.Graphics.ReleaseHdc(hdc); }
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
    public static void ExportPdf(RichTextBox rtb, UdfDocument doc, string title, string outPath)
    {
        if (!PdfPrinterAvailable())
            throw new InvalidOperationException("Windows'ta \"Microsoft Print to PDF\" yazıcısı bulunamadı. Windows Özellikleri'nden etkinleştirebilirsiniz.");
        if (File.Exists(outPath)) File.Delete(outPath);
        using var pd = CreateDocument(rtb, doc, title);
        pd.PrinterSettings.PrinterName = PdfPrinter;
        pd.PrinterSettings.PrintToFile = true;
        pd.PrinterSettings.PrintFileName = outPath;
        ApplyPaper(pd, doc);
        pd.Print();
    }
}
