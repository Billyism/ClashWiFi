using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace ClashWifi
{
    /// <summary>
    /// Simplified native WinForms settings dialog:
    ///  - network adapters and nearby Wi-Fi SSIDs are picked from dropdowns (not typed)
    ///  - Clash Verge config dir / API endpoint are auto-detected
    ///  - subscriptions are picked by their Clash Verge display names
    /// </summary>
    public sealed class SettingsForm : Form
    {
        private readonly AppConfig _cfg;
        private readonly Action _onSaved;
        private readonly ToolTip _tip = new ToolTip();

        // Wi-Fi tab
        private ComboBox _poll;
        private ComboBox _hotspotAdapter, _hotspotSsid;
        private ComboBox _usbAdapter, _usbSsid;
        private CheckBox _autoHotspot, _autoUsb;
        private Button _scanButton;

        // Subscription tab
        private TextBox _detectedDir;
        private ComboBox _normalProfile, _zeroProfile;
        private TextBox _endpointInfo;
        private Button _refreshProfilesButton;

        // Zero & route tab
        private TextBox _zeroHost;
        private NumericUpDown _zeroPort;
        private CheckBox _probeTcp;
        private CheckBox _routeCheck;
        private TextBox _routeDest, _routeMask;

        // Behavior & logging tab
        private CheckBox _tunNormal, _tunZero, _balloon, _autoStart, _pauseDisconnectUsb;
        private NumericUpDown _connectSec, _httpSec, _logMb;
        private TextBox _workTrayColor;
        private Panel _traySwatch;
        private PictureBox _trayPreview32, _trayPreview16;
        private Label _trayColorHint;

        // Update tab
        private CheckBox _updateAuto;
        private TextBox _updateMirror, _updateToken;

        public event Action<string> TrayColorSaved;

        public SettingsForm(AppConfig cfg, Action onSaved)
        {
            _cfg = cfg;
            _onSaved = onSaved;

            Text = "ClashWiFi 设置";
            Icon appIcon = LoadAppIcon();
            if (appIcon != null) this.Icon = appIcon;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(720, 620);
            MinimumSize = new Size(600, 500);
            Font = SystemFonts.DefaultFont;
            MaximizeBox = false;
            MinimizeBox = false;

            TabControl tabs = new TabControl();
            tabs.Dock = DockStyle.Fill;

            // ---------------- Tab 1: Wi-Fi & polling
            TableLayoutPanel tWifi = NewTable(8);
            int r = 0;
            _scanButton = AddButton(tWifi, r++, "刷新网卡 / 扫描附近 Wi-Fi", delegate { RefreshAdapters(); StartScan(true); });
            _poll = AddCombo(tWifi, r++, "轮询间隔", true, "自动检测的间隔；可直接选择 30秒 / 1分钟 / 3分钟 / 5分钟 / 10分钟，也可手动输入秒数或带“秒/分钟”的数值（范围 10–86400 秒）；已连接目标时跳过扫描，未连接时只定向扫描配置的目标 SSID");
            _poll.Items.AddRange(new object[] { "30秒", "1分钟", "3分钟", "5分钟", "10分钟" });
            _poll.Text = FormatPollInterval(cfg.PollIntervalSeconds);
            _hotspotAdapter = AddCombo(tWifi, r++, "主 Wi-Fi 网卡", false, "从本机无线网卡中选择");
            _hotspotSsid = AddCombo(tWifi, r++, "主 Wi-Fi 热点（SSID）", true, "点击上方按钮扫描附近 Wi-Fi 后选择；连上它时进入正常模式");
            _usbAdapter = AddCombo(tWifi, r++, "USB Wi-Fi 网卡", false, "从本机无线网卡中选择");
            _usbSsid = AddCombo(tWifi, r++, "USB Wi-Fi（SSID）", true, "点击上方按钮扫描附近 Wi-Fi 后选择；工位模式开 TUN 前必须连上它");
            _autoHotspot = AddCheck(tWifi, r++, "主 Wi-Fi 未连接热点时自动尝试重连", cfg.AutoConnectHotspot, "关闭后仅检测状态，不主动重连主 Wi-Fi");
            _autoUsb = AddCheck(tWifi, r++, "USB Wi-Fi 未连目标时自动尝试重连", cfg.AutoConnectUsb, "关闭后若未连上目标 SSID，工位模式会直接取消开 TUN");
            TabPage tabWifi = new TabPage("Wi-Fi");
            tabWifi.Controls.Add(tWifi);
            tabs.TabPages.Add(tabWifi);

            // ---------------- Tab 2: subscriptions
            TableLayoutPanel tSub = NewTable(5);
            r = 0;
            _detectedDir = AddReadOnlyText(tSub, r++, "Clash Verge 配置目录（自动识别）", cfg.ConfigDir, "自动在系统常见位置查找 Clash Verge 配置目录");
            _normalProfile = AddCombo(tSub, r++, "正常模式订阅", false, "主 Wi-Fi 连上热点时使用的订阅，按 Clash Verge 中的订阅名选择");
            _zeroProfile = AddCombo(tSub, r++, "工位模式订阅", false, "主 Wi-Fi 未连接时使用的订阅，按 Clash Verge 中的订阅名选择");
            _endpointInfo = AddReadOnlyText(tSub, r++, "API 地址与密钥（自动读取）", "", "自动从 Clash Verge 的 clash-verge.yaml 读取外部控制器地址和 secret");
            _refreshProfilesButton = AddButton(tSub, r++, "刷新订阅列表与 API 信息", delegate { RefreshProfiles(); RefreshEndpointInfo(); });
            TabPage tabSub = new TabPage("订阅");
            tabSub.Controls.Add(tSub);
            tabs.TabPages.Add(tabSub);

            // ---------------- Tab 3: Zero & route
            TableLayoutPanel tZero = NewTable(6);
            r = 0;
            _zeroHost = AddText(tZero, r++, "工位主机地址", cfg.ZeroHost, "工位主机地址，用于 payload 校验与 TCP 探测");
            _zeroPort = AddNum(tZero, r++, "工位主机端口", cfg.ZeroPort, 1, 65535, "工位主机 socks5 端口");
            _probeTcp = AddCheck(tZero, r++, "开 TUN 前探测工位主机 TCP 可达性", cfg.ProbeTcp, "仅记录日志提示，不阻断切换");
            _routeCheck = AddCheck(tZero, r++, "检查指定网段路由是否走 USB 网卡", cfg.RouteCheckEnabled, "只读检查并写日志，不修改路由");
            _routeDest = AddText(tZero, r++, "检查网段（目标地址）", cfg.RouteDestination, "如 10.0.0.0");
            _routeMask = AddText(tZero, r++, "检查网段（掩码）", cfg.RouteMask, "如 255.0.0.0");
            TabPage tabZero = new TabPage("工位与路由");
            tabZero.Controls.Add(tZero);
            tabs.TabPages.Add(tabZero);

            // ---------------- Tab 4: behavior / timeouts / logging
            TableLayoutPanel tBehavior = NewTable(9);
            r = 0;
            _tunNormal = AddCheck(tBehavior, r++, "正常模式开启 TUN", cfg.TunOnNormal, "默认关闭；正常模式走主 Wi-Fi 热点");
            _tunZero = AddCheck(tBehavior, r++, "工位模式开启 TUN", cfg.TunOnZero, "默认开启；工位模式通过 TUN 经 USB Wi-Fi 走工位主机");
            _pauseDisconnectUsb = AddCheck(tBehavior, r++, "暂停检测时断开 USB Wi-Fi", cfg.PauseDisconnectUsb, "勾选后，托盘选择“暂停检测（恢复正常上网）”成功关闭 TUN 并切回正常订阅时，会断开 USB 网卡与工位 SSID（工位 Wi-Fi）的连接；取消勾选则保留当前 USB Wi-Fi 连接");
            _balloon = AddCheck(tBehavior, r++, "模式变化时弹出气泡通知", cfg.NotifyBalloon, null);
            _workTrayColor = AddTrayColorRow(tBehavior, r++, "工位模式托盘图标颜色", cfg.WorkTrayColor);
            _workTrayColor.TextChanged += delegate { UpdateTrayColorPreview(); };
            UpdateTrayColorPreview();
            _autoStart = AddCheck(tBehavior, r++, "开机自动启动", AutoStart.IsEnabled(), "登录 Windows 后自动启动 ClashWiFi 托盘");
            _connectSec = AddNum(tBehavior, r++, "Wi-Fi 连接超时（秒）", MillisToSeconds(cfg.ConnectTimeoutMs), 1, 120, "netsh wlan connect 后等待 SSID 生效的最长时间");
            _httpSec = AddNum(tBehavior, r++, "API 请求超时（秒）", MillisToSeconds(cfg.HttpTimeoutMs), 1, 120, "访问 mihomo 外部控制器的最长时间");
            decimal mb = Math.Round((decimal)cfg.LogMaxBytes / (1024m * 1024m), 1);
            _logMb = AddNum(tBehavior, r++, "单个日志文件上限（MB）", mb, 0.5m, 100m, "单个日志文件超过该大小后自动清空重写");
            _logMb.DecimalPlaces = 1;
            _logMb.Increment = 0.5m;
            TabPage tabBehavior = new TabPage("行为与日志");
            tabBehavior.Controls.Add(tBehavior);
            tabs.TabPages.Add(tabBehavior);

            // ---------------- Tab 5: update check
            TableLayoutPanel tUpdate = NewTable(3);
            r = 0;
            _updateAuto = AddCheck(tUpdate, r++, "启动时自动检查更新", cfg.UpdateAutoCheck, "启动后在后台检查 GitHub 最新版本；发现新版本时用托盘气泡提示");
            _updateMirror = AddText(tUpdate, r++, "GitHub 镜像地址", cfg.UpdateMirror, "国内环境建议填写 GitHub 镜像前缀，例如 https://gh-proxy.com/；也可使用 {url} 占位符的模板；留空表示直连 GitHub");
            _updateToken = AddText(tUpdate, r++, "GitHub Token（私有仓库可选）", cfg.UpdateToken, "仓库为公开时留空；仓库为私有时填写只读 Token。Token 仅在直连 raw.githubusercontent.com 时发送，不会发送给镜像");
            _updateToken.UseSystemPasswordChar = true;
            TabPage tabUpdate = new TabPage("更新");
            tabUpdate.Controls.Add(tUpdate);
            tabs.TabPages.Add(tabUpdate);

            FlowLayoutPanel bottom = new FlowLayoutPanel();
            bottom.Dock = DockStyle.Fill;
            bottom.FlowDirection = FlowDirection.RightToLeft;
            bottom.AutoSize = true;
            bottom.Padding = new Padding(8);
            Button save = new Button();
            save.Text = "保存并应用";
            save.Width = 110;
            save.Height = 30;
            save.Click += OnSaveClick;
            Button cancel = new Button();
            cancel.Text = "取消";
            cancel.Width = 90;
            cancel.Height = 30;
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            bottom.Controls.Add(cancel);
            bottom.Controls.Add(save);

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.RowCount = 2;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.Controls.Add(tabs, 0, 0);
            root.Controls.Add(bottom, 0, 1);
            Controls.Add(root);

            RefreshAdapters();
            InitSsidLists();
            RefreshProfiles();
            RefreshEndpointInfo();
            Shown += delegate { StartScan(false); };
        }

        private static Icon LoadAppIcon()
        {
            try
            {
                using (Stream stream = typeof(SettingsForm).Assembly.GetManifestResourceStream("ClashWifi.app.ico"))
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
            try { return Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { return null; }
        }

        private static decimal MillisToSeconds(int ms)
        {
            decimal sec = Math.Ceiling((decimal)ms / 1000m);
            if (sec < 1) sec = 1;
            if (sec > 120) sec = 120;
            return sec;
        }

        private static string FormatPollInterval(int seconds)
        {
            if (seconds >= 60 && seconds % 60 == 0) return (seconds / 60) + "分钟";
            return seconds + "秒";
        }

        internal static bool TryParsePollInterval(string text, out int seconds)
        {
            seconds = 0;
            string s = (text ?? "").Trim().ToLowerInvariant().Replace(" ", "");
            if (s.Length == 0) return false;
            double multiplier = 1;
            string[] minuteSuffixes = new string[] { "分钟", "分", "mins", "min", "m" };
            string[] secondSuffixes = new string[] { "秒钟", "秒", "secs", "sec", "s" };
            bool matched = false;
            foreach (string suf in minuteSuffixes)
            {
                if (s.EndsWith(suf))
                {
                    s = s.Substring(0, s.Length - suf.Length);
                    multiplier = 60;
                    matched = true;
                    break;
                }
            }
            if (!matched)
            {
                foreach (string suf in secondSuffixes)
                {
                    if (s.EndsWith(suf))
                    {
                        s = s.Substring(0, s.Length - suf.Length);
                        multiplier = 1;
                        matched = true;
                        break;
                    }
                }
            }
            double v;
            if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return false;
            double total = v * multiplier;
            if (total < 10 || total > 86400) return false;
            seconds = (int)Math.Round(total);
            return true;
        }

        private static TableLayoutPanel NewTable(int rows)
        {
            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill;
            t.ColumnCount = 2;
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 240F));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            t.RowCount = rows + 1;
            for (int i = 0; i < rows; i++) t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            // Absorb any leftover vertical space in an empty trailing row so the last real row
            // doesn't stretch and push its label/input far apart.
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            t.AutoScroll = true;
            t.Padding = new Padding(12);
            t.GrowStyle = TableLayoutPanelGrowStyle.AddRows;
            return t;
        }

        private Label MakeLabel(string label)
        {
            Label l = new Label();
            l.Text = label;
            l.AutoSize = true;
            l.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            l.Margin = new Padding(3, 6, 3, 3);
            return l;
        }

        private TextBox AddText(TableLayoutPanel t, int row, string label, string value, string tip)
        {
            Label l = MakeLabel(label);
            TextBox tb = new TextBox();
            tb.Text = value ?? "";
            tb.Dock = DockStyle.Fill;
            tb.Margin = new Padding(3, 4, 3, 4);
            t.Controls.Add(l, 0, row);
            t.Controls.Add(tb, 1, row);
            if (!string.IsNullOrEmpty(tip)) _tip.SetToolTip(tb, tip);
            return tb;
        }

        private TextBox AddReadOnlyText(TableLayoutPanel t, int row, string label, string value, string tip)
        {
            Label l = MakeLabel(label);
            TextBox tb = new TextBox();
            tb.Text = value ?? "";
            tb.ReadOnly = true;
            tb.Dock = DockStyle.Fill;
            tb.BackColor = SystemColors.Control;
            tb.Margin = new Padding(3, 4, 3, 4);
            t.Controls.Add(l, 0, row);
            t.Controls.Add(tb, 1, row);
            if (!string.IsNullOrEmpty(tip)) _tip.SetToolTip(tb, tip);
            return tb;
        }

        private ComboBox AddCombo(TableLayoutPanel t, int row, string label, bool editable, string tip)
        {
            Label l = MakeLabel(label);
            ComboBox cb = new ComboBox();
            cb.DropDownStyle = editable ? ComboBoxStyle.DropDown : ComboBoxStyle.DropDownList;
            cb.Dock = DockStyle.Fill;
            cb.Margin = new Padding(3, 4, 3, 4);
            t.Controls.Add(l, 0, row);
            t.Controls.Add(cb, 1, row);
            if (!string.IsNullOrEmpty(tip)) _tip.SetToolTip(cb, tip);
            return cb;
        }

        private NumericUpDown AddNum(TableLayoutPanel t, int row, string label, decimal value, decimal min, decimal max, string tip)
        {
            Label l = MakeLabel(label);
            NumericUpDown num = new NumericUpDown();
            num.Minimum = min;
            num.Maximum = max;
            num.DecimalPlaces = 0;
            num.ThousandsSeparator = false;
            if (value < min) value = min;
            if (value > max) value = max;
            num.Value = value;
            num.Width = 150;
            num.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            num.Margin = new Padding(3, 4, 3, 4);
            t.Controls.Add(l, 0, row);
            t.Controls.Add(num, 1, row);
            if (!string.IsNullOrEmpty(tip)) _tip.SetToolTip(num, tip);
            return num;
        }

        private CheckBox AddCheck(TableLayoutPanel t, int row, string label, bool value, string tip)
        {
            CheckBox cb = new CheckBox();
            cb.Text = label;
            cb.Checked = value;
            cb.AutoSize = true;
            cb.Margin = new Padding(3, 7, 3, 3);
            t.Controls.Add(cb, 0, row);
            t.SetColumnSpan(cb, 2);
            if (!string.IsNullOrEmpty(tip)) _tip.SetToolTip(cb, tip);
            return cb;
        }

        private Button AddButton(TableLayoutPanel t, int row, string text, EventHandler onClick)
        {
            Button b = new Button();
            b.Text = text;
            b.AutoSize = true;
            b.Height = 28;
            b.Margin = new Padding(3, 4, 3, 4);
            b.Click += onClick;
            t.Controls.Add(b, 0, row);
            t.SetColumnSpan(b, 2);
            return b;
        }

        private TextBox AddTrayColorRow(TableLayoutPanel t, int row, string label, string value)
        {
            Label l = MakeLabel(label);
            t.Controls.Add(l, 0, row);

            TableLayoutPanel cell = new TableLayoutPanel();
            cell.Dock = DockStyle.Fill;
            cell.AutoSize = true;
            cell.ColumnCount = 1;
            cell.RowCount = 2;
            cell.Margin = new Padding(0);
            cell.Padding = new Padding(0);
            cell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            cell.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            FlowLayoutPanel rowPanel = new FlowLayoutPanel();
            rowPanel.FlowDirection = FlowDirection.LeftToRight;
            rowPanel.WrapContents = false;
            rowPanel.AutoSize = true;
            rowPanel.Margin = new Padding(0);
            rowPanel.Padding = new Padding(0);

            TextBox tb = new TextBox();
            tb.Text = value ?? "";
            tb.Width = 100;
            tb.Margin = new Padding(3, 4, 8, 4);
            _tip.SetToolTip(tb, "输入十六进制颜色代码，如 #3B82F6（# 可省略），或点击「选择颜色…」；留空使用内置橙色图标");

            Button pickColor = new Button();
            pickColor.Text = "选择颜色…";
            pickColor.AutoSize = true;
            pickColor.Height = 26;
            pickColor.Margin = new Padding(0, 3, 8, 3);
            pickColor.Click += delegate
            {
                Color current;
                string currentHex;
                using (ColorDialog dlg = new ColorDialog())
                {
                    dlg.FullOpen = true;
                    dlg.AllowFullOpen = true;
                    if (TrayIconRenderer.TryParseHexColor(tb.Text, out current, out currentHex)) dlg.Color = current;
                    else dlg.Color = TrayIconRenderer.DefaultWorkPalette.Top;
                    if (dlg.ShowDialog(this) == DialogResult.OK)
                    {
                        tb.Text = string.Format("#{0:X2}{1:X2}{2:X2}", dlg.Color.R, dlg.Color.G, dlg.Color.B);
                    }
                }
            };
            _tip.SetToolTip(pickColor, "打开 Windows 原生取色器选择颜色");

            _traySwatch = new Panel();
            _traySwatch.Width = 24;
            _traySwatch.Height = 24;
            _traySwatch.BorderStyle = BorderStyle.FixedSingle;
            _traySwatch.Margin = new Padding(0, 2, 10, 2);
            _traySwatch.BackColor = TrayIconRenderer.DefaultWorkPalette.Top;
            _tip.SetToolTip(_traySwatch, "图标顶部渐变颜色");

            _trayPreview32 = new PictureBox();
            _trayPreview32.Width = 32;
            _trayPreview32.Height = 32;
            _trayPreview32.SizeMode = PictureBoxSizeMode.CenterImage;
            _trayPreview32.Margin = new Padding(0, 0, 4, 0);
            _trayPreview32.BackColor = SystemColors.Control;
            _tip.SetToolTip(_trayPreview32, "32px 预览");

            _trayPreview16 = new PictureBox();
            _trayPreview16.Width = 16;
            _trayPreview16.Height = 16;
            _trayPreview16.SizeMode = PictureBoxSizeMode.CenterImage;
            _trayPreview16.Margin = new Padding(0, 8, 10, 0);
            _trayPreview16.BackColor = SystemColors.Control;
            _tip.SetToolTip(_trayPreview16, "16px 预览");

            Button reset = new Button();
            reset.Text = "恢复默认";
            reset.AutoSize = true;
            reset.Height = 24;
            reset.Margin = new Padding(0, 0, 8, 0);
            reset.Click += delegate { tb.Text = ""; tb.Focus(); };

            rowPanel.Controls.Add(tb);
            rowPanel.Controls.Add(pickColor);
            rowPanel.Controls.Add(_traySwatch);
            rowPanel.Controls.Add(_trayPreview32);
            rowPanel.Controls.Add(_trayPreview16);

            FlowLayoutPanel rowPanel2 = new FlowLayoutPanel();
            rowPanel2.FlowDirection = FlowDirection.LeftToRight;
            rowPanel2.WrapContents = false;
            rowPanel2.AutoSize = true;
            rowPanel2.Margin = new Padding(0, 2, 0, 0);
            rowPanel2.Padding = new Padding(0);

            _trayColorHint = new Label();
            _trayColorHint.AutoSize = true;
            _trayColorHint.ForeColor = Color.FromArgb(100, 116, 139);
            _trayColorHint.Margin = new Padding(0, 4, 3, 2);

            rowPanel2.Controls.Add(reset);
            rowPanel2.Controls.Add(_trayColorHint);

            cell.Controls.Add(rowPanel, 0, 0);
            cell.Controls.Add(rowPanel2, 0, 1);
            t.Controls.Add(cell, 1, row);
            return tb;
        }

        private void UpdateTrayColorPreview()
        {
            if (_workTrayColor == null || _traySwatch == null || _trayPreview32 == null || _trayPreview16 == null) return;
            string raw = (_workTrayColor.Text ?? "").Trim();
            if (raw.Length == 0)
            {
                TrayIconPalette def = TrayIconRenderer.DefaultWorkPalette;
                _traySwatch.BackColor = def.Top;
                SetPreviewImage(_trayPreview32, TrayIconRenderer.RenderWorkBitmap(32, def));
                SetPreviewImage(_trayPreview16, TrayIconRenderer.RenderWorkBitmap(16, def));
                _trayColorHint.Text = "留空使用内置橙色图标";
                _trayColorHint.ForeColor = Color.FromArgb(100, 116, 139);
                return;
            }
            Color selected;
            string normalized;
            if (!TrayIconRenderer.TryParseHexColor(raw, out selected, out normalized))
            {
                _traySwatch.BackColor = SystemColors.ControlDark;
                SetPreviewImage(_trayPreview32, null);
                SetPreviewImage(_trayPreview16, null);
                _trayColorHint.Text = "格式无效，请输入 #RRGGBB，例如 #3B82F6";
                _trayColorHint.ForeColor = Color.Firebrick;
                return;
            }
            TrayIconPalette palette = TrayIconRenderer.BuildWorkPalette(selected);
            _traySwatch.BackColor = palette.Top;
            SetPreviewImage(_trayPreview32, TrayIconRenderer.RenderWorkBitmap(32, palette));
            SetPreviewImage(_trayPreview16, TrayIconRenderer.RenderWorkBitmap(16, palette));
            _trayColorHint.Text = palette.WasAdjusted
                ? "颜色偏浅，已自动压暗以保证清晰"
                : "预览：自动生成渐变与描边";
            _trayColorHint.ForeColor = palette.WasAdjusted
                ? Color.FromArgb(180, 83, 9)
                : Color.FromArgb(100, 116, 139);
        }

        private static void SetPreviewImage(PictureBox box, Image image)
        {
            Image old = box.Image;
            box.Image = image;
            if (old != null) old.Dispose();
        }

        // ---------------------------------------------------------------- data loading

        private void RefreshAdapters()
        {
            WifiService wifi = new WifiService(_cfg);
            List<WlanAdapterInfo> adapters;
            try { adapters = wifi.GetWlanAdapters(); }
            catch { adapters = new List<WlanAdapterInfo>(); }

            FillAdapterCombo(_hotspotAdapter, adapters, _cfg.HotspotAdapter);
            FillAdapterCombo(_usbAdapter, adapters, _cfg.UsbAdapter);
        }

        private static void FillAdapterCombo(ComboBox combo, List<WlanAdapterInfo> adapters, string preferredAlias)
        {
            string want = preferredAlias;
            if (combo.SelectedItem is WlanAdapterInfo) want = ((WlanAdapterInfo)combo.SelectedItem).Alias;
            combo.Items.Clear();
            int select = -1;
            foreach (WlanAdapterInfo a in adapters)
            {
                int idx = combo.Items.Add(a);
                if (string.Equals(a.Alias, want, StringComparison.OrdinalIgnoreCase)) select = idx;
            }
            if (select < 0 && !string.IsNullOrEmpty(want))
            {
                WlanAdapterInfo dummy = new WlanAdapterInfo();
                dummy.Alias = want;
                dummy.Description = "当前配置（未检测到该无线网卡）";
                dummy.State = 0;
                combo.Items.Add(dummy);
                select = combo.Items.Count - 1;
            }
            if (select >= 0) combo.SelectedIndex = select;
        }

        private void InitSsidLists()
        {
            _hotspotSsid.Items.Clear();
            _usbSsid.Items.Clear();
            AddSsidUnique(_hotspotSsid, _cfg.HotspotSsid);
            AddSsidUnique(_usbSsid, _cfg.UsbSsid);
            _hotspotSsid.Text = _cfg.HotspotSsid;
            _usbSsid.Text = _cfg.UsbSsid;
        }

        private void StartScan(bool showEmptyMessage)
        {
            if (!_scanButton.Enabled) return;
            _scanButton.Enabled = false;
            _scanButton.Text = "正在扫描附近的 Wi-Fi...";
            string curHot = _hotspotSsid.Text;
            string curUsb = _usbSsid.Text;
            Thread t = new Thread(delegate()
            {
                List<string> ssids = new List<string>();
                string error = null;
                try { ssids = new WifiService(_cfg).ScanNearbySsids(); }
                catch (Exception ex) { error = ex.Message; }
                try
                {
                    BeginInvoke(new Action(delegate { ApplyScanResult(ssids, error, curHot, curUsb, showEmptyMessage); }));
                }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
        }

        private void ApplyScanResult(List<string> ssids, string error, string curHot, string curUsb, bool showEmptyMessage)
        {
            _scanButton.Enabled = true;
            _scanButton.Text = "刷新网卡 / 扫描附近 Wi-Fi（找到 " + ssids.Count + " 个）";
            _hotspotSsid.Items.Clear();
            _usbSsid.Items.Clear();
            foreach (string s in ssids) AddSsidUnique(_hotspotSsid, s);
            foreach (string s in ssids) AddSsidUnique(_usbSsid, s);
            AddSsidUnique(_hotspotSsid, curHot);
            AddSsidUnique(_usbSsid, curUsb);
            _hotspotSsid.Text = curHot;
            _usbSsid.Text = curUsb;
            if (showEmptyMessage && (ssids.Count == 0 || error != null))
            {
                string msg = error != null ? ("扫描 Wi-Fi 失败：" + error) : "没有扫描到附近的 Wi-Fi（可检查无线网卡是否已打开，或手动输入 SSID）。";
                MessageBox.Show(msg, "ClashWiFi", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private static void AddSsidUnique(ComboBox combo, string ssid)
        {
            if (string.IsNullOrEmpty(ssid)) return;
            if (!combo.Items.Contains(ssid)) combo.Items.Add(ssid);
        }

        private void RefreshProfiles()
        {
            List<ClashProfile> profiles = ProfileStore.LoadProfiles(_cfg);
            FillProfileCombo(_normalProfile, profiles, _cfg.SanmaoProfileUid);
            FillProfileCombo(_zeroProfile, profiles, _cfg.ZeroProfileUid);
            _detectedDir.Text = _cfg.ConfigDir;
        }

        private static void FillProfileCombo(ComboBox combo, List<ClashProfile> profiles, string preferredUid)
        {
            string wantUid = preferredUid;
            if (combo.SelectedItem is ClashProfile) wantUid = ((ClashProfile)combo.SelectedItem).Uid;
            combo.Items.Clear();
            int select = -1;
            foreach (ClashProfile p in profiles)
            {
                int idx = combo.Items.Add(p);
                if (p.Uid == wantUid) select = idx;
            }
            if (select < 0 && !string.IsNullOrEmpty(wantUid))
            {
                ClashProfile dummy = new ClashProfile();
                dummy.Uid = wantUid;
                dummy.Name = wantUid + "（未在 profiles.yaml 找到）";
                combo.Items.Add(dummy);
                select = combo.Items.Count - 1;
            }
            if (select >= 0) combo.SelectedIndex = select;
            else if (combo.Items.Count > 0) combo.SelectedIndex = 0;
        }

        private void RefreshEndpointInfo()
        {
            try
            {
                ClashService clash = new ClashService(_cfg, new Logger(_cfg));
                clash.LoadEndpoint();
                string secretState = string.IsNullOrEmpty(clash.Secret) ? "未找到（可能无需密钥）" : "已读取";
                _endpointInfo.Text = clash.Controller + "  ·  密钥：" + secretState;
            }
            catch (Exception ex)
            {
                _endpointInfo.Text = "读取失败：" + ex.Message;
            }
        }

        // ---------------------------------------------------------------- save

        private static string T(TextBox tb)
        {
            return (tb.Text ?? "").Trim();
        }

        private static string SelectedAlias(ComboBox cb)
        {
            if (cb.SelectedItem is WlanAdapterInfo) return ((WlanAdapterInfo)cb.SelectedItem).Alias;
            return (cb.Text ?? "").Trim();
        }

        private static string SelectedUid(ComboBox cb)
        {
            if (cb.SelectedItem is ClashProfile) return ((ClashProfile)cb.SelectedItem).Uid;
            return "";
        }

        private void OnSaveClick(object sender, EventArgs e)
        {
            string hotspotAdapter = SelectedAlias(_hotspotAdapter);
            string usbAdapter = SelectedAlias(_usbAdapter);
            string hotspotSsid = (_hotspotSsid.Text ?? "").Trim();
            string usbSsid = (_usbSsid.Text ?? "").Trim();
            string normalUid = SelectedUid(_normalProfile);
            string zeroUid = SelectedUid(_zeroProfile);

            if (string.IsNullOrEmpty(hotspotAdapter) || string.IsNullOrEmpty(usbAdapter))
            {
                MessageBox.Show("请先选择主 Wi-Fi 网卡和 USB Wi-Fi 网卡。", "ClashWiFi", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (string.IsNullOrEmpty(hotspotSsid) || string.IsNullOrEmpty(usbSsid))
            {
                MessageBox.Show("请选择或输入主 Wi-Fi 热点和 USB Wi-Fi 的 SSID。", "ClashWiFi", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (string.IsNullOrEmpty(normalUid) || string.IsNullOrEmpty(zeroUid))
            {
                MessageBox.Show("请选择正常模式订阅和工位模式订阅。", "ClashWiFi", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (string.IsNullOrEmpty((_zeroHost.Text ?? "").Trim()))
            {
                MessageBox.Show("请填写工位主机地址。", "ClashWiFi", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            int pollSeconds;
            if (!TryParsePollInterval(_poll.Text, out pollSeconds))
            {
                MessageBox.Show("轮询间隔格式不正确，请输入 10–86400 秒之间的数值，或选择 30秒 / 1分钟 / 3分钟 / 5分钟 / 10分钟。", "ClashWiFi", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            string normalizedWorkColor = "";
            string workTrayColorText = (_workTrayColor.Text ?? "").Trim();
            if (workTrayColorText.Length > 0)
            {
                Color parsedColor;
                if (!TrayIconRenderer.TryParseHexColor(workTrayColorText, out parsedColor, out normalizedWorkColor))
                {
                    MessageBox.Show("工位模式托盘图标颜色格式不正确，请输入 #RRGGBB，例如 #3B82F6，或留空使用默认橙色图标。", "ClashWiFi", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    _workTrayColor.Focus();
                    return;
                }
            }

            Dictionary<string, object> wifi = new Dictionary<string, object>();
            wifi["hotspotAdapter"] = hotspotAdapter;
            wifi["hotspotSsid"] = hotspotSsid;
            wifi["usbAdapter"] = usbAdapter;
            wifi["usbSsid"] = usbSsid;
            wifi["autoConnectHotspot"] = _autoHotspot.Checked;
            wifi["autoConnectUsb"] = _autoUsb.Checked;

            Dictionary<string, object> clash = new Dictionary<string, object>();
            clash["normalProfileUid"] = normalUid;
            clash["zeroProfileUid"] = zeroUid;

            Dictionary<string, object> zero = new Dictionary<string, object>();
            zero["host"] = (_zeroHost.Text ?? "").Trim();
            zero["port"] = (long)_zeroPort.Value;
            zero["probeTcp"] = _probeTcp.Checked;

            Dictionary<string, object> route = new Dictionary<string, object>();
            route["checkEnabled"] = _routeCheck.Checked;
            route["destination"] = (_routeDest.Text ?? "").Trim();
            route["mask"] = (_routeMask.Text ?? "").Trim();

            Dictionary<string, object> behavior = new Dictionary<string, object>();
            behavior["tunOnNormal"] = _tunNormal.Checked;
            behavior["tunOnZero"] = _tunZero.Checked;
            behavior["notifyBalloon"] = _balloon.Checked;
            behavior["pauseDisconnectUsb"] = _pauseDisconnectUsb.Checked;

            Dictionary<string, object> timeouts = new Dictionary<string, object>();
            timeouts["connectMs"] = (long)_connectSec.Value * 1000L;
            timeouts["httpMs"] = (long)_httpSec.Value * 1000L;

            Dictionary<string, object> logging = new Dictionary<string, object>();
            logging["maxBytes"] = (long)Math.Round((double)_logMb.Value * 1024.0 * 1024.0);

            Dictionary<string, object> appearance = new Dictionary<string, object>();
            appearance["workTrayColor"] = normalizedWorkColor;

            string updateMirror = (_updateMirror.Text ?? "").Trim();
            if (updateMirror.Length > 0 &&
                !updateMirror.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !updateMirror.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show("GitHub 镜像地址格式不正确，请输入以 http:// 或 https:// 开头的地址（例如 https://gh-proxy.com/），或留空直连。", "ClashWiFi", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _updateMirror.Focus();
                return;
            }
            Dictionary<string, object> update = new Dictionary<string, object>();
            update["autoCheck"] = _updateAuto.Checked;
            update["mirror"] = updateMirror;
            update["token"] = (_updateToken.Text ?? "").Trim();

            Dictionary<string, object> root = new Dictionary<string, object>();
            root["pollIntervalSeconds"] = (long)pollSeconds;
            root["wifi"] = wifi;
            root["clash"] = clash;
            root["zero"] = zero;
            root["route"] = route;
            root["behavior"] = behavior;
            root["appearance"] = appearance;
            root["update"] = update;
            root["timeouts"] = timeouts;
            root["logging"] = logging;

            string json = MiniJson.SerializePretty(root);
            AppConfig check = new AppConfig();
            string err = check.ApplyJson(json);
            if (err != null)
            {
                MessageBox.Show("配置有误，未保存：\n" + err, "ClashWiFi", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_cfg.ConfigFile));
                File.WriteAllText(_cfg.ConfigFile, json, new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                MessageBox.Show("写入配置文件失败：\n" + ex.Message, "ClashWiFi", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            try
            {
                AutoStart.SetEnabled(_autoStart.Checked, Application.ExecutablePath);
            }
            catch (Exception ex)
            {
                MessageBox.Show("更新开机自启设置失败：\n" + ex.Message, "ClashWiFi", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }

            if (TrayColorSaved != null) TrayColorSaved(normalizedWorkColor);
            if (_onSaved != null) _onSaved();
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}