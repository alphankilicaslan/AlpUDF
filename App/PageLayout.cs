namespace AlpUDF;

/// <summary>Bir belgenin RichEdit kutulari: govde (sayfalanir) + istege bagli ust/alt bilgi (her sayfada tekrarlanir).</summary>
sealed class DocBoxes
{
    public required RichTextBox Body;
    public RichTextBox? Head, Foot;
    public required UdfDocument Doc;
}

/// <summary>Sayfa ici yerlesim (twip, sayfanin sol ust kosesi orijin). Ekran ve yazici ayni kurali kullanir.</summary>
readonly struct PageRects
{
    public Native.RECT Page { get; init; }
    public Native.RECT Body { get; init; }
    public Native.RECT? Head { get; init; }
    public Native.RECT? Foot { get; init; }
    /// <summary>Sayfa numarasinin yazilacagi bant (alt bilgi altinda).</summary>
    public Native.RECT? Number { get; init; }

    static int Tw(double pt) => (int)Math.Round(pt * 20);

    public static PageRects Compute(DocBoxes b, IntPtr target, int pageW, int pageH)
    {
        var d = b.Doc;
        int left = Tw(d.MarginL), right = pageW - Tw(d.MarginR);
        int top = Tw(d.MarginT), bottom = pageH - Tw(Math.Max(d.MarginB, 20));
        const int gap = 160;          // ~8 pt govde ile ust/alt bilgi arasi
        const int numberH = 280;      // ~14 pt sayfa no bandi

        Native.RECT? head = null, foot = null, number = null;
        if (b.Head != null)
        {
            int hh = Measure(b.Head, target, right - left);
            int ht = Math.Min(Tw(d.HeaderOffsetPt), top);
            head = new Native.RECT { Left = left, Top = ht, Right = right, Bottom = ht + hh };
            top = Math.Max(top, ht + hh + gap);
        }
        int footBottom = pageH - Math.Max(Tw(d.FooterOffsetPt), 280);
        if (d.PageNumbers)
        {
            number = new Native.RECT { Left = left, Top = footBottom - numberH, Right = right, Bottom = footBottom };
            footBottom -= numberH;
            bottom = Math.Min(bottom, footBottom - gap);
        }
        if (b.Foot != null)
        {
            int fh = Measure(b.Foot, target, right - left);
            foot = new Native.RECT { Left = left, Top = footBottom - fh, Right = right, Bottom = footBottom };
            bottom = Math.Min(bottom, footBottom - fh - gap);
        }
        if (bottom - top < 2880) bottom = Math.Min(pageH, top + 2880);   // asiri buyuk ust/alt bilgide bile govdeye yer kalsin

        return new PageRects
        {
            Page = new Native.RECT { Left = 0, Top = 0, Right = pageW, Bottom = pageH },
            Body = new Native.RECT { Left = left, Top = top, Right = right, Bottom = bottom },
            Head = head, Foot = foot, Number = number,
        };
    }

    static int Measure(RichTextBox box, IntPtr target, int width)
    {
        var rc = new Native.RECT { Left = 0, Top = 0, Right = width, Bottom = 1440 * 40 };
        Native.FormatRange(box.Handle, target, target, rc, rc, 0, -1, render: false, out int used);
        Native.FormatRangeDone(box.Handle);
        return Math.Max(0, used);
    }

    /// <summary>Ust/alt bilgiyi verilen DC'ye cizer (rc'ler bu DC'nin orijinine gore, twip).</summary>
    public static void DrawRegion(RichTextBox? box, IntPtr hdc, IntPtr target, Native.RECT? rc, Native.RECT page)
    {
        if (box is null || rc is null) return;
        Native.FormatRange(box.Handle, hdc, target, rc.Value, page, 0, -1, render: true);
        Native.FormatRangeDone(box.Handle);
    }

    public static Native.RECT Offset(Native.RECT r, int dx, int dy)
        => new() { Left = r.Left + dx, Top = r.Top + dy, Right = r.Right + dx, Bottom = r.Bottom + dy };
}
