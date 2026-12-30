# Screwdriver

[![Tests](https://github.com/anilcanipsalali/screwdriver/actions/workflows/tests.yml/badge.svg)](https://github.com/anilcanipsalali/screwdriver/actions/workflows/tests.yml) · [English](README.md)

Windows sürücülerini Microsoft'un kendi kaynaklarından güncelleyen, reklamsız ve küçük bir masaüstü uygulaması. Arka planda çalışan hizmeti, başlangıç kaydı, hesabı ya da telemetrisi yoktur; istenirse açılan haftalık denetim yalnızca çalıştığı sürece bellektedir.

## Nasıl çalışır?

1. Takılı aygıtlar ve kurulu sürücüleri okunur (yönetici izni gerekmez).
2. Üretici sürücüsü kullanan ve sürücüsü eksik aygıtlar [Microsoft Update Catalog](https://www.catalog.update.microsoft.com/) üzerinde aranır.
3. Windows Update'in bu bilgisayara özel önerileri de sorulur. Bunlar listede işaretli gelir; yalnızca katalogda bulunanları siz seçersiniz.
4. Kurulumda tek bir yönetici izni istenir. Paket Microsoft'tan indirilir, SHA-256 özeti doğrulanır, istenirse geri yükleme noktası oluşturulur ve sürücü `pnputil` ile kurulur. İmza denetimini Windows yapar.
5. Kurulumdan sonra aygıtın çalıştığına bakılır: sorun kodu birkaç saniye izlenir, aygıta toparlanması için 30 saniyeye kadar süre tanınır. Aygıt sorun bildirirse sonuç ekranı önceki sürücüye dönmeyi önerir. Sonradan çıkan sorunlar her taramada yakalanır. Windows'un fark etmediği sorunlar (ör. ses gelmemesi) görülemez.
6. Kurulum bitince sonuç ekranı hangi sürücülerin kurulduğunu, hangilerinin neden kurulamadığını gösterir. Kurulanlar listeden çıkar.
7. Geçmiş sekmesinden önceki sürücüye dönülebilir. Güncellenen sürücünün eskisi önceden `C:\ProgramData\Screwdriver\backups` altına yedeklenir; aygıt başına son iki yedek tutulur.

## Yedekleme

Yedek ve temizlik sekmesi, üretici sürücülerini seçilen klasöre `pnputil /export-driver` ile çıkarır (yönetici izni gerekmez). Kullanılan tüm paketler ile takılı olmayan aygıtların en yeni paketi alınır; aynı paketin eski kopyaları ve Windows'la gelen Microsoft paketleri alınmaz. Uygulamanın kendisi de yedeğe konur, böylece format sonrasında internet olmadan geri yüklenebilir. Yedek, uygulama olmadan da Aygıt Yöneticisi'nin "Sürücüyü güncelleştir" seçeneğiyle kullanılabilir.

Geri yükleme yönetici izni ister ve aygıtta daha yeni bir sürücü varsa onu değiştirmez. Yedek klasörü seçilince içindekiler listelenir; yalnızca istenen paketler yüklenebilir.

Otomatik yedek (varsayılan olarak kapalı) her ayın ilk günü Görev Zamanlayıcı ile penceresiz çalışır. Klasördeki en yeni yedek bugünkü paketlerle aynıysa yenisi alınmaz. Yalnızca bu görevin aldığı yedekler silinir ve son ikisi tutulur; içine başka dosya konmuş ya da başka bilgisayara ait klasörlere dokunulmaz.

Sürücüsüz kalan bir aygıtın (kod 1, 18, 28) sürücüsü bilinen yedeklerden birinde varsa Tüm aygıtlar sekmesinde "Yedekten onar" düğmesi çıkar. Üreticinin sürücüsü kalkınca Windows çoğu zaman kendi genel sürücüsünü koyar; yedek alınırken kullanılan paket artık Windows'ta yoksa bu aygıtlar için de önerilir. Sürücüsü olup da çalışmayan aygıtlarda bunun yerine Geçmiş'teki geri dönüş kullanılır.

Yedekler NTFS disklerde Windows'un kendi dosya sıkıştırmasıyla (`compact /exe:xpress16k`) küçültülür; ölçümde 3,0 GB'lık yedek 1,5 GB'a indi. Dosyalar her programda eskisi gibi açılır, başka diske kopyalanınca kendiliğinden açılmış olur.

Yedeği doğrula, dosyaların SHA-256 özetini `backup.json` ile, imza dosyalarını Windows'un kendi denetimiyle karşılaştırır. 1.3.0'dan önceki yedeklerde özet bulunmadığı için yalnızca boyutlara ve imzalara bakılır.

Bir paket ancak mimarisi ve Windows sürümü uyuyorsa, aygıtı kurulu sürücü kadar özel bir kimlikle destekliyorsa, sürümü daha yeni ve tarihi daha eski değilse önerilir.

## Değişiklik günlüğü

Geçmiş sekmesi, bu uygulamayla yapılanların yanında başka programların değiştirdiği sürücüleri de gösterir. Her taramada sürücülerin sürümü bir öncekiyle karşılaştırılır; değişikliğin zamanı Windows'un aygıt kaydından, yapan program `setupapi.dev.log` dosyasından okunur ve bulunamazsa boş kalır. Windows'la gelen sürücüler listelenmez. Kayıtlar yalnızca bu bilgisayardadır.

## Aygıt ayrıntıları, arama ve BIOS

Tüm aygıtlar sekmesinde bir aygıta tıklayınca sürücüsünün sürümü, imzalayanı, kurulduğu an, donanım kimliği ve o aygıtın geçmişi açılır. Arama kutusu (Ctrl+F) Windows'la gelen sürücülerde de arar. Üstteki kart anakart modelini ve BIOS sürümünü gösterir, üreticinin sayfasına bağlantı verir; BIOS güncellemesi yapılmaz.

## Çökme takibi

Geçmiş sekmesi, Windows'un Sistem günlüğündeki son 90 günün mavi ekranlarını ve ekran kartı sürücüsü hatalarını da gösterir. On dakika içindeki kayıtlar tek olay sayılır. Bir sürücü değişikliğinden sonra en az iki çökme olmuş ve sıklığı öncekinin iki katını geçmişse uyarılır; önceki en az yedi gün bilinmiyorsa uyarı verilmez. Ekran kartıyla ilgili olmayan mavi ekranlar en son değişen sürücüyle karşılaştırılır. Mavi ekran kaydı olmayan ani kapanmalar listelenir ama hesaba katılmaz. Günlük yalnızca okunur, hiçbir yere gönderilmez.

## Aygıt sabitleme

Aygıtın ayrıntılarından sabitlenen model için güncelleme gösterilmez ve bildirilmez. Windows bir paketi desteklediği bütün aygıtlara kurduğu için, paketin değiştireceği aygıtlardan biri bile sabitse paket hiç önerilmez. Windows Update bundan etkilenmez.

## Bileşenler

Bileşenler sekmesi kurulu .NET, Visual C++ (2015 ve sonrası) ve Java sürümlerini listeler. .NET kendi ana sürümü içinde, Visual C++ son sürüme güncellenir; ikisi de Microsoft'un kendi kurulum dosyasıyla, imzası doğrulanarak kurulur. Kurulu olmayan bir şey önerilmez, hiçbir sürüm kaldırılmaz. Desteği bitenler yalnızca belirtilir; Java için üreticinin sayfasına bağlantı verilir. Eski Visual C++ sürümleri (2013 ve öncesi) artık güncelleme almadığı için, .NET Framework'ü de Windows Update güncellediği için listelenmez.

## Sorun raporu

Ayarlar'daki rapor, hata bildirirken paylaşılabilecek bir özettir. Kullanıcı ve bilgisayar adı, seri numarası içerebilen kimlikler ve telefon, kulaklık gibi kişisel adlar girmez. Kopyalanıp paylaşılmadıkça hiçbir yere gönderilmez.

## Sorunlu aygıtlar

Windows'un sorun bildirdiği aygıtlar Tüm aygıtlar sekmesinin başında, nedeni ve denenecek ilk adımla birlikte listelenir.

## Eski sürücü temizliği

Yedek ve temizlik sekmesi, hiçbir aygıtın kullanmadığı ve aynı paketin daha yenisi bulunan sürücü paketlerini `pnputil /delete-driver` ile siler (`/force` kullanılmaz). Tek kopya olan paketler ve Geçmiş'ten geri dönmek için gereken, otomatik yedeği olmayan sürücüler listelenmez.

## Haftalık denetim

Ayarlar sekmesindedir ve varsayılan olarak kapalıdır. Açılınca Görev Zamanlayıcı'da `ScrewdriverWeeklyCheck` görevi oluşur: uygulama seçilen gün ve saatte (varsayılan pazartesi 12.00; bilgisayar kapalıysa açıldıktan sonra) penceresiz ve yönetici izni olmadan çalışır, tarar ve kapanır. Yalnızca yeni sürücü varsa bildirim gösterir, hiçbir şeyi kendiliğinden kurmaz. Yoksayılan paketler için bildirim gelmez. Kapatınca görev ve bildirim için gereken kayıt defteri anahtarları silinir.

## Ayarlar

Dil (Türkçe, İngilizce), tema (Windows ile aynı, açık, kum, koyu, gri, gece mavisi, siyah), vurgu rengi, açılışta tarama, NVIDIA denetimi, haftalık denetim, geri yükleme noktası, Başlat menüsü kısayolu ve uygulama güncellemeleri. Ayarlar `%LOCALAPPDATA%\Screwdriver\settings.json` dosyasında tutulur.

Uygulamanın önceki adı DriverUpdater idi; o adla kaydedilen ayarlar, geçmiş, otomatik yedekler ve haftalık görev ilk kullanımda kendiliğinden taşınır. Eski yedek klasörleri de geçerlidir.

Simgenin kaynağı `src/Screwdriver/Assets/logo.svg`; 32 piksel ve altı için `logo-small.svg` kullanılır.

## Uygulamanın kendini güncellemesi

Açılışta GitHub'daki en son sürüme bakılır. Kullanıcı isterse yeni `Screwdriver.exe` indirilir, GitHub'ın verdiği SHA-256 özetiyle doğrulanır ve çalışan dosyanın yerine konur; kendiliğinden hiçbir şey kurulmaz. Dosya ayrıca imzalanmadığı için güvenlik GitHub hesabına dayanır. **Bu özellik yalnızca depo herkese açıksa çalışır.**

Yeni sürüm yayımlamak için `Directory.Build.props` içindeki sürümü artırın, `CHANGELOG.md` ve `Core/WhatsNew.cs` dosyalarına o sürümün bölümünü ekleyin ve aynı numarayla etiket gönderin; testler geçerse sürüm GitHub'da kendiliğinden oluşur:

```powershell
git tag v1.1.0
```

```powershell
git push origin v1.1.0
```

Uygulama henüz winget listesinde değil. İleride başvurmak için manifestleri üretip doğrulamak (sürüm yayımlandıktan sonra):

```powershell
.\packaging\New-WingetManifest.ps1 -Version 1.2.0
```

winget ile kurulan kopya kendini güncellemez; `winget upgrade Screwdriver` önerir.

## Çeviri

Metinler kodda Türkçe yazılır (`L.T("…")`, `L.F($"…")`, XAML'de `{l:Localize '…'}`); İngilizceleri `Core/EnglishTexts.cs` içindedir. Eksik çeviri testlerde hata verir.

## Sınırlar

- NVIDIA, AMD ve Intel ekran kartı sürücüleri kataloğa üretici sitesinden sonra gelir. NVIDIA için en yeni Game Ready sürümü ayrıca NVIDIA'nın arama servisinden sorulur ve istenirse kurulur. Paketten Windows'un `tar` aracıyla yalnızca ekran sürücüsü çıkarılır; NVIDIA'nın kurulum programı, HDMI/DisplayPort ses sürücüsünü kaldırdığı için çalıştırılmaz. `tar` LZMA desteklemiyorsa (Windows 10 ve ilk Windows 11'ler) yalnızca indirme sayfası gösterilir; bu servis belgelenmemiştir, değişirse denetim sessizce sonuç vermez. Kurulum 10 GB boş yer ister; yeni sürücü ve öncekinin yedeği bunun yaklaşık 6 GB'ını kullanmaya devam eder. Diğerleri için Tüm aygıtlar sekmesinde üretici sayfasına bağlantı vardır.
- BIOS/donanım yazılımı ve üreticiye özel kurulum programları kapsam dışıdır.
- Katalogda resmi bir API yoktur; Microsoft sayfa yapısını değiştirirse aygıtlar "Denetlenemedi" görünür ve `Core/CatalogParser.cs` güncellenmelidir.
- Katalog çok sık aramayı birkaç dakika engeller. Uygulama önce aygıt başına tek arama yapar ve sonuçları gösterir; kalan aramaları arka planda, gerekirse bekleyerek tamamlar. Sonuçlar 6 saat, boş sonuçlar 7 gün saklanır; yenisi alınamazsa eskisi gösterilir.

## Gizlilik

Microsoft'a yalnızca donanım model kimlikleri (ör. `PCI\VEN_8086&DEV_15F3`) gönderilir; seri numarası içerebilen aygıt örnek kimlikleri gönderilmez. NVIDIA denetimi açıksa NVIDIA'ya yalnızca ekran kartı modelinin numarası gider. Uygulama güncellemesi denetimi açıksa GitHub'a yalnızca sürüm sorusu gider.

## Derleme

.NET SDK 6 veya üstü gerekir. Çıktı, Windows 11'de hazır bulunan .NET Framework 4.8 ile çalışan tek bir `.exe` dosyasıdır.

```powershell
dotnet test -c Release
```

```powershell
dotnet build src/Screwdriver -c Release -o dist
```

Arayüz açmadan rapor almak için (`--no-wu` Windows Update denetimini atlar):

```powershell
.\dist\Screwdriver.exe --report report.txt
```

## Lisans

[GPL-3.0](LICENSE). Kodu herkes kullanabilir ve değiştirebilir; değiştirip dağıtanlar kendi kodlarını da aynı lisansla açmak zorundadır. Hiçbir garanti verilmez. İmza ve gizlilik politikaları: [CODE_SIGNING.md](CODE_SIGNING.md), [PRIVACY.md](PRIVACY.md).
