using System;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Screwdriver.Core
{
    /// <summary>
    /// Arama kutusu için dilden bağımsız eşleştirme. Türkçede I'nın küçüğü ı olduğu için sıradan karşılaştırma "intel" yazınca
    /// Intel'i bulamaz; burada ı/i, ş/s gibi harfler aynı sayılır.
    /// </summary>
    public static class SearchText
    {
        /// <param name="query">Boşlukla ayrılan her sözcük metinde geçmelidir.</param>
        public static bool Matches(string text, string query)
        {
            var folded = Fold(text);
            return Fold(query).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).All(word => folded.IndexOf(word, StringComparison.Ordinal) >= 0);
        }

        private static string Fold(string text) => string.Concat(text.Replace('ı', 'i').Replace('İ', 'I').Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)).ToLowerInvariant();
    }
}
