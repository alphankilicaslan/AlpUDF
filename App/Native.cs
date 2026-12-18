using System.Runtime.InteropServices;

namespace AlpUDF;

static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct CHARRANGE { public int cpMin, cpMax; }

    [StructLayout(LayoutKind.Sequential)]
    public struct FORMATRANGE
    {
        public IntPtr hdc, hdcTarget;
        public RECT rc, rcPage;
        public CHARRANGE chrg;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct GETTEXTLENGTHEX { public uint flags, codepage; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct OPENASINFO
    {
        public string? pcszFile;
        public string? pcszClass;
        public int oaifInFlags;
    }

    public const int EM_SETRECT = 0x00B3;
    public const int EM_FORMATRANGE = 0x0439;
    public const int EM_GETTEXTLENGTHEX = 0x045F;
    public const int EM_SETEDITSTYLE = 0x04CC, SES_HIDEGRIDLINES = 0x00020000;
    public const int LOGPIXELSX = 88, LOGPIXELSY = 90;
    public const int PHYSICALWIDTH = 110, PHYSICALHEIGHT = 111, PHYSICALOFFSETX = 112, PHYSICALOFFSETY = 113;

    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, ref RECT r);
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, ref FORMATRANGE r);
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, int msg, ref GETTEXTLENGTHEX w, IntPtr l);
    [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
    [DllImport("gdi32.dll")] public static extern int GetDeviceCaps(IntPtr hdc, int index);
    [DllImport("shell32.dll")] public static extern void SHChangeNotify(int eventId, uint flags, IntPtr a, IntPtr b);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern int SHOpenWithDialog(IntPtr hwnd, ref OPENASINFO info);

    /// <summary>RichEdit metin uzunlugu (paragraf sonu = 1 karakter, EM_FORMATRANGE ile ayni sayim).</summary>
    public static int TextLength(IntPtr rtb)
    {
        var g = new GETTEXTLENGTHEX { flags = 0, codepage = 1200 };
        return (int)SendMessage(rtb, EM_GETTEXTLENGTHEX, ref g, IntPtr.Zero);
    }

    /// <summary>EM_FORMATRANGE: render=false ise sadece olcer. Sonraki sayfanin baslangic karakterini dondurur.</summary>
    public static int FormatRange(IntPtr rtb, IntPtr hdc, IntPtr target, RECT rcTw, RECT pageTw, int cpMin, int cpMax, bool render)
        => FormatRange(rtb, hdc, target, rcTw, pageTw, cpMin, cpMax, render, out _);

    /// <summary>usedBottom: RichEdit'in fiilen kullandigi alanin alt kenari (twip).</summary>
    public static int FormatRange(IntPtr rtb, IntPtr hdc, IntPtr target, RECT rcTw, RECT pageTw, int cpMin, int cpMax, bool render, out int usedBottom)
    {
        var fr = new FORMATRANGE
        {
            hdc = hdc, hdcTarget = target, rc = rcTw, rcPage = pageTw,
            chrg = new CHARRANGE { cpMin = cpMin, cpMax = cpMax },
        };
        int r = (int)SendMessage(rtb, EM_FORMATRANGE, render ? (IntPtr)1 : IntPtr.Zero, ref fr);
        usedBottom = fr.rc.Bottom;
        return r;
    }

    public static void FormatRangeDone(IntPtr rtb) => SendMessage(rtb, EM_FORMATRANGE, IntPtr.Zero, IntPtr.Zero);
}
