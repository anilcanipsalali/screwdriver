using System.Collections.Generic;
using System.Linq;

namespace Screwdriver.ViewModels
{
    public enum ResultKind { Installed, PendingReboot, RolledBack, BackedUp, Removed, Unchanged, Problem, Failed }

    /// <summary>Sonuç ekranındaki tek sürücü.</summary>
    public sealed class ResultItem
    {
        public ResultItem(string name, string detail, ResultKind kind)
        {
            Name = name;
            Detail = detail;
            Kind = kind;
        }

        public string Name { get; }
        public string Detail { get; }
        public ResultKind Kind { get; }
        /// <summary>Sorun çıkaran sürücünün geçmiş kaydı; varsa satırda geri dönme düğmesi görünür.</summary>
        public HistoryRow? Rollback { get; set; }
        public bool Succeeded => Kind == ResultKind.Installed || Kind == ResultKind.PendingReboot || Kind == ResultKind.RolledBack || Kind == ResultKind.BackedUp || Kind == ResultKind.Removed;
        public string Tone => Succeeded ? "good" : Kind == ResultKind.Failed || Kind == ResultKind.Problem ? "bad" : "muted";
        public string Icon => ResultReport.IconFor(Tone);
        public string Label => Kind switch
        {
            ResultKind.Installed => "Kuruldu",
            ResultKind.PendingReboot => "Yeniden başlatma bekliyor",
            ResultKind.RolledBack => "Geri alındı",
            ResultKind.BackedUp => "Yedeklendi",
            ResultKind.Removed => "Silindi",
            ResultKind.Unchanged => "Değişmedi",
            ResultKind.Problem => "Sorun var",
            _ => "Başarısız",
        };
    }

    /// <summary>Kurulum ya da geri alma bitince gösterilen sonuç ekranı.</summary>
    public sealed class ResultReport
    {
        private ResultReport(string title, string subtitle, string tone, IReadOnlyList<ResultItem> items, IReadOnlyList<string> notes, bool reboot)
        {
            Title = title;
            Subtitle = subtitle;
            Tone = tone;
            Items = items;
            Notes = notes;
            RebootRequired = reboot;
        }

        public string Title { get; }
        public string Subtitle { get; }
        /// <summary>good, warn, bad veya muted.</summary>
        public string Tone { get; }
        public string Icon => IconFor(Tone);
        public IReadOnlyList<ResultItem> Items { get; }
        public IReadOnlyList<string> Notes { get; }
        public bool RebootRequired { get; }
        /// <summary>Geri dönme düğmesi öne çıksın diye kapatma düğmesi geri planda kalır.</summary>
        public bool OffersRollback => Items.Any(i => i.Rollback != null);
        /// <summary>"Klasörü aç" düğmesinin göstereceği yer; yoksa null.</summary>
        public string? FolderPath { get; private set; }

        public static ResultReport ForInstall(IReadOnlyList<ResultItem> items, IReadOnlyList<string> notes, bool reboot)
        {
            var good = items.Count(i => i.Succeeded);
            var failed = items.Count(i => i.Kind == ResultKind.Failed);
            var problem = items.Count(i => i.Kind == ResultKind.Problem);
            var unchanged = items.Count - good - failed - problem;

            string title;
            if (good == items.Count) title = good == 1 ? "Sürücü başarıyla kuruldu" : $"{good} sürücü başarıyla kuruldu";
            else if (items.Count == 1) title = problem == 1 ? "Sürücü kuruldu ama aygıt çalışmıyor" : failed == 1 ? "Sürücü kurulamadı" : "Sürücü değiştirilmedi";
            else
            {
                title = string.Join(", ", new[] { (good, "kuruldu"), (problem, "sorun çıkardı"), (failed, "kurulamadı"), (unchanged, "değişmedi") }
                    .Where(p => p.Item1 > 0).Select(p => $"{p.Item1} sürücü {p.Item2}"));
            }

            var subtitle = problem > 0 ? ProblemAdvice(items, reboot)
                : failed > 0 ? "Kurulamayanlar listede kaldı; yeniden deneyebilirsiniz."
                : good == 0 ? (unchanged == 1 ? "Bu paket bir daha önerilmeyecek." : "Bu paketler bir daha önerilmeyecek.")
                : reboot ? ""
                : good == 1 ? "Windows aygıtta sorun bildirmiyor. Yapmanız gereken başka bir şey yok."
                : "Windows aygıtlarda sorun bildirmiyor. Yapmanız gereken başka bir şey yok.";
            var tone = failed + problem > 0 ? (good > 0 ? "warn" : "bad") : good > 0 ? "good" : "muted";

            // Önce ilgilenilmesi gerekenler.
            return new ResultReport(title, subtitle, tone, FailedFirst(items), notes, reboot);
        }

        private static string ProblemAdvice(IEnumerable<ResultItem> items, bool reboot) =>
            reboot ? "Önce bilgisayarı yeniden başlatın. Sorun sürerse Geçmiş sekmesinden önceki sürücüye dönün."
            : items.Any(i => i.Rollback != null) ? "Önceki sürücüye dönmeniz önerilir."
            : "Bilgisayarı yeniden başlatıp yeniden tarayın.";

        public static ResultReport ForRollback(ResultItem item, IReadOnlyList<string> notes, bool reboot) => item.Kind == ResultKind.Problem
            ? new ResultReport("Önceki sürücüye dönüldü ama aygıt çalışmıyor", "Bilgisayarı yeniden başlatıp yeniden tarayın.", "bad", new[] { item }, notes, reboot)
            : item.Succeeded
            ? new ResultReport("Önceki sürücüye dönüldü", "Geri alınan paket bir daha önerilmeyecek.", "good", new[] { item }, notes, reboot)
            : new ResultReport("Önceki sürücüye dönülemedi", "", "bad", new[] { item }, notes, reboot);

        public static ResultReport ForBackup(IReadOnlyList<ResultItem> items, string folder, string size, IReadOnlyList<string> notes)
        {
            var good = items.Count(i => i.Succeeded);
            var failed = items.Count - good;
            return new ResultReport($"{good} sürücü yedeklendi" + (failed > 0 ? $", {failed} sürücü yedeklenemedi" : ""), $"{size} · {folder}",
                failed > 0 ? "warn" : "good", FailedFirst(items), notes, reboot: false) { FolderPath = folder };
        }

        public static ResultReport ForCleanup(IReadOnlyList<ResultItem> items, string freed, IReadOnlyList<string> notes)
        {
            var good = items.Count(i => i.Succeeded);
            var failed = items.Count - good;
            var title = good == 0 ? "Eski sürücüler silinemedi" : $"{good} eski sürücü silindi" + (failed > 0 ? $", {failed} tanesi yerinde kaldı" : "");
            return new ResultReport(title, good > 0 && freed.Length > 0 ? $"{freed} yer açıldı." : "", failed == 0 ? "good" : good > 0 ? "warn" : "bad", FailedFirst(items), notes, reboot: false);
        }

        /// <param name="completed">Geri yükleme sonuna kadar çalıştı mı?</param>
        public static ResultReport ForRestore(IReadOnlyList<ResultItem> items, IReadOnlyList<string> notes, bool reboot, bool completed)
        {
            var good = items.Count(i => i.Succeeded);
            var problem = items.Count(i => i.Kind == ResultKind.Problem);
            var failed = items.Count - good - problem;
            if (!completed) return new ResultReport("Geri yükleme tamamlanamadı", "Son durumu görmek için yeniden tarayın.", "bad", FailedFirst(items), notes, reboot);
            if (items.Count == 0)
                return new ResultReport("Sürücüler zaten yerinde", "Aygıtlarınız yedektekiyle aynı ya da daha yeni sürücüleri kullanıyor; hiçbiri değişmedi.", "good", items, notes, reboot);
            var title = string.Join(", ", new[] { (good, "aygıtın sürücüsü geri yüklendi"), (problem, "aygıt sorun bildiriyor"), (failed, "paket eklenemedi") }
                .Where(p => p.Item1 > 0).Select(p => $"{p.Item1} {p.Item2}"));
            return new ResultReport(title, problem > 0 ? ProblemAdvice(items, reboot) : "", failed + problem == 0 ? "good" : good > 0 ? "warn" : "bad", FailedFirst(items), notes, reboot);
        }

        private static IReadOnlyList<ResultItem> FailedFirst(IReadOnlyList<ResultItem> items) =>
            items.OrderBy(i => i.Kind == ResultKind.Problem ? 0 : i.Kind == ResultKind.Failed ? 1 : 2).ToList();

        // Segoe Fluent Icons / Segoe MDL2 Assets ortak simgeleri.
        internal static string IconFor(string tone) => tone switch
        {
            "good" => "\uE73E",
            "bad" => "\uE711",
            "warn" => "\uE7BA",
            _ => "\uE738",
        };
    }
}
