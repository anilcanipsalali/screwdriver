using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using Screwdriver.Core;

namespace Screwdriver.Services
{
    public sealed class BackupCheck
    {
        /// <summary>Yedekteki sırasıyla her paketin sorunu; sağlamsa null.</summary>
        public IReadOnlyList<string?> Problems { get; set; } = Array.Empty<string?>();
        /// <summary>Tek bir pakete bağlanamayan sorun; yoksa null.</summary>
        public string? GeneralProblem { get; set; }
        /// <summary>Dosyaların içeriği de karşılaştırılabildi mi? 1.3.0'dan önceki yedeklerde dosya özetleri yoktur.</summary>
        public bool IsComplete { get; set; }
        public bool IsHealthy => GeneralProblem == null && Problems.All(p => p == null);
    }

    /// <summary>
    /// Yedeğin eksik ya da bozuk olup olmadığına bakar. Kötü niyetli değişikliğe karşı asıl koruma bu değildir: sürücü kurulurken
    /// Windows her dosyayı imzalı katalogla ayrıca karşılaştırır.
    /// </summary>
    public static class BackupVerifier
    {
        /// <summary>Paketteki dosyaların boyutu ve SHA-256 özeti.</summary>
        public static List<BackupFile> Describe(string packageFolder, CancellationToken ct) => new DirectoryInfo(packageFolder)
            .EnumerateFiles("*", SearchOption.AllDirectories)
            .Select(f => new BackupFile { Path = f.FullName.Substring(packageFolder.Length).TrimStart('\\'), Size = f.Length, Sha256 = Hash(f.FullName, ct) })
            .ToList();

        public static BackupCheck Check(string folder, BackupManifest manifest, IProgress<(double Percent, string Text)> progress, CancellationToken ct)
        {
            var problems = new List<string?>();
            long done = 0, onDisk = 0;
            foreach (var (item, i) in manifest.Packages.Select((p, i) => (p, i)))
            {
                ct.ThrowIfCancellationRequested();
                var size = Tools.FolderSize(PackageFolder(folder, item) ?? "");
                onDisk += size;
                progress.Report((100.0 * done / Math.Max(1, manifest.SizeBytes), L.F($"Denetleniyor ({i + 1} / {manifest.Packages.Count}): {item.Name}")));
                problems.Add(CheckPackage(folder, item, ct));
                done += size;
            }
            var complete = manifest.Packages.All(p => p.Files.Count > 0);
            return new BackupCheck
            {
                Problems = problems,
                IsComplete = complete,
                GeneralProblem = !complete && onDisk != manifest.SizeBytes && problems.All(p => p == null)
                    ? L.F($"Yedeğin toplam boyutu tutmuyor: {onDisk / 1e6:0.0} MB var, {manifest.SizeBytes / 1e6:0.0} MB olmalıydı. Bazı dosyalar eksik ya da yarım kalmış olabilir.") : null,
            };
        }

        private static string? PackageFolder(string folder, BackupItem item)
        {
            try { return Path.GetDirectoryName(BackupService.InfPath(folder, item)); }
            catch (InvalidOperationException) { return null; }
        }

        private static string? CheckPackage(string folder, BackupItem item, CancellationToken ct)
        {
            var package = PackageFolder(folder, item);
            if (package == null) return L.T("Yedek kaydı bozuk.");
            if (!File.Exists(Path.Combine(package, item.Inf))) return L.F($"Eksik dosya: {item.Inf}");
            try
            {
                foreach (var file in item.Files)
                {
                    var path = Path.GetFullPath(Path.Combine(package, file.Path));
                    if (!path.StartsWith(package + "\\", StringComparison.OrdinalIgnoreCase)) return L.T("Yedek kaydı bozuk.");
                    var info = new FileInfo(path);
                    if (!info.Exists) return L.F($"Eksik dosya: {file.Path}");
                    if (info.Length != file.Size || Hash(path, ct) != file.Sha256) return L.F($"Bozuk dosya: {file.Path}");
                }
                var catalogs = Directory.GetFiles(package, "*.cat");
                if (catalogs.Length == 0) return L.T("İmza dosyası (.cat) yok; Windows bu sürücüyü kurmaz.");
                var unsigned = catalogs.FirstOrDefault(c => !Signature.IsTrusted(c));
                return unsigned == null ? null : L.F($"İmza geçersiz: {Path.GetFileName(unsigned)}");
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return L.T("Okunamadı: ") + ex.Message; }
        }

        private static string Hash(string path, CancellationToken ct)
        {
            using var sha = new SHA256Cng();
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan);
            var buffer = new byte[1 << 20];
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                sha.TransformBlock(buffer, 0, read, null, 0);
            }
            sha.TransformFinalBlock(buffer, 0, 0);
            return Convert.ToBase64String(sha.Hash);
        }
    }

    /// <summary>Windows'un kendi imza denetimi.</summary>
    public static class Signature
    {
        // İptal listesine ulaşılamadı ya da sertifikada listenin adresi yok.
        private const int RevocationOffline = unchecked((int)0x80092013), NoRevocationCheck = unchecked((int)0x80092012);

        /// <summary>İnternet gerekmez; iptal listesi sorulmaz.</summary>
        public static bool IsTrusted(string file) => Verify(file, checkRevocation: false) == 0;

        /// <summary>İmza geçerli mi, iptal edilmemiş mi ve sahibi bu kuruluş mu?</summary>
        public static bool IsSignedBy(string file, string organization)
        {
            if (!IsTrusted(file) || !(Verify(file, checkRevocation: true) is 0 or RevocationOffline or NoRevocationCheck)) return false;
            using var signer = new X509Certificate2(X509Certificate.CreateFromSignedFile(file));
            return signer.SubjectName.Decode(X500DistinguishedNameFlags.UseNewLines).Split('\n').Any(p => p.Trim() == "O=" + organization);
        }

        private static int Verify(string file, bool checkRevocation)
        {
            var fileInfo = new WINTRUST_FILE_INFO { cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(), pcwszFilePath = file };
            var pointer = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
            try
            {
                Marshal.StructureToPtr(fileInfo, pointer, false);
                var action = new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
                var data = new WINTRUST_DATA
                {
                    cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(), dwUIChoice = 2 /* arayüz yok */, dwUnionChoice = 1 /* dosya */, pFile = pointer,
                    dwStateAction = 1 /* denetle */, 
                    fdwRevocationChecks = checkRevocation ? 1u : 0u, dwProvFlags = checkRevocation ? 0x80u /* kök dışında zincir */ : 0x10u | 0x1000u /* iptal ve ağ yok */,
                };
                var result = WinVerifyTrust(new IntPtr(-1), ref action, ref data);
                data.dwStateAction = 2; // kapat
                WinVerifyTrust(new IntPtr(-1), ref action, ref data);
                return result;
            }
            finally
            {
                Marshal.DestroyStructure<WINTRUST_FILE_INFO>(pointer);
                Marshal.FreeHGlobal(pointer);
            }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WINTRUST_FILE_INFO { public uint cbStruct; [MarshalAs(UnmanagedType.LPWStr)] public string pcwszFilePath; public IntPtr hFile, pgKnownSubject; }

        [StructLayout(LayoutKind.Sequential)]
        private struct WINTRUST_DATA
        {
            public uint cbStruct;
            public IntPtr pPolicyCallbackData, pSIPClientData;
            public uint dwUIChoice, fdwRevocationChecks, dwUnionChoice;
            public IntPtr pFile;
            public uint dwStateAction;
            public IntPtr hWVTStateData, pwszURLReference;
            public uint dwProvFlags, dwUIContext;
            public IntPtr pSignatureSettings;
        }

        [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
        private static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref WINTRUST_DATA data);
    }
}
