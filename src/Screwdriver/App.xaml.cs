using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Screwdriver.Core;
using Screwdriver.Services;

namespace Screwdriver
{
    public partial class App : Application
    {
        /// <summary>Bildirimden açılınca, açılışta tarama kapalı olsa da bulunanlar listelensin.</summary>
        public const string ScanVerb = "--scan";
        /// <summary>Yönetici olarak açılan süreç, iletilerini arayüzün dilinde yazsın.</summary>
        public const string LanguageOption = "--lang=";

        protected override async void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            Migration.MoveUserData();
            var verb = e.Args.FirstOrDefault();
            var settings = Settings.Load();
            L.Use(e.Args.FirstOrDefault(a => a.StartsWith(LanguageOption, StringComparison.Ordinal))?.Substring(LanguageOption.Length) ?? settings.Language);

            if (ElevatedWorker.IsVerb(verb))
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                Shutdown(await Task.Run(() => ElevatedWorker.Run(e.Args)));
            }
            else if (verb == WeeklyCheck.Verb)
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                Shutdown(await WeeklyCheck.RunAsync());
            }
            else if (verb == AutoBackup.Verb)
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                Shutdown(await AutoBackup.RunAsync());
            }
            else if (verb == "--report" && e.Args.Length > 1)
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                Shutdown(await WriteReportAsync(e.Args[1], e.Args.Contains("--no-wu")));
            }
            else
            {
                ThemeManager.Apply(settings.Theme, settings.Accent);
                MainWindow = new MainWindow(settings, scan: settings.ScanOnStart || e.Args.Contains(ScanVerb));
                MainWindow.Show();
                ((MainWindow)MainWindow).AfterStart(updated: verb == AppUpdater.UpdatedVerb);
            }
        }

        /// <summary>Dil değişince pencereyi aynı yerde yeni dilde açar.</summary>
        public static void Reopen(Settings settings)
        {
            var old = (MainWindow)Current.MainWindow;
            L.Use(settings.Language);
            var window = new MainWindow(settings, scan: old.HasScanned)
            {
                WindowStartupLocation = WindowStartupLocation.Manual, Left = old.Left, Top = old.Top, Width = old.Width, Height = old.Height, WindowState = old.WindowState,
                ShowActivated = old.ShowActivated, ShowInTaskbar = old.ShowInTaskbar,
            };
            Current.MainWindow = window;
            window.ShowSettings();
            window.Show();
            old.Close();
        }

        private static async Task<int> WriteReportAsync(string path, bool skipWindowsUpdate)
        {
            try
            {
                using var service = new ScanService();
                var results = await service.ScanAsync(null, CancellationToken.None);
                await service.CompleteAsync(results, () => { }, CancellationToken.None);
                var state = L.T("atlandı");
                if (!skipWindowsUpdate)
                {
                    try { await service.ApplyWindowsUpdateAsync(results, CancellationToken.None); state = L.T("denetlendi"); }
                    catch (Exception ex) { state = L.T("denetlenemedi: ") + ex.Message; }
                }
                File.WriteAllText(path, ScanReport.Create(results, state), Encoding.UTF8);
                return 0;
            }
            catch (Exception ex)
            {
                File.WriteAllText(path, L.T("Tarama başarısız: ") + ex, Encoding.UTF8);
                return 1;
            }
        }
    }
}
