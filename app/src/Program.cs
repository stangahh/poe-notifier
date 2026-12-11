using System;
using System.IO;
using System.Windows.Forms;

namespace PoeNotifier
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            // A silent death is the worst failure for a tray app: record why it died.
            AppDomain.CurrentDomain.UnhandledException += (o, e) =>
            {
                try
                {
                    var dir = Path.GetDirectoryName(Settings.DefaultFile);
                    Directory.CreateDirectory(dir);
                    File.AppendAllText(Path.Combine(dir, "crash.log"), DateTime.Now + "\r\n" + e.ExceptionObject + "\r\n\r\n");
                }
                catch { }
            };
            Screenshot.SetProcessDPIAware();   // without this, window sizes are reported scaled on high-DPI displays
            Application.EnableVisualStyles();
            Application.Run(new MainForm());
        }
    }
}
