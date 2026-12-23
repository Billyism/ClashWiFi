using System;
using System.Collections.Generic;
using System.Threading;

namespace ClashWifi
{
    public sealed class StatusSnapshot
    {
        public string Mode = "启动中…";
        public string WlanSsid = "-";
        public string UsbSsid = "-";
        public bool IsZero;
        public bool TunEnabled;
        public bool Paused;
        public DateTime Timestamp;
    }

    /// <summary>
    /// Decision engine + worker thread.
    /// Poll every PollIntervalSeconds and immediately at startup; every poll checks the configured SSIDs:
    ///  - If an adapter is already connected to its configured SSID, skip scanning that adapter completely.
    ///  - Otherwise targeted-scan only that adapter for that configured SSID (stop as soon as found or scan complete).
    ///  - WLAN connected to the configured hotspot SSID -> NORMAL: TUN off, 三毛+喵喵 payload
    ///  - otherwise                                      -> ZERO: ensure USB connected to configured USB SSID (gate!) -> Zero payload -> TUN on
    /// USB Wi-Fi is also kept connected to the configured USB SSID on every poll, in both modes.
    /// Manual recheck / force actions are queued from the tray menu.
    /// </summary>
    public sealed class Orchestrator
    {
        private const int ActPoll = 0;
        private const int ActForceNormal = 1;
        private const int ActForceZero = 2;
        private const int ActReloadConfig = 3;
        private const int ActPause = 4;
        private const int ActResume = 5;

        private readonly AppConfig _cfg;
        private readonly Logger _log;
        private readonly WifiService _wifi;
        private readonly ClashService _clash;
        private readonly PayloadBuilder _payloads;
        private readonly RouteGuard _guard;

        private readonly object _queueLock = new object();
        private readonly Queue<int> _actions = new Queue<int>();
        private readonly AutoResetEvent _signal = new AutoResetEvent(false);
        private Thread _thread;
        private volatile bool _running;
        private volatile bool _paused;

        public Action<StatusSnapshot> OnStatus;
        public bool IsPaused { get { return _paused; } }

        public Orchestrator(AppConfig cfg, Logger log, WifiService wifi, ClashService clash, PayloadBuilder payloads, RouteGuard guard)
        {
            _cfg = cfg; _log = log; _wifi = wifi; _clash = clash; _payloads = payloads; _guard = guard;
        }

        public void Start()
        {
            _running = true;
            _thread = new Thread(WorkerLoop);
            _thread.IsBackground = true;
            _thread.Name = "ClashWifiWorker";
            Enqueue(ActPoll); // startup sync
            _thread.Start();
        }

        public void Stop()
        {
            _running = false;
            try { _signal.Set(); } catch { }
        }

        public void RequestRecheck() { if (_paused) return; Enqueue(ActPoll); }
        public void RequestManualNormal() { if (_paused) return; Enqueue(ActForceNormal); }
        public void RequestManualZero() { if (_paused) return; Enqueue(ActForceZero); }
        public void RequestReloadConfig() { if (_paused) return; Enqueue(ActReloadConfig); }

        public void RequestPause()
        {
            lock (_queueLock)
            {
                _actions.Clear();
                _paused = true;
                _actions.Enqueue(ActPause);
            }
            try { _signal.Set(); } catch { }
        }

        public void RequestResume()
        {
            lock (_queueLock)
            {
                _actions.Clear();
                _paused = false;
                _actions.Enqueue(ActResume);
            }
            try { _signal.Set(); } catch { }
        }

        private void Enqueue(int action)
        {
            lock (_queueLock) { _actions.Enqueue(action); }
            try { _signal.Set(); } catch { }
        }

        private int Dequeue()
        {
            lock (_queueLock)
            {
                if (_actions.Count == 0) return -1;
                return _actions.Dequeue();
            }
        }

        private void WorkerLoop()
        {
            DateTime nextPoll = DateTime.UtcNow.AddSeconds(_cfg.PollIntervalSeconds);
            while (_running)
            {
                int action = Dequeue();
                if (action < 0)
                {
                    if (_paused)
                    {
                        _signal.WaitOne(60000);
                        continue;
                    }
                    TimeSpan remain = nextPoll - DateTime.UtcNow;
                    if (remain <= TimeSpan.Zero)
                    {
                        action = ActPoll;
                    }
                    else
                    {
                        int waitMs = (int)Math.Min(remain.TotalMilliseconds, 60000.0);
                        if (waitMs < 1) waitMs = 1;
                        _signal.WaitOne(waitMs);
                        continue;
                    }
                }

                if (_paused && action != ActPause && action != ActResume) continue;
                if (action == ActPoll) nextPoll = DateTime.UtcNow.AddSeconds(_cfg.PollIntervalSeconds);
                if (action == ActResume) nextPoll = DateTime.UtcNow.AddSeconds(_cfg.PollIntervalSeconds);

                try
                {
                    if (action == ActForceNormal) { _log.Info("=== 手动操作：切到 三毛+喵喵 ==="); ApplyNormalInternal("手动"); }
                    else if (action == ActForceZero) { _log.Info("=== 手动操作：切到工位模式 ==="); ApplyZeroInternal("手动"); }
                    else if (action == ActReloadConfig) { ReloadConfig(); }
                    else if (action == ActPause) { PauseAndRestoreNormal(); }
                    else if (action == ActResume) { _log.Info("=== 恢复自动检测 ==="); ReloadConfig(); }
                    else { Poll(); }
                }
                catch (Exception ex)
                {
                    _log.Error("执行动作失败", ex);
                    if (_paused) PublishStatus("已暂停检测（出错，详见日志）", false);
                    else PublishStatus("出错（详见日志）", false);
                }
            }
        }

        private void ReloadConfig()
        {
            _log.Info("=== 重新加载配置文件 ===");
            string err = _cfg.ReloadFromFile();
            if (err != null)
            {
                _log.Error("重新加载配置失败，继续使用当前配置: " + err);
                PublishStatus("配置加载失败（详见日志）", false);
                return;
            }
            _log.Info(string.Format("配置已重新加载: 轮询={0}s, 热点={1}/{2}, USB={3}/{4}, 正常配置={5}, 工位配置={6}",
                _cfg.PollIntervalSeconds, _cfg.HotspotAdapter, _cfg.HotspotSsid, _cfg.UsbAdapter, _cfg.UsbSsid,
                _cfg.NormalProfilePath, _cfg.ZeroProfilePath));
            Enqueue(ActPoll); // run a fresh check with the new config (resets poll timer)
        }

        private void Poll()
        {
            if (_paused)
            {
                _log.Info("自动检测已暂停，跳过本次轮询");
                return;
            }
            _log.Info("===== 定时周期检测（间隔 " + _cfg.PollIntervalSeconds + " 秒）=====");

            Dictionary<string, string> ssids = SafeSsids();
            string wlan = GetSsid(ssids, _cfg.HotspotAdapter);
            string usb = GetSsid(ssids, _cfg.UsbAdapter);
            _log.Info(string.Format("当前连接: {0}={1}, {2}={3}",
                _cfg.HotspotAdapter, Show(wlan), _cfg.UsbAdapter, Show(usb)));

            // Only scan adapters that are NOT already on their configured SSID; each scan targets just that SSID.
            string usbAfter;
            EnsureTargetConnected("USB WiFi", _cfg.UsbAdapter, _cfg.UsbSsid, usb, _cfg.AutoConnectUsb, out usbAfter);

            string wlanAfter;
            bool hotspotConnected = EnsureTargetConnected("主 WiFi", _cfg.HotspotAdapter, _cfg.HotspotSsid, wlan, _cfg.AutoConnectHotspot, out wlanAfter);

            _log.Info(string.Format("检测后连接: {0}={1}, {2}={3}",
                _cfg.HotspotAdapter, Show(wlanAfter), _cfg.UsbAdapter, Show(usbAfter)));

            if (hotspotConnected)
            {
                _log.Info("判定：热点 \"" + _cfg.HotspotSsid + "\" 已连接 -> 正常模式（三毛 + TUN " + (_cfg.TunOnNormal ? "开" : "关") + "）");
                ApplyNormalInternal("自动");
            }
            else
            {
                _log.Info(string.Format("判定：热点未连接 -> 工位模式（先保证 USB 连 {0}，再切工位模式并{1}TUN）", _cfg.UsbSsid, _cfg.TunOnZero ? "开" : "关"));
                ApplyZeroInternal("自动");
            }
        }

        private bool EnsureTargetConnected(string label, string adapterAlias, string targetSsid, string currentSsid, bool autoConnect, out string finalSsid)
        {
            finalSsid = currentSsid;
            if (_paused) return false;
            if (string.Equals(currentSsid, targetSsid, StringComparison.Ordinal))
            {
                _log.Info(string.Format("{0} 已连接配置目标 \"{1}\"，跳过扫描", label, targetSsid));
                return true;
            }

            _log.Info(string.Format("{0} 未连接 \"{1}\"（当前: {2}），定向扫描网卡 \"{3}\" 检查目标是否存在...",
                label, targetSsid, Show(currentSsid), adapterAlias));
            int elapsed;
            string scanErr;
            bool visible = _wifi.ScanForSsid(adapterAlias, targetSsid, 2500, out elapsed, out scanErr);
            if (!string.IsNullOrEmpty(scanErr))
                _log.Warn(string.Format("{0} 定向扫描失败（耗时 {1} ms）: {2}", label, elapsed, scanErr));
            else
                _log.Info(string.Format("{0} 定向扫描完成: \"{1}\" {2}（耗时 {3} ms）", label, targetSsid, visible ? "存在" : "未发现", elapsed));
            if (_paused)
            {
                _log.Info("自动检测已暂停，取消连接 " + label);
                return false;
            }
            if (!visible) return false;

            if (!autoConnect)
            {
                _log.Info(string.Format("{0} 扫描到目标 \"{1}\"，但自动重连开关已关闭，不连接", label, targetSsid));
                return false;
            }

            _log.Info(string.Format("{0} 扫描到目标 \"{1}\"，尝试连接...", label, targetSsid));
            string msg;
            bool ok = _wifi.Connect(adapterAlias, targetSsid, targetSsid, _cfg.ConnectTimeoutMs, out msg);
            _log.Info(string.Format("连接{0}: {1} | {2}", label, ok ? "成功" : "失败", msg));
            string diag;
            string now = _wifi.GetSsid(adapterAlias, out diag);
            finalSsid = now;
            if (string.Equals(now, targetSsid, StringComparison.Ordinal)) return true;
            _log.Warn(string.Format("{0} 连接后当前 SSID 仍为 {1}（目标: \"{2}\"）", label, Show(now), targetSsid));
            return false;
        }

        // ---------------------------------------------------------------- Normal

        private void ApplyNormalInternal(string reason, bool ensureUsb = true)
        {
            _log.Info(string.Format("应用正常模式：三毛+喵喵 / TUN {0}（{1}）", _cfg.TunOnNormal ? "开" : "关", reason));

            // Best-effort: keep USB Wi-Fi on the configured USB SSID in normal mode as well.
            if (ensureUsb)
            {
                string diagUsb;
                string usb = _wifi.GetSsid(_cfg.UsbAdapter, out diagUsb);
                if (!string.Equals(usb, _cfg.UsbSsid, StringComparison.Ordinal) && _cfg.AutoConnectUsb)
                {
                    _log.Info(string.Format("USB WiFi 当前不是 {0}（{1}），尝试连接 {0}...", _cfg.UsbSsid, Show(usb)));
                    string msg;
                    _wifi.Connect(_cfg.UsbAdapter, _cfg.UsbSsid, _cfg.UsbSsid, _cfg.ConnectTimeoutMs, out msg);
                    _log.Info("连接 " + _cfg.UsbSsid + " 结果: " + msg);
                }
            }

            string pingDetail;
            if (!_clash.Ping(out pingDetail))
            {
                _log.Warn("Clash 控制器不可用: " + pingDetail + "，跳过订阅切换");
                PublishStatus("正常 · 三毛+喵喵（Clash 未运行）", false);
                return;
            }

            bool wantTun = _cfg.TunOnNormal;
            if (!wantTun && _clash.GetTunEnabled())
            {
                _log.Info("TUN 当前开启，先关闭 TUN");
                _clash.SetTun(false);
                _log.Info("TUN 已关闭");
            }

            if (_clash.IsZeroLive())
            {
                string src;
                string yaml = _payloads.BuildSanmaoPayload(out src);
                _log.Info("PUT 三毛配置（" + yaml.Length + " chars，template=" + src + "）");
                _clash.ReloadPayload(yaml);
                if (_clash.IsZeroLive())
                    throw new InvalidOperationException("PUT 三毛后 /proxies 仍检测到工位订阅节点。");
                _log.Info("三毛配置已生效");
            }
            else
            {
                _log.Info("当前已是三毛订阅，无需重载配置");
            }

            if (_clash.GetTunEnabled() != wantTun)
            {
                _log.Warn("三毛配置重载后 TUN 状态不符，调整为 " + (wantTun ? "开启" : "关闭"));
                _clash.SetTun(wantTun);
            }

            _log.Info(string.Format("正常模式就绪：三毛+喵喵，TUN {0}", wantTun ? "开启" : "关闭"));
            PublishStatus(string.Format("正常 · 三毛+喵喵（TUN {0}）", wantTun ? "开" : "关"), false);
        }

        // ---------------------------------------------------------------- Zero

        private void ApplyZeroInternal(string reason)
        {
            if (_paused)
            {
                _log.Info("自动检测已暂停，取消工位模式应用");
                return;
            }
            _log.Info("应用工位模式（" + reason + "）：先校验 USB WiFi 已连目标 SSID，再切换配置并开 TUN");

            // Gate 1: USB Wi-Fi must be connected to the configured USB SSID.
            string diag;
            string usb = _wifi.GetSsid(_cfg.UsbAdapter, out diag);
            if (!string.Equals(usb, _cfg.UsbSsid, StringComparison.Ordinal) && _cfg.AutoConnectUsb)
            {
                _log.Info(string.Format("USB WiFi 当前不是 {0}（{1}），尝试连接 {0}... [{2}]", _cfg.UsbSsid, Show(usb), diag));
                string msg;
                _wifi.Connect(_cfg.UsbAdapter, _cfg.UsbSsid, _cfg.UsbSsid, _cfg.ConnectTimeoutMs, out msg);
                _log.Info("连接 " + _cfg.UsbSsid + " 结果: " + msg);
                usb = _wifi.GetSsid(_cfg.UsbAdapter, out diag);
            }
            if (!string.Equals(usb, _cfg.UsbSsid, StringComparison.Ordinal))
            {
                _log.Warn(string.Format("USB WiFi 未连接 {0}（当前: {1}），已取消，不开启 TUN", _cfg.UsbSsid, Show(usb)));
                DisableTunBestEffort("USB WiFi 未连接 " + _cfg.UsbSsid);
                PublishStatus("工位模式已取消：USB WiFi 未连 " + _cfg.UsbSsid, false);
                return;
            }

            // Gate 2: valid IPv4 + gateway on the work Wi-Fi interface.
            string ip, gw;
            bool hasIp = _guard.TryGetIpv4(_cfg.UsbAdapter, out ip, out gw);
            if (!hasIp || string.IsNullOrEmpty(gw))
            {
                _log.Warn(string.Format("{0} 已连接但 IPv4/网关无效（ip={1}, gw={2}），已取消，不开启 TUN",
                    _cfg.UsbAdapter, ip ?? "-", gw ?? "-"));
                DisableTunBestEffort("USB 无有效 IPv4/网关");
                PublishStatus("工位模式已取消：" + _cfg.UsbAdapter + " 无有效 IPv4/网关", false);
                return;
            }
            _log.Info(string.Format("{0} 网络就绪: IP={1}, GW={2}", _cfg.UsbAdapter, ip, gw));

            if (_cfg.RouteCheckEnabled)
            {
                string routeLine;
                bool hasRoute = _guard.HasRoute10(ip, out routeLine);
                if (hasRoute) _log.Info(string.Format("{0}/{1} 路由指向 USB 网卡: {2}", _cfg.RouteDestination, _cfg.RouteMask, routeLine));
                else _log.Warn(string.Format("{0}/{1} 路由未指向 {2}（工位模式下默认路由仍走 USB，继续）", _cfg.RouteDestination, _cfg.RouteMask, _cfg.UsbAdapter));
            }
            else
            {
                _log.Info("路由检查已在配置中关闭（route.checkEnabled=false）");
            }

            // Clash controller must answer.
            string pingDetail;
            if (!_clash.Ping(out pingDetail))
            {
                _log.Warn("Clash 控制器不可用: " + pingDetail + "，不切换");
                PublishStatus("工位模式未完成：Clash 控制器不可用", false);
                return;
            }

            // Switch subscription first (Zero YAML is always re-read fresh from disk).
            if (_paused)
            {
                _log.Info("自动检测已暂停，不切换工位订阅");
                return;
            }
            if (!_clash.IsZeroLive())
            {
                if (_clash.GetTunEnabled())
                {
                    _log.Info("当前不是工位模式但 TUN 开着，切换前先关闭 TUN");
                    _clash.SetTun(false);
                }
                string yaml = _payloads.BuildZeroPayload();
                _log.Info("PUT 工位配置（" + yaml.Length + " chars）");
                _clash.ReloadPayload(yaml);
                if (!_clash.IsZeroLive())
                    throw new InvalidOperationException("PUT 工位配置后 /proxies 仍未检测到工位节点。");
                _log.Info("工位配置已生效");
            }
            else
            {
                _log.Info("当前已是工位模式订阅，无需重载配置");
            }

            // Gate 3: re-check right before enabling TUN that USB is still on the target SSID.
            usb = _wifi.GetSsid(_cfg.UsbAdapter, out diag);
            if (!string.Equals(usb, _cfg.UsbSsid, StringComparison.Ordinal))
            {
                _log.Warn(string.Format("开启 TUN 前复查失败：USB WiFi 已不在 {0}（当前: {1}），不开启 TUN", _cfg.UsbSsid, Show(usb)));
                DisableTunBestEffort("开启 TUN 前 " + _cfg.UsbSsid + " 断开");
                PublishStatus("工位模式已取消：开启 TUN 前 " + _cfg.UsbSsid + " 断开", false);
                return;
            }

            if (_cfg.ProbeTcp)
            {
                bool tcpOk = _guard.TcpProbe(_cfg.ZeroHost, _cfg.ZeroPort, 2000);
                _log.Info("工位主机 TCP 探测 " + _cfg.ZeroHost + ":" + _cfg.ZeroPort + " => " + (tcpOk ? "可达" : "不可达（仅提示）"));
            }

            bool wantTun = _cfg.TunOnZero;
            if (_paused)
            {
                _log.Info("自动检测已暂停，不开启 TUN");
                return;
            }
            bool tunNow = _clash.GetTunEnabled();
            if (tunNow != wantTun)
            {
                _log.Info((wantTun ? "开启" : "关闭") + " TUN（仅改 tun.enable，保留 stack/dns 等其余字段）");
                _clash.SetTun(wantTun);
                _log.Info(string.Format("TUN 已{0}", wantTun ? "开启" : "关闭"));
            }
            else
            {
                _log.Info(string.Format("TUN 已是{0}状态", wantTun ? "开启" : "关闭"));
            }

            _log.Info(string.Format("工位模式就绪：工位模式订阅，TUN {0}，经 {1} WiFi 走工位主机", wantTun ? "开启" : "关闭", _cfg.UsbSsid));
            PublishStatus(wantTun
                ? string.Format("工位模式 + TUN（经 {0} WiFi）", _cfg.UsbSsid)
                : string.Format("工位模式（TUN 关，经 {0} WiFi）", _cfg.UsbSsid), true);
        }

        // ---------------------------------------------------------------- Pause / resume

        private void PauseAndRestoreNormal()
        {
            _log.Info("=== 暂停自动检测并恢复正常上网模式 ===");
            bool ok = true;
            string failReason = "";
            string pingDetail;
            if (!_clash.Ping(out pingDetail))
            {
                ok = false;
                failReason = "Clash 控制器不可用: " + pingDetail;
                _log.Warn("暂停恢复跳过 Clash 切换：" + failReason);
            }
            else
            {
                try
                {
                    if (_clash.GetTunEnabled())
                    {
                        _log.Info("暂停恢复：先关闭 TUN");
                        _clash.SetTun(false);
                        _log.Info("暂停恢复：TUN 已关闭");
                    }
                    else
                    {
                        _log.Info("暂停恢复：TUN 已处于关闭状态");
                    }

                    if (_clash.IsZeroLive())
                    {
                        string src;
                        string yaml = _payloads.BuildSanmaoPayload(out src);
                        _log.Info("暂停恢复：PUT 三毛配置（" + yaml.Length + " chars，template=" + src + "）");
                        _clash.ReloadPayload(yaml);
                        if (_clash.IsZeroLive())
                            throw new InvalidOperationException("PUT 三毛后仍检测到工位订阅节点。");
                        _log.Info("暂停恢复：三毛配置已生效");
                    }
                    else
                    {
                        _log.Info("暂停恢复：当前已是三毛订阅，无需重载配置");
                    }

                    if (_clash.GetTunEnabled())
                    {
                        _log.Warn("暂停恢复：切换后 TUN 仍开启，再次关闭");
                        _clash.SetTun(false);
                    }
                    if (_clash.GetTunEnabled())
                        throw new InvalidOperationException("TUN 仍处于开启状态。");
                }
                catch (Exception ex)
                {
                    ok = false;
                    failReason = ex.Message;
                    _log.Error("暂停恢复：恢复正常上网模式失败", ex);
                    try
                    {
                        if (_clash.Ping(out pingDetail) && _clash.GetTunEnabled())
                        {
                            _clash.SetTun(false);
                            _log.Warn("暂停恢复失败后已尽力关闭 TUN");
                        }
                    }
                    catch (Exception ex2) { _log.Error("暂停恢复：尽力关闭 TUN 失败", ex2); }
                }
            }

            if (!ok)
            {
                _log.Warn("暂停恢复未完成：" + failReason + "；保持暂停状态，未主动断开 USB WiFi");
                PublishStatus("已暂停检测（恢复正常失败，请检查 Clash）", false);
                return;
            }

            if (_cfg.PauseDisconnectUsb)
            {
                try
                {
                    string diagUsb;
                    string usb = _wifi.GetSsid(_cfg.UsbAdapter, out diagUsb);
                    if (!string.IsNullOrEmpty(_cfg.UsbSsid) && string.Equals(usb, _cfg.UsbSsid, StringComparison.Ordinal))
                    {
                        _log.Info(string.Format("暂停恢复：按设置断开 USB WiFi {0} 与 \"{1}\" 的连接", _cfg.UsbAdapter, _cfg.UsbSsid));
                        string msg;
                        bool disconnected = _wifi.Disconnect(_cfg.UsbAdapter, out msg);
                        _log.Info("暂停恢复：断开 USB WiFi " + (disconnected ? "成功" : "失败") + " | " + msg);
                    }
                    else
                    {
                        _log.Info("暂停恢复：USB WiFi 当前未连接配置的工位 SSID，无需断开");
                    }
                }
                catch (Exception ex)
                {
                    _log.Error("暂停恢复：断开 USB WiFi 失败", ex);
                }
            }
            else
            {
                _log.Info("暂停恢复：设置未开启“暂停检测时断开 USB Wi-Fi”，保留当前 USB WiFi 连接");
            }

            _log.Info("已暂停自动检测：正常订阅 + TUN 关闭，等待手动恢复检测");
            PublishStatus("已暂停检测（正常上网）", false);
        }

        // ---------------------------------------------------------------- helpers

        /// <summary>Never leave TUN enabled when the target SSID precondition no longer holds.</summary>
        private void DisableTunBestEffort(string why)
        {
            try
            {
                string detail;
                if (!_clash.Ping(out detail)) return;
                if (_clash.GetTunEnabled())
                {
                    _log.Warn("按安全策略关闭 TUN：" + why);
                    _clash.SetTun(false);
                    _log.Info("TUN 已关闭");
                }
            }
            catch (Exception ex)
            {
                _log.Error("按安全策略关闭 TUN 失败", ex);
            }
        }

        private Dictionary<string, string> SafeSsids()
        {
            try { return _wifi.GetConnectedSsids(); }
            catch (Exception ex)
            {
                _log.Error("读取当前 SSID 失败", ex);
                return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }
        }

        private static string GetSsid(Dictionary<string, string> map, string alias)
        {
            string v;
            if (map != null && map.TryGetValue(alias, out v)) return v;
            return null;
        }

        private static string Show(string ssid)
        {
            return string.IsNullOrEmpty(ssid) ? "(未连接)" : "\"" + ssid + "\"";
        }

        private void PublishStatus(string mode, bool isZero)
        {
            StatusSnapshot snap = new StatusSnapshot();
            snap.Mode = mode;
            snap.IsZero = isZero;
            snap.Paused = _paused;
            snap.Timestamp = DateTime.Now;
            try
            {
                string d1, d2;
                snap.WlanSsid = _wifi.GetSsid(_cfg.HotspotAdapter, out d1);
                snap.UsbSsid = _wifi.GetSsid(_cfg.UsbAdapter, out d2);
            }
            catch { }
            try { snap.TunEnabled = _clash.GetTunEnabled(); }
            catch { snap.TunEnabled = false; }
            Action<StatusSnapshot> cb = OnStatus;
            if (cb != null)
            {
                try { cb(snap); } catch { }
            }
        }
    }
}