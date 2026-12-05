# 跨平台审计（2026-12-05）

> 结论（初始审计）：UI 层已迁移到 Avalonia，但项目当时仍是 **Windows-only 构建**。
> 主要阻断点是终端/编辑器使用的 WebView2（WinForms 宿主），其次是凭据加密（DPAPI）、
> RDP（mstsc）、DWM/注册表调用和 Segoe MDL2 图标字体。
>
> **实施状态（同日完成）**：已切换为 .NET 10 + Avalonia 12，终端/编辑器改用 MIT 许可的
> `NativeWebView`（Windows WebView2 / macOS WKWebView / Linux WebKitGTK），移除 WinForms；
> 凭据在 Linux/macOS 使用本机 AES-GCM 密钥；RDP 按平台调用 mstsc / FreeRDP / Microsoft
> Remote Desktop；DWM 与注册表访问已做平台保护；图标改用 FluentIcons；构建与 CI 覆盖
> win-x64、linux-x64、osx-arm64/osx-x64。详见第 5 节与 `docs/PROGRESS.md` 第 27 节。

## 1. 构建配置

> 以下第 1-5 节是迁移前的审计记录，用于说明当时的阻断点；当前实现见第 6 节。

| 位置 | 内容 | 影响 |
| --- | --- | --- |
| `src/MobaDesk/MobaDesk.csproj:4` | `<TargetFramework>net8.0-windows</TargetFramework>` | 无法在 Linux/macOS 上构建 |
| `src/MobaDesk/MobaDesk.csproj:13` | `<UseWindowsForms>true</UseWindowsForms>` | 引入 Windows Desktop 运行时；WebView2 走 WinForms 宿主 |
| `src/MobaDesk/MobaDesk.csproj:50` | `Microsoft.Web.WebView2` | Windows 专属内核 |
| `src/MobaDesk/MobaDesk.csproj:54` | `System.Security.Cryptography.ProtectedData` | DPAPI，仅 Windows 可用 |
| `src/MobaDesk/MobaDesk.csproj:44` | `RuntimeIdentifier win-x64` | 只产出 Windows x64 |
| `src/MobaDesk/app.manifest` | Windows 清单（DPI、longPath、supportedOS） | 非 Windows 构建需排除 |
| `src/MobaDesk/Properties/PublishProfiles/ClickOnceProfile.pubxml` | ClickOnce | Windows 专属发布方式 |

## 2. 功能级阻断点

| 功能 | 位置 | Windows 依赖 | 跨平台替代 |
| --- | --- | --- | --- |
| SSH 终端 | `Views/SshTerminalView.axaml.cs`（1029 行） | `Microsoft.Web.WebView2.Core`（第 9 行），xterm.js 页面、JS 消息桥、虚拟主机映射 | 跨平台 WebView 后端（见第 4 节） |
| 远程编辑器 | `Views/RemoteEditorView.axaml.cs`（756 行） | 同上（第 9 行，`SetVirtualHostNameToFolderMapping` 第 138 行） | 同上 |
| WebView2 宿主 | `Controls/WebView2Host.cs`（150 行） | `NativeControlHost` 中托管 WinForms `WebView2`（第 5-6 行） | 平台抽象 `IWebViewHost` + 各平台实现 |
| 密码 / 私钥口令 | `Services/CredentialProtector.cs:21,41,53` | Windows DPAPI（`DataProtectionScope.CurrentUser`） | Windows 继续 DPAPI；Linux 用 Secret Service/libsecret 或 0600 权限的 AES 密钥；macOS 用 Keychain |
| RDP | `Services/RdpLauncher.cs:87` | 调用 `mstsc.exe`，密码使用 DPAPI hex blob | Linux 调 `xfreerdp`；macOS 调 Microsoft Remote Desktop 或提示不支持 |
| RDP 视图 | `Views/RdpView.axaml` | 文案硬编码 `mstsc` | 按平台显示客户端名称 |
| 系统主题 | `Services/ThemeService.cs:128` | 读 `HKCU\...\Themes\Personalize` 注册表 | 用 Avalonia `PlatformSettings.ColorValuesChanged` / `ActualThemeVariant` |
| Mica/Acrylic | `Services/ThemeService.cs:201-205` | `dwmapi.dll` P/Invoke | Windows 保留；其他平台回退纯色/半透明 |
| 选择修饰键 | `MainWindow.axaml.cs:1408` | `user32.dll GetKeyState` | Avalonia `KeyModifiers` / 指针事件参数 |
| 图标 | 79 处 `FontFamily="Segoe MDL2 Assets"`（MainWindow 29、FileBrowser 18、SshTerminal 11、Settings 7 等） | Windows 系统字体 | 内置开源图标字体（如 Fluent System Icons）或 PathIcon 资源 |
| 安装包 | `installer/`（Inno Setup）、`build-clickonce.ps1` | Windows 专属 | Linux: tar.gz / .deb；macOS: .app / .dmg |

## 3. 已可跨平台的部分

- 业务服务：SSH.NET（SSH）、FluentFTP（FTP/FTPS）、监控采集（Linux `/proc`）均与 OS 无关。
- 数据层：`JsonStore`、`AppPaths`（`LocalApplicationData`）、DPAPI 之外的模型代码可直接复用。
- UI 层：Avalonia 控件、主题资源、本地化附加属性、拖拽、文件选择器（StorageProvider）、剪贴板均为跨平台 API。
- Web 资源：`Assets/terminal.html`、`Assets/editor/*` 只依赖标准 Web API，可运行在 WebView2 / WKWebView / WebKitGTK 中。

## 4. 跨平台 WebView 选项

| 方案 | 许可 | 引擎 | 说明 |
| --- | --- | --- | --- |
| `Avalonia.Controls.WebView`（官方 11.3） | 商业 Pro / Accelerate | Windows WebView2、macOS WKWebView、Linux WebKitGTK/WPE | 接口最完整，但需商业授权 |
| `WebView.Avalonia`（社区） | 开源 | WebView2 / WKWebView / WebKitGTK | 免费，需自行验证消息桥、脚本注入与虚拟主机映射能力 |
| 社区 `NativeWebView`（wieslawsoltes） | 开源 | 各平台原生 | 另一条可选路线，成熟度需实测 |

Linux 运行 WebKitGTK 需要目标机安装 `libwebkit2gtk-4.1-0` 等依赖，打包时需声明。

## 5. 建议路线

1. **平台抽象层**：引入 `IWebViewHost`、`ICredentialProtector`、`IRemoteDesktopLauncher`、`IWindowMaterial`，
   Windows 实现保持现状，其他平台提供降级实现。此步不改变 Windows 行为。
2. **多目标构建**：`net8.0-windows` + `net8.0`，条件引用 WinForms/WebView2/ProtectedData，
   让 Linux/macOS 能 `dotnet publish`。
3. **功能补齐**：接入免费跨平台 WebView（终端/编辑器），实现 Linux/macOS 凭据保护与 RDP 启动器，替换图标字体。
4. **CI 多平台打包**：GitHub Actions matrix（windows-latest / ubuntu-latest / macos-latest），
   分别产出 Inno Setup、tar.gz（或 .deb）、.app/.dmg，并统一上传到 Release。

在完成第 2-3 步之前，Linux/macOS 包只能启用 FTP/FTPS 等不依赖 WebView2 的功能，
SSH 终端、远程编辑、RDP 需显式提示「当前平台暂不支持」。

## 6. 实施记录（2026-12-05）

| 项目 | 结果 |
| --- | --- |
| 目标框架 | `net10.0`（Linux/macOS）+ `net10.0-windows10.0.19041.0`（Windows） |
| UI 框架 | Avalonia 12.2.1；移除 Windows App SDK / WinForms |
| WebView | `NativeWebView` 12.2.x：Windows WebView2、macOS WKWebView、Linux WebKitGTK；页面由 127.0.0.1 回环 HTTP 服务提供 |
| 凭据 | Windows 继续 DPAPI；Linux/macOS 使用 `credentials.key`（0600）的 AES-GCM |
| RDP | Windows 标签页内嵌 RDP ActiveX（mstscax.dll），可切换全屏；Linux FreeRDP、macOS Microsoft Remote Desktop 为外部客户端 |
| 主题 | 系统主题通过 Avalonia `ActualThemeVariant` 读取；DWM/Mica 仅 Windows，其他平台纯色回退 |
| 图标 | FluentIcons.Avalonia（含动态协议/文件/折叠图标） |
| 打包 | `packaging/linux/build-package.sh`（tar.gz + deb）、`packaging/macos/build-app.sh`（app + zip + dmg） |
| CI | `.github/workflows/build-installer.yml` 矩阵构建 Windows / Linux / macOS 并在 tag 上发布 |

Windows 上已用真实应用验证：NativeWebView 初始化、终端页面加载与 JS 消息桥、
连接失败覆盖层。Linux/macOS 已通过交叉 `dotnet publish` 验证编译与打包，
运行时仍需在对应真机 / CI 上做最终验收。
