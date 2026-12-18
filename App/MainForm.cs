using System.Diagnostics;
using System.Drawing.Imaging;
using AlpEcosystem.Shared;

namespace AlpUDF;

/// <summary>Akis gorunumu: Ctrl+tekerlek ile yakinlastirma icin RichTextBox'in kendi davranisini devralir.</summary>
sealed class FlowBox : RichTextBox
{
    const int WM_MOUSEWHEEL = 0x020A;
    public event Action<int>? CtrlWheel;

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_MOUSEWHEEL && (ModifierKeys & Keys.Control) != 0)
        {
            CtrlWheel?.Invoke((short)(((long)m.WParam) >> 16));
            return;
        }
        base.WndProc(ref m);
    }
}

sealed class MainForm : Form
{
    static readonly Color BarColor = Color.FromArgb(246, 247, 249);
    static readonly Color LineColor = Color.FromArgb(224, 226, 230);
    static readonly Color Accent = Color.FromArgb(37, 99, 235);

    readonly Settings _cfg;
    readonly ToolTip _tips = new() { InitialDelay = 400 };
    readonly Panel _top, _status, _content;
    readonly FlowBox _rtb;
    readonly RichTextBox _bodyBox, _headBox, _footBox;   // gizli: sayfalama/yazdirma kaynaklari
    DocBoxes? _boxes;
    List<Signer>? _signers;
    readonly PageView _pages;
    readonly Panel _welcome;
    readonly ToolButton _bPrev, _bNext, _bPage, _bFlow, _bZoomOut, _bZoomIn, _bFit, _bPrint, _bPdf, _bMore;
    readonly Label _zoomLbl, _statusLeft, _statusRight;
    readonly LinkLabel _assocLink, _signLink;
    readonly TextBox _find;

    readonly Task<UdfDocument>? _load;
    readonly string? _shot, _pdfOut;
    readonly List<string> _log = new();

    string? _path;
    UdfDocument? _doc;
    float _zoom;
    bool _pageMode;
    int _seq;
    ContextMenuStrip? _moreMenu;

    bool Headless => _shot != null || _pdfOut != null;

    public MainForm(string? path, Task<UdfDocument>? load, string? shot, string? pdfOut, float zoom, string? view)
    {
        _path = path; _load = load; _shot = shot; _pdfOut = pdfOut;
        _cfg = Headless ? new Settings() : Settings.Load();
        _zoom = zoom > 0 ? zoom : _cfg.Zoom;
        _pageMode = view switch { "page" => true, "flow" => false, _ => _cfg.PageMode };

        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = AppInfo.Name;
        Font = SystemFonts.MessageBoxFont ?? Font;
        ClientSize = new Size(1000, 900);
        MinimumSize = new Size(640, 400);
        BackColor = BarColor;
        AllowDrop = true;
        KeyPreview = true;
        try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!); } catch { }

        if (Headless)
        {   // Test/disa aktarma modu: ekranda gorunmez, odak calmaz.
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Location = new Point(-20000, 0);
        }
        else if (_cfg.Bounds.Width > 300 && SystemInformation.VirtualScreen.IntersectsWith(_cfg.Bounds))
        {
            StartPosition = FormStartPosition.Manual;
            Bounds = _cfg.Bounds;
            if (_cfg.Maximized) WindowState = FormWindowState.Maximized;
        }
        else StartPosition = FormStartPosition.CenterScreen;

        // ── Ust arac cubugu ──
        _top = new Panel { Dock = DockStyle.Top, Width = 1000, Height = 44, BackColor = BarColor };
        _top.Paint += (_, e) => { using var p = new Pen(LineColor); e.Graphics.DrawLine(p, 0, _top.Height - 1, _top.Width, _top.Height - 1); };
        int x = 8;
        ToolButton Add(string glyph, string text, string tip, Action act, int gapAfter = 2)
        {
            var b = new ToolButton(glyph, text, tip, _tips) { Left = x, Top = 6 };
            b.Click += (_, _) => act();
            _top.Controls.Add(b);
            x += b.Width + gapAfter;
            return b;
        }
        void Sep()
        {
            x += 6;
            _top.Controls.Add(new Panel { Left = x, Top = 12, Width = 1, Height = 20, BackColor = LineColor });
            x += 7;
        }

        Add("", "Aç", "Dosya aç (Ctrl+O)", BrowseOpen);
        Sep();
        _bPrev = Add("", "", "Klasördeki önceki UDF (Alt+←)", () => Step(-1));
        _bNext = Add("", "", "Klasördeki sonraki UDF (Alt+→)", () => Step(1));
        Sep();
        _bPage = Add("", "Sayfa", "Sayfa görünümü", () => SetView(true));
        _bFlow = Add("", "Akış", "Akış görünümü: metin seçme ve kopyalama", () => SetView(false));
        Sep();
        _bZoomOut = Add("", "", "Uzaklaştır (Ctrl+−)", () => SetZoom(_zoom / 1.15f), 0);
        _zoomLbl = new Label { Left = x, Top = 6, Width = 50, Height = 32, TextAlign = ContentAlignment.MiddleCenter, Text = "100%", Cursor = Cursors.Hand };
        _zoomLbl.Click += (_, _) => SetZoom(1f);
        _tips.SetToolTip(_zoomLbl, "Gerçek boyut (Ctrl+0)");
        _top.Controls.Add(_zoomLbl);
        x += 50;
        _bZoomIn = Add("", "", "Yakınlaştır (Ctrl++)", () => SetZoom(_zoom * 1.15f));
        _bFit = Add("", "", "Sayfa genişliğine sığdır", FitWidth);
        Sep();
        _bPrint = Add("", "Yazdır", "Yazdır (Ctrl+P)", PrintDoc);
        _bPdf = Add("", "PDF", "PDF olarak kaydet (Ctrl+S)", SavePdf);

        _bMore = new ToolButton("", "", "Diğer", _tips) { Top = 6, Anchor = AnchorStyles.Top | AnchorStyles.Right };
        _bMore.Left = 1000 - _bMore.Width - 8;
        _bMore.Click += (_, _) => ShowMore();
        _top.Controls.Add(_bMore);

        _find = new TextBox
        {
            Width = 190, Top = 11, Anchor = AnchorStyles.Top | AnchorStyles.Right,
            PlaceholderText = "Belgede ara (Ctrl+F)", BorderStyle = BorderStyle.FixedSingle,
        };
        _find.Left = _bMore.Left - _find.Width - 8;
        _find.KeyDown += FindKeyDown;
        _top.Controls.Add(_find);

        // ── Alt durum cubugu ──
        _status = new Panel { Dock = DockStyle.Bottom, Height = 26, BackColor = BarColor };
        _status.Paint += (_, e) => { using var p = new Pen(LineColor); e.Graphics.DrawLine(p, 0, 0, _status.Width, 0); };
        _statusLeft = new Label { Left = 10, Top = 5, Height = 18, Width = 520, AutoEllipsis = true, ForeColor = Color.FromArgb(80, 80, 90) };
        _statusRight = new Label { Width = 80, Top = 5, Height = 18, TextAlign = ContentAlignment.TopRight, ForeColor = Color.FromArgb(140, 140, 150), Text = "v" + AppInfo.Version };
        _assocLink = new LinkLabel
        {
            AutoSize = true, Top = 5, Visible = false, LinkColor = Accent, LinkBehavior = LinkBehavior.HoverUnderline,
            Text = "UDF dosyalarını çift tıkla açmak için varsayılan yap",
        };
        _assocLink.LinkClicked += (_, _) => MakeDefault();
        _signLink = new LinkLabel
        {
            AutoSize = true, Top = 5, Visible = false, LinkColor = Color.FromArgb(21, 128, 61), LinkBehavior = LinkBehavior.HoverUnderline,
        };
        _signLink.LinkClicked += (_, _) => ShowSignatures();
        _status.Controls.AddRange(new Control[] { _statusLeft, _statusRight, _assocLink, _signLink });
        _status.Resize += (_, _) => LayoutStatus();

        // ── Icerik ──
        _content = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(232, 233, 236) };
        _rtb = new FlowBox
        {
            Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, DetectUrls = false,
            HideSelection = false, WordWrap = true, ScrollBars = RichTextBoxScrollBars.Vertical, AllowDrop = true,
            Visible = false,
        };
        _rtb.BackColor = Color.White;
        _pages = new PageView { Dock = DockStyle.Fill, Visible = false, AllowDrop = true };
        RichTextBox Hidden() => new() { Visible = false, ReadOnly = true, BackColor = Color.White, BorderStyle = BorderStyle.None, DetectUrls = false, WordWrap = true };
        _bodyBox = Hidden(); _headBox = Hidden(); _footBox = Hidden();
        _welcome = BuildWelcome();
        _content.Controls.AddRange(new Control[] { _pages, _rtb, _welcome, _bodyBox, _headBox, _footBox });

        Controls.Add(_content);
        Controls.Add(_status);
        Controls.Add(_top);
        ResumeLayout(false);

        _rtb.CtrlWheel += d => SetZoom(d > 0 ? _zoom * 1.1f : _zoom / 1.1f);
        _pages.CtrlWheel += d => SetZoom(d > 0 ? _zoom * 1.1f : _zoom / 1.1f);
        _pages.PageChanged += (_, _) => UpdateStatus();
        _rtb.SizeChanged += (_, _) => ApplyFlowLayout();
        _welcome.Resize += (_, _) => CenterWelcome();
        foreach (Control c in new Control[] { this, _rtb, _pages, _welcome })
        {
            c.DragEnter += OnDragEnter;
            c.DragDrop += OnDragDrop;
        }
        UpdateButtons();
    }

    protected override bool ShowWithoutActivation => Headless;

    void T(string what) => _log.Add($"{what}: {(DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds:F0} ms");

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        try
        {
            Update();
            T("pencere gorundu");
            if (_load != null) Apply(await _load, _path!);
            else ShowWelcome();
            T("belge yuklendi");

            if (_pdfOut != null)
            {
                try
                {
                    EnsurePaged();
                    Printing.ExportPdf(_boxes!, DocTitle, _pdfOut, _pages.PageCount);
                    T("pdf yazildi");
                }
                catch (Exception ex) { T("pdf hatasi: " + ex.Message); }
                File.WriteAllLines(_pdfOut + ".txt", _log);
                Close();
                return;
            }
            if (_shot != null)
            {
                await Task.Delay(250);
                T($"sayfa sayisi {_pages.PageCount}");
                SaveShot();
                Close();
                return;
            }

            if (_pageMode && _doc != null) _pages.Focus(); else _rtb.Focus();
            Ecosystem.Start(this);
            if (!AppInfo.IsDevBuild)
            {
                bool isDefault = await Task.Run(() => { try { return FileAssoc.IsDefault(); } catch { return true; } });
                if (!isDefault) { _assocLink.Visible = true; LayoutStatus(); }
            }
        }
        catch (Exception ex)
        {
            AlpLogger.Error("UI", "Açılış", ex);
            _statusLeft.Text = "Hata: " + ex.Message;
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!Headless)
        {
            _cfg.PageMode = _pageMode;
            _cfg.Zoom = _zoom;
            _cfg.Maximized = WindowState == FormWindowState.Maximized;
            _cfg.Bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            _cfg.Save();
        }
        base.OnFormClosing(e);
    }

    void LayoutStatus()
    {
        int pad = (int)(10 * DeviceDpi / 96.0);
        _statusRight.Left = _status.ClientSize.Width - _statusRight.Width - pad;
        int x = _statusRight.Left;
        if (_signLink.Visible) { _signLink.Left = x - _signLink.Width - pad; x = _signLink.Left; }
        if (_assocLink.Visible) { _assocLink.Left = x - _assocLink.Width - pad; x = _assocLink.Left; }
        int right = x;
        _statusLeft.Width = Math.Max(80, right - _statusLeft.Left - pad);
    }

    // ───────────────────────── Karsilama ekrani ─────────────────────────

    Panel BuildWelcome()
    {
        var p = new Panel { Dock = DockStyle.Fill, BackColor = BarColor, Visible = false };
        var box = new Panel { Width = 460, Height = 430, Name = "box" };
        var title = new Label
        {
            Text = AppInfo.Name, Font = new Font("Segoe UI Semibold", 24f), AutoSize = false, Width = 460, Height = 54,
            TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.FromArgb(30, 41, 59),
        };
        var sub = new Label
        {
            Text = "UYAP UDF belgelerini hızlıca görüntüleyin, yazdırın, PDF'e aktarın.", AutoSize = false,
            Width = 460, Height = 24, Top = 56, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.FromArgb(100, 110, 125),
        };
        var open = new Button
        {
            Text = "UDF Dosyası Aç", Width = 220, Height = 44, Top = 100, Left = 120, FlatStyle = FlatStyle.Flat,
            BackColor = Accent, ForeColor = Color.White, Font = new Font("Segoe UI Semibold", 11f), Cursor = Cursors.Hand,
        };
        open.FlatAppearance.BorderSize = 0;
        open.Click += (_, _) => BrowseOpen();
        var hint = new Label
        {
            Text = "veya dosyayı bu pencereye sürükleyip bırakın", AutoSize = false, Width = 460, Height = 22, Top = 150,
            TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.FromArgb(140, 145, 155),
        };
        var recentTitle = new Label
        {
            Text = "Son açılanlar", Name = "recentTitle", AutoSize = false, Width = 460, Height = 22, Top = 196,
            ForeColor = Color.FromArgb(70, 80, 95), Font = new Font("Segoe UI Semibold", 9.5f),
        };
        var list = new FlowLayoutPanel { Name = "recent", Top = 220, Width = 460, Height = 205, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
        box.Controls.AddRange(new Control[] { title, sub, open, hint, recentTitle, list });
        p.Controls.Add(box);
        return p;
    }

    void ShowWelcome()
    {
        _doc = null;
        _path = null;
        _pages.Clear();
        _pages.Visible = _rtb.Visible = false;
        var box = _welcome.Controls["box"]!;
        var list = (FlowLayoutPanel)box.Controls["recent"]!;
        list.Controls.Clear();
        foreach (var r in _cfg.Recent.Where(File.Exists).Take(8))
        {
            var l = new LinkLabel
            {
                Text = Path.GetFileName(r), AutoSize = false, Width = 440, Height = 24, AutoEllipsis = true,
                LinkColor = Accent, LinkBehavior = LinkBehavior.HoverUnderline, Tag = r,
            };
            _tips.SetToolTip(l, r);
            l.LinkClicked += (s, e) => { _ = OpenAsync((string)((Control)s!).Tag!); };
            list.Controls.Add(l);
        }
        box.Controls["recentTitle"]!.Visible = list.Controls.Count > 0;
        _welcome.Visible = true;
        _welcome.BringToFront();
        CenterWelcome();
        Text = AppInfo.Name;
        UpdateStatus();
        UpdateButtons();
    }

    void CenterWelcome()
    {
        var box = _welcome.Controls["box"];
        if (box is null) return;
        box.Left = Math.Max(0, (_welcome.ClientSize.Width - box.Width) / 2);
        box.Top = Math.Max(10, (_welcome.ClientSize.Height - box.Height) / 2 - 20);
    }

    // ───────────────────────── Acma / gezinme ─────────────────────────

    void BrowseOpen()
    {
        using var dlg = new OpenFileDialog
        {
            Filter = "UDF belgeleri (*.udf)|*.udf|Tüm dosyalar (*.*)|*.*",
            Title = "UDF aç",
            InitialDirectory = _path != null ? Path.GetDirectoryName(_path) : null,
        };
        if (dlg.ShowDialog(this) == DialogResult.OK) _ = OpenAsync(dlg.FileName);
    }

    async Task OpenAsync(string path)
    {
        int seq = ++_seq;
        _statusLeft.Text = "Açılıyor…";
        var doc = await Task.Run(() => UdfReader.Load(path));
        if (seq != _seq) return;
        Apply(doc, path);
        if (_pageMode) _pages.Focus(); else _rtb.Focus();
    }

    void Step(int dir)
    {
        if (_path is null) return;
        try
        {
            var folder = Path.GetDirectoryName(_path);
            if (folder is null) return;
            var files = Directory.GetFiles(folder, "*.udf");
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            int i = Array.FindIndex(files, f => string.Equals(f, _path, StringComparison.OrdinalIgnoreCase));
            if (i < 0 || files.Length < 2) { _statusLeft.Text = "Bu klasörde başka UDF yok."; return; }
            _ = OpenAsync(files[(i + dir + files.Length) % files.Length]);
        }
        catch (Exception ex) { _statusLeft.Text = "Hata: " + ex.Message; }
    }

    void Apply(UdfDocument doc, string path)
    {
        _doc = doc;
        _path = path;
        _welcome.Visible = false;
        // Kenarliksiz tablolarda RichEdit'in ekranda cizdigi soluk izgara cizgilerini gizle.
        Native.SendMessage(_rtb.Handle, Native.EM_SETEDITSTYLE, (IntPtr)Native.SES_HIDEGRIDLINES, (IntPtr)Native.SES_HIDEGRIDLINES);
        try
        {
            _rtb.Rtf = doc.Rtf;
            _bodyBox.Rtf = doc.BodyRtf.Length > 0 ? doc.BodyRtf : doc.Rtf;
            if (doc.HeaderRtf != null) _headBox.Rtf = doc.HeaderRtf;
            if (doc.FooterRtf != null) _footBox.Rtf = doc.FooterRtf;
        }
        catch (Exception ex)
        {
            _rtb.Rtf = _bodyBox.Rtf = UdfReader.TextRtf("Belge görüntülenemedi", ex.Message, error: true);
            doc.HeaderRtf = doc.FooterRtf = null;
        }
        _ = _bodyBox.Handle; _ = _headBox.Handle; _ = _footBox.Handle;   // gizliyken de RichEdit penceresi gerekli
        _boxes = new DocBoxes
        {
            Body = _bodyBox, Doc = doc,
            Head = doc.HeaderRtf != null ? _headBox : null,
            Foot = doc.FooterRtf != null ? _footBox : null,
        };
        _pages.Clear();
        LoadSignatures(doc);
        if (doc.Error is null && !Headless) { _cfg.AddRecent(path); _cfg.Save(); }

        Text = Path.GetFileName(path) + " — " + AppInfo.Name;
        if (_pdfOut != null) return;   // PDF aktarimi icin gorunum gerekmez
        SetView(_pageMode && doc.Error is null, force: true);
        UpdateButtons();
    }

    void SetView(bool page, bool force = false)
    {
        if (_doc is null) { _pageMode = page; UpdateButtons(); return; }
        if (!force && page == _pageMode) return;
        _pageMode = page;

        int caret = _rtb.SelectionStart;
        if (page)
        {
            EnsurePaged();
            _pages.SetZoom(_zoom);
            _pages.Visible = true;
            _pages.BringToFront();
            _rtb.Visible = false;
            if (!force && caret > 0) _pages.GoToPage(_pages.PageOfChar(caret));
            _pages.Focus();
        }
        else
        {
            _rtb.Visible = true;
            _rtb.BringToFront();
            _pages.Visible = false;
            ApplyZoom();
            if (force) { _rtb.Select(0, 0); _rtb.ScrollToCaret(); }
            _rtb.Focus();
        }
        UpdateButtons();
        UpdateStatus();
    }

    void UpdateButtons()
    {
        bool has = _doc != null;
        _bPage.Checked = _pageMode;
        _bFlow.Checked = !_pageMode;
        foreach (var b in new[] { _bPrev, _bNext, _bPage, _bFlow, _bZoomOut, _bZoomIn, _bFit, _bPrint, _bPdf }) b.Enabled = has;
        _bPage.Invalidate(); _bFlow.Invalidate();
        _find.Enabled = has;
        _zoomLbl.Text = $"{Math.Round(_zoom * 100)}%";
    }

    void UpdateStatus()
    {
        if (_doc is null) { _statusLeft.Text = "Hazır"; return; }
        var parts = new List<string>();
        if (_pageMode && _pages.PageCount > 0)
        {
            double per = Math.Max(1.0, _pages.AutoScrollMinSize.Height / (double)_pages.PageCount);
            int cur = Math.Clamp((int)((-_pages.AutoScrollPosition.Y + _pages.ClientSize.Height / 3) / per), 0, _pages.PageCount - 1) + 1;
            parts.Add($"Sayfa {cur} / {_pages.PageCount}");
        }
        else parts.Add("Akış görünümü: metni seçip kopyalayabilirsiniz");
        if (_path != null) parts.Add(Path.GetFileName(_path));
        _statusLeft.Text = string.Join("   •   ", parts);
    }

    // ───────────────────────── Yakinlastirma ─────────────────────────

    void SetZoom(float z)
    {
        _zoom = Math.Clamp(z, 0.25f, 5f);
        ApplyZoom();
        UpdateButtons();
    }

    void ApplyZoom()
    {
        if (_doc is null) return;
        if (_pageMode) _pages.SetZoom(_zoom);
        else
        {
            _rtb.ZoomFactor = 1f;            // RichEdit ayni degeri bazen yok sayar; sifirlayip uygula
            if (Math.Abs(_zoom - 1f) > 0.001f) _rtb.ZoomFactor = _zoom;
            ApplyFlowLayout();
        }
        _zoomLbl.Text = $"{Math.Round(_zoom * 100)}%";
    }

    void FitWidth()
    {
        if (_doc is null) return;
        float z = _pageMode ? _pages.FitWidthZoom()
                            : (float)Math.Clamp((_rtb.ClientSize.Width - 24) / (_doc.PageWidthPt / 72.0 * DeviceDpi), 0.25, 5);
        SetZoom(z);
    }

    /// <summary>Akis gorunumunde metni sayfa genisliginde ortalar (EM_SETRECT).</summary>
    void ApplyFlowLayout()
    {
        if (!_rtb.IsHandleCreated || _doc is null) return;
        var cs = _rtb.ClientSize;
        if (cs.Width < 50 || cs.Height < 50) return;
        double pxPerPt = DeviceDpi / 72.0 * _zoom;
        double pageW = _doc.PageWidthPt * pxPerPt;
        int min = (int)(14 * DeviceDpi / 96.0 * _zoom);
        int side = Math.Max(min, (int)((cs.Width - pageW) / 2 + _doc.MarginL * pxPerPt));
        int top = (int)(Math.Min(_doc.MarginT, 36) * pxPerPt);
        var rc = new Native.RECT { Left = side, Top = top, Right = Math.Max(side + 50, cs.Width - side), Bottom = cs.Height };
        Native.SendMessage(_rtb.Handle, Native.EM_SETRECT, IntPtr.Zero, ref rc);
    }

    // ───────────────────────── Yazdir / PDF ─────────────────────────

    string DocTitle => _path != null ? Path.GetFileNameWithoutExtension(_path) : "Belge";

    void PrintDoc()
    {
        if (_doc is null) return;
        try
        {
            EnsurePaged();
            using var pd = Printing.CreateDocument(_boxes!, DocTitle, _pages.PageCount);
            int max = _pages.PageCount > 0 ? _pages.PageCount : 9999;
            pd.PrinterSettings.MinimumPage = 1;
            pd.PrinterSettings.MaximumPage = max;
            pd.PrinterSettings.FromPage = 1;
            pd.PrinterSettings.ToPage = max;
            using var dlg = new PrintDialog { Document = pd, UseEXDialog = true, AllowSomePages = true };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            UseWaitCursor = true;
            _statusLeft.Text = "Yazdırılıyor…";
            pd.Print();
            _statusLeft.Text = "Yazıcıya gönderildi.";
        }
        catch (Exception ex)
        {
            AlpLogger.Error("PRINT", "Yazdırma", ex);
            MessageBox.Show(this, "Yazdırılamadı:\n" + ex.Message, AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { UseWaitCursor = false; }
    }

    void SavePdf()
    {
        if (_doc is null) return;
        using var dlg = new SaveFileDialog
        {
            Filter = "PDF belgesi (*.pdf)|*.pdf", FileName = DocTitle + ".pdf", Title = "PDF olarak kaydet",
            InitialDirectory = _path != null ? Path.GetDirectoryName(_path) : null, OverwritePrompt = true,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            UseWaitCursor = true;
            _statusLeft.Text = "PDF oluşturuluyor…";
            _status.Update();
            EnsurePaged();
            Printing.ExportPdf(_boxes!, DocTitle, dlg.FileName, _pages.PageCount);
            _statusLeft.Text = "PDF kaydedildi: " + dlg.FileName;
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{dlg.FileName}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AlpLogger.Error("PDF", "PDF aktarma", ex);
            MessageBox.Show(this, "PDF oluşturulamadı:\n" + ex.Message, AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            UpdateStatus();
        }
        finally { UseWaitCursor = false; }
    }

    // ───────────────────────── Diger menusu ─────────────────────────

    void ShowMore()
    {
        if (_moreMenu is null)
        {
            _moreMenu = new ContextMenuStrip { ShowImageMargin = false };
            _moreMenu.Items.Add("Tüm metni kopyala", null, (_, _) => CopyAll());
            _moreMenu.Items.Add("Dosyanın klasörünü aç", null, (_, _) =>
            {
                if (_path != null) Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{_path}\"") { UseShellExecute = true });
            });
            _moreMenu.Items.Add("e-İmza ve doğrulama bilgisi", null, (_, _) => ShowSignatures());
            _moreMenu.Items.Add(new ToolStripSeparator());
            _moreMenu.Items.Add("Varsayılan UDF uygulaması yap", null, (_, _) => MakeDefault());
            _moreMenu.Items.Add("Güncellemeleri denetle", null, async (_, _) =>
            {
                _statusLeft.Text = "Güncelleme denetleniyor…";
                string msg = await Ecosystem.CheckNowAsync();
                UpdateStatus();
                MessageBox.Show(this, msg, AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
            });
            _moreMenu.Items.Add(new ToolStripSeparator());
            _moreMenu.Items.Add($"{AppInfo.Name} v{AppInfo.Version} hakkında", null, (_, _) =>
                MessageBox.Show(this,
                    $"{AppInfo.Name} v{AppInfo.Version}\nHızlı UDF (UYAP Doküman Formatı) görüntüleyici.\n\n" +
                    "Kısayollar:\nCtrl+O aç   •   Ctrl+P yazdır   •   Ctrl+S PDF\nCtrl+F ara (Enter sonraki, Shift+Enter önceki)\n" +
                    "Ctrl+tekerlek veya Ctrl + / − / 0 yakınlaştırma\nAlt+← / → klasördeki önceki/sonraki UDF\n\nAlphan Kılıçaslan • AlpTogether",
                    AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Information));
        }
        _moreMenu.Items[0].Enabled = _moreMenu.Items[1].Enabled = _doc != null;
        _moreMenu.Items[2].Enabled = _doc is { } d && (d.SignatureData != null || d.VerifyCode != null);
        _moreMenu.Show(_bMore, new Point(_bMore.Width, _bMore.Height), ToolStripDropDownDirection.BelowLeft);
    }

    void EnsurePaged()
    {
        if (_boxes != null && _pages.PageCount == 0) _pages.SetDocument(_boxes);
    }

    // ───────────────────────── e-Imza ─────────────────────────

    async void LoadSignatures(UdfDocument doc)
    {
        _signers = null;
        _signLink.Visible = false;
        if (doc.SignatureData is null && doc.VerifyCode is null) { LayoutStatus(); return; }
        List<Signer>? list = null;
        if (doc.SignatureData != null)
        {
            try { list = await Task.Run(() => SignatureInfo.Parse(doc.SignatureData)); }
            catch (Exception ex) { AlpLogger.Warn("SIGN", ex.Message); }
        }
        if (!ReferenceEquals(doc, _doc)) return;
        _signers = list;
        _signLink.Text = list is { Count: > 0 }
            ? "e-İmza: " + string.Join(", ", list.Select(x => x.Name))
            : doc.Signed ? "e-İmza (okunamadı)" : "Doğrulama kodu: " + doc.VerifyCode;
        _signLink.Visible = true;
        LayoutStatus();
    }

    void ShowSignatures()
    {
        if (_doc is null) return;
        var sb = new System.Text.StringBuilder();
        if (_signers is { Count: > 0 })
        {
            sb.AppendLine(_signers.Count == 1 ? "Belge 1 kişi tarafından e-imzalanmış:" : $"Belge {_signers.Count} kişi tarafından e-imzalanmış:");
            sb.AppendLine();
            foreach (var x in _signers)
            {
                sb.AppendLine("• " + x.Name);
                if (x.SignedAt is { } t) sb.AppendLine($"    İmza zamanı: {t:dd.MM.yyyy HH:mm}");
                sb.AppendLine("    Sertifika: " + x.Issuer);
                sb.AppendLine($"    Geçerlilik: {x.ValidFrom:dd.MM.yyyy} – {x.ValidTo:dd.MM.yyyy}" +
                              (x.SignedAt is { } st && (st < x.ValidFrom || st > x.ValidTo) ? "  (imza tarihinde geçersiz!)" : ""));
                sb.AppendLine();
            }
        }
        else if (_doc.Signed) sb.AppendLine("Belgede imza dosyası var ancak okunamadı.\r\n");
        else sb.AppendLine("Belgede e-imza dosyası yok.\r\n");

        if (_doc.VerifyCode != null)
        {
            sb.AppendLine("UYAP doğrulama kodu: " + _doc.VerifyCode);
            sb.AppendLine();
        }
        sb.Append("Not: Bu bilgiler imza dosyasından okunur. Belgenin değiştirilmediğini kesin olarak doğrulamak için " +
                  "doğrulama kodunu UYAP Vatandaş Portalı'ndaki evrak doğrulama ekranında kullanın.");

        using var f = new Form
        {
            Text = "e-İmza ve Doğrulama — " + AppInfo.Name, StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(520, 380), MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false,
            FormBorderStyle = FormBorderStyle.FixedDialog, Font = Font, AutoScaleMode = AutoScaleMode.Dpi, AutoScaleDimensions = new SizeF(96F, 96F),
        };
        var box = new TextBox
        {
            Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Text = sb.ToString(),
            Left = 12, Top = 12, Width = 496, Height = 310, BackColor = Color.White, BorderStyle = BorderStyle.FixedSingle,
        };
        var ok = new Button { Text = "Kapat", Width = 90, Height = 30, Left = 418, Top = 336, DialogResult = DialogResult.OK };
        f.Controls.AddRange(new Control[] { box, ok });
        if (_doc.VerifyCode != null)
        {
            var copy = new Button { Text = "Doğrulama kodunu kopyala", Width = 190, Height = 30, Left = 12, Top = 336 };
            string code = _doc.VerifyCode;
            copy.Click += (_, _) => { try { Clipboard.SetText(code); copy.Text = "Kopyalandı ✓"; } catch { } };
            f.Controls.Add(copy);
        }
        f.AcceptButton = ok;
        f.ShowDialog(this);
    }

    void CopyAll()
    {
        if (_doc is null) return;
        try
        {
            var data = new DataObject();
            data.SetData(DataFormats.Rtf, _doc.Rtf);
            data.SetData(DataFormats.UnicodeText, _rtb.Text);
            Clipboard.SetDataObject(data, true);
            _statusLeft.Text = "Tüm metin panoya kopyalandı.";
        }
        catch (Exception ex) { _statusLeft.Text = "Kopyalanamadı: " + ex.Message; }
    }

    void MakeDefault()
    {
        try
        {
            FileAssoc.MakeDefault(this, _path);
            _assocLink.Visible = !FileAssoc.IsDefault();
            LayoutStatus();
            if (!_assocLink.Visible) _statusLeft.Text = "AlpUDF artık varsayılan UDF uygulaması.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Varsayılan uygulama ayarlanamadı:\n" + ex.Message, AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    // ───────────────────────── Arama ─────────────────────────

    void FindKeyDown(object? s, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter) { FindNext(e.Shift); e.SuppressKeyPress = true; }
        else if (e.KeyCode == Keys.Escape)
        {
            _find.Text = "";
            if (_pageMode) _pages.Focus(); else _rtb.Focus();
            e.SuppressKeyPress = true;
        }
    }

    void FindNext(bool backwards)
    {
        var q = _find.Text;
        if (string.IsNullOrEmpty(q) || _doc is null) return;
        if (_pageMode) SetView(false);   // vurgulama ve secim akis gorunumunde
        int idx;
        if (backwards)
        {
            idx = _rtb.SelectionStart > 0 ? _rtb.Find(q, 0, _rtb.SelectionStart, RichTextBoxFinds.Reverse) : -1;
            if (idx < 0) idx = _rtb.Find(q, RichTextBoxFinds.Reverse);
        }
        else
        {
            int from = _rtb.SelectionStart + _rtb.SelectionLength;
            idx = from < _rtb.TextLength ? _rtb.Find(q, from, RichTextBoxFinds.None) : -1;
            if (idx < 0) idx = _rtb.Find(q, 0, RichTextBoxFinds.None);
        }
        if (idx >= 0) { _rtb.ScrollToCaret(); _statusLeft.Text = $"Bulundu: \"{q}\"   (Enter: sonraki, Shift+Enter: önceki, Esc: temizle)"; }
        else _statusLeft.Text = $"Bulunamadı: \"{q}\"";
        _find.Focus();
    }

    // ───────────────────────── Surukle-birak / kisayollar ─────────────────────────

    static void OnDragEnter(object? s, DragEventArgs e)
        => e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Copy : DragDropEffects.None;

    void OnDragDrop(object? s, DragEventArgs e)
    {
        if (e.Data?.GetData(DataFormats.FileDrop) is string[] f && f.Length > 0) _ = OpenAsync(f[0]);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Control | Keys.O: BrowseOpen(); return true;
            case Keys.Control | Keys.P: PrintDoc(); return true;
            case Keys.Control | Keys.S: SavePdf(); return true;
            case Keys.Control | Keys.F: if (_doc != null) { _find.Focus(); _find.SelectAll(); } return true;
            case Keys.F3: FindNext(false); return true;
            case Keys.Shift | Keys.F3: FindNext(true); return true;
            case Keys.Alt | Keys.Left: Step(-1); return true;
            case Keys.Alt | Keys.Right: Step(1); return true;
            case Keys.Control | Keys.Oemplus:
            case Keys.Control | Keys.Add: SetZoom(_zoom * 1.1f); return true;
            case Keys.Control | Keys.OemMinus:
            case Keys.Control | Keys.Subtract: SetZoom(_zoom / 1.1f); return true;
            case Keys.Control | Keys.D0:
            case Keys.Control | Keys.NumPad0: SetZoom(1f); return true;
            case Keys.Control | Keys.C when _pageMode && _doc != null && !_find.Focused: CopyAll(); return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // ───────────────────────── Test: gorunmeyen pencereden PNG ─────────────────────────

    void SaveShot()
    {
        using var bmp = new Bitmap(Width, Height);
        using (var g = Graphics.FromImage(bmp))
        {
            IntPtr hdc = g.GetHdc();
            try { Native.PrintWindow(Handle, hdc, 2); }
            finally { g.ReleaseHdc(hdc); }
        }
        bmp.Save(_shot!, ImageFormat.Png);
        File.WriteAllLines(_shot + ".txt", _log);
    }
}
