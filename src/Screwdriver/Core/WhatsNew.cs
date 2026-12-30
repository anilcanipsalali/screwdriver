using System;
using System.Collections.Generic;
using System.Linq;

namespace Screwdriver.Core
{
    /// <summary>Uygulama içinde gösterilen yenilikler. İnternet gerekmesin ve iki dilde olsun diye uygulamayla birlikte gelir.</summary>
    public static class WhatsNew
    {
        /// <summary>Yeniden eskiye. Her yeni sürümde buraya ve CHANGELOG.md'ye bir bölüm eklenir; testler unutulanı yakalar.</summary>
        public static IReadOnlyList<(Version Version, IReadOnlyList<string> Items)> All => new (Version, IReadOnlyList<string>)[]
        {
            (new Version(1, 9, 0), new[]
            {
                L.T("Çökme takibi: Windows'un kaydettiği mavi ekranlar ve ekran kartı hataları Geçmiş'te görünür. Bir sürücüden sonra çökmeler artarsa uyarır."),
                L.T("NVIDIA sürücülerinde Ne değişti? düğmesi sürüm notlarını gösterir."),
                L.T("Yedekler sıkıştırılır ve diskte yaklaşık yarı yer kaplar."),
            }),
            (new Version(1, 8, 0), new[]
            {
                L.T("Yedekten onar: üreticisinin sürücüsünü kaybeden bir aygıtın sürücüsü yedeğinizde varsa tek düğmeyle geri yüklenir."),
                L.T("Otomatik yedek: isterseniz ayda bir, sürücüler değiştiyse kendiliğinden yedek alınır."),
                L.T("Aygıt sabitleme: güncellenmesini istemediğiniz aygıtı ayrıntılarından sabitleyebilirsiniz."),
                L.T("Geri dönüş yedeklerinin boyutu görünür ve silinebilir; bekleyen yeniden başlatma hatırlatılır; haftalık denetim .NET ve Visual C++'a da bakar."),
            }),
            (new Version(1, 7, 0), new[]
            {
                L.T("NVIDIA ekran kartı sürücüleri artık uygulamadan indirilip kurulabilir. Yalnızca ekran sürücüsü kurulur, öncekine Geçmiş sekmesinden dönülebilir."),
            }),
            (new Version(1, 6, 0), new[]
            {
                L.T("Yeni Bileşenler sekmesi: kurulu .NET, Visual C++ ve Java sürümlerini gösterir, .NET ve Visual C++ için yenisini Microsoft'tan kurar, desteği bitenleri belirtir."),
                L.T("Yarıda kesilen indirmeler kaldığı yerden sürer."),
            }),
            (new Version(1, 5, 0), new[]
            {
                L.T("Tarama daha hızlı ve hiç bekletmiyor: sonuçlar hemen görünür, kalanlar arka planda tamamlanır."),
                L.T("Microsoft'un arama sınırı yüzünden bazı aygıtlarda görünen \"Denetlenemedi\" düzeltildi."),
            }),
            (new Version(1, 4, 1), new[]
            {
                L.T("Güncelle ve yeniden aç düğmesi, tarama sürerken de çalışır."),
            }),
            (new Version(1, 4, 0), new[]
            {
                L.T("Yeni temalar: Kum, Gri, Gece mavisi ve Siyah. Vurgu renkleri yenilendi; İndigo ve Gri eklendi."),
                L.T("Yedekleme, son yedek aldığınız klasörden başlar."),
            }),
            (new Version(1, 3, 1), new[]
            {
                L.T("Yedek klasöründeki kayıt dosyasının adı artık İngilizce: backup.json. Eski yedekleriniz de okunur."),
            }),
            (new Version(1, 3, 0), new[]
            {
                L.T("Yedekten geri yüklerken istediğiniz sürücüleri seçebilirsiniz; her birinin yanında sizde kurulu olup olmadığı yazar."),
                L.T("Yedeği doğrula düğmesi, dosyaların eksik ya da bozuk olmadığını ve imzaların geçerli olduğunu denetler."),
                L.T("Güncellemelerden sonra yenilikler bu pencerede görünür."),
            }),
            (new Version(1, 2, 0), new[]
            {
                L.T("Tüm aygıtlar sekmesinde bir aygıta tıklayınca sürücüsünün ayrıntıları ve geçmişi açılır."),
                L.T("Arama kutusu (Ctrl+F) Windows'la gelen aygıtlarda da arar."),
                L.T("Anakart modeli ve BIOS sürümü gösterilir."),
                L.T("Hata bildirirken paylaşmak için kişisel bilgi içermeyen bir sorun raporu hazırlanabilir."),
            }),
        };

        /// <param name="last">Kullanıcının en son gördüğü sürüm; bilinmiyorsa yalnızca en yeni bölüm gösterilir.</param>
        public static IReadOnlyList<(Version Version, IReadOnlyList<string> Items)> Since(Version? last) =>
            last == null ? All.Take(1).ToList() : All.Where(v => v.Version > last).ToList();
    }
}
