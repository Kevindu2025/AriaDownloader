# AriaDownloader

一个用 **C# + WinUI 3（Windows App SDK）** 写的 Windows 下载器，下载引擎是
[aria2-next](https://github.com/AnInsomniacy/aria2-next) 3.1.2。界面为中文，默认是
非打包（unpackaged）单 exe，Windows App SDK 自包含，`dotnet build` 后即可直接启动；
同一份源码也可以用 `scripts\build-msix.ps1` 打成 MSIX（默认未签名）。

```
┌──────────────────────────────┐         JSON-RPC over HTTP (loopback)        ┌─────────────────────┐
│  AriaDownloader.exe (WinUI)  │ ───────────────────────────────────────────► │ aria2-next.exe      │
│  Core: 进程管理 / RPC / 模型  │ ◄─────────────────────────────────────────── │ --enable-rpc        │
└──────────────────────────────┘            WebSocket 事件通知                 └─────────────────────┘
```

引擎是**独立子进程**：应用只通过 `http://127.0.0.1:<随机端口>/jsonrpc`（随机 token）
与它通信，不链接任何 GPL 代码。

---

## 功能

| 分类 | 已实现 |
|---|---|
| HTTP / HTTPS | 多链接批量添加、连接数（默认 64）、单任务限速、断点续传（`--continue`）、预检（状态码 / 大小 / 文件名 / 是否支持续传） |
| BT / 磁力 | `.torrent` 文件选择或拖入、magnet 链接、文件列表与选择、tracker 列表、info hash、做种时间；内置一组公共 tracker，补齐没有 `tr=` 的磁力链接 |
| ED2K | `ed2k://` 链接直接下载；内置 eMule 服务器列表与 Kad 引导节点（`server.met` / `nodes.dat`），首次启动自动安装 |
| 新建任务 | 打开对话框时读取剪贴板：是标准链接就自动填入，直接点“开始下载”即可；手动输入的链接优先，点“清空”可忽略剪贴板内容 |
| 任务控制 | 暂停 / 继续 / 全部暂停 / 全部继续 / 删除 / 重试 / 清除记录 |
| 观察 | 1 秒轮询状态、总下载/上传速度、进行中/等待中计数、每个任务的进度、速度、剩余时间、连接数、peer 数 |
| 详情面板 | 大小与百分比、文件列表（多文件可勾选后“应用文件选择并继续”）、保存目录、tracker、错误码中文说明 |
| 设置 | 默认目录、最大并发、每任务连接数（默认 64）、全局上下行限速、做种时间、主题、完成提示、磁力先暂停、退出行为、引擎路径 |
| 代理 | 全局 HTTP / SOCKS5 代理（可选用户名密码、绕过列表）、单任务“跟随全局 / 直连 / 自定义代理”、端口连通性测试；保存后立即生效 |
| 系统集成 | 通知区域图标（显示窗口 / 全部暂停继续 / 退出）、退出行为三选一（驻留托盘 / 仅退出界面并保留后台下载 / 完全退出）、下载完成系统通知（Windows App SDK AppNotification）、单实例（重复启动会唤起已有窗口）、**随 Windows 启动（托盘驻留并提前拉起引擎）** |
| 会话 | `--save-session` + `--input-file`，重启应用后未完成任务自动恢复 |

界面：左侧按“全部 / 下载中 / 等待中 / 已完成 / 出错”过滤；顶部为速度与计数卡片；
右键或详情面板可打开保存目录、复制原始链接。

## 运行要求

- Windows 10 1809 (17763) 或更高，x64。
- 运行：无需安装 .NET（`SelfContained=true`，输出目录自带运行时）。
- 构建：.NET 8 SDK + Windows App SDK 2.7.0（NuGet 还原）。

## 快速开始

```powershell
# 1) 取引擎（写入 .\engine\aria2-next.exe，并校验官方 SHA-256）
.\scripts\fetch-engine.ps1
#    已有引擎时也可以离线复制：
#    .\scripts\fetch-engine.ps1 -FromPath C:\Users\me\Downloads\aria2-next-3.1.2-windows-x86_64.exe

# 2) 构建
dotnet build AriaDownloader.slnx

# 3) 运行
.\src\AriaDownloader.App\bin\Debug\net8.0-windows10.0.26100.0\win-x64\AriaDownloader.exe
```

发布便携版：

```powershell
dotnet publish src\AriaDownloader.App\AriaDownloader.App.csproj -c Release -r win-x64 --self-contained true
# 产物：src\AriaDownloader.App\bin\Release\net8.0-windows10.0.26100.0\win-x64\publish\
```

打包 MSIX（Release，显式开优化器，默认不签名）：

```powershell
powershell -ExecutionPolicy Bypass -File scripts\build-msix.ps1
# 产物：dist\msix\AriaDownloader_<版本>_x64_unsigned.msix
# Add-AppxPackage 只收已签名的包：开发者模式也不够，用 scripts\install-msix.ps1 自签名后侧载
```

```powershell
# 安装（管理员）：自签名证书 → 信任 → 签名副本 → 侧载，不动 dist 里的未签名原件
powershell -ExecutionPolicy Bypass -File scripts\install-msix.ps1
```

安装后可在“设置 → 行为 → 随 Windows 启动”打开自启：登录后窗口留在托盘，
引擎（`aria2-next.exe`）自动启动并恢复上次会话，无需手动打开应用。
细节与排错见 [docs/BUILD.md](docs/BUILD.md)。

构建脚本说明见 [docs/BUILD.md](docs/BUILD.md)。

## 目录结构

| 路径 | 说明 |
|---|---|
| `src/AriaDownloader.Core` | 纯 .NET 8 类库，无 UI 依赖：引擎进程管理、JSON-RPC 客户端、下载服务、设置、错误码映射。可单测。 |
| `src/AriaDownloader.App` | WinUI 3 应用：XAML 视图、MVVM（CommunityToolkit.Mvvm）、托盘、通知。 |
| `tests/AriaDownloader.Core.Tests` | xUnit 单测（参数构造、快照计算、错误码、设置等）。 |
| `tests/AriaDownloader.Smoke` | 端到端冒烟测试：本地 HTTP 服务 → 真引擎 → 校验 SHA-256；并覆盖暂停/继续/限速/文件选择/重试/torrent。 |
| `engine/` | `aria2-next.exe` 与 GPLv2 的 `COPYING`、上游 README。 |
| `scripts/fetch-engine.ps1` | 下载/复制引擎并校验官方 SHA-256。 |
| `scripts/make-icon.ps1` | 用 System.Drawing 生成 `Assets` 下的图标与 `.ico`（无二进制美术资源依赖）。 |

## 数据与日志

| 内容 | 位置 |
|---|---|
| 设置 | `%LOCALAPPDATA%\AriaDownloader\settings.json` |
| 引擎状态、会话 | `%LOCALAPPDATA%\AriaDownloader\engine\`（`session.txt`、`runtime.json` 等） |
| ED2K 引导数据 | `%LOCALAPPDATA%\AriaDownloader\engine\ed2k\`（`server.met`、`nodes.dat`；首次启动从应用目录复制，已有文件不覆盖） |
| 引擎日志 | `%LOCALAPPDATA%\AriaDownloader\logs\engine.log` |
| 应用日志 | `%LOCALAPPDATA%\AriaDownloader\logs\app.log` |
| 默认下载目录 | `%USERPROFILE%\Downloads\AriaDownloader`（可在设置中修改） |

端口每次启动随机选取，RPC token 首次运行随机生成并保存在 `settings.json`。
默认的退出行为会传 `--stop-with-process=<应用 PID>`，保证应用被强杀时引擎也会退出；
选择“直接退出（引擎继续下载）”时不传该参数，并把 `PID / 端口 / token` 写入
`engine\runtime.json`，下一次启动直接接管这个后台引擎（不会另起一个）。

代理密码同样以明文写入 `settings.json`（文件位于当前用户的 `%LOCALAPPDATA%`），
并通过命令行参数传给引擎；如果不希望明文落盘，请使用不需要认证的代理。

## 测试

```powershell
dotnet test tests\AriaDownloader.Core.Tests\AriaDownloader.Core.Tests.csproj   # 单测
dotnet run --project tests\AriaDownloader.Smoke                              # 端到端（需要 engine\aria2-next.exe）
```

冒烟测试自带一个支持 Range 的 `HttpListener`，验证下载内容哈希一致，并检查
`aria2.pause / unpause / changeOption / removeDownloadResult`、错误码与重试、
以及本地生成的 `.torrent` 的解析结果（名称、长度、info hash、文件选择）；
另外会启动一个不带 `--stop-with-process` 的引擎，验证 `runtime.json` 写入、
`TryAdoptAsync` 接管（端口/token 来自记录）、`DetachAsync` 后引擎仍存活、
以及 `StopAsync` 清理记录。

## 实现要点

- **不并行化 KDF、不处理压缩算法**：压缩/加密全部由引擎负责，应用只解析状态。
- **RPC 必须绕过系统代理**：`AriaRpcClient` 使用 `SocketsHttpHandler { UseProxy = false }`，
  否则 WinHTTP/IE 代理会让 loopback 请求变成 absolute-form target，引擎返回 404。
  WebSocket 通知连接同样显式传入了禁用代理的 `HttpMessageInvoker`——系统代理开启时
  `ClientWebSocket` 默认会走代理，导致通知循环连不上本地引擎。
- **代理保存即生效**：`aria2.changeGlobalOption` 接受 `all-proxy` / `all-proxy-user` /
  `all-proxy-passwd` / `no-proxy`，所以设置页保存时不需要重启引擎；同时 `EngineOptions`
  在启动参数里也带上了同样的值。单任务的 `all-proxy = ""` 表示该任务直连。
- **事件驱动刷新**：WebSocket 通知（开始 / 暂停 / 完成 / 出错等）会去抖 200 ms 后触发一次
  刷新，1 秒轮询保留作为速度、连接数等无通知字段的兜底。
- **单实例**：第一个实例持有 `Local\AriaDownloader.SingleInstance` 互斥体并监听命名管道
  `AriaDownloader.Activate`；再次启动只发送一个字节，已有窗口会被恢复并置前，然后第二个
  进程退出（不会启动第二个引擎）。
- **退出行为**：关闭窗口时按设置执行——驻留托盘、仅退出界面（引擎继续下载）、完全退出
  （先 `aria2.shutdown` 再必要时结束进程）。前两种模式可以随时在设置里切换；从“完全退出”
  切到“仅退出界面”会重启引擎以去掉 `--stop-with-process`。
- **后台引擎接管**：`engine\runtime.json` 记录 PID、端口、token 和启动时间。启动时先校验
  该进程存在且名为 `aria2-*`，再用记录里的端口/token 调 `aria2.getVersion`，成功就接管，
  失败则删除过期文件并按常规启动。
- **BT/ED2K 的可达性**：aria2-next 默认只靠 DHT 找 BT peer，且 ED2K 没有任何服务器和
  Kad 联系人。应用启动时会追加一组公共 tracker（`--bt-tracker`），并把
  `Assets\ed2k\server.met`、`nodes.dat` 安装到引擎状态目录后传
  `--ed2k-server-list` / `--ed2k-node-list`。公共 tracker 列表可在 `settings.json` 的
  `BtTrackers` 中修改（逗号分隔，留空即关闭）；`server.met` / `nodes.dat` 可用
  [emule-security](https://upd.emule-security.org/) 的新文件替换，删除后会恢复内置版本。
- **剪贴板默认值**：新建任务对话框打开时用 Win32 剪贴板读取文本；只有 http/https/ftp/sftp、
  magnet、ed2k、thunder 链接才会自动填入。手动输入覆盖剪贴板；把输入框清空后点开始仍会用
  剪贴板内容，点“清空”则完全忽略。
- **数字字段是字符串**：JSON-RPC 的 `totalLength`、`downloadSpeed` 等均为十进制字符串，
  统一经 `RpcNumbers.ToLong` 转换。
- **删除是异步的**：`aria2.remove` 之后要等任务真正进入 stopped 列表，`removeDownloadResult`
  才会成功，`DownloadService.RemoveCompletelyAsync` 会短暂重试。
- **文件选择**：`select-file` 只能对已暂停的任务生效，界面因此只在暂停状态显示“应用文件选择并继续”。
- **通知**：`AppNotificationManager.Register()` 在启动时尝试注册；失败（组策略禁用等）时静默降级为应用内提示。

## 已知限制 / 路线图

- 代理只支持一个全局配置（HTTP / SOCKS5），暂不支持按协议分别设置或用 PAC。
- 第二个实例会唤起已有窗口；但若第一个实例完全卡死，第二次启动仍会直接退出。
- “仅退出界面”模式下应用不在运行，下载完成通知也不会出现；重新打开应用会自动接管后台引擎。
- 无计划任务、自动更新；`dist` 里的 MSIX 不带代码签名，本地安装需自签名（`scripts\install-msix.ps1`）；ED2K 没有独立的搜索 / 来源管理界面，BT 没有 tracker / peer 编辑界面。
- BT 的 DHT / PEX 行为沿用引擎默认值；应用只额外补一组公共 tracker；种子选择仅支持“单文件/多文件勾选”。

## 许可与合规

- 下载引擎 **aria2-next 3.1.2** 以 **GPLv2** 发布，见 `engine/COPYING` 与
  `engine/README-aria2-next.md`；源码：<https://github.com/AnInsomniacy/aria2-next>。
- 引擎以**独立进程**运行，通过 HTTP/JSON-RPC 交互；`engine/aria2-next.exe` 未做任何修改，
  应用本体不链接其代码。再分发时请一并保留 `COPYING` 并提供对应源码获取方式。
- 本仓库的应用代码（`src/`、`tests/`）不包含 GPL 代码，可自行选择许可证；当前未声明。
