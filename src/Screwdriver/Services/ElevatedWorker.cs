using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Screwdriver.Core;

namespace Screwdriver.Services
{
    /// <summary>Arayüz ile yönetici olarak açılan ikinci süreç arasındaki köprü.</summary>
    public static class ElevatedWorker
    {
        public const string InstallVerb = "--install", RollbackVerb = "--rollback", RestoreVerb = "--restore", CleanVerb = "--clean", ComponentsVerb = "--components";

        public static bool IsVerb(string? verb) => verb is InstallVerb or RollbackVerb or RestoreVerb or CleanVerb or ComponentsVerb;

        /// <returns>Kullanıcı yönetici iznini reddettiyse false.</returns>
        public static Task<bool> InstallAsync(IEnumerable<string> updateIds, bool restorePoint, Action<WorkerMessage> onMessage) =>
            LaunchAsync(InstallVerb, $"{string.Join(",", updateIds)} {(restorePoint ? "1" : "0")}", onMessage);

        /// <returns>Kullanıcı yönetici iznini reddettiyse false.</returns>
        public static Task<bool> RollbackAsync(string infName, Action<WorkerMessage> onMessage) =>
            LaunchAsync(RollbackVerb, infName, onMessage);

        /// <returns>Kullanıcı yönetici iznini reddettiyse false.</returns>
        public static Task<bool> RestoreAsync(string folder, IEnumerable<int> packages, bool restorePoint, Action<WorkerMessage> onMessage) =>
            LaunchAsync(RestoreVerb, $"{Convert.ToBase64String(Encoding.UTF8.GetBytes(folder))} {(restorePoint ? "1" : "0")} {string.Join(",", packages)}", onMessage);

        /// <returns>Kullanıcı yönetici iznini reddettiyse false.</returns>
        public static Task<bool> CleanAsync(IEnumerable<string> infNames, Action<WorkerMessage> onMessage) =>
            LaunchAsync(CleanVerb, string.Join(",", infNames), onMessage);

        /// <returns>Kullanıcı yönetici iznini reddettiyse false.</returns>
        public static Task<bool> UpdateComponentsAsync(IEnumerable<string> ids, bool restorePoint, Action<WorkerMessage> onMessage) =>
            LaunchAsync(ComponentsVerb, $"{string.Join(",", ids)} {(restorePoint ? "1" : "0")}", onMessage);

        private static async Task<bool> LaunchAsync(string verb, string arguments, Action<WorkerMessage> onMessage)
        {
            var name = "Screwdriver-" + Guid.NewGuid().ToString("N");
            using var pipe = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);

            Process process;
            try
            {
                process = Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, $"{verb} {name} {arguments} {App.LanguageOption}{L.Language}")
                {
                    UseShellExecute = true, Verb = "runas",
                })!;
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return false; }

            using (process)
            {
                var connected = pipe.WaitForConnectionAsync();
                var exited = Task.Run(() => process.WaitForExit());
                await Task.WhenAny(connected, exited);
                if (!pipe.IsConnected) throw new IOException(L.T("Kurulum süreci beklenmedik şekilde kapandı."));

                var finished = false;
                using var reader = new StreamReader(pipe, Encoding.UTF8);
                while (await reader.ReadLineAsync() is { } line)
                {
                    var message = Json.Deserialize<WorkerMessage>(line);
                    if (message.Kind == "done") finished = true; else onMessage(message);
                }
                if (!finished) throw new IOException(L.T("Kurulum süreci tamamlanmadan kapandı."));
                return true;
            }
        }

        /// <summary>Yükseltilmiş sürecin giriş noktası.</summary>
        public static int Run(string[] args)
        {
            if (args.Length < 3 || !Installer.IsElevated) return 1;
            using var pipe = new NamedPipeClientStream(".", args[1], PipeDirection.Out);
            pipe.Connect(15000);
            using var writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true };

            void Send(WorkerMessage m)
            {
                // Arayüz kapansa bile başlamış kurulum yarıda bırakılmaz.
                try { writer.WriteLine(Json.Serialize(m)); } catch (IOException) { }
            }

            try
            {
                Migration.MoveSharedData();
                var installer = new Installer(Send);
                var restorePoint = args.Length > 3 && args[3] == "1";
                if (args[0] == RollbackVerb) installer.Rollback(args[2]);
                else if (args[0] == ComponentsVerb) installer.InstallComponentsAsync(args[2].Split(','), restorePoint).GetAwaiter().GetResult();
                else if (args[0] == CleanVerb) installer.Clean(args[2].Split(','));
                else if (args[0] == RestoreVerb) installer.Restore(Encoding.UTF8.GetString(Convert.FromBase64String(args[2])), args[4].Split(',').Select(int.Parse).ToList(), restorePoint);
                else
                {
                    var ids = args[2].Split(',').Select(id => Guid.Parse(id).ToString("D")).ToList();
                    installer.InstallAsync(ids, restorePoint).GetAwaiter().GetResult();
                }
            }
            catch (Exception ex) { Send(new WorkerMessage { Kind = "result", Outcome = "failed", Text = ex.Message }); }
            Send(new WorkerMessage { Kind = "done" });
            return 0;
        }
    }
}
