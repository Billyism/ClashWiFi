# ClashWiFi

Windows 原生托盘小工具：根据电脑当前连接的 Wi-Fi，自动通过 Clash Verge（mihomo 外部控制器 API）热切换订阅和 TUN 模式。

- 纯 WinForms + NotifyIcon，无 WebView / Electron，无第三方依赖（.NET Framework 4.x，系统自带 `csc.exe` 编译）。
- 只调用 mihomo 外部控制器 API（`/configs`、`/proxies`）做配置热切换和 TUN 开关，不修改 Clash Verge 的配置文件，不重启 Verge，不点 GUI。
- 通用化设计：无线网卡、Wi-Fi SSID、Clash Verge 配置目录、订阅、控制器地址与 secret 都可自动识别或在设置界面下拉选择，不写死某一台机器。

## 流程图与网络拓扑

程序从触发检测到正常/工位模式切换的完整流程如下：

![ClashWiFi 程序流程](docs/flow.svg)

本机、Clash Verge（mihomo）与两条 Wi-Fi 出口之间的网络拓扑和流量路径如下：

![ClashWiFi 网络拓扑](docs/topology.svg)

- **正常模式**：主 Wi-Fi 连接主热点（如 `手机热点`）时，切换正常订阅并关闭 TUN，流量走主 Wi-Fi 出口。
- **工位模式**：主热点未连接时，确保 USB Wi-Fi 连接目标 SSID（如 `WORK-WIFI`）且 IPv4/网关有效，切换工位订阅并开启 TUN，流量经工位主机 SOCKS5 出口转发。
- **安全门槛**：USB 未连接目标 SSID、无有效 IPv4/网关、API 不可用或热切校验失败时，不会开启 TUN。

## 功能概览

- 两种工作模式：
  - **正常模式**：主 Wi-Fi 连上指定热点时，切到正常订阅（三毛+喵喵），并**关闭 TUN**。
  - **工位模式**：主 Wi-Fi 未连热点时，先确保 USB Wi-Fi 连上指定 SSID（如 `WORK-WIFI`）且有有效 IPv4/网关，再切到工位订阅，最后**开启 TUN**。
- **暂停检测（恢复正常上网）**：托盘右键勾选后停止轮询与网络事件自动检测，关闭 TUN 并热切回正常订阅（三毛+喵喵），不再自动扫描/连接主热点与 USB `WORK-WIFI`，主 Wi-Fi 留给用户手动连接其他临时热点；按设置可一次性断开 USB Wi-Fi 与工位 Wi-Fi 的连接。取消勾选后重新加载配置并立即检测。暂停状态仅本次运行有效，重启程序后自动恢复检测。
- 轮询间隔默认 10 分钟，可在设置中选择 30 秒 / 1 分钟 / 3 分钟 / 5 分钟 / 10 分钟或自行输入；启动时立即检测一次；状态已经一致时不重复写 API。
- **每轮轮询只做定向检查**：网卡已连接配置目标 SSID 时跳过扫描；未连接时才只对该网卡定向扫描配置的 SSID（找到或扫描完成就立即返回）。扫描到主热点（如 `手机热点`）时先自动连接，再按结果切换；同时每轮都确保 USB Wi-Fi 连在配置的目标 SSID（如 `WORK-WIFI`）上，两个模式下都保持。
- **断网/网络变化即时触发**：监听 Windows 网络可用性与地址变化事件，Wi-Fi 断开、重连或切换后约 2 秒自动立即检测一次，不必等 10 分钟轮询。
- 托盘图标颜色区分模式；悬浮提示显示模式、TUN 状态、WLAN 与 USB 当前 SSID。
- 工位模式托盘图标支持自定义颜色：在设置中输入 `#RRGGBB` 颜色代码，或点击「选择颜色…」使用 Windows 原生取色器；渐变与描边自动生成，留空使用内置橙色图标。
- 原生设置窗口：Wi-Fi 扫描、网卡下拉、订阅按 Clash Verge 名称下拉、自动读取 API 地址/密钥。
- 单日志文件，超出上限自动清空重写；托盘右键可直接用记事本打开日志文件。
- **GitHub 更新检测**：托盘点「检查更新」或启动时自动检查 `latest.json` 最新版本；默认通过 `https://gh-proxy.com/` 镜像访问 GitHub，也可以在同一设置页自行填写镜像前缀（支持 `{url}` 占位符模板）或留空直连。发现新版本时可打开带镜像的下载链接；私有仓库可额外填写只读 GitHub Token（仅直连时使用，不发送给镜像；若更新检查实际走了 Token 直连，下载也会使用 GitHub 原地址，需要浏览器已登录有权限的账号）。
- 支持 `--dry-run` 只读诊断，不切换模式、不改系统状态。

## 安装

### 使用安装包（推荐）

1. 从仓库 Releases 下载 `ClashWiFi-Setup-x.y.z.exe`。
2. 双击运行，按向导安装（**按当前用户安装，无需管理员权限**）。
3. 可选任务：开机自动启动托盘、创建桌面快捷方式。
4. 首次启动会自动弹出「ClashWiFi 设置」向导，完成必填项后保存即可。

默认安装目录：`%LOCALAPPDATA%\Programs\ClashWiFi`
用户数据目录：`%LOCALAPPDATA%\ClashWifi`（配置 `config.json`、日志 `logs\ClashWifi.log`，升级/卸载不会删除配置）

### 便携使用

直接运行 `dist\ClashWifi.exe` 即可；配置文件仍在 `%LOCALAPPDATA%\ClashWifi\config.json`。

## 首次配置向导

首次运行（或无配置文件）会自动打开设置窗口：

1. **Wi-Fi 页**：选择「主 Wi-Fi 网卡」和「USB Wi-Fi 网卡」；点「刷新网卡 / 扫描附近 Wi-Fi」后，从下拉框选择主热点 SSID 和 USB Wi-Fi SSID。
2. **订阅页**：程序自动识别 Clash Verge 配置目录、API 地址与密钥；选择「正常模式订阅」和「工位模式订阅」。
3. **工位与路由页**：填写工位主机地址和端口（用于 payload 校验与 TCP 探测），按需勾选路由检查。
4. **行为与日志页**：确认正常模式关 TUN、工位模式开 TUN，超时默认 5 秒，日志单文件上限默认 1 MB。
5. 点「保存并应用」。

## 切换逻辑

| 条件 | 模式 | 动作 |
|---|---|---|
| 主 Wi-Fi 网卡已连接主热点 SSID | 正常模式 | 关闭 TUN → 如当前是工位订阅则 `PUT /configs?force=true` 热切到正常订阅 → 复查 TUN 为关闭 |
| 主 Wi-Fi 网卡未连接主热点 | 工位模式 | 校验 USB 网卡已连目标 SSID 且有有效 IPv4/网关 → 如 TUN 开则先关 → `PUT` 热切到工位订阅 → 再查一次 USB SSID → `PATCH /configs` 开启 TUN |

安全门槛：USB 网卡未连目标 SSID、无有效 IPv4/网关、API 不可用、或 PUT 后校验失败时，都不会开启 TUN；开启前还会再次确认 SSID。

订阅自动更新：每次热切都会现场重读订阅文件、`config.yaml` 与 `dns_config.yaml`，Verge 自动更新订阅后不用改配置。

## 托盘菜单

- 状态 / WLAN 与 USB 当前 SSID / 更新时间
- 暂停检测（恢复正常上网）（勾选式；暂停期间禁用立即检测、重载配置和手动切换项）
- 立即重新检测
- 重新加载配置并检测
- 手动切到三毛+喵喵
- 手动切到工位模式
- 开机自动启动（勾选式，直接读写当前用户的启动项）
- 打开配置文件
- 打开日志文件
- 检查更新（发现新版本时显示「发现 vX.Y.Z」）
- 设置
- 退出

双击托盘图标 = 立即重新检测。托盘悬浮提示按行显示：`ClashWiFi 版本号` / `正常模式`或`工位模式` / `TUN：on`或`TUN：off` / `WLAN：...` / `USB：...`。Wi-Fi 断开或网络变化时会在约 2 秒后自动重新检测，主热点掉线会立即触发工位模式切换流程。

## 设置界面说明

- **Wi-Fi**：轮询间隔（下拉可选 30 秒 / 1 分钟 / 3 分钟 / 5 分钟 / 10 分钟，也支持手动输入）；主/ USB 无线网卡下拉选择；SSID 可编辑下拉框 + 扫描附近 Wi-Fi；自动重连选项。
- **订阅**：自动显示 Clash Verge 配置目录、API 地址与密钥读取状态；正常/工位订阅按 Verge 中的订阅名称选择。
- **工位与路由**：工位主机地址/端口、TCP 探测、指定网段路由只读检查。
- **行为与日志**：TUN 开关、暂停检测时断开 USB Wi-Fi、气泡通知、工位模式托盘图标颜色（输入 `#RRGGBB` 或点击「选择颜色…」呼出 Windows 原生取色器，实时预览 32/16px 效果，留空恢复默认橙色）、开机自动启动、Wi-Fi 连接超时（秒）、API 超时（秒）、单日志文件上限（MB）。
- **更新**：启动时自动检查更新；GitHub 镜像地址（默认 `https://gh-proxy.com/`，支持 `{url}` 占位符，留空直连）；GitHub Token（仅私有仓库需要，直连时使用，不发送给镜像）。

## 配置文件

位置：`%LOCALAPPDATA%\ClashWifi\config.json`；字段缺失时使用通用默认值，旧版/未知字段忽略。

| 配置项 | 默认值 | 说明 |
|---|---|---|
| `pollIntervalSeconds` | `600` | 轮询间隔（秒），10–86400；设置界面可选 30秒/1分钟/3分钟/5分钟/10分钟，也可手填秒数或带“秒/分钟”的数值 |
| `wifi.hotspotAdapter` | `WLAN` | 主 Wi-Fi 网卡别名 |
| `wifi.hotspotSsid` | `""` | 主热点 SSID（首次运行向导选择） |
| `wifi.usbAdapter` | `WLAN 3` | USB Wi-Fi 网卡别名 |
| `wifi.usbSsid` | `""` | USB Wi-Fi SSID（首次运行向导选择） |
| `wifi.autoConnectHotspot` | `true` | 主 Wi-Fi 未连热点时是否自动重连 |
| `wifi.autoConnectUsb` | `true` | USB 网卡未连目标时是否自动重连 |
| `clash.normalProfileUid` | `""` | 正常模式订阅 uid（设置界面按名称选择） |
| `clash.zeroProfileUid` | `""` | 工位模式订阅 uid（设置界面按名称选择） |
| `zero.host` / `zero.port` | `""` / `7897` | 工位主机地址与 socks5 端口 |
| `zero.probeTcp` | `true` | 开 TUN 前是否做工位主机 TCP 探测（仅提示） |
| `route.checkEnabled` | `true` | 是否只读检查指定网段是否走 USB 网卡 |
| `route.destination` / `route.mask` | `10.0.0.0` / `255.0.0.0` | 要检查的目标网段 |
| `behavior.tunOnNormal` | `false` | 正常模式期望 TUN 关闭 |
| `behavior.tunOnZero` | `true` | 工位模式期望 TUN 开启 |
| `behavior.notifyBalloon` | `true` | 模式变化弹气泡通知 |
| `behavior.pauseDisconnectUsb` | `true` | 勾选「暂停检测（恢复正常上网）」并成功关闭 TUN、切回正常订阅后，是否断开 USB Wi-Fi 与工位 SSID 的连接 |
| `appearance.workTrayColor` | `""` | 工位模式托盘图标顶部颜色，`#RRGGBB`（可省略 `#`）；留空使用内置橙色图标，渐变与描边自动推导 |
| `update.autoCheck` | `true` | 启动时是否自动检查 GitHub 最新版本 |
| `update.mirror` | `https://gh-proxy.com/` | GitHub 镜像地址；作为前缀拼接到原始 GitHub URL，或使用 `{url}` 占位符；留空表示直连 GitHub |
| `update.token` | `""` | 可选的 GitHub 只读 Token，仅在直连 `raw.githubusercontent.com` 时作为 Authorization 头发送，不会发送给镜像；仓库公开时留空 |
| `timeouts.connectMs` | `5000` | Wi-Fi 连接等待超时（毫秒） |
| `timeouts.httpMs` | `5000` | 普通 API 请求超时（毫秒）；整包 PUT 重载单独使用至少 30 秒超时 |
| `logging.maxBytes` | `1048576` | 单日志文件上限（字节，默认 1 MB），超限清空重写 |

高级覆盖项（一般不需填写）：`clash.configDir`、`clash.normalProfileFile`、`clash.zeroProfileFile`、`clash.zeroProxyMarker`、`clash.controller`、`clash.secret`，留空即自动识别。

## 自动识别说明

程序会自动查找 Clash Verge 配置目录（`%APPDATA%\io.github.clash-verge-rev.clash-verge-rev` 等，以及目录名同时包含 clash 与 verge 的目录），并读取：
- `profiles.yaml`：列出 remote/local 订阅名称、uid、文件名
- `clash-verge.yaml`：读取外部控制器地址和 secret
- `profiles\<uid>.yaml`：订阅原文
- `config.yaml`、`dns_config.yaml`：合成正常订阅 payload 的基础配置

## 构建

环境要求：Windows + .NET Framework 4.x（自带 `csc.exe`）；打包安装需要 Inno Setup 6/7。

```powershell
# 编译托盘程序和测试程序
powershell -ExecutionPolicy Bypass -File D:\code\clashwifi\build.ps1

# 编译 + 用 Inno Setup 生成安装包
powershell -ExecutionPolicy Bypass -File D:\code\clashwifi\build_installer.ps1
```

产物：
- `dist\ClashWifi.exe`：托盘程序
- `tests\ClashWifi.Test.exe`：只读自测程序
- `assets\app.ico`：应用主图标（设置窗口、开始菜单、exe、安装/卸载项）
- `assets\tray_normal.ico`、`assets\tray_work.ico`：托盘正常/工位模式图标
- `tools\GenerateIcons.cs`：图标生成源码（多尺寸 ICO 绘制）
- `dist\installer\ClashWiFi-Setup-x.y.z.exe`：安装包（当前版本 1.0.14）

## 测试与诊断（只读，不会切换模式）

```powershell
# 逻辑自测 + 只读诊断
D:\code\clashwifi\tests\ClashWifi.Test.exe

# 只读诊断报告
D:\code\clashwifi\dist\ClashWifi.exe --dry-run
Get-Content "$env:LOCALAPPDATA\ClashWifi\dryrun-report.txt" -Encoding UTF8
```

## 注意事项 / 故障排查

- **Clash Verge 界面 TUN 开关不同步**：程序通过外部控制器 API 改的是 mihomo 内核实际状态；Verge 界面开关来自其自身的 `verge.yaml`，可能仍显示开启，但以 API `/configs` 的 `tun.enable` 与实际网络状态为准（正常模式应为 `false`）。
- **整包 PUT 超时**：三毛订阅代理节点较多，首次热重载可能超过普通 5 秒 API 超时；程序已为整包 PUT 单独放宽到 30 秒，并在超时后等待确认内核是否已完成重载。
- **Wi-Fi 扫描只看到少数网络**：设置窗口会先主动触发无线网卡扫描再枚举附近 SSID，打开后等待约 2–3 秒刷新列表。
- 配置文件与日志都保存在当前用户的 `%LOCALAPPDATA%\ClashWifi`，不会写入 Clash Verge 目录。

## 源码结构

- `src/Program.cs`：入口、单实例、首次运行设置向导
- `src/Config.cs`：配置模型、通用默认值、自动识别 Clash Verge 配置目录
- `src/ProfileStore.cs`：解析 `profiles.yaml`，解析订阅文件与工位代理名
- `src/WlanNative.cs`：wlanapi.dll P/Invoke 枚举无线网卡、读已连 SSID、主动扫描附近 Wi-Fi
- `src/WifiService.cs`：SSID 读取、无线网卡列表、附近 Wi-Fi 扫描、`netsh wlan connect`
- `src/ClashService.cs`：mihomo API 封装（Ping / 订阅识别 / TUN 开关 / 配置热重载）
- `src/PayloadBuilder.cs`：正常订阅合并、工位订阅读取与校验
- `src/RouteGuard.cs`：USB 网卡 IPv4/网关、路由检查、TCP 探测
- `src/Orchestrator.cs`：轮询状态机、模式切换流程与安全门槛
- `src/TrayApp.cs`：NotifyIcon / 托盘菜单 / 气泡 / 单实例控制
- `src/SettingsForm.cs`：原生 WinForms 设置窗口
- `src/AppInfo.cs`：应用版本号
- `src/TrayIconRenderer.cs`：工位托盘图标颜色解析、渐变推导与运行时多尺寸 ICO 生成
- `src/Logger.cs`：单日志文件，超限重置并清理旧轮转文件
- `src/MiniJson.cs`：极简 JSON 解析/序列化
- `src/Diagnostics.cs`：只读 dry-run 报告
- `installer/ClashWifi.iss`：Inno Setup 安装包脚本
- `docs/flow.svg`：程序流程图
- `docs/topology.svg`：网络拓扑与流量路径图
- `tests/RunTests.cs`：逻辑与只读测试