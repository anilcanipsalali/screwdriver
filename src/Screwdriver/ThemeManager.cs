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

        private static readonly string[] ColorNames = { "Bg", "Surface", "SurfaceHover", "Line", "Thumb", "Text", "Muted", "Good", "Bad", "WarnBg", "Warn", "Scrim" };

        /// <summary>Temalar; renkler <see cref="ColorNames"/> sırasıyladır. Her tema ve vurgu birleşiminin okunabilirliği testle denetlenir.</summary>
        private static readonly (string Key, string Label, bool IsDark, string Colors)[] ThemeColors =
        {
            ("Light", "Açık", false, "#F3F5F7 #FFFFFF #E8ECF0 #D3DAE1 #B4BEC9 #1A1F26 #56606D #0F7352 #B93227 #FBEFD5 #7D5200 #99232A33"),
            ("Sand", "Kum", false, "#F5F1E8 #FFFDF8 #ECE5D6 #DAD0BC #C2B69E #2B251B #645B4B #0F7050 #B23125 #F6E7C1 #775000 #99352E22"),
            ("Dark", "Koyu", true, "#15181D #1D2127 #262B33 #2E343D #3C444F #ECEFF3 #98A2B0 #5BC8A0 #F0857D #332B1A #EBC477 #C0090B0E"),
            ("Gray", "Gri", true, "#2A2C30 #33363B #3E4147 #4A4E55 #5E636C #F2F3F5 #B7BCC5 #74D6B2 #FFA39B #463C25 #F3CF88 #B0121316"),
            ("Midnight", "Gece mavisi", true, "#0F1624 #171F31 #212B41 #2B3750 #3D4B69 #E8EDF7 #98A6C0 #5BC8A0 #F58F88 #332F22 #EBC477 #C0060A13"),
            ("Black", "Siyah", true, "#000000 #0F1012 #1B1D20 #2A2D32 #3D4147 #F0F2F5 #9AA2AD #5BC8A0 #F0857D #2B2415 #EBC477 #C8000000"),
        };

        /// <summary>
        /// Vurgu renkleri: dolgu, üzerine gelince, dolgunun üstündeki yazı, zemindeki yazı. Dolgu ile yazı ayrı tonlardır; aynı parlak ton
        /// hem düğmede hem yazıda kullanılınca düğmeler çiğ duruyor.
        /// </summary>
        private static readonly (string Key, string Label, string Dark, string Light)[] AccentColors =
        {
            ("Green", "Yeşil", "#5BC8A0 #74D6B2 #0C1F18 #6BD3AD", "#0F7352 #0B5C41 #FFFFFF #0F7050"),
            ("Blue", "Mavi", "#2F6FE0 #2862CC #FFFFFF #8AB6FF", "#1F5FCC #1A50AD #FFFFFF #1F5FCC"),
            ("Indigo", "İndigo", "#5B5BD6 #5050C4 #FFFFFF #B4AFFF", "#4F4FC4 #4343AD #FFFFFF #4F4FC4"),
            ("Purple", "Mor", "#8E4EC6 #7E42B3 #FFFFFF #D3A8FF", "#7E3FB5 #6C349D #FFFFFF #7E3FB5"),
            ("Pink", "Gül", "#CF3568 #B92B5A #FFFFFF #FF9DB9", "#C0285C #A3204D #FFFFFF #B82556"),
            ("Orange", "Kehribar", "#E8A33D #F0B45C #2B1B00 #F2B866", "#EDA93F #E09A2C #2B1B00 #845000"),
            ("Gray", "Gri", "#D3D8DF #E4E8ED #1B1F25 #D3D8DF", "#3D4550 #2F363F #FFFFFF #3D4550"),
        };

        private static string _theme = System, _accent = "Green";
        private static bool _watching;

        /// <summary>Renkler değişti; pencere başlığını Windows çizdiği için ayrıca haber verilir.</summary>
        public static event Action? Changed;

        public static bool IsDark { get; private set; } = true;

        /// <summary>Ayarlar ekranındaki temalar. "Windows ile aynı" için iki önizleme vardır: açık ve koyu.</summary>
        public static IEnumerable<(string Key, string Label, IReadOnlyList<ThemePreview> Previews)> Themes =>
            new[] { (System, L.T("Windows ile aynı"), (IReadOnlyList<ThemePreview>)new[] { new ThemePreview(Light), new ThemePreview(Dark) }) }
                .Concat(ThemeColors.Select(t => (t.Key, L.T(t.Label), (IReadOnlyList<ThemePreview>)new[] { new ThemePreview(t.Key) })));

        /// <summary>Vurgu renkleri, şu anki temadaki dolgu tonlarıyla.</summary>
        public static IEnumerable<(string Key, string Label, Brush Swatch)> Accents => AccentColors.Select(a => (a.Key, L.T(a.Label), Parse((IsDark ? a.Dark : a.Light).Split(' ')[0])));

        public static void Apply(string theme, string accent)
        {
            (_theme, _accent) = (theme, accent);
            var shown = Resolve(theme);
            IsDark = Find(shown).IsDark;
            foreach (var color in Colors(shown, accent)) Application.Current.Resources[color.Key] = Parse(color.Value);
            Changed?.Invoke();

            if (_watching) return;
            _watching = true;
            SystemEvents.UserPreferenceChanged += (_, e) =>
            {
                if (e.Category == UserPreferenceCategory.General)
                    Application.Current?.Dispatcher.InvokeAsync(() => { if (Resolve(_theme) != _theme && IsDark != WindowsUsesDark) Apply(_theme, _accent); });
            };
        }

        /// <summary>"Windows ile aynı" ve bilinmeyen adlar, Windows'un ayarına göre Açık ya da Koyu olur.</summary>
        private static string Resolve(string theme) => ThemeColors.Any(t => t.Key == theme) ? theme : WindowsUsesDark ? Dark : Light;

        private static (string Key, string Label, bool IsDark, string Colors) Find(string theme) => ThemeColors.First(t => t.Key == theme);

        /// <summary>Bilinmeyen vurgu adı yeşile döner.</summary>
        public static IReadOnlyDictionary<string, string> Colors(string theme, string accent)
        {
            var (_, _, dark, list) = Find(theme);
            var colors = ColorNames.Zip(list.Split(' '), (name, color) => (name, color)).ToDictionary(c => c.name, c => c.color);
            var chosen = AccentColors.FirstOrDefault(a => a.Key == accent);
            if (chosen.Key == null) chosen = AccentColors[0];
            var shades = (dark ? chosen.Dark : chosen.Light).Split(' ');
            (colors["Accent"], colors["AccentHover"], colors["OnAccent"], colors["AccentText"]) = (shades[0], shades[1], shades[2], shades[3]);
            return colors;
        }

        private static bool WindowsUsesDark =>
            Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is int light && light == 0;

        internal static Brush Parse(string color)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            brush.Freeze();
            return brush;
        }
    }

    /// <summary>Tema seçicideki küçük pencere.</summary>
    public sealed class ThemePreview
    {
        public ThemePreview(string theme)
        {
            var colors = ThemeManager.Colors(theme, "");
            (Bg, Surface, Text, Muted) = (ThemeManager.Parse(colors["Bg"]), ThemeManager.Parse(colors["Surface"]), ThemeManager.Parse(colors["Text"]), ThemeManager.Parse(colors["Muted"]));
        }

        public Brush Bg { get; }
        public Brush Surface { get; }
        public Brush Text { get; }
        public Brush Muted { get; }
    }
}
