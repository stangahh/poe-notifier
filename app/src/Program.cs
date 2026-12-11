using System;
using System.Windows.Forms;

namespace PoeNotifier
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            Screenshot.SetProcessDPIAware();   // without this, window sizes are reported scaled on high-DPI displays
            Application.EnableVisualStyles();
            Application.Run(new MainForm());
        }
    }
}
