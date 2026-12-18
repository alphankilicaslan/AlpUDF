namespace AlpUDF;

/// <summary>Hafif, kendisi cizilen arac cubugu dugmesi: Segoe Fluent/MDL2 simge + istege bagli yazi.</summary>
sealed class ToolButton : Control
{
    static Font? _iconFont;
    static readonly Color Hover = Color.FromArgb(225, 230, 238), Press = Color.FromArgb(205, 214, 228);
    static readonly Color Accent = Color.FromArgb(37, 99, 235);

    readonly string _glyph;
    bool _hover, _down;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Checked { get; set; }

    public static Font IconFont
    {
        get
        {
            if (_iconFont != null) return _iconFont;
            foreach (var name in new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" })
            {
                var f = new Font(name, 11f);
                if (f.Name == name) return _iconFont = f;
                f.Dispose();
            }
            return _iconFont = new Font("Segoe UI Symbol", 10f);
        }
    }

    public ToolButton(string glyph, string text, string tip, ToolTip tips)
    {
        _glyph = glyph;
        Text = text;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                 ControlStyles.SupportsTransparentBackColor, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        Cursor = Cursors.Hand;
        Height = 32;
        int w = 34;
        if (text.Length > 0) w += TextRenderer.MeasureText(text, SystemFonts.MessageBoxFont ?? Control.DefaultFont).Width + 4;
        Width = w;
        if (!string.IsNullOrEmpty(tip)) tips.SetToolTip(this, tip);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? BackColor);
        var r = new Rectangle(0, 0, Width - 1, Height - 1);
        if (Enabled && (_down || _hover || Checked))
        {
            using var b = new SolidBrush(_down ? Press : Hover);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var path = Rounded(r, 6);
            g.FillPath(b, path);
        }

        var fg = !Enabled ? Color.FromArgb(170, 170, 170) : Checked ? Accent : Color.FromArgb(40, 40, 46);
        float s = DeviceDpi / 96f;
        int iconW = (int)(30 * s);
        TextRenderer.DrawText(g, _glyph, IconFont, new Rectangle((int)(4 * s), 0, iconW - (int)(4 * s), Height), fg,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        if (Text.Length > 0)
            TextRenderer.DrawText(g, Text, Font, new Rectangle(iconW, 0, Width - iconW, Height), fg,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    static System.Drawing.Drawing2D.GraphicsPath Rounded(Rectangle r, int rad)
    {
        var p = new System.Drawing.Drawing2D.GraphicsPath();
        int d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
