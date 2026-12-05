# MobaDesk

Avalonia UI 构建的跨平台（Windows / Linux / macOS）多协议服务器工作台（类似 MobaXterm），不限并发 SSH 连接数。开发进度见 [docs/PROGRESS.md](docs/PROGRESS.md)，跨平台审计见 [docs/CROSSPLATFORM.md](docs/CROSSPLATFORM.md)。

## 功能

| 模块 | 说明 |
| --- | --- |
| SSH 终端 | xterm.js（系统 WebView）：ANSI 颜色、回滚、自适应；`Ctrl+Shift+C` 复制、`Ctrl+V` 粘贴、`Ctrl+滚轮` 缩放；密码 / 私钥 / 键盘交互认证 |
| SFTP | 目录浏览、上传下载（含递归）、重命名删除、Unix 权限、按类型着色图标、右键菜单 |
| 文本编辑器 | 内嵌 CodeMirror，按扩展名自动高亮，行号 / 括号匹配，无写权限时只读 |
| FTP / FTPS | 显式 TLS，目录管理与传输 |
| RDP | Windows 默认在标签页内嵌 RDP ActiveX 会话，工具栏按钮切换全屏 / 标签页显示；Linux 用 FreeRDP，macOS 用 Microsoft Remote Desktop |
| 服务器监控 | CPU / 内存 / Swap / 负载 / 网络 / 磁盘 / 高 CPU 进程（Linux `/proc`） |
| 并发会话 | 多选后同一标签页排布（每行两列），键入 / 粘贴 / 命令实时镜像，多行命令栏统一下发 |
| 标签页 | 数量不限；右键关闭当前 / 其他 / 左侧 / 右侧 / 全部 |
| 凭据安全 | Windows 使用 DPAPI；Linux / macOS 使用本机 AES-GCM 密钥（0600），不落明文 |
| 会话管理 | 搜索、编辑、复制、删除；文件夹分组与拖拽；新建时可直接测试连通性 |
| 外观 | Semi.Avalonia 主题（深浅色、统一圆角与控件样式）；Windows 支持 Mica / Mica Alt / Acrylic（DWM），其他平台回退纯色；跟随系统 / 深 / 浅主题；简体中文 / English |

## 环境要求

- Windows 10 1809+ / Windows 11：WebView2 Runtime（Windows 11 自带）
- Linux：GTK 3 + WebKitGTK 4.1（`libgtk-3-0`、`libwebkit2gtk-4.1-0`）或 WebKitGTK 4.0
- macOS 11+
- [.NET 10 SDK](https://dotnet.microsoft.com/)

## 构建与运行

```powershell
# Windows
dotnet build .\src\MobaDesk\MobaDesk.csproj -c Debug -f net10.0-windows10.0.19041.0
.\src\MobaDesk\bin\Debug\net10.0-windows10.0.19041.0\MobaDesk.exe
```

```bash
# Linux / macOS
dotnet run --project src/MobaDesk/MobaDesk.csproj -c Debug -f net10.0
```

## 发布

Windows（自包含，可复制即用）：

```powershell
.\publish.ps1          # 自包含（默认，~185 MB，输出 publish\win-x64）
.\publish.ps1 -Fx      # 依赖运行时（~68 MB，需 .NET 10 Desktop Runtime）
.\publish.ps1 -R2R     # 自包含 + ReadyToRun（启动更快，体积更大）
.\publish.ps1 -Aot     # Native AOT（实验性，见下）
```

Linux / macOS：

```bash
# Linux：tar.gz + .deb（安装包依赖 libgtk-3-0 / libwebkit2gtk-4.1-0）
bash packaging/linux/build-package.sh 1.1.3 linux-x64
bash packaging/linux/build-package.sh 1.1.3 linux-arm64

# macOS：.app + .zip + .dmg（未签名，首次启动需右键 → 打开）
bash packaging/macos/build-app.sh 1.1.3 osx-arm64
bash packaging/macos/build-app.sh 1.1.3 osx-x64
```

- `-Aot` 需要 MSVC 链接器（VS「使用 C++ 的桌面开发」工作负载）。原生 WebView 后端未经官方 AOT 验证，发布后请在目标机器上验证 SSH / RDP / 文件浏览功能。

## 安装包与自动更新

| 平台 | 形态 | 命令 | 产物 |
| --- | --- | --- | --- |
| Windows | Inno Setup | `.\installer\build-installer.ps1` | `MobaDesk-Setup-<ver>.exe` + `version.json` |
| Windows | ClickOnce | `.\build-clickonce.ps1` | `publish\clickonce\`（`setup.exe` 引导） |
| Windows | 便携版 | `.\publish.ps1` 后压缩目录 | 解压即用，配合 `MOBADESK_DATA_DIR` 多实例 |
| Linux | tar.gz / deb | `packaging/linux/build-package.sh` | `MobaDesk-<ver>-linux-<arch>.tar.gz` / `.deb` |
| macOS | app / zip / dmg | `packaging/macos/build-app.sh` | `MobaDesk-<ver>-macos-<arch>.zip` / `.dmg` |

自动更新（仅 Windows Inno Setup 安装版）：

- 应用自动检测 GitHub 最新 Release，读取 `version.json`（版本 / 下载地址 / SHA-256），
  比对 SemVer 版本（支持 `1.2.0-beta.1` 这类预发布）→ 下载 → SHA-256 校验 →
  `/VERYSILENT` 静默升级；`url` 可相对 `version.json` 所在目录。
- 便携版与 ClickOnce 不执行应用内更新（ClickOnce 自行更新；便携版请下载新的 Portable ZIP）；
  Linux/macOS 使用对应平台的安装包。
- 若 `version.json` 带 `signature` 字段，还会验证安装包的 Authenticode 签名与签名证书
  SHA-256 指纹，签名无效的安装包会被拒绝。
- 代码签名由 CI 可选启用：配置仓库 secrets `WINDOWS_CERT_PFX_BASE64` 与
  `WINDOWS_CERT_PASSWORD` 后，`installer/build-installer.ps1` 会用 `signtool` 签名并把
  指纹写入 `version.json`。未配置时产物未签名，下载执行可能触发 SmartScreen 提示。

## GitHub Actions 自动发布

推送 `v*` tag 即自动构建全平台安装包并发布到 GitHub Release：

```powershell
# 1. 修改 src/MobaDesk/MobaDesk.csproj 的 <Version>
# 2. 提交后打 tag
git tag v1.0.1
git push origin v1.0.1
```

产物：

- Windows：`MobaDesk-Setup-<ver>.exe`、`MobaDesk-Portable-<ver>-win-x64.zip`、`MobaDesk-ClickOnce-<ver>.zip`、`version.json`
- Linux：`MobaDesk-<ver>-linux-x64.tar.gz` / `.deb`
- macOS：`MobaDesk-<ver>-macos-arm64|x64.zip` / `.dmg`

更新检测固定为 `https://api.github.com/repos/MemorySum/MobaDesk/releases/latest`，读取该 Release 的 `version.json` 资产确定下载地址与 SHA-256。

## 使用要点

- 左侧新建 SSH / SFTP / FTP / RDP；新建或编辑会话时可用「测试连接」检查主机和端口的 TCP 连通性。
- RDP 会话默认在标签页内打开；标签页工具栏的「全屏」按钮在标签页显示与全屏之间切换，全屏时可用远程桌面连接栏的还原按钮退出。
- 拖到文件夹分组。
- `Ctrl` / `Shift` 多选后双击 → 并发标签页，键入 / 粘贴 / 命令实时镜像；`Ctrl+Enter` 下发、`Enter` 换行。
- 终端：`Ctrl+Shift+C` 复制、`Ctrl+V` 粘贴、`Ctrl+Shift+F` 查找、`Ctrl+Shift+L` 清屏、`Ctrl+滚轮` 缩放、`Ctrl+T` 新建、`Ctrl+W` 关闭。
- SSH 页内开 SFTP / 监控侧栏；双击文件在新标签页编辑。
- 设置（主题 / 材质 / 语言 / 字号）即时生效。

## 数据位置

默认位于系统本地应用数据目录下的 `MobaDesk`：Windows 为 `%LOCALAPPDATA%\MobaDesk`，
Linux 为 `~/.local/share/MobaDesk`，macOS 为 `~/Library/Application Support/MobaDesk`。
可用 `MOBADESK_DATA_DIR` 覆盖（便携模式）。

| 内容 | 文件 |
| --- | --- |
| 会话 / 分组 / 设置 | `profiles.json`、`folders.json`、`settings.json` |
| 日志 | `logs/app.log` |
| RDP 临时配置 | `rdp/*.rdp` |
| Linux/macOS 凭据密钥 | `credentials.key`（0600） |

## 架构

```
src/MobaDesk/
  Models/ Services/ Views/ Dialogs/ Controls/   业务模型、服务、界面
  Services/Localization.cs  JsonStore.cs  ThemeService.cs
  Localization/  Assets/  Resources/Lang/
tests/MobaDesk.ServiceProbe/   服务层端到端探针
installer/   Inno Setup 脚本与打包
```

- UI：Avalonia UI 12 + .NET 10，使用 Semi.Avalonia 主题（主色映射到应用强调色），自绘标题栏 / 对话框 / InfoBar / 图标字体。
- WebView：`NativeWebView` 托管系统内核——Windows WebView2、macOS WKWebView、Linux WebKitGTK；
  页面资产由仅监听 127.0.0.1 的极简 HTTP 服务提供。
- 终端：xterm.js，C#↔JS 走 base64 二进制消息，输出批处理 + 背压。
- 编辑器：CodeMirror 5（离线内置，MIT）。
- 存储：`JsonStore` 统一读写（源生成序列化 + 原子写入）。
- SSH / SFTP 用 SSH.NET；FTP / FTPS 用 FluentFTP；RDP 在 Windows 内嵌 `mstscax.dll` ActiveX 控件（AxHost），其他平台调原生客户端；监控走独立 SSH 通道采集 `/proc`。
- 图标：FluentIcons.Avalonia（开源 Fluent System Icons），三平台一致。

## 安全

- 密码加密：Windows 使用 DPAPI（CurrentUser），Linux / macOS 使用本机 AES-GCM 密钥文件（0600）。
- SSH 主机密钥首次连接自动信任，标题栏显示 SHA-256 指纹（生产环境请自行核对）。
- 客户端直连服务器，不经过第三方；下载拒绝带路径分隔符 / `..` 的文件名，SFTP 写临时文件原子替换。

## 验证

```powershell
dotnet run --project .\tests\MobaDesk.ServiceProbe -- 127.0.0.1 22 user pass 21 ftpuser ftppass
dotnet run --project .\tests\MobaDesk.ServiceProbe -- --update .\installer\output\version.json --download
```

## 已知限制

- 监控仅支持 Linux（`/proc`）；Windows 服务器无法解析。
- Windows 内嵌 RDP 依赖系统自带的 RDP ActiveX 控件（`mstscax.dll`，标准 Windows 组件）；Linux 需要安装 FreeRDP，macOS 需要 Microsoft Remote Desktop，且这两个平台使用外部客户端窗口。
- Mica / Mica Alt / Acrylic 仅 Windows 11 可用，Linux / macOS 回退纯色背景。
- macOS 构建未签名，首次启动需右键 → 打开；Linux 需要系统安装 WebKitGTK 运行库。
- SFTP / 监控各自占用一条 SSH 连接；并发输入仅对 SSH 生效。
- 会话文件夹仅单层，不支持嵌套；折叠状态不跨重启。
