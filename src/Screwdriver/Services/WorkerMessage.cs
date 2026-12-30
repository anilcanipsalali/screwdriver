namespace Screwdriver.Services
{
    /// <summary>Yükseltilmiş süreçten arayüze giden tek satırlık durum iletisi.</summary>
    public sealed class WorkerMessage
    {
        /// <summary>progress, warning, result veya done.</summary>
        public string Kind { get; set; } = "";
        public string UpdateId { get; set; } = "";
        public string Text { get; set; } = "";
        /// <summary>Yedekten geri yüklemede sonucun ait olduğu aygıt ya da paket.</summary>
        public string Name { get; set; } = "";
        public int Percent { get; set; }
        /// <summary>installed, problem (kuruldu ama aygıt sorun bildiriyor), unchanged, removed, cancelled veya failed.</summary>
        public string Outcome { get; set; } = "";
        /// <summary>Kurulumdan sonra aygıtın gerçekten kullandığı sürüm.</summary>
        public string Version { get; set; } = "";
        /// <summary>Kurulan sürücünün depodaki adı; geçmiş kaydını bulmak için.</summary>
        public string Inf { get; set; } = "";
        public bool RebootRequired { get; set; }
        /// <summary>Henüz hiçbir şey değişmedi; kullanıcı vazgeçebilir.</summary>
        public bool CanCancel { get; set; }
    }
}
