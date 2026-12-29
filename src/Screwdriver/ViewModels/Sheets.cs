using System;
using System.Collections.Generic;
using System.Linq;
using Screwdriver.Core;
using Screwdriver.Services;

namespace Screwdriver.ViewModels
{
    /// <summary>Pencerenin üstünde açılan bilgi sayfası.</summary>
    public abstract class Sheet
    {
        public abstract string Title { get; }
        public abstract string Subtitle { get; }
        public abstract string CopyLabel { get; }
        /// <summary>Kopyalanacak bir şey yoksa boş.</summary>
        public abstract string CopyText { get; }
        public abstract string LinkLabel { get; }
        /// <summary>Bağlantı yoksa boş.</summary>
        public abstract string LinkUrl { get; }
        public bool CanCopy => CopyText.Length > 0;
        public bool HasLink => LinkUrl.Length > 0;
    }

    public sealed class DeviceDetails : Sheet
    {
        private readonly InstalledDevice _device;

        /// <param name="package">Aygıtın üretici paketi; Windows'la gelen sürücülerde ya da depo okunmadıysa null.</param>
        public DeviceDetails(DeviceResult result, DriverPackage? package, IEnumerable<HistoryRow> history)
        {
            var d = _device = result.Device;
            Icon = DeviceClasses.Icon(d.DeviceClass);
            HasProblem = d.ProblemCode != 0 && ProblemRow.Applies(d);
            Status = d.ProblemCode == 0 ? L.T("Windows bu aygıtta sorun bildirmiyor.")
                : HasProblem ? HealthCheck.Describe(d.ProblemCode) + " " + HealthCheck.Advise(d.ProblemCode)
                : L.F($"Aygıt şu an kullanılmıyor (kod {d.ProblemCode}).");
            var thirdParty = d.InfName.StartsWith("oem", StringComparison.OrdinalIgnoreCase);
            Fields = new[]
            {
                (L.T("Tür"), DeviceClasses.Label(d.DeviceClass)),
                (L.T("Sürücüyü yapan"), d.Provider),
                (L.T("Sürüm"), d.HasDriver ? d.DriverVersion!.ToString() : L.T("Sürücü yok")),
                (L.T("Sürücü tarihi"), $"{d.DriverDate:d MMMM yyyy}"),
                (L.T("Bu aygıta kuruldu"), $"{d.InstallDate:d MMMM yyyy HH:mm}"),
                (L.T("İmzalayan"), thirdParty ? package?.Signer ?? "" : d.HasDriver ? "Microsoft Windows" : ""),
                (L.T("Sürücü dosyası"), package == null ? d.InfName : $"{d.InfName} ({package.OriginalName})" + (package.SizeBytes > 0 ? " · " + UpdateRow.SizeText(package.SizeBytes) : "")),
                (L.T("Denetim"), DeviceRow.StatusText(result.Status)),
            }.Where(f => f.Item2.Trim().Length > 0).Select(f => new KeyValuePair<string, string>(f.Item1, f.Item2)).ToList();
            History = history.Where(h => h.DeviceName == d.Name).ToList();
        }

        public string Icon { get; }
        public string Status { get; }
        public bool HasProblem { get; }
        public IReadOnlyList<KeyValuePair<string, string>> Fields { get; }
        public IReadOnlyList<HistoryRow> History { get; }
        public bool HasHistory => History.Count > 0;
        /// <summary>Model kimliği; seri numarası içermez.</summary>
        public string HardwareId => _device.HardwareIds.Count > 1 ? _device.HardwareIds[1] : _device.HardwareIds.FirstOrDefault() ?? "";

        public override string Title => _device.Name;
        public override string Subtitle => "";
        public override string CopyLabel => L.T("Donanım kimliğini kopyala");
        public override string CopyText => HardwareId;
        public override string LinkLabel => L.T("Katalogda ara");
        public override string LinkUrl => HardwareId.Length == 0 || !UpdateMatcher.IsCheckable(_device) ? "" : "https://www.catalog.update.microsoft.com/Search.aspx?q=" + Uri.EscapeDataString(HardwareId);
    }

    public sealed class ReportSheet : Sheet
    {
        public ReportSheet(string text) => CopyText = text;
        public override string Title => L.T("Sorun raporu");
        public override string Subtitle => L.T("Kullanıcı ve bilgisayar adınız ile seri numaraları raporda yer almaz. Yine de paylaşmadan önce göz atın.");
        public override string CopyLabel => L.T("Raporu kopyala");
        public override string CopyText { get; }
        public override string LinkLabel => L.T("GitHub'da bildir");
        // Rapor adrese eklenmez; ne paylaşacağına kullanıcı yapıştırarak karar verir.
        public override string LinkUrl => AppUpdater.Repository + "/issues/new?template=bug_report.md";
    }
}
