using System;
using System.IO;
using System.Linq;
using Screwdriver.Services;
using Screwdriver.ViewModels;
using Xunit;

namespace Screwdriver.Tests
{
    public class SettingsTests
    {
        public static TheoryData<bool, string> Looks()
        {
            var data = new TheoryData<bool, string>();
            foreach (var accent in new[] { "Green", "Blue", "Purple", "Orange", "Pink" }) { data.Add(true, accent); data.Add(false, accent); }
            return data;
        }

        [Theory]
        [MemberData(nameof(Looks))]
        public void Text_is_readable_in_every_theme_and_accent(bool dark, string accent)
        {
            var c = ThemeManager.Colors(dark, accent);
            foreach (var (text, back) in new[] { ("Text", "Bg"), ("Text", "Surface"), ("Text", "SurfaceHover"), ("Muted", "Bg"), ("Muted", "Surface"), ("Muted", "SurfaceHover"),
                ("Accent", "Surface"), ("OnAccent", "Accent"), ("OnAccent", "AccentHover"), ("Good", "SurfaceHover"), ("Bad", "SurfaceHover"), ("Warn", "WarnBg") })
                Assert.True(Contrast(c[text], c[back]) >= 4.5, $"{text} / {back}: {Contrast(c[text], c[back]):0.00}");
        }

        [Fact]
        public void Both_themes_define_the_same_colors() =>
            Assert.Equal(ThemeManager.Colors(true, "Green").Keys.OrderBy(k => k), ThemeManager.Colors(false, "yok").Keys.OrderBy(k => k));

        [Fact]
        public void Only_one_choice_is_selected_and_changes_are_reported()
        {
            var changed = "";
            var list = Choice.List(new[] { ("a", "A", (System.Windows.Media.Brush?)null), ("b", "B", null) }, "bozuk değer", v => changed += v);
            Assert.True(list[0].IsSelected);
            list[1].IsSelected = true;
            Assert.Equal(new[] { false, true }, list.Select(c => c.IsSelected));
            Assert.Equal("b", changed);
        }

        [Fact]
        public void Settings_saved_by_the_old_version_keep_working()
        {
            var s = Json.Deserialize<Settings>("{\"CreateRestorePoint\":false,\"IgnoredUpdateIds\":[\"x\"]}");
            Assert.False(s.CreateRestorePoint);
            Assert.Equal(new[] { "x" }, s.IgnoredUpdateIds);
            Assert.Equal((ThemeManager.System, "Green", true, 1, 12), (s.Theme, s.Accent, s.ScanOnStart, s.CheckDay, s.CheckHour));
        }

        [Fact]
        public void Old_data_is_moved_once_and_never_overwrites_new_data()
        {
            var root = Path.Combine(Path.GetTempPath(), "ScrewdriverTests-" + Guid.NewGuid().ToString("N"));
            string old = Path.Combine(root, "old"), now = Path.Combine(root, "new");
            try
            {
                Directory.CreateDirectory(old);
                File.WriteAllText(Path.Combine(old, "history.json"), "1");
                Assert.True(Migration.MoveFolder(old, now));
                Assert.Equal("1", File.ReadAllText(Path.Combine(now, "history.json")));
                Assert.False(Directory.Exists(old));
                Directory.CreateDirectory(old);
                Assert.False(Migration.MoveFolder(old, now));
                Assert.Equal("1", File.ReadAllText(Path.Combine(now, "history.json")));
            }
            finally { Directory.Delete(root, recursive: true); }
        }

        private static double Contrast(string a, string b)
        {
            var (x, y) = (Luminance(a), Luminance(b));
            return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
        }

        private static double Luminance(string hex)
        {
            double Channel(int i)
            {
                var v = Convert.ToInt32(hex.Substring(i, 2), 16) / 255.0;
                return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Channel(1) + 0.7152 * Channel(3) + 0.0722 * Channel(5);
        }
    }
}
