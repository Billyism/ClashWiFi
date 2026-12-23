using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace ClashWifi
{
    /// <summary>Native WinForms tray UI (NotifyIcon + ContextMenuStrip, no window).</summary>
    public sealed class TrayApp : ApplicationContext
    {
        private readonly AppConfig _cfg;
        private readonly Logger _log;
        private readonly Orchestrator _orch;
        private readonly Control _marshal = new Control();

        private readonly NotifyIcon _notify = new NotifyIcon();
        private readonly ContextMenuStrip _menu = new ContextMenuStrip();
        private readonly ToolStripMenuItem _statusItem = new ToolStripMenuItem("状态：启动中…");
        private readonly ToolStripMenuItem _wifiItem = new ToolStripMenuItem("WLAN=-  USB=-");
        private readonly ToolStripMenuItem _timeItem = new ToolStripMenuItem("更新时间：-");
        private readonly ToolStripMenuItem _startupItem = new ToolStripMenuItem("开机自动启动");
        private readonly ToolStripMenuItem _pauseItem = new ToolStripMenuItem("暂停检测（恢复正常上网）");
        private readonly ToolStripMenuItem _recheckItem = new ToolStripMenuItem("立即重新检测");
        private readonly ToolStripMenuItem _reloadItem = new ToolStripMenuItem("重新加载配置并检测");
        private readonly ToolStripMenuItem _manualNormalItem = new ToolStripMenuItem("手动切到 三毛+喵喵");
        private readonly ToolStripMenuItem _manualZeroItem = new ToolStripMenuItem("手动切到工位模式");
        private readonly ToolStripMenuItem _updateItem = new ToolStripMenuItem("检查更新");
        private readonly Icon _iconNormal;
        private Icon _iconZero;
        private bool _lastIsZero;

        private string _lastModeKey;
        private bool _hasStatus;
        private readonly System.Threading.Timer _netTimer;
        private System.Threading.Timer _updateTimer;
        private int _updateChecking;
        private string _pendingDownloadUrl;

        public TrayApp(AppConfig cfg, Logger log, Orchestrator orch)
        {
            _cfg = cfg;
            _log = log;
            _orch = orch;
            IntPtr forceHandle = _marshal.Handle; // create handle on the UI thread for BeginInvoke marshaling

            _iconNormal = LoadIconResource("ClashWifi.tray_normal.ico", Color.FromArgb(46, 160, 67), "C");
            _iconZero = CreateWorkIcon(_cfg.WorkTrayColor);

            _statusItem.Enabled = false;
            _wifiItem.Enabled = false;
            _timeItem.Enabled = false;

            _recheckItem.Click += delegate { _orch.RequestRecheck(); };
            _reloadItem.Click += delegate { _orch.RequestReloadConfig(); };
            _pauseItem.Click += delegate
            {
                bool wantPause = !_orch.IsPaused;
                _pauseItem.Checked = wantPause;
                UpdatePausedMenuState(wantPause);
                _statusItem.Text = wantPause ? "状态：正在暂停并恢复正常上网…" : "状态：正在恢复自动检测…";
                if (wantPause) _orch.RequestPause();
                else _orch.RequestResume();
            };
            ToolStripMenuItem settings = new ToolStripMenuItem("设置");
            settings.Click += delegate { ShowSettings(); };
            _startupItem.Checked = AutoStart.IsEnabled();
            _startupItem.Click += delegate
            {
                bool want = !_startupItem.Checked;
                try
                {
                    AutoStart.SetEnabled(want, Application.ExecutablePath);
                    _startupItem.Checked = AutoStart.IsEnabled();
                }
                catch (Exception ex)
                {
                    _log.Error("更新开机自启失败", ex);
                    MessageBox.Show("更新开机自启设置失败：\n" + ex.Message, "ClashWiFi", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            };
            ToolStripMenuItem openConfig = new ToolStripMenuItem("打开配置文件");
            openConfig.Click += delegate
            {
                try { Process.Start("notepad.exe", "\"" + _cfg.ConfigFile + "\""); }
                catch (Exception ex) { _log.Error("打开配置文件失败", ex); }
            };
            _manualNormalItem.Click += delegate { _orch.RequestManualNormal(); };
            _manualZeroItem.Click += delegate { _orch.RequestManualZero(); };
            ToolStripMenuItem openLog = new ToolStripMenuItem("打开日志文件");
            openLog.Click += delegate
            {
                try
                {
                    if (!File.Exists(_log.LogFile))
                    {
                        Directory.CreateDirectory(_log.LogDir);
                        File.WriteAllText(_log.LogFile, "");
                    }
                    Process.Start("notepad.exe", "\"" + _log.LogFile + "\"");
                }
                catch (Exception ex) { _log.Error("打开日志文件失败", ex); }
            };
            ToolStripMenuItem exit = new ToolStripMenuItem("退出");
            exit.Click += delegate { ExitApp(); };
            _updateItem.Click += delegate { CheckForUpdates(true); };

            _menu.Items.Add(_statusItem);
            _menu.Items.Add(_wifiItem);
            _menu.Items.Add(_timeItem);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(_pauseItem);
            _menu.Items.Add(_recheckItem);
            _menu.Items.Add(_reloadItem);
            _menu.Items.Add(_manualNormalItem);
            _menu.Items.Add(_manualZeroItem);
            _menu.Items.Add(_startupItem);
            _menu.Items.Add(openConfig);
            _menu.Items.Add(openLog);
            _menu.Items.Add(_updateItem);
            _menu.Items.Add(settings);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(exit);
            _menu.Opening += delegate
            {
                _startupItem.Checked = AutoStart.IsEnabled();
                bool paused = _orch.IsPaused;
                _pauseItem.Checked = paused;
                UpdatePausedMenuState(paused);
            };

            // React immediately when Wi-Fi disconnects / network address changes (debounced 2 s).
            _netTimer = new System.Threading.Timer(delegate
            {
                try
                {
                    if (!_orch.IsPaused) _orch.RequestRecheck();
                }
                catch { }
            }, null, Timeout.Infinite, Timeout.Infinite);
            NetworkChange.NetworkAvailabilityChanged += OnNetworkAvailabilityChanged;
            NetworkChange.NetworkAddressChanged += OnNetworkAddressChanged;

            _notify.Icon = _iconNormal;
            _notify.Text = "ClashWiFi";
            _notify.ContextMenuStrip = _menu;
            _notify.Visible = true;
            _notify.DoubleClick += delegate { _orch.RequestRecheck(); };
            _notify.BalloonTipClicked += delegate
            {
                string url = _pendingDownloadUrl;
                _pendingDownloadUrl = null;
                if (!string.IsNullOrEmpty(url)) OpenUrl(url);
            };

            _orch.OnStatus = delegate(StatusSnapshot snap)
            {
                try { _marshal.BeginInvoke((MethodInvoker)delegate { ApplyStatus(snap); }); }
                catch { }
            };
            _orch.Start();

            if (_cfg.UpdateAutoCheck)
            {
                _updateTimer = new System.Threading.Timer(delegate { CheckForUpdates(false); }, null, 4000, Timeout.Infinite);
            }
        }

        private void ShowSettings()
        {
            try
            {
                bool saved = false;
                using (SettingsForm f = new SettingsForm(_cfg, delegate { _orch.RequestReloadConfig(); }))
                {
                    f.TrayColorSaved += delegate(string colorText) { RefreshWorkIcon(colorText); };
                    f.ShowDialog();
                    saved = f.DialogResult == DialogResult.OK;
                }
                if (saved)
                {
                    try { _cfg.ReloadFromFile(); } catch { }
                }
            }
            catch (Exception ex)
            {
                _log.Error("打开设置窗口失败", ex);
                MessageBox.Show("打开设置窗口失败：" + ex.Message, "ClashWiFi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void ApplyStatus(StatusSnapshot s)
        {
            try
            {
                _statusItem.Text = "状态：" + s.Mode;
                _wifiItem.Text = string.Format("WLAN={0}  USB={1}", ShowSsid(s.WlanSsid), ShowSsid(s.UsbSsid));
                _timeItem.Text = "更新时间：" + s.Timestamp.ToString("yyyy-MM-dd HH:mm:ss");
                _pauseItem.Checked = s.Paused;
                UpdatePausedMenuState(s.Paused);

                string nl = Environment.NewLine;
                string title = "ClashWiFi " + AppInfo.Version;
                string modeLine = ClipText(s.Paused ? "已暂停检测" : ShortMode(s.Mode), 8);
                string tunLine = "TUN：" + (s.TunEnabled ? "on" : "off");
                int fixedLength = title.Length + modeLine.Length + tunLine.Length + "WLAN：".Length + "USB：".Length + 4 * nl.Length;
                int ssidBudget = 63 - fixedLength;
                if (ssidBudget < 8) ssidBudget = 8;
                string wlanFull = ShowSsid(s.WlanSsid);
                string usbFull = ShowSsid(s.UsbSsid);
                int usbReserve = Math.Min(usbFull.Length, ssidBudget / 2);
                string wlanText = ClipText(wlanFull, Math.Max(1, Math.Min(wlanFull.Length, ssidBudget - usbReserve)));
                if (wlanText.Length > ssidBudget) wlanText = ClipText(wlanFull, ssidBudget);
                int usbRemain = Math.Max(1, ssidBudget - wlanText.Length);
                string usbText = ClipText(usbFull, Math.Max(1, Math.Min(usbFull.Length, usbRemain)));
                string tooltip = title + nl
                    + modeLine + nl
                    + tunLine + nl
                    + "WLAN：" + wlanText + nl
                    + "USB：" + usbText;
                if (tooltip.Length > 63) tooltip = tooltip.Substring(0, 63);
                _notify.Text = tooltip;
                _notify.Icon = s.IsZero ? _iconZero : _iconNormal;
                _lastIsZero = s.IsZero;

                string key = s.IsZero + "|" + s.Mode;
                if (_hasStatus && key != _lastModeKey && _cfg.NotifyBalloon)
                {
                    _pendingDownloadUrl = null;
                    _notify.ShowBalloonTip(4000, "ClashWiFi", s.Mode, s.IsZero ? ToolTipIcon.Warning : ToolTipIcon.Info);
                }
                _lastModeKey = key;
                _hasStatus = true;
            }
            catch (Exception ex)
            {
                _log.Error("更新托盘状态失败", ex);
            }
        }

        private void CheckForUpdates(bool manual)
        {
            if (Interlocked.CompareExchange(ref _updateChecking, 1, 0) != 0)
            {
                if (manual)
                {
                    try { MessageBox.Show("正在检查更新，请稍候…", "ClashWiFi", MessageBoxButtons.OK, MessageBoxIcon.Information); }
                    catch { }
                }
                return;
            }
            if (manual)
            {
                try
                {
                    _updateItem.Enabled = false;
                    _updateItem.Text = "检查更新中…";
                }
                catch { }
            }
            ThreadPool.QueueUserWorkItem(delegate
            {
                UpdateCheckResult result;
                try
                {
                    result = UpdateChecker.Check(_cfg, _log);
                }
                catch (Exception ex)
                {
                    _log.Error("检查更新异常", ex);
                    result = new UpdateCheckResult();
                    result.Success = false;
                    result.Error = ex.Message;
                }
                try
                {
                    _marshal.BeginInvoke((MethodInvoker)delegate
                    {
                        try { HandleUpdateResult(result, manual); }
                        finally
                        {
                            Interlocked.Exchange(ref _updateChecking, 0);
                            _updateItem.Enabled = true;
                            if (result == null || !result.Success || !result.UpdateAvailable) _updateItem.Text = "检查更新";
                        }
                    });
                }
                catch { Interlocked.Exchange(ref _updateChecking, 0); }
            });
        }

        private void HandleUpdateResult(UpdateCheckResult r, bool manual)
        {
            if (r == null || !r.Success)
            {
                string err = r == null ? "未知错误" : r.Error;
                _log.Warn("检查更新失败: " + err);
                if (manual)
                {
                    MessageBox.Show("检查更新失败：\n" + err + "\n\n可在“设置 → 更新”中修改 GitHub 镜像地址或填写 GitHub Token。",
                        "ClashWiFi", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                return;
            }
            if (r.UpdateAvailable)
            {
                _updateItem.Text = "检查更新（发现 v" + r.LatestVersion + "）";
                string url = r.UsedDirectAuthenticated
                    ? r.DownloadUrl
                    : UpdateChecker.BuildMirrorUrl(_cfg.UpdateMirror, r.DownloadUrl);
                _log.Info("发现新版本 v" + r.LatestVersion + "（当前 v" + r.CurrentVersion + "），下载地址: " + url);
                if (manual)
                {
                    string notes = (r.Notes ?? "").Trim();
                    if (notes.Length > 500) notes = notes.Substring(0, 500) + "…";
                    string msg = "发现新版本 v" + r.LatestVersion + "\n当前版本 v" + r.CurrentVersion;
                    if (notes.Length > 0) msg += "\n\n" + notes;
                    msg += "\n\n是否打开下载页面？";
                    if (MessageBox.Show(msg, "ClashWiFi 检查更新", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                    {
                        OpenUrl(url);
                    }
                }
                else
                {
                    _pendingDownloadUrl = url;
                    _notify.ShowBalloonTip(6000, "ClashWiFi 发现新版本",
                        "当前 v" + r.CurrentVersion + " → 最新 v" + r.LatestVersion + "，点击查看下载",
                        ToolTipIcon.Info);
                }
            }
            else
            {
                _log.Info("检查更新完成：当前已是最新版本 v" + r.CurrentVersion);
                if (manual)
                {
                    MessageBox.Show("当前已是最新版本（v" + r.CurrentVersion + "）。", "ClashWiFi 检查更新",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
        }

        private void OpenUrl(string url)
        {
            try
            {
                Uri uri;
                if (!Uri.TryCreate(url, UriKind.Absolute, out uri) ||
                    (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                {
                    _log.Warn("忽略无效的下载地址: " + url);
                    return;
                }
                Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                _log.Error("打开下载地址失败", ex);
                try { MessageBox.Show("打开下载地址失败：\n" + ex.Message + "\n\n地址：" + url, "ClashWiFi", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
                catch { }
            }
        }

        private void UpdatePausedMenuState(bool paused)
        {
            _recheckItem.Enabled = !paused;
            _reloadItem.Enabled = !paused;
            _manualNormalItem.Enabled = !paused;
            _manualZeroItem.Enabled = !paused;
        }

        private static string ShortMode(string mode)
        {
            if (mode == null) return "?";
            if (mode.StartsWith("工位模式")) return "工位模式";
            if (mode.StartsWith("正常")) return "正常模式";
            if (mode.StartsWith("配置加载失败")) return "配置错误";
            if (mode.StartsWith("出错")) return "错误";
            return mode;
        }

        private static string ShowSsid(string ssid)
        {
            return string.IsNullOrEmpty(ssid) ? "-" : ssid;
        }

        private static string ClipText(string text, int maxLength)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= maxLength) return text ?? "";
            if (maxLength <= 1) return text.Substring(0, maxLength);
            return text.Substring(0, maxLength - 1) + "…";
        }

        private Icon CreateWorkIcon(string colorText)
        {
            Color selected;
            string normalized;
            if (TrayIconRenderer.TryParseHexColor(colorText, out selected, out normalized))
            {
                try
                {
                    return TrayIconRenderer.CreateWorkIcon(TrayIconRenderer.BuildWorkPalette(selected));
                }
                catch { }
            }
            return LoadIconResource("ClashWifi.tray_work.ico", Color.FromArgb(230, 126, 34), "工");
        }

        private void RefreshWorkIcon(string colorText)
        {
            try
            {
                Icon fresh = CreateWorkIcon(colorText);
                Icon old = _iconZero;
                _iconZero = fresh;
                if (_lastIsZero) _notify.Icon = _iconZero;
                if (old != null && !ReferenceEquals(old, _iconNormal))
                {
                    try { old.Dispose(); } catch { }
                }
                _log.Info("工位模式托盘图标颜色已更新: " + (string.IsNullOrEmpty(colorText) ? "默认橙色" : colorText));
            }
            catch (Exception ex)
            {
                _log.Error("更新工位模式托盘图标失败", ex);
            }
        }

        private static Icon LoadIconResource(string resourceName, Color fallbackColor, string fallbackLetter)
        {
            try
            {
                using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName))
                {
                    if (stream != null)
                    {
                        using (Icon loaded = new Icon(stream))
                        {
                            return (Icon)loaded.Clone();
                        }
                    }
                }
            }
            catch { }
            return MakeIcon(fallbackColor, fallbackLetter);
        }

        private static Icon MakeIcon(Color color, string letter)
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    using (Brush b = new SolidBrush(color)) g.FillEllipse(b, 1, 1, 30, 30);
                    using (Font f = new Font("Microsoft YaHei UI", 15, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (Brush tb = new SolidBrush(Color.White))
                    {
                        StringFormat sf = new StringFormat();
                        sf.Alignment = StringAlignment.Center;
                        sf.LineAlignment = StringAlignment.Center;
                        g.DrawString(letter, f, tb, new RectangleF(0, 0, 32, 32), sf);
                    }
                }
                IntPtr h = bmp.GetHicon();
                Icon icon = (Icon)Icon.FromHandle(h).Clone();
                try { DestroyIcon(h); } catch { }
                return icon;
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr handle);

        private void OnNetworkAvailabilityChanged(object sender, NetworkAvailabilityEventArgs e)
        {
            if (_orch.IsPaused)
            {
                _log.Info("已暂停检测，忽略网络可用性变化事件");
                return;
            }
            _log.Info(e.IsAvailable
                ? "检测到网络已恢复，2 秒后立即重新检测"
                : "检测到网络断开，2 秒后立即重新检测");
            ScheduleNetworkRecheck();
        }

        private void OnNetworkAddressChanged(object sender, EventArgs e)
        {
            if (_orch.IsPaused)
            {
                _log.Info("已暂停检测，忽略网络地址变化事件");
                return;
            }
            _log.Info("检测到 Wi-Fi/网络地址变化，2 秒后立即重新检测");
            ScheduleNetworkRecheck();
        }

        private void ScheduleNetworkRecheck()
        {
            if (_orch.IsPaused) return;
            try { _netTimer.Change(2000, Timeout.Infinite); } catch { }
        }

        private void ExitApp()
        {
            try { NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailabilityChanged; } catch { }
            try { NetworkChange.NetworkAddressChanged -= OnNetworkAddressChanged; } catch { }
            try { _netTimer.Dispose(); } catch { }
            try { if (_updateTimer != null) _updateTimer.Dispose(); } catch { }
            try { _orch.Stop(); } catch { }
            try { _notify.Visible = false; _notify.Dispose(); } catch { }
            ExitThread();
        }
    }
}