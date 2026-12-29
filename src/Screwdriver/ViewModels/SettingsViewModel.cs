using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Media;
using Screwdriver.Services;

namespace Screwdriver.ViewModels
{
    /// <summary>Yan yana gösterilen seçeneklerden biri.</summary>
    public sealed class Choice : Observable
    {
        private readonly Action<Choice> _selected;
        private bool _isSelected;

        public Choice(string value, string label, Brush? swatch, Action<Choice> selected)
        {
            Value = value;
            Label = label;
            Swatch = swatch;
            _selected = selected;
        }

        public string Value { get; }
        public string Label { get; }
        public Brush? Swatch { get; }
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
        private string _weeklyText = "";

        public SettingsViewModel(Settings settings, Action<string> notify)
        {
            _settings = settings;
            _notify = notify;
            Themes = Choice.List(new (string, string, Brush?)[] { (ThemeManager.System, "Windows ile aynı", null), (ThemeManager.Light, "Açık", null), (ThemeManager.Dark, "Koyu", null) },
                settings.Theme, value => { _settings.Theme = value; SaveLook(); });
            Accents = Choice.List(ThemeManager.Accents.Select(a => (a.Key, a.Label, (Brush?)a.Swatch)), settings.Accent, value => { _settings.Accent = value; SaveLook(); });
            Days = Choice.List(new[] { "Pzt", "Sal", "Çar", "Per", "Cum", "Cmt", "Paz" }.Select((label, i) => (((i + 1) % 7).ToString(), label, (Brush?)null)),
                settings.CheckDay.ToString(), value => { _settings.CheckDay = int.Parse(value); Reschedule(); });
            Hours = Choice.List(new[] { 9, 12, 15, 18, 21 }.Select(h => (h.ToString(), $"{h:00}.00", (Brush?)null)),
                settings.CheckHour.ToString(), value => { _settings.CheckHour = int.Parse(value); Reschedule(); });

            Guard("Haftalık denetim güncellenemedi: ", () => WeeklyCheck.FollowApp(_settings));
            LoadWeeklyCheck();
        }

        public IReadOnlyList<Choice> Themes { get; }
        public IReadOnlyList<Choice> Accents { get; }
        public IReadOnlyList<Choice> Days { get; }
        public IReadOnlyList<Choice> Hours { get; }
        public string About { get; } = $"Screwdriver {Assembly.GetExecutingAssembly().GetName().Version.ToString(2)} · Reklamsız, hesapsız, telemetrisiz.";

        public bool ScanOnStart
        {
            get => _settings.ScanOnStart;
            set { _settings.ScanOnStart = value; _settings.Save(); Raise(nameof(ScanOnStart)); }
        }

        public bool CheckNvidia
        {
            get => _settings.CheckNvidia;
            set { _settings.CheckNvidia = value; _settings.Save(); Raise(nameof(CheckNvidia)); }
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
                Guard("Haftalık denetim ayarlanamadı: ", () =>
                {
                    if (!value) { WeeklyCheck.Disable(); return; }
                    WeeklyCheck.Enable(_settings);
                    try { Notifier.Show("Haftalık denetim açık", "Yeni bir sürücü bulunursa böyle bir bildirim göreceksiniz."); }
                    catch (Exception ex) { _notify("Haftalık denetim açıldı ama Windows bildirimi gösterilemedi: " + ex.Message); }
                });
                LoadWeeklyCheck();
            }
        }

        public string WeeklyCheckText { get => _weeklyText; private set => Set(ref _weeklyText, value); }

        private void SaveLook()
        {
            _settings.Save();
            ThemeManager.Apply(_settings.Theme, _settings.Accent);
        }

        private void Reschedule()
        {
            _settings.Save();
            if (_isWeekly) Guard("Haftalık denetim ayarlanamadı: ", () => WeeklyCheck.Enable(_settings));
            LoadWeeklyCheck();
        }

        private void LoadWeeklyCheck()
        {
            DateTime? next = null;
            Guard("Görev Zamanlayıcı okunamadı: ", () => next = WeeklyCheck.NextRun());
            _isWeekly = next != null;
            var last = CheckLog.Load();
            var result = last == null || !DateTime.TryParse(last.At, out var at) ? ""
                : $"\nSon denetim: {at:d MMMM HH:mm}, " + (last.Updates > 0 ? $"{last.Updates} yeni sürücü" : last.Error.Length > 0 ? "tamamlanamadı" : "yeni sürücü yok");
            WeeklyCheckText = next == null
                ? "Haftada bir penceresiz tarar, yalnızca yeni sürücü varsa bildirir. Hiçbir şeyi kendiliğinden kurmaz."
                : $"Sonraki denetim: {next:d MMMM dddd HH:mm}. Bilgisayar kapalıysa açıldıktan sonra yapılır.{result}";
            Raise(nameof(IsWeeklyCheckOn));
        }

        private void Guard(string problem, Action action)
        {
            try { action(); }
            catch (Exception ex) when (ex is COMException || ex is UnauthorizedAccessException || ex is IOException) { _notify(problem + ex.Message); }
        }
    }
}
