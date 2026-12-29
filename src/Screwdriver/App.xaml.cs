using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Screwdriver.Services;

namespace Screwdriver
{
    public partial class App : Application
    {
        /// <summary>Bildirimden açılınca, açılışta tarama kapalı olsa da bulunanlar listelensin.</summary>
        public const string ScanVerb = "--scan";

        protected override async void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            Migration.MoveUserData();
            var verb = e.Args.FirstOrDefault();

            if (verb == ElevatedWorker.InstallVerb || verb == ElevatedWorker.RollbackVerb || verb == ElevatedWorker.RestoreVerb || verb == ElevatedWorker.CleanVerb)
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                Shutdown(await Task.Run(() => ElevatedWorker.Run(e.Args)));
            }
            else if (verb == WeeklyCheck.Verb)
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                Shutdown(await WeeklyCheck.RunAsync());
            }
            else if (verb == "--report" && e.Args.Length > 1)
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                Shutdown(await WriteReportAsync(e.Args[1], e.Args.Contains("--no-wu")));
            }
            else
            {
                var settings = Settings.Load();
                ThemeManager.Apply(settings.Theme, settings.Accent);
                MainWindow = new MainWindow(settings, scan: settings.ScanOnStart || verb == ScanVerb);
                MainWindow.Show();
            }
        }

        private static async Task<int> WriteReportAsync(string path, bool skipWindowsUpdate)
        {
            try
            {
                using var service = new ScanService();
                var results = await service.ScanAsync(null, CancellationToken.None);
                var state = "atlandı";
                if (!skipWindowsUpdate)
                {
                    try { await service.ApplyWindowsUpdateAsync(results, CancellationToken.None); state = "denetlendi"; }
                    catch (Exception ex) { state = "denetlenemedi: " + ex.Message; }
                }
                File.WriteAllText(path, ScanReport.Create(results, state), Encoding.UTF8);
                return 0;
            }
            catch (Exception ex)
            {
                File.WriteAllText(path, "Tarama başarısız: " + ex, Encoding.UTF8);
                return 1;
            }
        }
    }
}
