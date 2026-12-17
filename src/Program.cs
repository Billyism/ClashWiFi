using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace ClashWifi
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            AppConfig cfg = new AppConfig();
            bool firstRun = !File.Exists(cfg.ConfigFile);
            string cfgWriteErr = cfg.EnsureConfigFile();
            string cfgLoadErr = null;
            if (cfgWriteErr == null) cfgLoadErr = cfg.ReloadFromFile();

            Logger log = new Logger(cfg);
            log.CleanupOldLogs();
            if (cfgWriteErr != null) log.Warn(cfgWriteErr);
            if (cfgLoadErr != null) log.Warn("加载配置文件失败，使用内置默认值: " + cfgLoadErr);

            bool dryRun = false;
            string reportPath = Path.Combine(cfg.DataDir, "dryrun-report.txt");
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], "--dry-run", StringComparison.OrdinalIgnoreCase)) dryRun = true;
                else if (string.Equals(args[i], "--report", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    reportPath = args[i + 1];
                    i++;
                }
            }

            if (dryRun)
            {
                string report = Diagnostics.BuildDryRunReport(cfg, log);
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(reportPath)));
                File.WriteAllText(reportPath, report, new UTF8Encoding(false));
                return;
            }

            bool createdNew;
            using (Mutex mutex = new Mutex(true, @"Local\ClashWifiTray", out createdNew))
            {
                if (!createdNew) return; // already running; let the existing tray handle it

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                bool needsSetup = firstRun || string.IsNullOrEmpty(cfg.HotspotSsid) ||
                    string.IsNullOrEmpty(cfg.UsbSsid) || string.IsNullOrEmpty(cfg.SanmaoProfileUid) ||
                    string.IsNullOrEmpty(cfg.ZeroProfileUid) || string.IsNullOrEmpty(cfg.ZeroHost);
                if (needsSetup)
                {
                    using (SettingsForm setup = new SettingsForm(cfg, null))
                    {
                        if (setup.ShowDialog() != DialogResult.OK)
                        {
                            try { File.Delete(cfg.ConfigFile); } catch { }
                            log.Info("首次设置已取消，退出");
                            return;
                        }
                    }
                    string reloadErr = cfg.ReloadFromFile();
                    if (reloadErr != null) log.Warn("首次设置重新加载失败: " + reloadErr);
                }

                log.Info("==================================================");
                log.Info("ClashWiFi 启动（轮询间隔 " + cfg.PollIntervalSeconds + " 秒）");
                log.Info("配置文件: " + cfg.ConfigFile);

                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
                {
                    log.Error("UI 线程未处理异常", e.Exception);
                };
                AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
                {
                    log.Error("后台线程未处理异常: " + Convert.ToString(e.ExceptionObject));
                };

                WifiService wifi = new WifiService(cfg);
                ClashService clash = new ClashService(cfg, log);
                PayloadBuilder payloads = new PayloadBuilder(cfg, log);
                RouteGuard guard = new RouteGuard(cfg);
                Orchestrator orch = new Orchestrator(cfg, log, wifi, clash, payloads, guard);

                Application.Run(new TrayApp(cfg, log, orch));
                log.Info("ClashWiFi 退出");
            }
        }
    }
}