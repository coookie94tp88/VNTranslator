using System;
using System.Net;
using System.Windows;
using VNTranslator.Native;
using VNTranslator.UI;

namespace VNTranslator
{
    public static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            // Ensure Per-Monitor V2 DPI awareness for crisp overlay & accurate multi-monitor capture
            Win32.EnablePerMonitorDpiAwareness();

            // Enable TLS 1.2 & TLS 1.3 for modern LLM APIs on .NET Framework 4.8
            ServicePointManager.SecurityProtocol =
                SecurityProtocolType.Tls12 | (SecurityProtocolType)3072;

            Application app = new Application();
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;
            app.DispatcherUnhandledException += delegate(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
            {
                MessageBox.Show(
                    "發生未預期的錯誤：\n" + e.Exception.Message,
                    "VN 螢幕即時翻譯器",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                e.Handled = true;
            };

            ControlPanelWindow mainWindow = new ControlPanelWindow();
            app.Run(mainWindow);
        }
    }
}
