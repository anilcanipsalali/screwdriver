using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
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
