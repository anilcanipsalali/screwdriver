using System;
using System.IO;

namespace Screwdriver.Services
{
    /// <summary>Uygulamanın önceki adıyla (DriverUpdater) kaydettiği verileri yeni adına taşır.</summary>
    public static class Migration
    {
        public const string OldName = "DriverUpdater", NewName = "Screwdriver";

        /// <summary>Ayarlar ve arama önbelleği. Ayarlar okunmadan önce çağrılmalıdır.</summary>
        public static void MoveUserData() => MoveFolder(Environment.SpecialFolder.LocalApplicationData);

        /// <summary>Kurulum geçmişi ve otomatik yedekler. Yalnızca yöneticiler yazabildiği için yükseltilmiş süreç taşır.</summary>
        public static void MoveSharedData() => MoveFolder(Environment.SpecialFolder.CommonApplicationData);

        /// <summary>Taşıma henüz yapılmadıysa eski klasörü verir; böylece geçmiş hiçbir aşamada kaybolmuş görünmez.</summary>
        public static string SharedFolder
        {
            get
            {
                var (old, now) = Folders(Environment.SpecialFolder.CommonApplicationData);
                return !Directory.Exists(now) && Directory.Exists(old) ? old : now;
            }
        }

        /// <returns>Yeni klasör zaten varsa ya da eskisi yoksa false.</returns>
        public static bool MoveFolder(string old, string now)
        {
            if (Directory.Exists(now) || !Directory.Exists(old)) return false;
            try { Directory.Move(old, now); return true; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return false; }
        }

        private static void MoveFolder(Environment.SpecialFolder root)
        {
            var (old, now) = Folders(root);
            MoveFolder(old, now);
        }

        private static (string Old, string New) Folders(Environment.SpecialFolder root)
        {
            var path = Environment.GetFolderPath(root);
            return (Path.Combine(path, OldName), Path.Combine(path, NewName));
        }
    }
}
