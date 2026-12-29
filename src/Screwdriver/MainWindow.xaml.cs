using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Screwdriver.Services;
using Screwdriver.ViewModels;
using Screwdriver.Core;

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
            ThemeManager.Changed += _model.Preferences.RefreshSwatches;
            Closed += (_, _) => { ThemeManager.Changed -= PaintTitleBar; ThemeManager.Changed -= _model.Preferences.RefreshSwatches; _model.Stop(); };
            Loaded += async (_, _) => await Task.WhenAll(scan ? _model.ScanAsync() : Task.CompletedTask, _model.LoadBackupSummaryAsync());
        }

        public bool HasScanned => _model.HasScanned;

        public void ShowSettings() => SettingsTab.IsChecked = true;

        /// <summary>Yalnızca uygulama açılışında; dil değişince yinelenmez.</summary>
        public void AfterStart(bool updated) => _ = _model.AfterStartAsync(updated);

        private void HistorySeen(object sender, RoutedEventArgs e) => _model.MarkHistorySeen();

        protected override void OnPreviewKeyDown(System.Windows.Input.KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);
            if (_model.IsOverlayOpen) return;
            if (e.Key == System.Windows.Input.Key.F && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control)
            {
                DevicesTab.IsChecked = true;
                Dispatcher.InvokeAsync(() => { SearchBox.Focus(); SearchBox.SelectAll(); }, DispatcherPriority.Input);
                e.Handled = true;
            }
            else if (e.Key == System.Windows.Input.Key.Escape && SearchBox.IsKeyboardFocused)
            {
                _model.SearchQuery = "";
                e.Handled = true;
            }
        }

        private void FocusSheetButton(object sender, DependencyPropertyChangedEventArgs e)
        {
            if ((bool)e.NewValue) Dispatcher.InvokeAsync(() => (CloseSheetButton.IsVisible ? CloseSheetButton : LeaveSheetButton).Focus(), DispatcherPriority.Input);
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            base.OnClosing(e);
            if (!_model.IsInstalling && !_model.IsBackingUp) return;
            e.Cancel = true;
            MessageBox.Show(this, _model.IsBackingUp ? L.T("Yedek işlemi sürüyor. Bitmesini bekleyin ya da önce iptal edin.")
                : L.T("Sürücü kurulumu sürüyor. Bittiğinde pencereyi kapatabilirsiniz."), Title, MessageBoxButton.OK, MessageBoxImage.Information);
        }

        /// <summary>Sonuç ekranı Enter ya da Esc ile kapanabilsin.</summary>
        private void FocusReportButton(object sender, DependencyPropertyChangedEventArgs e)
        {
            if ((bool)e.NewValue) Dispatcher.InvokeAsync(() => (ReportButton.IsVisible ? ReportButton : KeepButton).Focus(), DispatcherPriority.Input);
        }

        private void PaintTitleBar()
        {
            const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20, DWMWA_CAPTION_COLOR = 35, DWMWA_TEXT_COLOR = 36;
            var on = ThemeManager.IsDark ? 1 : 0;
            var handle = new WindowInteropHelper(this).Handle;
            DwmSetWindowAttribute(handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref on, sizeof(int));
            // Başlık çubuğu temayla aynı renkte olur; Windows 10 bu iki ayarı yok sayar.
            foreach (var (attribute, name) in new[] { (DWMWA_CAPTION_COLOR, "Bg"), (DWMWA_TEXT_COLOR, "Text") })
            {
                var color = ((System.Windows.Media.SolidColorBrush)FindResource(name)).Color;
                var value = color.R | color.G << 8 | color.B << 16;
                DwmSetWindowAttribute(handle, attribute, ref value, sizeof(int));
            }
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    }
}
