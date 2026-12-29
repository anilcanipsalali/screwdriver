using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Xml.Linq;
using Microsoft.Win32;

namespace Screwdriver.Services
{
    /// <summary>
    /// Windows bildirimi gösterir. Bildirim merkezi, kurulumsuz bir uygulamanın adını ve tıklanınca açılacak adresini
    /// kullanıcının kayıt defterinden okur; bu iki anahtar haftalık denetim kapatılınca silinir.
    /// </summary>
    internal static class Notifier
    {
        private const string AppId = "AnilcanIpsalali.Screwdriver", Scheme = "screwdriver-app";
        private const string OldAppKey = @"Software\Classes\AppUserModelId\AnilcanIpsalali.DriverUpdater", OldSchemeKey = @"Software\Classes\driver-updater";
        private const string AppKey = @"Software\Classes\AppUserModelId\" + AppId, SchemeKey = @"Software\Classes\" + Scheme;

        public static void Show(string title, string body)
        {
            Register();
            // WinRT türlerine yansıma ile erişilir; böylece ek kitaplık dağıtmak gerekmez.
            var documentType = WinRt("Windows.Data.Xml.Dom.XmlDocument", "Windows.Data.Xml.Dom");
            var toastType = WinRt("Windows.UI.Notifications.ToastNotification", "Windows.UI.Notifications");
            var notifierType = WinRt("Windows.UI.Notifications.ToastNotifier", "Windows.UI.Notifications");
            var managerType = WinRt("Windows.UI.Notifications.ToastNotificationManager", "Windows.UI.Notifications");

            var document = Activator.CreateInstance(documentType)!;
            Call(documentType, document, "LoadXml", typeof(string), ToastXml(title, body).ToString(SaveOptions.DisableFormatting));
            var toast = Activator.CreateInstance(toastType, document)!;
            var notifier = Call(managerType, null, "CreateToastNotifier", typeof(string), AppId)!;
            Call(notifierType, notifier, "Show", toastType, toast);
        }

        public static XElement ToastXml(string title, string body) =>
            new XElement("toast", new XAttribute("activationType", "protocol"), new XAttribute("launch", Scheme + ":open"),
                new XElement("visual", new XElement("binding", new XAttribute("template", "ToastGeneric"),
                    new XElement("text", title), new XElement("text", body))));

        public static void Unregister()
        {
            UnregisterOldName();
            Registry.CurrentUser.DeleteSubKeyTree(AppKey, throwOnMissingSubKey: false);
            Registry.CurrentUser.DeleteSubKeyTree(SchemeKey, throwOnMissingSubKey: false);
        }

        public static void UnregisterOldName()
        {
            Registry.CurrentUser.DeleteSubKeyTree(OldAppKey, throwOnMissingSubKey: false);
            Registry.CurrentUser.DeleteSubKeyTree(OldSchemeKey, throwOnMissingSubKey: false);
        }

        private static void Register()
        {
            using (var app = Registry.CurrentUser.CreateSubKey(AppKey))
            {
                app.SetValue("DisplayName", "Screwdriver");
                if (SaveIcon() is { } icon) app.SetValue("IconUri", icon);
            }
            using var scheme = Registry.CurrentUser.CreateSubKey(SchemeKey);
            scheme.SetValue("", "URL:Screwdriver");
            scheme.SetValue("URL Protocol", "");
            // Adresin kendisi (%1) uygulamaya verilmez; bir web sayfası bu yolla parametre geçiremez.
            using var command = scheme.CreateSubKey(@"shell\open\command");
            command.SetValue("", $"\"{Assembly.GetExecutingAssembly().Location}\" {App.ScanVerb}");
        }

        /// <summary>Bildirim merkezi simgeyi yalnızca dosyadan okuyabilir.</summary>
        private static string? SaveIcon()
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Migration.NewName, "icon.png");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using var source = Application.GetResourceStream(new Uri("/Screwdriver;component/Assets/logo.png", UriKind.Relative)).Stream;
                using var target = File.Create(path);
                source.CopyTo(target);
                return path;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return null; } // Simgesiz de gösterilir.
        }

        private static Type WinRt(string type, string ns) => Type.GetType($"{type}, {ns}, ContentType=WindowsRuntime", throwOnError: true)!;

        private static object? Call(Type type, object? target, string method, Type parameter, object argument)
        {
            try { return type.GetMethod(method, new[] { parameter })!.Invoke(target, new[] { argument }); }
            catch (TargetInvocationException ex) when (ex.InnerException != null) { throw ex.InnerException; }
        }
    }
}
