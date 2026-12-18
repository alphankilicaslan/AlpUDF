using System.Globalization;
using AlpEcosystem.Shared;

namespace AlpUDF;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        string? path = null, shot = null, pdf = null, view = null;
        float zoom = 0;
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            if (a == "--shot" && i + 1 < args.Length) shot = Path.GetFullPath(args[++i]);
            else if (a == "--pdf" && i + 1 < args.Length) pdf = Path.GetFullPath(args[++i]);
            else if (a == "--zoom" && i + 1 < args.Length) float.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out zoom);
            else if (a == "--view" && i + 1 < args.Length) view = args[++i];
            else if (path is null && !a.StartsWith("--", StringComparison.Ordinal)) path = Path.GetFullPath(a);
        }

        // Belge ayristirma, pencere hazirlanirken paralel baslar.
        Task<UdfDocument>? load = path is null ? null : Task.Run(() => UdfReader.Load(path));

        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
        {
            AlpLogger.Error("UI_CRASH", "ThreadException", e.Exception);
            MessageBox.Show($"{AppInfo.Name} beklenmeyen bir hatayla karşılaştı ancak kurtarıldı.\n\nDetay: {e.Exception.Message}",
                AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex) AlpLogger.Error("CRASH", "UnhandledException", ex);
        };

        Application.Run(new MainForm(path, load, shot, pdf, zoom, view));
    }
}
