using System;
using System.Threading;
using System.Windows.Forms;

namespace HapticMotionAuraLight
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            using (Mutex mutex = new Mutex(true, "Global\\HapticMotionAuraLightMutex-98F123A4-1234-4321-B123-123456789ABC", out bool createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show(
                        "HapticMotion Aura Light is already running in the system tray.\nTo open settings, right-click its tray icon.",
                        "HapticMotion Aura Light",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information
                    );
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);

                Application.Run(new TrayApplicationContext());
            }
        }
    }
}
