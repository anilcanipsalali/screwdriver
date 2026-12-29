using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Screwdriver.Core;

namespace Screwdriver.Services
{
    public static class ScanReport
    {
        public static string Create(IReadOnlyList<DeviceResult> results, string windowsUpdateState)
        {
            var text = new StringBuilder();
            text.AppendLine(L.F($"Sürücü taraması - {DateTime.Now:g} - Windows yapı {Environment.OSVersion.Version.Build}"));
            text.AppendLine($"Windows Update: {windowsUpdateState}");
            foreach (var group in results.GroupBy(r => r.Status).OrderBy(g => g.Key == DeviceStatus.UpdateAvailable ? 0 : (int)g.Key + 1))
            {
                text.AppendLine().AppendLine($"[{group.Key}] {group.Count()}");
                if (group.Key == DeviceStatus.NotChecked) continue;
                foreach (var r in group.OrderBy(r => r.Device.Name))
                {
                    var d = r.Device;
                    text.Append($"  {d.Name} | {d.Provider} | {d.DriverVersion} ({d.DriverDate:yyyy-MM-dd})");
                    if (r.Update != null)
                        text.Append($" -> {r.Update.Details.Version} ({r.Update.Details.VersionDate:yyyy-MM-dd}) | {r.Update.Details.Title} | {r.Update.Details.UpdateId}{(r.Update.OfferedByWindowsUpdate ? " | WU" : "")}");
                    if (r.Error != null) text.Append(" | " + r.Error);
                    text.AppendLine();
                }
            }
            return text.ToString();
        }
    }
}
