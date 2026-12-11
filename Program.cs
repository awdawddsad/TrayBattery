using System;
using System.Threading;
using System.Windows.Forms;
using TrayBattery.Services;
using TrayBattery.UI;

namespace TrayBattery
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool isSelfTest = false;
            bool isDemo = false;
            string selfTestLogPath = null;

            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (string.Equals(args[i], "--self-test", StringComparison.OrdinalIgnoreCase))
                    {
                        isSelfTest = true;
                        if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                        {
                            selfTestLogPath = args[i + 1];
                            i++;
                        }
                    }
                    else if (string.Equals(args[i], "--demo", StringComparison.OrdinalIgnoreCase))
                    {
                        isDemo = true;
                    }
                }
            }

            if (isSelfTest)
            {
                return SelfTestRunner.Run(selfTestLogPath);
            }

            bool createdNew;
            using (var singleInstanceMutex = new Mutex(true, @"Local\TrayBattery_SingleInstance_Mutex", out createdNew))
            {
                if (!createdNew)
                {
                    return 0;
                }

                var configService = new ConfigService();
                using (var themeService = new ThemeService())
                using (var monitorService = new BatteryMonitorService(configService, isDemo))
                using (var context = new TrayApplicationContext(monitorService, themeService))
                {
                    Application.Run(context);
                }
            }

            return 0;
        }
    }
}
