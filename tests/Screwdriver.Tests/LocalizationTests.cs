using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using Screwdriver.Core;
using Screwdriver.ViewModels;
using Xunit;

namespace Screwdriver.Tests
{
    /// <summary>Dil tüm uygulamayı etkilediği için bu testler diğerleriyle aynı anda çalışmaz.</summary>
    [CollectionDefinition("Dil", DisableParallelization = true)]
    public class LanguageCollection { }

    [Collection("Dil")]
    public class LocalizationTests : IDisposable
    {
        public void Dispose() => L.Use(L.Turkish);

        [Fact]
        public void Plurals_and_formats_follow_the_language()
        {
            L.Use(L.English);
            Assert.Equal("1 driver selected", L.F($"{1} sürücü seçildi"));
            Assert.Equal("3 drivers selected", L.F($"{3} sürücü seçildi"));
            Assert.Equal("3 drivers installed successfully", ResultReport.ForInstall(Enumerable.Repeat(new ResultItem("", "", ResultKind.Installed), 3).ToList(), Array.Empty<string>(), false).Title);
            Assert.Equal("1.5 GB", UpdateRow.SizeText(3L << 29));
            L.Use(L.Turkish);
            Assert.Equal("3 sürücü seçildi", L.F($"{3} sürücü seçildi"));
            Assert.Equal("1,5 GB", UpdateRow.SizeText(3L << 29));
        }

        [Fact]
        public void Crash_warning_reads_well_in_english()
        {
            L.Use(L.English);
            string Text(int after, int before) => new CrashWarning("RTX 3070", "621.47", new DateTime(2026, 12, 20), new CrashComparison { After = after, Before = before, DaysAfter = 10, DaysBefore = 14 }, null).Text;
            Assert.StartsWith("Since version 621.47 was installed (20 December, 10 days) there were 2 crashes. In the 14 days before, there were 0.", Text(2, 0));
            Assert.Contains("there was 1.", Text(3, 1));
        }

        [Fact]
        public void Every_text_in_the_code_has_an_english_translation()
        {
            L.Use(L.English);
            var missing = new List<string>();
            foreach (var file in Sources("*.cs").Where(f => !f.EndsWith("EnglishTexts.cs")))
            {
                var code = File.ReadAllText(file);
                foreach (var (start, isFormat, text) in Literals(code))
                {
                    var wrapped = start >= 4 && (code.Substring(start - 4, 4) == "L.T(" || code.Substring(start - 4, 4) == "L.F(");
                    if (wrapped) { if (L.T(text) == text) missing.Add($"{Path.GetFileName(file)}: çeviri yok: {text}"); }
                    // Renk adları gösterilirken çevrilir; "Türkçe" her dilde aynı yazılır.
                    else if (Regex.IsMatch(isFormat ? Regex.Replace(text, @"\{[^}]*\}", "") : text, "[çğıöşüÇĞİÖŞÜ]") && text != "Türkçe" && !file.EndsWith("ThemeManager.cs"))
                        missing.Add($"{Path.GetFileName(file)}: çeviriye bağlanmamış: {text}");
                }
            }
            Assert.True(missing.Count == 0, string.Join("\n", missing));
        }

        [Fact]
        public void Every_text_in_the_window_has_an_english_translation()
        {
            L.Use(L.English);
            var xaml = string.Concat(Sources("*.xaml").Select(File.ReadAllText));
            var texts = Regex.Matches(xaml, @"\{l:Localize '((?:[^'\\]|\\.)*)'\}").Cast<Match>().Select(m => m.Groups[1].Value.Replace("\\'", "'")).ToList();
            Assert.True(texts.Count > 50);
            Assert.Empty(texts.Where(t => L.T(t) == t));
            Assert.Empty(Regex.Matches(Regex.Replace(xaml, "<!--.*?-->", "", RegexOptions.Singleline), @"=""([^""{][^""]*[çğıöşüÇĞİÖŞÜ][^""]*)""").Cast<Match>().Select(m => m.Groups[1].Value));
        }

        [Fact]
        public void Theme_and_accent_names_are_translated()
        {
            string[] Names() => ThemeManager.Themes.Select(t => t.Label).Concat(ThemeManager.Accents.Select(c => c.Label)).ToArray();
            var turkish = Names();
            L.Use(L.English);
            Assert.All(turkish.Zip(Names(), (t, e) => (t, e)), n => Assert.NotEqual(n.t, n.e));
        }

        private static IEnumerable<string> Sources(string pattern, [CallerFilePath] string here = "") =>
            Directory.GetFiles(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Screwdriver"), pattern, SearchOption.AllDirectories)
                .Where(f => !Regex.IsMatch(f, @"[\\/](obj|bin)[\\/]"));

        /// <summary>C# kodundaki dizeler. İçinde değişken olanlar derleyicinin ürettiği biçimle ("{0} sürücü") verilir; iç içe dizeler de bulunur.</summary>
        private static List<(int Start, bool IsFormat, string Text)> Literals(string code)
        {
            var found = new List<(int, bool, string)>();
            for (var i = 0; i < code.Length; i++)
            {
                if (string.CompareOrdinal(code, i, "//", 0, 2) == 0) { i = code.IndexOf('\n', i); if (i < 0) break; }
                else if (code[i] == '\'') { var m = Regex.Match(code.Substring(i, Math.Min(10, code.Length - i)), @"^'(\\.[0-9a-fA-F]*|[^\\])'"); if (m.Success) i += m.Length - 1; }
                else if (StartsString(code, i)) i = Read(code, i, found);
            }
            return found;
        }

        private static bool StartsString(string code, int i) => Regex.IsMatch(code.Substring(i, Math.Min(3, code.Length - i)), @"^[$@]{0,2}""");

        private static int Read(string code, int start, List<(int, bool, string)> found)
        {
            var i = start;
            while (code[i] != '"') i++;
            var prefix = code.Substring(start, i - start);
            bool format = prefix.Contains("$"), verbatim = prefix.Contains("@");
            var text = new StringBuilder();
            var holes = 0;
            for (i++; ; i++)
            {
                if (code[i] == '"') { if (verbatim && code[i + 1] == '"') { text.Append('"'); i++; continue; } break; }
                if (code[i] == '\\' && !verbatim) { i++; if (code[i] == 'u') { text.Append((char)Convert.ToInt32(code.Substring(i + 1, 4), 16)); i += 4; } else text.Append(code[i] == 'n' ? '\n' : code[i]); continue; }
                if (!format || code[i] != '{' || code[i + 1] == '{') { text.Append(code[i]); if (format && code[i] == '{') text.Append(code[++i]); continue; }

                var (depth, brackets, colon, conditional) = (1, 0, -1, false);
                for (i++; ; i++)
                {
                    if (StartsString(code, i)) { i = Read(code, i, found); continue; }
                    var c = code[i];
                    if (c == '(' || c == '[') brackets++;
                    if (c == ')' || c == ']') brackets--;
                    if (c == '{') depth++;
                    if (c == '}' && --depth == 0) break;
                    if (brackets == 0 && depth == 1 && c == '?') conditional = true;
                    if (brackets == 0 && depth == 1 && c == ':' && colon < 0 && !conditional) colon = i;
                }
                text.Append('{').Append(holes++).Append(colon < 0 ? "" : code.Substring(colon, i - colon)).Append('}');
            }
            found.Add((start, format, text.ToString()));
            return i;
        }
    }
}
