using System;
using System.Globalization;
using System.Linq;
using Microsoft.Win32;
using Screwdriver.Core;

namespace Screwdriver.Services
{
    /// <summary>
    /// Anakart ve BIOS bilgisi. Yalnızca gösterilir: yarıda kalan bir BIOS güncellemesi bilgisayarı açılmaz hâle getirebileceği için
    /// güncelleme üreticinin kendi aracına bırakılır.
    /// </summary>
    public sealed class FirmwareInfo
    {
        // Üreticilerin doldurmayı unuttuğu alanlar.
        private static readonly string[] Placeholders = { "", "system product name", "to be filled by o.e.m.", "default string", "not applicable", "o.e.m." };

        public string Model { get; private set; } = "";
        public string Manufacturer { get; private set; } = "";
        public string Version { get; private set; } = "";
        public DateTime? Date { get; private set; }
        /// <summary>Üreticinin destek sayfası; üretici tanınmıyorsa null.</summary>
        public string? SupportUrl { get; private set; }

        public static FirmwareInfo Read()
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
            string Text(string name) => (key?.GetValue(name) as string ?? "").Trim();
            return Create(Text("SystemManufacturer"), Text("SystemProductName"), Text("BaseBoardManufacturer"), Text("BaseBoardProduct"), Text("BIOSVersion"), Text("BIOSReleaseDate"));
        }

        /// <summary>Hazır bilgisayarlarda ürün adı, toplama bilgisayarlarda anakart adı kullanıcıya daha çok şey anlatır.</summary>
        public static FirmwareInfo Create(string systemMaker, string system, string boardMaker, string board, string version, string date)
        {
            var useSystem = !IsPlaceholder(system);
            var maker = useSystem && !IsPlaceholder(systemMaker) ? systemMaker : IsPlaceholder(boardMaker) ? systemMaker : boardMaker;
            var info = new FirmwareInfo
            {
                Model = useSystem ? system : IsPlaceholder(board) ? "" : board,
                Manufacturer = IsPlaceholder(maker) ? "" : maker,
                Version = version,
                Date = DateTime.TryParseExact(date, "MM/dd/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null,
            };
            info.SupportUrl = Support(info.Manufacturer, info.Model);
            return info;
        }

        private static bool IsPlaceholder(string text) => Placeholders.Contains(text.ToLowerInvariant());

        private static string? Support(string maker, string model)
        {
            bool Is(string name) => maker.StartsWith(name, StringComparison.OrdinalIgnoreCase);
            return Is("ASUS") ? "https://www.asus.com/searchresult?searchType=support&page=1&searchKey=" + Uri.EscapeDataString(model)
                : Is("Micro-Star") || Is("MSI") ? "https://www.msi.com/support/download"
                : Is("Gigabyte") ? "https://www.gigabyte.com/Support"
                : Is("ASRock") ? "https://www.asrock.com/support/index.asp"
                : Is("Dell") || Is("Alienware") ? "https://www.dell.com/support/home"
                : Is("HP") || Is("Hewlett") ? "https://support.hp.com/drivers"
                : Is("Lenovo") ? "https://support.lenovo.com"
                : Is("Acer") ? "https://www.acer.com/support"
                : null;
        }
    }
}
