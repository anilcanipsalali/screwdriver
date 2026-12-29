using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using Screwdriver.Core;

namespace Screwdriver
{
    /// <summary>Renkleri uygulama kaynaklarına yazar; arayüz bunları DynamicResource ile okuduğu için hemen değişir.</summary>
    public static class ThemeManager
    {
        public const string System = "System", Light = "Light", Dark = "Dark";

        private static readonly Dictionary<string, string> DarkColors = new Dictionary<string, string>
        {
            ["Bg"] = "#15181D", ["Surface"] = "#1D2127", ["SurfaceHover"] = "#262B33", ["Line"] = "#2E343D", ["Thumb"] = "#3C444F",
            ["Text"] = "#ECEFF3", ["Muted"] = "#98A2B0", ["Good"] = "#5BC8A0", ["Bad"] = "#F0857D", ["WarnBg"] = "#332B1A", ["Warn"] = "#EBC477",
            ["Scrim"] = "#C0090B0E",
        };

        private static readonly Dictionary<string, string> LightColors = new Dictionary<string, string>
        {
            ["Bg"] = "#F3F5F7", ["Surface"] = "#FFFFFF", ["SurfaceHover"] = "#E8ECF0", ["Line"] = "#D3DAE1", ["Thumb"] = "#B4BEC9",
            ["Text"] = "#1A1F26", ["Muted"] = "#56606D", ["Good"] = "#0F7352", ["Bad"] = "#B93227", ["WarnBg"] = "#FBEFD5", ["Warn"] = "#7D5200",
            ["Scrim"] = "#99232A33",
        };

        /// <summary>Vurgu renkleri: (ad, koyu temada renk/üzerine gelince/üstündeki yazı, açık temada renk/üzerine gelince).</summary>
        private static readonly (string Key, string Label, string[] Dark, string[] Light)[] AccentColors =
        {
            ("Green", "Yeşil", new[] { "#5BC8A0", "#74D6B2", "#0C1F18" }, new[] { "#0F7352", "#0B5C41", "#FFFFFF" }),
            ("Blue", "Mavi", new[] { "#6FB1F5", "#8CC2F8", "#0B1B2B" }, new[] { "#1B62BF", "#154F9B", "#FFFFFF" }),
            ("Purple", "Mor", new[] { "#B39DF3", "#C4B3F6", "#1A1230" }, new[] { "#6B46C8", "#5836AB", "#FFFFFF" }),
            ("Orange", "Turuncu", new[] { "#F2A65E", "#F5B97F", "#2A1704" }, new[] { "#A34A07", "#833B05", "#FFFFFF" }),
            ("Pink", "Pembe", new[] { "#F08FB4", "#F4A8C5", "#2C0E1B" }, new[] { "#B02E64", "#902551", "#FFFFFF" }),
        };

        private static string _theme = System, _accent = "Green";
        private static bool _watching;

        /// <summary>Renkler değişti; pencere başlığını Windows çizdiği için ayrıca haber verilir.</summary>
        public static event Action? Changed;

        public static bool IsDark { get; private set; } = true;

        /// <summary>Ayarlar ekranında gösterilecek vurgu renkleri.</summary>
        public static IEnumerable<(string Key, string Label, Brush Swatch)> Accents => AccentColors.Select(a => (a.Key, L.T(a.Label), Parse(a.Dark[0])));

        public static void Apply(string theme, string accent)
        {
            (_theme, _accent) = (theme, accent);
            IsDark = theme == Dark || (theme != Light && WindowsUsesDark);
            foreach (var color in Colors(IsDark, accent)) Application.Current.Resources[color.Key] = Parse(color.Value);
            Changed?.Invoke();

            if (_watching) return;
            _watching = true;
            SystemEvents.UserPreferenceChanged += (_, e) =>
            {
                if (e.Category == UserPreferenceCategory.General)
                    Application.Current?.Dispatcher.InvokeAsync(() => { if (_theme != Light && _theme != Dark && IsDark != WindowsUsesDark) Apply(_theme, _accent); });
            };
        }

        /// <summary>Bilinmeyen vurgu adı yeşile döner.</summary>
        public static IReadOnlyDictionary<string, string> Colors(bool dark, string accent)
        {
            var colors = new Dictionary<string, string>(dark ? DarkColors : LightColors);
            var chosen = AccentColors.FirstOrDefault(a => a.Key == accent);
            if (chosen.Key == null) chosen = AccentColors[0];
            var shades = dark ? chosen.Dark : chosen.Light;
            colors["Accent"] = shades[0];
            colors["AccentHover"] = shades[1];
            colors["OnAccent"] = shades[2];
            return colors;
        }

        private static bool WindowsUsesDark =>
            Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is int light && light == 0;

        private static Brush Parse(string color)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            brush.Freeze();
            return brush;
        }
    }
}
