using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Screwdriver.Services;
using Screwdriver.ViewModels;

namespace Screwdriver
{
    public partial class MainWindow : Window
    {
        private readonly MainViewModel _model;

        public MainWindow(Settings settings, bool scan)
        {
            _model = new MainViewModel(settings);
            InitializeComponent();
            DataContext = _model;
            SourceInitialized += (_, _) => PaintTitleBar();
            ThemeManager.Changed += PaintTitleBar;
            Loaded += async (_, _) => await Task.WhenAll(scan ? _model.ScanAsync() : Task.CompletedTask, _model.LoadBackupSummaryAsync());
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            base.OnClosing(e);
            if (!_model.IsInstalling && !_model.IsBackingUp) return;
            e.Cancel = true;
            MessageBox.Show(this, _model.IsBackingUp ? "Yedekleme sürüyor. Bitmesini bekleyin ya da önce İptal'e basın."
                : "Sürücü kurulumu sürüyor. Bittiğinde pencereyi kapatabilirsiniz.", Title, MessageBoxButton.OK, MessageBoxImage.Information);
        }

        /// <summary>Sonuç ekranı Enter ya da Esc ile kapanabilsin.</summary>
        private void FocusReportButton(object sender, DependencyPropertyChangedEventArgs e)
        {
            if ((bool)e.NewValue) Dispatcher.InvokeAsync(() => (ReportButton.IsVisible ? ReportButton : KeepButton).Focus(), DispatcherPriority.Input);
        }

        private void PaintTitleBar()
        {
            const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
            var on = ThemeManager.IsDark ? 1 : 0;
            DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref on, sizeof(int));
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    }
}
