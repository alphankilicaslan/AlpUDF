using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace AlpUDF;

/// <summary>
/// Belgeyi gercek A4 sayfalar halinde gosterir. Sayfalama ve cizim RichEdit'in kendi
/// EM_FORMATRANGE motoruyla yapilir (yazdirma ile birebir ayni sayfa kirilimlari).
/// Her sayfa bir kez vektorel EMF'e kaydedilir, sonra her yakinlastirmada keskin olcekle cizilir.
/// </summary>
sealed class PageView : ScrollableControl
{
    DocBoxes? _boxes;
    PageRects _rects;
    UdfDocument _doc = new();
    readonly List<int> _starts = new();
    readonly Dictionary<int, Metafile> _cache = new();
    float _zoom = 1f;
    int _lastPage = -1;

    public event Action<int, int>? PageChanged;   // (gecerli sayfa 1-tabanli, toplam)
    public event Action<int>? CtrlWheel;

    public PageView()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Color.FromArgb(232, 233, 236);
        AutoScroll = true;
    }

    public int PageCount => _starts.Count;
    public float Zoom => _zoom;

    int Gap => (int)(18 * DeviceDpi / 96.0);
    int PageW => (int)(_doc.PageWidthPt / 72.0 * DeviceDpi * _zoom);
    int PageH => (int)(_doc.PageHeightPt / 72.0 * DeviceDpi * _zoom);

    Native.RECT PageTw => new() { Left = 0, Top = 0, Right = (int)(_doc.PageWidthPt * 20), Bottom = (int)(_doc.PageHeightPt * 20) };

    public void SetDocument(DocBoxes boxes)
    {
        _boxes = boxes;
        _doc = boxes.Doc;
        ClearCache();
        _starts.Clear();
        _lastPage = -1;
        Paginate();
        AutoScrollPosition = Point.Empty;
        Relayout();
        Invalidate();
    }

    public void Clear()
    {
        _boxes = null;
        ClearCache();
        _starts.Clear();
        Relayout();
        Invalidate();
    }

    void ClearCache()
    {
        foreach (var m in _cache.Values) m.Dispose();
        _cache.Clear();
    }

    void Paginate()
    {
        if (_boxes is null) return;
        IntPtr h = _boxes.Body.Handle;
        int len = Native.TextLength(h);
        IntPtr dc = Native.GetDC(IntPtr.Zero);
        try
        {
            var page = PageTw;
            _rects = PageRects.Compute(_boxes, dc, page.Right, page.Bottom);
            int cp = 0;
            while (_starts.Count < 5000)
            {
                _starts.Add(cp);
                int next = Native.FormatRange(h, dc, dc, _rects.Body, page, cp, -1, render: false);
                if (next <= cp || next >= len) break;
                cp = next;
            }
        }
        finally
        {
            Native.FormatRangeDone(h);
            Native.ReleaseDC(IntPtr.Zero, dc);
        }
    }

    Metafile? GetPage(int i)
    {
        if (_cache.TryGetValue(i, out var mf)) return mf;
        if (_boxes is null || i < 0 || i >= _starts.Count) return null;

        IntPtr h = _boxes.Body.Handle;
        IntPtr refDc = Native.GetDC(IntPtr.Zero);
        try
        {
            float dx = Native.GetDeviceCaps(refDc, Native.LOGPIXELSX);
            float dy = Native.GetDeviceCaps(refDc, Native.LOGPIXELSY);
            var page = PageTw;
            var frame = new RectangleF(0, 0, page.Right * dx / 1440f, page.Bottom * dy / 1440f);
            mf = new Metafile(refDc, frame, MetafileFrameUnit.Pixel, EmfType.EmfOnly);
            using (var g = Graphics.FromImage(mf))
            {
                if (_rects.Number is { } nr)
                {
                    var r = new RectangleF(nr.Left * dx / 1440f, nr.Top * dy / 1440f, (nr.Right - nr.Left) * dx / 1440f, (nr.Bottom - nr.Top) * dy / 1440f);
                    PageNumber.Draw(g, r, i + 1, _starts.Count, 9f * dy / 72f, GraphicsUnit.Pixel);
                }
                IntPtr dc = g.GetHdc();
                try
                {
                    PageRects.DrawRegion(_boxes.Head, dc, refDc, _rects.Head, page);
                    PageRects.DrawRegion(_boxes.Foot, dc, refDc, _rects.Foot, page);
                    int end = i + 1 < _starts.Count ? _starts[i + 1] : -1;
                    Native.FormatRange(h, dc, refDc, _rects.Body, page, _starts[i], end, render: true);
                    Native.FormatRangeDone(h);
                }
                finally { g.ReleaseHdc(dc); }
            }
        }
        finally { Native.ReleaseDC(IntPtr.Zero, refDc); }

        _cache[i] = mf;
        return mf;
    }

    // ───────────────────────── Yerlesim / yakinlastirma ─────────────────────────

    public void SetZoom(float z)
    {
        z = Math.Clamp(z, 0.25f, 5f);
        if (Math.Abs(z - _zoom) < 0.001f) return;
        int range = Math.Max(1, AutoScrollMinSize.Height);
        double frac = (-AutoScrollPosition.Y + ClientSize.Height / 2.0) / range;
        _zoom = z;
        Relayout();
        int y = (int)(frac * AutoScrollMinSize.Height - ClientSize.Height / 2.0);
        AutoScrollPosition = new Point(-AutoScrollPosition.X, Math.Max(0, y));
        Invalidate();
    }

    /// <summary>Sayfa genisligi pencereye sigacak yakinlastirma orani.</summary>
    public float FitWidthZoom()
    {
        double w = _doc.PageWidthPt / 72.0 * DeviceDpi;
        return (float)Math.Clamp((ClientSize.Width - 2 * Gap - SystemInformation.VerticalScrollBarWidth) / w, 0.25, 5);
    }

    void Relayout()
    {
        int n = _starts.Count;
        AutoScrollMinSize = n == 0 ? Size.Empty : new Size(PageW + 2 * Gap, n * (PageH + Gap) + Gap);
        ReportPage();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Relayout();
    }

    protected override void OnScroll(ScrollEventArgs se)
    {
        base.OnScroll(se);
        ReportPage();
        Invalidate();
    }

    void ReportPage()
    {
        int n = _starts.Count;
        int cur = n == 0 ? 0 : Math.Clamp((int)((-AutoScrollPosition.Y + ClientSize.Height / 3) / (double)(PageH + Gap)), 0, n - 1) + 1;
        if (cur != _lastPage)
        {
            _lastPage = cur;
            PageChanged?.Invoke(cur, n);
        }
    }

    public void GoToPage(int index)
    {
        if (_starts.Count == 0) return;
        index = Math.Clamp(index, 0, _starts.Count - 1);
        AutoScrollPosition = new Point(-AutoScrollPosition.X, index * (PageH + Gap));
        ReportPage();
        Invalidate();
    }

    public int PageOfChar(int cp)
    {
        int i = _starts.BinarySearch(cp);
        return i >= 0 ? i : Math.Max(0, ~i - 1);
    }

    // ───────────────────────── Cizim ─────────────────────────

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        int n = _starts.Count;
        if (n == 0) return;

        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.SmoothingMode = SmoothingMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        int pw = PageW, ph = PageH, gap = Gap;
        int x = Math.Max(gap, (ClientSize.Width - pw) / 2) + AutoScrollPosition.X;
        int oy = AutoScrollPosition.Y;
        int first = Math.Max(0, (-oy - gap) / (ph + gap));
        int last = Math.Min(n - 1, (-oy + ClientSize.Height) / (ph + gap));

        using var shadow = new SolidBrush(Color.FromArgb(40, 0, 0, 0));
        for (int i = first; i <= last; i++)
        {
            var r = new Rectangle(x, gap + i * (ph + gap) + oy, pw, ph);
            if (!r.IntersectsWith(e.ClipRectangle)) continue;
            g.FillRectangle(shadow, r.X + 2, r.Y + 3, r.Width, r.Height);
            g.FillRectangle(Brushes.White, r);
            var mf = GetPage(i);
            if (mf != null) g.DrawImage(mf, r);
        }
    }

    // ───────────────────────── Fare / klavye ─────────────────────────

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if ((ModifierKeys & Keys.Control) != 0)
        {
            CtrlWheel?.Invoke(e.Delta);
            if (e is HandledMouseEventArgs h) h.Handled = true;
            return;
        }
        base.OnMouseWheel(e);
        ReportPage();
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        Focus();
        base.OnMouseDown(e);
    }

    protected override bool IsInputKey(Keys k) => k is Keys.Up or Keys.Down or Keys.Left or Keys.Right || base.IsInputKey(k);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        int line = (int)(60 * DeviceDpi / 96.0);
        int y = -AutoScrollPosition.Y;
        switch (e.KeyCode)
        {
            case Keys.Down: y += line; break;
            case Keys.Up: y -= line; break;
            case Keys.PageDown: case Keys.Space: y += ClientSize.Height - line; break;
            case Keys.PageUp: y -= ClientSize.Height - line; break;
            case Keys.Home: y = 0; break;
            case Keys.End: y = AutoScrollMinSize.Height; break;
            default: base.OnKeyDown(e); return;
        }
        AutoScrollPosition = new Point(-AutoScrollPosition.X, Math.Max(0, y));
        ReportPage();
        Invalidate();
        e.Handled = true;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) ClearCache();
        base.Dispose(disposing);
    }
}

static class PageNumber
{
    public static void Draw(Graphics g, RectangleF r, int page, int total, float fontSize, GraphicsUnit unit)
    {
        using var f = new Font("Times New Roman", fontSize, unit);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Far };
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.DrawString($"{page} / {total}", f, Brushes.Black, r, sf);
    }
}
