using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Screwdriver.Core;

namespace Screwdriver.Services
{
    /// <summary>Windows'un kendi komut satırı araçlarını tam yoluyla çalıştırır.</summary>
    public static class Tools
    {
        private static readonly string System32 = Environment.GetFolderPath(Environment.SpecialFolder.System);

        public static int Run(string tool, string arguments, out string output)
        {
            using var process = Start(tool, arguments);
            output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            return process.ExitCode;
        }

        /// <summary>İptal edilirse başlattığı aracı kapatır.</summary>
        public static Task<(int Code, string Output)> RunAsync(string tool, string arguments, CancellationToken ct) => Task.Run(() =>
        {
            using var process = Start(tool, arguments);
            using (ct.Register(() => { try { process.Kill(); } catch (Exception ex) when (ex is InvalidOperationException || ex is Win32Exception) { } }))
            {
                var output = process.StandardOutput.ReadToEnd();
                process.WaitForExit();
                ct.ThrowIfCancellationRequested();
                return (process.ExitCode, output);
            }
        }, ct);

        /// <summary>
        /// Windows 10'daki ve ilk Windows 11'lerdeki tar, .7z paketlerinin sıkıştırmasını (LZMA) açamaz.
        /// </summary>
        public static bool CanExtractLzma => LzmaSupport.Value;
        private static readonly Lazy<bool> LzmaSupport = new Lazy<bool>(() =>
        {
            try { return Run("tar.exe", "--version", out var version) == 0 && SupportsLzma(version); }
            catch (Win32Exception) { return false; }
        });

        public static bool SupportsLzma(string tarVersion) => tarVersion.IndexOf("liblzma", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>Paketin yalnızca bir klasörünü çıkarır.</summary>
        public static async Task ExtractAsync(string package, string folder, string target, CancellationToken ct)
        {
            var (code, _) = await RunAsync("tar.exe", $"-xf \"{package}\" -C \"{target}\" \"{folder}/*\"", ct).ConfigureAwait(false);
            if (code != 0 || !Directory.Exists(Path.Combine(target, folder))) throw new InvalidOperationException(L.F($"Paket açılamadı (tar hatası {code})."));
        }

        public static string LastLine(string output) =>
            output.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0) ?? L.T("ayrıntı yok");

        /// <summary>pnputil Windows hata koduyla çıkar; açıklaması kendi çıktısından daha anlaşılırdır.</summary>
        public static string PnpError(int code) => L.F($"{new Win32Exception(code).Message} (pnputil hatası {code})");

        /// <returns>Yolun diski (C:\ ya da \\sunucu\paylaşım); ayar dosyasından gelen yol boş ya da bozuksa boş.</returns>
        public static string Root(string path)
        {
            try { return path.Length == 0 ? "" : Path.GetPathRoot(path) ?? ""; }
            catch (ArgumentException) { return ""; }
        }

        public static bool IsOnWindowsDrive(string path) => Root(path).Equals(Root(Environment.SystemDirectory), StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Klasörü Windows'un kendi dosya sıkıştırmasıyla küçültür; dosyalar her programda eskisi gibi açılır. Yalnızca NTFS'te çalışır,
        /// başka diskte ya da hata olursa dosyalar olduğu gibi kalır.
        /// </summary>
        public static async Task CompressAsync(string folder, CancellationToken ct)
        {
            if (!CanCompress(folder)) return;
            // XPRESS16K ölçümde 3,0 GB'lık yedeği 14 saniyede 1,5 GB'a indirdi; LZX 80 saniyede 1,3 GB'a.
            try { await RunAsync("compact.exe", $"/c /s:\"{folder.TrimEnd('\\')}\" /a /i /q /exe:xpress16k *", ct).ConfigureAwait(false); }
            catch (Win32Exception) { }
        }

        public static bool CanCompress(string folder)
        {
            try
            {
                var root = Root(folder);
                return root.Length > 0 && !root.StartsWith(@"\\", StringComparison.Ordinal) && new DriveInfo(root) is { IsReady: true, DriveFormat: "NTFS" };
            }
            catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is UnauthorizedAccessException) { return false; }
        }

        /// <summary>Klasörün diskte gerçekten kapladığı yer; sıkıştırılmış dosyalarda boyutundan küçüktür.</summary>
        public static long DiskSize(string folder)
        {
            try
            {
                return new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f =>
                {
                    var low = GetCompressedFileSizeW(f.FullName, out var high);
                    return low == uint.MaxValue && Marshal.GetLastWin32Error() != 0 ? f.Length : ((long)high << 32) + low;
                });
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return 0; }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetCompressedFileSizeW(string file, out uint high);

        public static long FolderSize(string folder)
        {
            try { return new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return 0; }
        }

        /// <returns>Klasör silinemezse false; çağıran için sorun değildir.</returns>
        public static bool TryDeleteFolder(string folder)
        {
            try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); return true; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return false; }
        }

        private static Process Start(string tool, string arguments) => Process.Start(new ProcessStartInfo(Path.Combine(System32, tool), arguments)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
        })!;
    }
}
