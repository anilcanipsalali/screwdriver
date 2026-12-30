using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using Screwdriver.Core;
using Screwdriver.Services;

namespace Screwdriver.ViewModels
{
    /// <summary>Yan yana gösterilen seçeneklerden biri.</summary>
    public sealed class Choice : Observable
    {
        private readonly Action<Choice> _selected;
        private bool _isSelected;
        private Brush? _swatch;

        public Choice(string value, string label, Brush? swatch, Action<Choice> selected)
        {
            Value = value;
            Label = label;
            _swatch = swatch;
            _selected = selected;
        }

        public string Value { get; }
        public string Label { get; }
        public Brush? Swatch { get => _swatch; set => Set(ref _swatch, value); }
        /// <summary>Tema önizlemesi; tema olmayan seçeneklerde boş.</summary>
        public IReadOnlyList<ThemePreview> Previews { get; set; } = Array.Empty<ThemePreview>();
        public bool IsSelected
        {
            get => _isSelected;
            set { if (Set(ref _isSelected, value) && value) _selected(this); }
        }

        /// <param name="current">Listede yoksa ilk seçenek işaretlenir.</param>
        public static IReadOnlyList<Choice> List(IEnumerable<(string Value, string Label, Brush? Swatch)> options, string current, Action<string> changed)
        {
            var items = new List<Choice>();
            var ready = false;
            items.AddRange(options.Select(o => new Choice(o.Value, o.Label, o.Swatch, chosen =>
            {
                foreach (var other in items.Where(i => i != chosen)) other.IsSelected = false;
                if (ready) changed(chosen.Value);
            })).ToList());
            (items.FirstOrDefault(i => i.Value == current) ?? items[0]).IsSelected = true;
            ready = true;
            return items;
        }
    }

    public sealed class SettingsViewModel : Observable
    {
        private readonly Settings _settings;
        private readonly Action<string> _notify;
        private bool _isWeekly;
        private string _weeklyText = "", _autoBackupText = "";
        private bool _isAutoBackup;

        public SettingsViewModel(Settings settings, Action<string> notify)
        {
            _settings = settings;
            _notify = notify;
            var themes = ThemeManager.Themes.ToList();
            Themes = Choice.List(themes.Select(t => (t.Key, t.Label, (Brush?)null)), settings.Theme, value => { _settings.Theme = value; SaveLook(); });
            foreach (var (choice, theme) in Themes.Zip(themes, (c, t) => (c, t))) choice.Previews = theme.Previews;
            Languages = Choice.List(new (string, string, Brush?)[] { (L.System, L.T("Windows ile aynı"), null), (L.Turkish, "Türkçe", null), (L.English, "English", null) },
                settings.Language, value =>
                {
                    _settings.Language = value;
                    _settings.Save();
                    Application.Current.Dispatcher.InvokeAsync(() => App.Reopen(_settings));
                });
            Accents = Choice.List(ThemeManager.Accents.Select(a => (a.Key, a.Label, (Brush?)a.Swatch)), settings.Accent, value => { _settings.Accent = value; SaveLook(); });
            Days = Choice.List(new[] { L.T("Pzt"), L.T("Sal"), L.T("Çar"), L.T("Per"), L.T("Cum"), L.T("Cmt"), L.T("Paz") }.Select((label, i) => (((i + 1) % 7).ToString(), label, (Brush?)null)),
                settings.CheckDay.ToString(), value => { _settings.CheckDay = int.Parse(value); Reschedule(); });
            Hours = Choice.List(new[] { 9, 12, 15, 18, 21 }.Select(h => (h.ToString(), $"{h:00}{(L.Language == L.Turkish ? "." : ":")}00", (Brush?)null)),
                settings.CheckHour.ToString(), value => { _settings.CheckHour = int.Parse(value); Reschedule(); });

            Guard(L.T("Haftalık denetim güncellenemedi: "), () => WeeklyCheck.FollowApp(_settings));
            Guard(L.T("Başlat menüsü kısayolu güncellenemedi: "), StartMenu.FollowApp);
            Guard(L.T("Otomatik yedek güncellenemedi: "), AutoBackup.FollowApp);
            LoadWeeklyCheck();
            LoadAutoBackup();
        }

        public IReadOnlyList<Choice> Languages { get; }
        public IReadOnlyList<Choice> Themes { get; }
        public IReadOnlyList<Choice> Accents { get; }
        public IReadOnlyList<Choice> Days { get; }
        public IReadOnlyList<Choice> Hours { get; }
        public string About { get; } = L.F($"Screwdriver {Assembly.GetExecutingAssembly().GetName().Version.ToString(3)} · Reklamsız, hesapsız, telemetrisiz. · GPL-3.0");

        public bool ScanOnStart
        {
            get => _settings.ScanOnStart;
            set { _settings.ScanOnStart = value; _settings.Save(); Raise(nameof(ScanOnStart)); }
        }

        public bool CheckApp
        {
            get => _settings.CheckApp;
            set { _settings.CheckApp = value; _settings.Save(); Raise(nameof(CheckApp)); }
        }

        /// <summary>Doğru kaynak kısayolun kendisidir; ayrıca kaydedilmez.</summary>
        public bool IsInStartMenu
        {
            get => StartMenu.Exists;
            set { Guard(L.T("Başlat menüsü kısayolu ayarlanamadı: "), value ? StartMenu.Add : StartMenu.Remove); Raise(nameof(IsInStartMenu)); }
        }

        public bool CheckNvidia
        {
            get => _settings.CheckNvidia;
            set { _settings.CheckNvidia = value; _settings.Save(); Raise(nameof(CheckNvidia)); }
        }

        public bool CheckComponents
        {
            get => _settings.CheckComponents;
            set { _settings.CheckComponents = value; _settings.Save(); Raise(nameof(CheckComponents)); }
        }

        public bool CreateRestorePoint
        {
            get => _settings.CreateRestorePoint;
            set { _settings.CreateRestorePoint = value; _settings.Save(); Raise(nameof(CreateRestorePoint)); }
        }

        /// <summary>Haftalık denetim açık mı? Tek doğru kaynak Görev Zamanlayıcı'dır; ayrıca kaydedilmez.</summary>
        public bool IsWeeklyCheckOn
        {
            get => _isWeekly;
            set
            {
                Guard(L.T("Haftalık denetim ayarlanamadı: "), () =>
                {
                    if (!value) { WeeklyCheck.Disable(); return; }
                    WeeklyCheck.Enable(_settings);
                    try { Notifier.Show(L.T("Haftalık denetim açık"), L.T("Yeni bir güncelleme bulunursa böyle bir bildirim göreceksiniz.")); }
                    catch (Exception ex) { _notify(L.T("Haftalık denetim açıldı ama Windows bildirimi gösterilemedi: ") + ex.Message); }
                });
                LoadWeeklyCheck();
            }
        }

        /// <summary>Klasör seçtirir; vazgeçilirse null. Testlerde değiştirilir.</summary>
        public Func<string?> PickFolder { get; set; } = () => null;

        /// <summary>Aylık yedek açık mı? Tek doğru kaynak Görev Zamanlayıcı'dır.</summary>
        public bool IsAutoBackupOn
        {
            get => _isAutoBackup;
            set
            {
                if (!value) Guard(L.T("Otomatik yedek ayarlanamadı: "), AutoBackup.Disable);
                else if (PickFolder() is { } folder)
                {
                    _settings.AutoBackupFolder = folder;
                    _settings.Save();
                    Guard(L.T("Otomatik yedek ayarlanamadı: "), AutoBackup.Enable);
                }
                LoadAutoBackup();
            }
        }

        public void ChangeAutoBackupFolder()
        {
            if (PickFolder() is not { } folder) return;
            _settings.AutoBackupFolder = folder;
            _settings.Save();
            LoadAutoBackup();
        }

        public string AutoBackupText { get => _autoBackupText; private set => Set(ref _autoBackupText, value); }

        private void LoadAutoBackup()
        {
            DateTime? next = null;
            Guard(L.T("Görev Zamanlayıcı okunamadı: "), () => next = ScheduledTask.NextRun(AutoBackup.TaskName));
            var folder = _settings.AutoBackupFolder;
            if (!AutoBackup.HasFolder(_settings)) next = null; // Kapalı görünür; açınca klasör yeniden seçilir.
            _isAutoBackup = next != null;
            var log = AutoBackupLog.Load();
            AutoBackupText = next == null ? "" : L.F($"Klasör: {folder}\nSonraki yedek: {next:d MMMM}. Bilgisayar kapalıysa açıldıktan sonra alınır.")
                + (log == null || !DateTime.TryParse(log.At, out var at) ? "" : "\n" + (log.Outcome switch
                {
                    "created" => L.F($"Son yedek: {at:d MMMM}."),
                    "unchanged" => L.F($"{at:d MMMM}: sürücüler değişmediği için yeni yedek gerekmedi."),
                    _ => L.F($"{at:d MMMM}: yedek alınamadı. {log.Error}"),
                }))
                + (Tools.IsOnWindowsDrive(folder)
                    ? "\n" + L.T("Bu klasör Windows'la aynı diskte; format atacaksanız yedeği başka bir diske de kopyalayın.") : "");
            Raise(nameof(IsAutoBackupOn));
        }

        public string WeeklyCheckText { get => _weeklyText; private set => Set(ref _weeklyText, value); }

        /// <summary>Tema değişince vurgu renklerinin tonu da değişir.</summary>
        public void RefreshSwatches()
        {
            foreach (var (choice, accent) in Accents.Zip(ThemeManager.Accents, (c, a) => (c, a))) choice.Swatch = accent.Swatch;
        }

        private void SaveLook()
        {
            _settings.Save();
            ThemeManager.Apply(_settings.Theme, _settings.Accent);
        }

        private void Reschedule()
        {
            _settings.Save();
            if (_isWeekly) Guard(L.T("Haftalık denetim ayarlanamadı: "), () => WeeklyCheck.Enable(_settings));
            LoadWeeklyCheck();
        }

        private void LoadWeeklyCheck()
        {
            DateTime? next = null;
            Guard(L.T("Görev Zamanlayıcı okunamadı: "), () => next = WeeklyCheck.NextRun());
            _isWeekly = next != null;
            var last = CheckLog.Load();
            var result = last == null || !DateTime.TryParse(last.At, out var at) ? ""
                : L.F($"\nSon denetim: {at:d MMMM HH:mm}, ") + (last.Updates > 0 ? L.F($"{last.Updates} güncelleme") : last.Error.Length > 0 ? L.T("tamamlanamadı") : L.T("güncelleme yok"));
            WeeklyCheckText = next == null
                ? L.T("Haftada bir penceresiz tarar; yalnızca yeni sürücü, .NET ya da Visual C++ sürümü varsa bildirir. Hiçbir şeyi kendiliğinden kurmaz.")
                : L.F($"Sonraki denetim: {next:d MMMM dddd HH:mm}. Bilgisayar kapalıysa açıldıktan sonra yapılır.{result}");
            Raise(nameof(IsWeeklyCheckOn));
        }

        private void Guard(string problem, Action action)
        {
            try { action(); }
            catch (Exception ex) when (ex is COMException || ex is UnauthorizedAccessException || ex is IOException) { _notify(problem + ex.Message); }
        }
    }
}
