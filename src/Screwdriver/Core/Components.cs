using System;
using System.Collections.Generic;
using System.Linq;

namespace Screwdriver.Core
{
    public enum ComponentKind { VisualCpp, DotNet, Java }

    /// <summary>Unknown: henüz ya da hiç denetlenemedi. SelfManaged: sürümünü biz denetlemiyoruz.</summary>
    public enum ComponentState { Unknown, UpToDate, UpdateAvailable, Unsupported, SelfManaged }

    /// <summary>Programların çalışmak için kullandığı, bilgisayarda kurulu ortak bileşen.</summary>
    public sealed class InstalledComponent
    {
        /// <summary>vc-x64, dotnet-10.0-x64 veya java-…; yönetici sürecine yalnızca bu gider.</summary>
        public string Id { get; set; } = "";
        public ComponentKind Kind { get; set; }
        public string Name { get; set; } = "";
        /// <summary>x64 veya x86.</summary>
        public string Architecture { get; set; } = "";
        /// <summary>.NET'te 10.0 gibi ana sürüm.</summary>
        public string Channel { get; set; } = "";
        public Version Version { get; set; } = new Version(0, 0);
        /// <summary>.NET'in kurulu parçaları: runtime, aspnetcore-runtime, windowsdesktop.</summary>
        public Dictionary<string, Version> Parts { get; set; } = new Dictionary<string, Version>();

        public ComponentState State { get; set; }
        public Version? Latest { get; set; }
        public DateTime? EndOfSupport { get; set; }
        /// <summary>Üreticinin sayfası; yoksa boş.</summary>
        public string Url { get; set; } = "";
    }

    /// <summary>Üreticilerin yayımladığı son sürümler.</summary>
    public sealed class ComponentVersions
    {
        public string At { get; set; } = "";
        /// <summary>x64 / x86 → sürüm.</summary>
        public Dictionary<string, string> VisualCpp { get; set; } = new Dictionary<string, string>();
        public List<Channel> DotNet { get; set; } = new List<Channel>();

        public sealed class Channel
        {
            public string Name { get; set; } = "";
            public string Latest { get; set; } = "";
            /// <summary>yyyy-MM-dd; bilinmiyorsa boş.</summary>
            public string EndOfSupport { get; set; } = "";
        }
    }

    public static class ComponentRules
    {
        /// <summary>Son sürümleri kurulu bileşenlerle karşılaştırır. Bilinmeyen bir şey için güncelleme önerilmez.</summary>
        public static void Apply(IEnumerable<InstalledComponent> components, ComponentVersions? latest, DateTime today)
        {
            foreach (var c in components)
            {
                if (c.Kind == ComponentKind.Java)
                {
                    c.EndOfSupport = JavaEndOfSupport(c.Version.Major);
                    c.State = c.EndOfSupport <= today ? ComponentState.Unsupported : ComponentState.SelfManaged;
                    continue;
                }
                (c.State, c.Latest) = (ComponentState.Unknown, null);
                if (latest == null) continue;
                if (c.Kind == ComponentKind.VisualCpp)
                    c.Latest = latest.VisualCpp.TryGetValue(c.Architecture, out var vc) ? Parse(vc) : null;
                else if (latest.DotNet.FirstOrDefault(d => d.Name == c.Channel) is { } channel)
                {
                    c.EndOfSupport = DateTime.TryParse(channel.EndOfSupport, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var end) ? end : null;
                    if (c.EndOfSupport < today) { c.State = ComponentState.Unsupported; continue; }
                    c.Latest = Parse(channel.Latest);
                }
                if (c.Latest != null) c.State = c.Latest > c.Version ? ComponentState.UpdateAvailable : ComponentState.UpToDate;
            }
        }

        /// <summary>
        /// Uzun süreli desteklenmeyen Java sürümlerinin desteği altı ay sonraki sürümle biter; sürümler mart ve eylülde çıkar.
        /// Uzun süreli olanlar (8, 11, 17 ve sonra her dört sürümde bir) için null.
        /// </summary>
        public static DateTime? JavaEndOfSupport(int major) =>
            major is 8 or 11 || (major >= 17 && (major - 17) % 4 == 0) ? null
            : major < 8 ? new DateTime(2022, 7, 1) : major < 11 ? new DateTime(2018, 9, 1) : new DateTime(2022, 9, 1).AddMonths(6 * (major - 18));

        /// <summary>Karşılaştırma üç parçayla yapılır; dördüncüsü kayıt defterinde ve dosyada farklı yazılır.</summary>
        public static Version? Parse(string text) =>
            Version.TryParse(text.TrimStart('v', 'V'), out var v) && v.Build >= 0 ? new Version(v.Major, v.Minor, v.Build) : null;
    }
}
