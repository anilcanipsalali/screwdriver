using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace Screwdriver.Tests
{
    public class FileNameTests
    {
        /// <summary>Uygulamanın oluşturduğu dosyalar; yeni bir ad eklenirse İngilizce olduğundan emin olunup buraya yazılır.</summary>
        private static readonly string[] Known =
        {
            "auto-backup.json", "backup.json", "changes.json", "components.json", "drivers.json", "history.json", "last-check.json", "nvidia.json", "search-cache.json", "settings.json", "icon.png", "Screwdriver.lnk",
            "yedek.json", // yalnızca eski yedekleri okumak için
        };

        [Fact]
        public void Files_created_by_the_app_have_english_names()
        {
            var sources = Directory.GetFiles(Path.Combine(Here(), "..", "..", "src", "Screwdriver"), "*.cs", SearchOption.AllDirectories).Where(f => !Regex.IsMatch(f, @"[\\/](obj|bin)[\\/]"));
            var names = sources.SelectMany(f => Regex.Matches(File.ReadAllText(f), @"""([\w-]+\.(?:json|png|lnk|txt|log|csv))""").Cast<Match>()).Select(m => m.Groups[1].Value).Distinct();
            Assert.Empty(names.Except(Known));
        }

        private static string Here([CallerFilePath] string here = "") => Path.GetDirectoryName(here)!;
    }
}
