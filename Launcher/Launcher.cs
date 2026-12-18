using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace AlpUDF.Launcher
{
    /// <summary>
    /// AlpUDF baslaticisi. Sira:
    ///  1) Gomulu AlpUDF.App.exe'yi %LOCALAPPDATA%\AlpUDF\app\{surum}\ altina (gerekirse) cikarir.
    ///  2) .NET 9 Desktop Runtime makinede varsa dogrudan baslatir.
    ///  3) Yoksa resmi Microsoft paketlerini %LOCALAPPDATA%\AlpUDF\dotnet altina sessizce indirip
    ///     (yonetici izni / kurulum sihirbazi yok) DOTNET_ROOT ile baslatir.
    /// </summary>
    internal static class Program
    {
        const string RuntimeZip = "https://aka.ms/dotnet/9.0/dotnet-runtime-win-x64.zip";
        const string DesktopZip = "https://aka.ms/dotnet/9.0/windowsdesktop-runtime-win-x64.zip";

        [STAThread]
        static int Main(string[] args)
        {
            try
            {
                string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AlpUDF");
                var v = Assembly.GetExecutingAssembly().GetName().Version;
                string ver = $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";
                string appExe = Path.Combine(root, "app", ver, "AlpUDF.App.exe");

                EnsureApp(appExe);

                string dotnetRoot = null;
                bool forcePrivate = Environment.GetEnvironmentVariable("ALPUDF_TEST_PRIVATE_RUNTIME") == "1";
                if (forcePrivate || !HasGlobalRuntime())
                {
                    string priv = Path.Combine(root, "dotnet");
                    if (!HasRuntimeAt(priv) && !InstallPrivateRuntime(priv)) return 1;
                    dotnetRoot = priv;
                }

                var psi = new ProcessStartInfo(appExe, JoinArgs(args))
                {
                    UseShellExecute = false,
                    WorkingDirectory = Environment.CurrentDirectory,
                };
                psi.EnvironmentVariables["ALPUDF_LAUNCHER"] = Assembly.GetExecutingAssembly().Location;
                if (dotnetRoot != null)
                {
                    psi.EnvironmentVariables["DOTNET_ROOT"] = dotnetRoot;
                    psi.EnvironmentVariables["DOTNET_ROOT_X64"] = dotnetRoot;
                }
                Process.Start(psi);

                CleanupOldVersions(Path.Combine(root, "app"), ver);
                return 0;
            }
            catch (Exception ex)
            {
                MessageBox.Show("AlpUDF başlatılamadı:\n\n" + ex.Message, "AlpUDF", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        // ───────────── Gomulu uygulama ─────────────

        static void EnsureApp(string appExe)
        {
            using (var res = Assembly.GetExecutingAssembly().GetManifestResourceStream("AlpUDF.App.exe"))
            {
                if (res == null) throw new InvalidOperationException("Uygulama paketi bozuk (gömülü dosya yok).");
                var bytes = new byte[res.Length];
                int read = 0;
                while (read < bytes.Length) { int n = res.Read(bytes, read, bytes.Length - read); if (n <= 0) break; read += n; }
                string hash;
                using (var sha = System.Security.Cryptography.SHA256.Create()) hash = BitConverter.ToString(sha.ComputeHash(bytes));
                string marker = appExe + ".sha256";
                if (File.Exists(appExe) && File.Exists(marker) && File.ReadAllText(marker) == hash
                    && new FileInfo(appExe).Length == bytes.Length) return;

                Directory.CreateDirectory(Path.GetDirectoryName(appExe));
                string tmp = appExe + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllBytes(tmp, bytes);
                File.WriteAllText(marker, hash);
                try
                {
                    if (File.Exists(appExe)) File.Delete(appExe);
                    File.Move(tmp, appExe);
                }
                catch
                {
                    // Ayni anda baska bir kopya cikardiysa onunkini kullan.
                    try { File.Delete(tmp); } catch { }
                    if (!File.Exists(appExe)) throw;
                }
            }
        }

        static void CleanupOldVersions(string appRoot, string keep)
        {
            try
            {
                foreach (var d in Directory.GetDirectories(appRoot))
                    if (!string.Equals(Path.GetFileName(d), keep, StringComparison.OrdinalIgnoreCase))
                        try { Directory.Delete(d, true); } catch { /* calisan eski kopya kilitliyse sonra */ }
            }
            catch { }
        }

        // ───────────── .NET 9 Desktop Runtime ─────────────

        static bool HasGlobalRuntime()
        {
            if (HasRuntimeAt(Environment.GetEnvironmentVariable("DOTNET_ROOT_X64"))) return true;
            if (HasRuntimeAt(Environment.GetEnvironmentVariable("DOTNET_ROOT"))) return true;
            try
            {
                using (var k = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32)
                                          .OpenSubKey(@"SOFTWARE\dotnet\Setup\InstalledVersions\x64"))
                {
                    if (HasRuntimeAt(k?.GetValue("InstallLocation") as string)) return true;
                }
            }
            catch { }
            return HasRuntimeAt(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet"));
        }

        static bool HasRuntimeAt(string dotnetDir)
        {
            if (string.IsNullOrWhiteSpace(dotnetDir)) return false;
            return HasMajor9(Path.Combine(dotnetDir, "shared", "Microsoft.WindowsDesktop.App"))
                && HasMajor9(Path.Combine(dotnetDir, "shared", "Microsoft.NETCore.App"))
                && Directory.Exists(Path.Combine(dotnetDir, "host", "fxr"));
        }

        static bool HasMajor9(string dir)
        {
            try { return Directory.Exists(dir) && Directory.GetDirectories(dir, "9.*").Length > 0; }
            catch { return false; }
        }

        static bool InstallPrivateRuntime(string target)
        {
            using (var form = new SetupForm())
            {
                if (Environment.GetEnvironmentVariable("ALPUDF_TEST_PRIVATE_RUNTIME") == "1")
                {   // test: ekranda gosterme
                    form.ShowInTaskbar = false; form.StartPosition = FormStartPosition.Manual; form.Location = new Point(-20000, 0);
                }
                Exception error = null;
                form.Shown += (s, e) =>
                {
                    var t = new Thread(() =>
                    {
                        try { Download(target, form); }
                        catch (Exception ex) { error = ex; }
                        form.BeginInvoke((Action)form.Close);
                    }) { IsBackground = true };
                    t.Start();
                };
                Application.EnableVisualStyles();
                Application.Run(form);
                if (error != null)
                {
                    MessageBox.Show(
                        "AlpUDF ilk açılışta gerekli .NET bileşenlerini indiremedi.\n" +
                        "İnternet bağlantınızı kontrol edip tekrar deneyin.\n\nDetay: " + error.Message,
                        "AlpUDF", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }
                return HasRuntimeAt(target);
            }
        }

        static void Download(string target, SetupForm ui)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            string work = target + ".tmp-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            string tmpDir = Path.Combine(Path.GetTempPath(), "AlpUDF-setup");
            Directory.CreateDirectory(tmpDir);
            try
            {
                string[] urls = { RuntimeZip, DesktopZip };
                for (int i = 0; i < urls.Length; i++)
                {
                    string zip = Path.Combine(tmpDir, i == 0 ? "runtime.zip" : "desktop.zip");
                    int part = i;
                    using (var wc = new WebClient())
                    {
                        wc.Headers.Add("User-Agent", "AlpUDF-Launcher");
                        wc.DownloadProgressChanged += (s, e) => ui.SetProgress((part * 100 + e.ProgressPercentage) / 2);
                        var done = new ManualResetEventSlim();
                        Exception err = null;
                        wc.DownloadFileCompleted += (s, e) => { err = e.Error; done.Set(); };
                        wc.DownloadFileAsync(new Uri(urls[i]), zip);
                        done.Wait();
                        if (err != null) throw err;
                    }
                    ui.SetStatus("Bileşenler hazırlanıyor…");
                    ExtractOverwrite(zip, work);
                    try { File.Delete(zip); } catch { }
                }
                if (Directory.Exists(target)) Directory.Delete(target, true);
                Directory.Move(work, target);
            }
            finally
            {
                try { if (Directory.Exists(work)) Directory.Delete(work, true); } catch { }
            }
        }

        static void ExtractOverwrite(string zipPath, string dest)
        {
            string full = Path.GetFullPath(dest) + Path.DirectorySeparatorChar;
            using (var z = ZipFile.OpenRead(zipPath))
            {
                foreach (var e in z.Entries)
                {
                    string path = Path.GetFullPath(Path.Combine(dest, e.FullName));
                    if (!path.StartsWith(full, StringComparison.OrdinalIgnoreCase)) continue; // zip-slip korumasi
                    if (e.FullName.EndsWith("/")) { Directory.CreateDirectory(path); continue; }
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    e.ExtractToFile(path, true);
                }
            }
        }

        // ───────────── Arguman kacirma (Windows CommandLineToArgv kurallari) ─────────────

        static string JoinArgs(string[] args)
        {
            var sb = new StringBuilder();
            foreach (var a in args)
            {
                if (sb.Length > 0) sb.Append(' ');
                if (a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) { sb.Append(a); continue; }
                sb.Append('"');
                int bs = 0;
                foreach (char c in a)
                {
                    if (c == '\\') { bs++; continue; }
                    if (c == '"') { sb.Append('\\', bs * 2 + 1); sb.Append('"'); bs = 0; continue; }
                    sb.Append('\\', bs); bs = 0; sb.Append(c);
                }
                sb.Append('\\', bs * 2);
                sb.Append('"');
            }
            return sb.ToString();
        }
    }

    /// <summary>Yalnizca .NET yoksa, ilk acilista bir kez gorunen kucuk hazirlik penceresi.</summary>
    internal sealed class SetupForm : Form
    {
        readonly Label _label;
        readonly ProgressBar _bar;

        public SetupForm()
        {
            Text = "AlpUDF";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);
            ClientSize = new Size(380, 96);
            Font = SystemFonts.MessageBoxFont;
            try { Icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location); } catch { }
            _label = new Label { Left = 16, Top = 16, Width = 348, Height = 22, Text = "AlpUDF ilk kez hazırlanıyor (tek seferlik)…" };
            _bar = new ProgressBar { Left = 16, Top = 50, Width = 348, Height = 18, Maximum = 100 };
            Controls.Add(_label);
            Controls.Add(_bar);
        }

        public void SetProgress(int p)
        {
            if (!IsHandleCreated) return;
            BeginInvoke((Action)(() => _bar.Value = Math.Max(0, Math.Min(100, p))));
        }

        public void SetStatus(string s)
        {
            if (!IsHandleCreated) return;
            BeginInvoke((Action)(() => _label.Text = s));
        }
    }
}
