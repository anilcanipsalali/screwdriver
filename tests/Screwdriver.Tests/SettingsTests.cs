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
        public static TheoryData<string, string> Looks()
        {
            var data = new TheoryData<string, string>();
            foreach (var theme in ThemeManager.Themes.Skip(1)) foreach (var accent in ThemeManager.Accents) data.Add(theme.Key, accent.Key);
            return data;
        }

        [Theory]
        [MemberData(nameof(Looks))]
        public void Text_is_readable_in_every_theme_and_accent(string theme, string accent)
        {
            var c = ThemeManager.Colors(theme, accent);
            foreach (var (text, back) in new[] { ("Text", "Bg"), ("Text", "Surface"), ("Text", "SurfaceHover"), ("Muted", "Bg"), ("Muted", "Surface"), ("Muted", "SurfaceHover"),
                ("AccentText", "Bg"), ("AccentText", "Surface"), ("OnAccent", "Accent"), ("OnAccent", "AccentHover"), ("Good", "SurfaceHover"), ("Bad", "SurfaceHover"), ("Warn", "WarnBg") })
                Assert.True(Contrast(c[text], c[back]) >= 4.5, $"{text} / {back}: {Contrast(c[text], c[back]):0.00}");
        }

        [Fact]
        public void Every_theme_defines_every_color_and_unknown_accents_fall_back_to_green()
        {
            Assert.True(ThemeManager.Themes.Count() >= 7 && ThemeManager.Accents.Count() >= 7);
            foreach (var theme in ThemeManager.Themes.Skip(1)) Assert.All(ThemeManager.Colors(theme.Key, "Blue").Values, color => Assert.Matches("^#([0-9A-F]{6}|[0-9A-F]{8})$", color));
            Assert.Equal(ThemeManager.Colors("Dark", "Green"), ThemeManager.Colors("Dark", "yok"));
        }

        [Fact]
        public void Accents_saved_by_older_versions_still_exist() =>
            Assert.Empty(new[] { "Green", "Blue", "Purple", "Orange", "Pink" }.Except(ThemeManager.Accents.Select(a => a.Key)));

        [Fact]
        public void Backup_starts_where_the_last_one_was_made()
        {
            var root = Path.Combine(Path.GetTempPath(), "ScrewdriverTests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(root, "yedekler"));
            try
            {
                Assert.Equal(Path.Combine(root, "yedekler"), FolderPicker.StartFolder(Path.Combine(root, "yedekler", "DriverBackup_1"))); // yedeğin kendisi silinmiş olabilir
                Assert.Equal(root, FolderPicker.StartFolder(Path.Combine(root, "silinmiş", "DriverBackup_1")));
                Assert.Null(FolderPicker.StartFolder(""));
                Assert.Null(FolderPicker.StartFolder(@"?:\yok\DriverBackup_1"));
            }
            finally { Directory.Delete(root, recursive: true); }
        }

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
