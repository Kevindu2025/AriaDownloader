# 构建与运行

## 前置条件

| 依赖 | 说明 |
|---|---|
| Windows 10 1809+ x64 | WinUI 3 桌面应用（unpackaged） |
| .NET 8 SDK | `dotnet --list-sdks` 应包含 `8.x` |
| Windows App SDK 2.7.0 | 由 NuGet 还原（`Microsoft.WindowsAppSDK`） |
| aria2-next 3.1.2 | `scripts\fetch-engine.ps1`，或手动放到 `engine\aria2-next.exe` |

Visual Studio 不是必需的；`dotnet build` 即可。若使用 VS，请装“Windows 应用开发”工作负载。

## 一次性准备

```powershell
.\scripts\fetch-engine.ps1                  # 下载官方 exe 并校验 SHA-256
# 或在离线环境下：
.\scripts\fetch-engine.ps1 -FromPath <你本地的 aria2-next-3.1.2-windows-x86_64.exe>
```

脚本会写入：

```
engine\aria2-next.exe
engine\COPYING
engine\README-aria2-next.md
```

## 构建

```powershell
dotnet build AriaDownloader.slnx                       # Debug，四个项目
dotnet build AriaDownloader.slnx -c Release
```

产物：

```
src\AriaDownloader.App\bin\<Configuration>\net8.0-windows10.0.26100.0\win-x64\AriaDownloader.exe
```

`engine\aria2-next.exe` 通过 csproj 的 `Content` 项复制到输出目录的 `engine\` 下，
应用启动时按下面的顺序查找引擎：

1. 设置里的“aria2-next.exe 路径”（手动指定）；
2. 程序目录 `engine\aria2-next.exe`（构建产物默认位置）；
3. 程序目录与当前目录下的 `aria2-next.exe`。

## 发布

```powershell
dotnet publish src\AriaDownloader.App\AriaDownloader.App.csproj `
  -c Release -r win-x64 --self-contained true
```

`publish\` 目录可直接拷到另一台 Windows 10/11 x64 机器运行，无需安装 .NET 运行时。
引擎是独立 exe，必须随包分发 `engine\` 目录（含 `COPYING`）。`Assets\ed2k\` 下的
`server.met` / `nodes.dat` 也会由 `Content` 项复制到产物，应用首次启动时再把它们
安装到 `%LOCALAPPDATA%\AriaDownloader\engine\ed2k\`。

## MSIX 打包（Release + 优化器，默认不签名）

日常开发仍使用上面的 unpackaged 构建（csproj 里 `WindowsPackageType=None`）。
需要分发时用脚本把同一份源码切到 MSIX 打包目标：

```powershell
powershell -ExecutionPolicy Bypass -File scripts\build-msix.ps1
```

脚本等价于：

```powershell
dotnet publish src\AriaDownloader.App\AriaDownloader.App.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:Optimize=true `
  -p:WindowsPackageType=MSIX -p:EnableMsixTooling=true `
  -p:GenerateAppxPackageOnBuild=true -p:AppxPackageSigningEnabled=false `
  -p:AppxBundle=Never -p:AppxPackageDir=<输出目录>\
```

输出：

```
dist\msix\AriaDownloader_<版本>_x64_unsigned.msix     # 约 98 MB
```

包内已经包含：应用与 Windows App SDK（self-contained，目标机器不用装运行时）、
`engine\aria2-next.exe`、`Assets\ed2k\server.met` / `nodes.dat`，以及合并好的
`resources.pri`（少了它 WinUI 启动会直接崩在 `combase.dll`，0x80004005）。

身份信息在 `src\AriaDownloader.App\Package.appxmanifest`：

- `Identity Name="AriaDownloader"`、`Publisher="CN=AriaDownloader"`、x64；
- `runFullTrust` 桌面应用，`internetClient` + `privateNetworkClientServer`；
- 通知激活扩展（`desktop:ToastNotificationActivation` + `com:ExeServer`）。
  `Arguments` 必须是 `----AppNotificationActivated:`，这是 Windows App SDK
  查找 COM 服务器的固定标记；改掉后 `AppNotificationManager.Register()` 会报
  “找不到元素”。CLSID 可换，但两处必须一致。

版本号只改 `Package.appxmanifest` 的 `Identity Version`；脚本用正则从该文件读取
版本并写进包名。

### 安装未签名包

未签名 MSIX 只有在**开发者模式**下才能直接部署：

```powershell
# 设置 → 系统 → 开发者选项 → 开发人员模式，或（管理员）：
reg add "HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock" /t REG_DWORD /f /v AllowDevelopmentWithoutDevLicense /d 1

Add-AppxPackage .\dist\msix\AriaDownloader_0.1.0.0_x64_unsigned.msix
```

未开启开发者模式时 `Add-AppxPackage` 会以 `0x80073CF0`（证书不受信任）失败，
这是预期行为。

### 侧载签名（可选）

证书主题必须与 manifest 的 `Publisher` 完全一致（这里是 `CN=AriaDownloader`）。
自签名证书需要装进**本机**受信任存储（`Cert:\CurrentUser\TrustedPeople` 不够，
会报 `0x800B0109`）：

```powershell
$cert = New-SelfSignedCertificate -Type Custom -Subject 'CN=AriaDownloader' `
  -KeyUsage DigitalSignature -KeySpec Signature `
  -CertStoreLocation Cert:\CurrentUser\My `
  -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3','2.5.29.19={text}')

Export-Certificate -Cert $cert -FilePath .\AriaDownloader.cer
# 管理员 PowerShell：
Import-Certificate -FilePath .\AriaDownloader.cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople

# 先复制一份再签，保留未签名原件
Copy-Item .\dist\msix\AriaDownloader_0.1.0.0_x64_unsigned.msix .\dist\msix\AriaDownloader_signed.msix
signtool sign /fd SHA256 /sha1 $cert.Thumbprint .\dist\msix\AriaDownloader_signed.msix
Add-AppxPackage .\dist\msix\AriaDownloader_signed.msix
```

用同一 Identity 重复安装要先卸载：

```powershell
Get-AppxPackage -Name AriaDownloader | Remove-AppxPackage
```

卸载 MSIX 版不会删除 `%LOCALAPPDATA%\AriaDownloader`（设置、会话、日志、ED2K 列表），
重新安装后任务和历史仍在。


## 测试

```powershell
# 单元测试（纯 Core 逻辑，不需要引擎）
dotnet test tests\AriaDownloader.Core.Tests\AriaDownloader.Core.Tests.csproj

# 端到端（启动真引擎、本地 HTTP 服务、下载并校验 SHA-256）
dotnet run --project tests\AriaDownloader.Smoke\AriaDownloader.Smoke.csproj
```

冒烟测试覆盖：

- 3 MiB 文件下载 + SHA-256 比对（支持 Range 的本地 `HttpListener`）；
- `aria2.getFiles` / `SetGlobalLimits` / `SetMaxConcurrentDownloads`；
- 慢速任务暂停 → 改单任务限速 → 继续 → 删除（含 `removeDownloadResult` 的异步重试）；
- 全局代理写入 / 清除与单任务 `all-proxy=""` 直连（把全局代理指向不可达端口，验证流量确实经过代理）；
- 404 任务的错误码映射与 `RetryAsync`；
- 现场生成单文件 `.torrent`，验证 BT 元数据、info hash、暂停 / 选择文件 / 继续 / 删除；
- 后台驻留：`StopWithProcess=false` 启动 → `runtime.json` 写入 → 另一个实例 `TryAdoptAsync`
  接管（端口/token 取自记录）→ `DetachAsync` 后引擎仍可访问 → `StopAsync` 删除记录。

## 常见问题

**启动后提示“找不到 aria2-next.exe”**
把引擎放到 `engine\` 下，或在“设置 → 引擎”里指定完整路径后点“重启引擎”。

**引擎启动失败 / 端口被占用**
端口每次启动随机选取。若仍失败，先看 `%LOCALAPPDATA%\AriaDownloader\logs\engine.log`，
再点“设置 → 引擎 → 打开日志目录”。

**添加任务后一直停在“等待中”**
检查“最大并发任务”是否已满，或该任务是否因 404 / DNS 失败进入“出错”分类（详情面板会给出中文原因）。

**BT / 磁力一直 0 个 peer**
应用会给每个种子补一组公共 tracker（见 `settings.json` 的 `BtTrackers`，逗号分隔，留空即关闭）。
详情面板会列出实际 tracker；若列表为空或全部报错，检查网络是否允许 UDP/DHT，以及代理是否
覆盖了 tracker。冷门资源即使 tracker 正常也可能没有 peer，先用热门种子验证。

**ED2K 一直 0 个来源**
应用会把内置的 `server.met` / `nodes.dat` 安装到 `engine\ed2k\` 并传给引擎，详情面板显示
“来源 x · 服务器 y/z · Kad n”。刚启动时要先连服务器、再做 Kad 引导，通常需要几分钟；
如果服务器和 Kad 都连上但仍无来源，说明该文件本身没有在线源（冷门资源很常见）。
列表过期时可用 <https://upd.emule-security.org/> 的新文件替换，删除后会自动恢复内置版本。

**关闭窗口后程序不见了**
取决于“设置 → 行为 → 关闭窗口时”：

- “驻留后台”：程序仍在通知区域运行，双击托盘图标恢复窗口，或右键“退出”；
- “直接退出”：界面关闭，但 `aria2-next` 仍在后台下载；再次启动会自动接管它；
- “完全退出”：界面、托盘和下载引擎一起结束（默认）。

**换了退出行为后要重启引擎吗**
从“完全退出 / 驻留后台”切到“直接退出”时，保存设置会自动重启引擎一次，
因为 `--stop-with-process` 只能在启动时决定。反方向切换同样会自动重启。

**设置了代理后全部任务失败**
先在“设置 → 代理”里点“测试连接”，确认主机和端口可达。代理对 HTTP(BT) 的
tracker 也生效；如果只有部分站点需要直连，把它们填进“不使用代理的地址”
（逗号分隔，支持 `*.example.com`）。单任务里的“不使用代理（直连）”会覆盖全局设置。
保存后立即生效，不需要重启引擎。

**鼠标点“开始下载”后窗口卡住**
`aria2.probe` 是扩展方法，某些链接的预检会等待服务器响应；预检有 30 秒超时，任务本身不受影响。
