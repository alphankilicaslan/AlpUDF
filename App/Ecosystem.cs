using AlpEcosystem.Shared;
using Microsoft.Win32;

namespace AlpUDF;

static class AppInfo
{
    public const string Id = "alpudf";
    public const string Name = "AlpUDF";
    public const string ProgId = "AlpUDF.Belge";
    public static readonly string Version = AlpUpdater.GetCurrentAppVersion();
    public static readonly string DataDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AlpUDF");

    /// <summary>
    /// Kullanicinin gordugu exe: baslatici (AlpUDF.exe) varsa onun yolu, yoksa bu surecin yolu.
    /// Guncelleme, kaldirma ve dosya iliskilendirmesi hep bu yolu hedefler.
    /// </summary>
    public static readonly string ExePath = ResolveExePath();

    static string ResolveExePath()
    {
        var l = Environment.GetEnvironmentVariable("ALPUDF_LAUNCHER");
        if (!string.IsNullOrWhiteSpace(l) && File.Exists(l)) return l;
        return Environment.ProcessPath ?? "";
    }

    /// <summary>Gelistirme ciktisindan (bin/publish/kaynak klasoru) calisiyorsa guncelleme/kaldirma/iliskilendirme yapilmaz.</summary>
    public static bool IsDevBuild
    {
        get
        {
            string p = ExePath.ToLowerInvariant();
            return p.Contains("\\bin\\") || p.Contains("\\publish\\") || p.Contains("\\desktop\\alpudf\\");
        }
    }
}

/// <summary>Kucuk, metin tabanli ayar dosyasi (%LOCALAPPDATA%\AlpUDF\settings.txt).</summary>
sealed class Settings
{
    public bool PageMode = true;
    public float Zoom = 1f;
    public Rectangle Bounds;
    public bool Maximized;
    public List<string> Recent = new();

    static string FilePath => Path.Combine(AppInfo.DataDir, "settings.txt");

    public static Settings Load()
    {
        var s = new Settings();
        try
        {
            if (!File.Exists(FilePath)) return s;
            foreach (var line in File.ReadAllLines(FilePath))
            {
                int i = line.IndexOf('=');
                if (i <= 0) continue;
                string k = line[..i], v = line[(i + 1)..];
                switch (k)
                {
                    case "page": s.PageMode = v == "1"; break;
                    case "zoom": if (float.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var z)) s.Zoom = Math.Clamp(z, 0.25f, 5f); break;
                    case "max": s.Maximized = v == "1"; break;
                    case "bounds":
                        var p = v.Split(',');
                        if (p.Length == 4 && int.TryParse(p[0], out var x) && int.TryParse(p[1], out var y) &&
                            int.TryParse(p[2], out var w) && int.TryParse(p[3], out var h))
                            s.Bounds = new Rectangle(x, y, w, h);
                        break;
                    case "recent": if (v.Length > 0 && s.Recent.Count < 12) s.Recent.Add(v); break;
                }
            }
        }
        catch { }
        return s;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppInfo.DataDir);
            var lines = new List<string>
            {
                "page=" + (PageMode ? "1" : "0"),
                "zoom=" + Zoom.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "max=" + (Maximized ? "1" : "0"),
                $"bounds={Bounds.X},{Bounds.Y},{Bounds.Width},{Bounds.Height}",
            };
            foreach (var r in Recent) lines.Add("recent=" + r);
            File.WriteAllLines(FilePath, lines);
        }
        catch { }
    }

    public void AddRecent(string path)
    {
        Recent.RemoveAll(r => string.Equals(r, path, StringComparison.OrdinalIgnoreCase));
        Recent.Insert(0, path);
        if (Recent.Count > 10) Recent.RemoveRange(10, Recent.Count - 10);
    }
}

/// <summary>.udf dosya iliskilendirmesi (yalnizca kullanici kapsami, HKCU; yonetici izni gerekmez).</summary>
static class FileAssoc
{
    const string Classes = @"Software\Classes\";

    public static bool IsDefault()
    {
        using var k = Registry.CurrentUser.OpenSubKey(Classes + ".udf");
        return string.Equals(k?.GetValue("") as string, AppInfo.ProgId, StringComparison.OrdinalIgnoreCase)
               && !HasOtherUserChoice();
    }

    static bool HasOtherUserChoice()
    {
        using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\.udf\UserChoice");
        var prog = k?.GetValue("ProgId") as string;
        return !string.IsNullOrEmpty(prog) && !prog.Equals(AppInfo.ProgId, StringComparison.OrdinalIgnoreCase)
               && !prog.Contains("AlpUDF", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// ProgID + "Birlikte ac" kaydini yazar. .udf icin baska bir varsayilan yoksa (veya zaten bizsek) varsayilan yapar.
    /// Yalnizca degisiklik varsa yazar; idempotenttir.
    /// </summary>
    public static void Register(bool forceDefault = false)
    {
        string exe = AppInfo.ExePath;
        if (string.IsNullOrEmpty(exe)) return;
        string cmd = $"\"{exe}\" \"%1\"";
        bool changed = false;

        changed |= Set(Classes + AppInfo.ProgId, "", "UDF Belgesi");
        changed |= Set(Classes + AppInfo.ProgId, "FriendlyTypeName", "UDF Belgesi");
        changed |= Set(Classes + AppInfo.ProgId + @"\DefaultIcon", "", $"\"{exe}\",0");
        changed |= Set(Classes + AppInfo.ProgId + @"\shell\open", "FriendlyAppName", AppInfo.Name);
        changed |= Set(Classes + AppInfo.ProgId + @"\shell\open\command", "", cmd);
        changed |= Set(Classes + @"Applications\AlpUDF.exe\shell\open\command", "", cmd);
        changed |= Set(Classes + @"Applications\AlpUDF.exe\SupportedTypes", ".udf", "");
        changed |= Set(Classes + @".udf\OpenWithProgids", AppInfo.ProgId, "");

        using (var ext = Registry.CurrentUser.CreateSubKey(Classes + ".udf"))
        {
            var cur = ext.GetValue("") as string;
            if (forceDefault || string.IsNullOrEmpty(cur))
            {
                if (!string.Equals(cur, AppInfo.ProgId, StringComparison.Ordinal))
                {
                    ext.SetValue("", AppInfo.ProgId);
                    changed = true;
                }
            }
        }

        if (changed) Native.SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); // SHCNE_ASSOCCHANGED
    }

    static bool Set(string key, string name, string value)
    {
        using var k = Registry.CurrentUser.CreateSubKey(key);
        if (k.GetValue(name) is string s && s == value) return false;
        k.SetValue(name, value);
        return true;
    }

    /// <summary>Windows'un "Her zaman bu uygulamayi kullan" secicisini acar (Windows 10/11 varsayilan uygulama korumasi nedeniyle tek guvenilir yol).</summary>
    public static void MakeDefault(IWin32Window owner, string? sampleFile)
    {
        Register(forceDefault: true);
        if (!HasOtherUserChoice()) return;

        string file = sampleFile ?? "";
        if (!File.Exists(file))
        {
            Directory.CreateDirectory(AppInfo.DataDir);
            file = Path.Combine(AppInfo.DataDir, "Ornek.udf");
            if (!File.Exists(file)) File.WriteAllBytes(file, Array.Empty<byte>());
        }
        var info = new Native.OPENASINFO { pcszFile = file, oaifInFlags = 0x1 | 0x2 }; // ALLOW_REGISTRATION | REGISTER_EXT
        Native.SHOpenWithDialog(owner.Handle, ref info);
    }
}

/// <summary>AlpTogether ekosistemi: log, katalogdan kaldirma, sessiz arka plan guncellemesi.</summary>
static class Ecosystem
{
    public static void Start(Form ui)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(1500).ConfigureAwait(false);   // acilis hizini etkilemesin
                AlpLogger.Init(AppInfo.Id);
                AlpUpdater.SelfExePathOverride = AppInfo.ExePath;
                if (AppInfo.IsDevBuild) return;

                try { FileAssoc.Register(); } catch (Exception ex) { AlpLogger.Warn("ASSOC", ex.Message); }

                var (retired, reason) = await AlpUpdater.CheckCatalogRetirementAsync(AppInfo.Id).ConfigureAwait(false);
                if (retired && AlpUpdater.TriggerSelfUninstall(AppInfo.Id))
                {
                    AlpLogger.Warn("CATALOG", "Uygulama katalogdan kaldırıldı: " + reason);
                    ui.BeginInvoke(() =>
                    {
                        MessageBox.Show(ui, $"{AppInfo.Name} AlpTogether kataloğundan kaldırıldı.\n\n{reason}", AppInfo.Name,
                            MessageBoxButtons.OK, MessageBoxIcon.Information);
                        Application.Exit();
                    });
                    return;
                }

                // Yeni surum varsa indirir + SHA-256 dogrular; uygulama kapaninca sessizce yerine koyar.
                await AlpUpdater.AutoUpdateInBackgroundAsync(AppInfo.Id, AppInfo.Version, restartImmediately: false).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                AlpLogger.Error("ECOSYSTEM", "Arka plan görevleri", ex);
            }
        });
    }

    /// <summary>Elle "Guncellemeleri denetle". Donus: kullaniciya gosterilecek mesaj.</summary>
    public static async Task<string> CheckNowAsync()
    {
        AlpUpdater.SelfExePathOverride = AppInfo.ExePath;
        var info = await AlpUpdater.CheckForUpdateAsync(AppInfo.Id, AppInfo.Version);
        if (info is null) return $"{AppInfo.Name} güncel (v{AppInfo.Version}).";
        if (AppInfo.IsDevBuild) return $"Yeni sürüm var: v{info.LatestVersion} (geliştirme kopyası, otomatik güncellenmez).";
        bool ok = await AlpUpdater.DownloadAndApplySelfUpdateAsync(info, restartAfterReplace: true);
        return ok ? $"v{info.LatestVersion} indirildi. Uygulama kapanınca güncellenip yeniden açılacak."
                  : "Güncelleme indirilemedi. İnternet bağlantınızı kontrol edin.";
    }
}
