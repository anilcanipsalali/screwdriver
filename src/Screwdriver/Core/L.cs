using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading;

namespace Screwdriver.Core
{
    /// <summary>
    /// Arayüz dili. Metinler kodda Türkçe yazılır; İngilizceleri English sözlüğünde Türkçe metnin kendisiyle aranır.
    /// Eksik çeviri uygulamayı bozmaz, Türkçesi görünür; testler eksikleri yakalar.
    /// </summary>
    public static class L
    {
        public const string System = "System", Turkish = "tr", English = "en";

        // Uygulama kültürü değiştirmeden önceki Windows ayarları.
        private static readonly bool WindowsIsTurkish = IsTurkish(CultureInfo.InstalledUICulture) || IsTurkish(CultureInfo.CurrentUICulture) || IsTurkish(CultureInfo.CurrentCulture);

        public static string Language { get; private set; } = Turkish;

        /// <param name="setting">System, tr veya en. System, Windows'un dili ya da bölgesi Türkçe ise Türkçedir.</param>
        public static void Use(string setting)
        {
            Language = setting == Turkish || (setting != English && WindowsIsTurkish) ? Turkish : English;
            var culture = CultureInfo.GetCultureInfo(Language == Turkish ? "tr-TR" : "en-US");
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = culture;
            Thread.CurrentThread.CurrentCulture = Thread.CurrentThread.CurrentUICulture = culture;
        }

        public static string T(string turkish) =>
            Language == English && EnglishTexts.All.TryGetValue(turkish, out var english) ? english : turkish;

        /// <summary>Değişken içeren metin; sözlükteki anahtarı "{0} sürücü" biçimindedir.</summary>
        public static string F(FormattableString turkish)
        {
            var arguments = turkish.GetArguments();
            return string.Format(CultureInfo.CurrentCulture, Plural(T(turkish.Format), arguments), arguments);
        }

        /// <summary>İngilizce çoğulları seçer: "{0} [0:driver|drivers]" metni 1 için driver, diğerleri için drivers verir.</summary>
        private static string Plural(string format, IReadOnlyList<object?> arguments) => Language == Turkish ? format
            : Regex.Replace(format, @"\[(\d):([^|\]]*)\|([^\]]*)\]", m =>
                Convert.ToString(arguments[m.Groups[1].Value[0] - '0'], CultureInfo.InvariantCulture) == "1" ? m.Groups[2].Value : m.Groups[3].Value);

        private static bool IsTurkish(CultureInfo culture) => culture.TwoLetterISOLanguageName == Turkish;
    }
}
