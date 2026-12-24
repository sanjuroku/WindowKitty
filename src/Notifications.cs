using System;
using System.IO;
using System.Security;
using System.Windows.Forms;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace WindowKitty
{
    static class Notifications
    {
        const string ToastAppId = @"{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe";   // an id that Windows knows already
        public static NotifyIcon Tray;
        public static Action<string, string> Show = ShowToast;   // replaced in the tests

        static void ShowToast(string title, string text)
        {
            try { SendToast(title, text); }
            catch (Exception error)
            {
                Log.Write("Toast failed, using a balloon tip: " + error.Message);
                if (Tray != null) Tray.ShowBalloonTip(8000, title, text, ToolTipIcon.Info);
            }
        }

        static void SendToast(string title, string text)
        {
            string picture = App.Data("icon.png");
            if (!File.Exists(picture)) using (Stream source = Ui.Resource("icon.png")) using (Stream target = File.Create(picture)) source.CopyTo(target);
            var xml = new XmlDocument();
            xml.LoadXml("<toast><visual><binding template='ToastGeneric'><text>" + SecurityElement.Escape(title) + "</text><text>" + SecurityElement.Escape(text) +
                "</text><image placement='appLogoOverride' src='" + SecurityElement.Escape(new Uri(picture).AbsoluteUri) + "'/></binding></visual></toast>");
            ToastNotificationManager.CreateToastNotifier(ToastAppId).Show(new ToastNotification(xml));
        }
    }
}
