# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## 项目概览

这是仅支持 Windows 10/11 x64 的本地 WPF RDP 配置管理器。它不实现 RDP 协议：连接时生成临时 `.rdp` 文件并启动系统的 `mstsc.exe`。配置保存在当前用户的 `%LocalAppData%\RemoteDesktopManager\profiles.v1.json`，密码只保存于 Windows Credential Manager，不得进入 JSON、`.rdp` 文件、日志或命令行。

解决方案 `RemoteDesktopManager.sln` 包含四个项目：

- `src/RemoteDesktopManager.Core`：无 UI/平台实现的领域模型、验证、服务契约以及 `.rdp` 编解码器。`RemoteProfile.ExtraProperties` 用于保留未知的 `.rdp` 属性；修改导入/导出逻辑时必须维持这种往返保留行为。
- `src/RemoteDesktopManager.Infrastructure`：`Core` 契约的实现。包括原子 JSON 持久化、3 秒 TCP 端口探测、Win32 Credential Manager 互操作、临时 `.rdp` 文件与 `mstsc.exe` 启动，以及 JSON/`.rdp` 导入导出。
- `src/RemoteDesktopManager.App`：.NET 8 WPF `WinExe`（`net8.0-windows10.0.19041.0`）。`App.xaml.cs` 是组合根，注册单例服务、ViewModel 和主窗口；`MainViewModel` 协调配置 CRUD、导入导出、连接与状态刷新，最多同时执行 8 个 TCP 探测。界面使用 XAML + CommunityToolkit.Mvvm。
- `tests/RemoteDesktopManager.Tests`：xUnit 测试，引用全部三个生产项目。`WindowsCredentialServiceTests` 在 Windows 上会创建并清理临时的 Credential Manager 条目。

核心依赖方向是 `App → Infrastructure → Core`，其中 App 也直接引用 Core；Core 不应引用 WPF 或 Infrastructure。新增基础设施能力时先在 `Core/Services/Contracts.cs` 定义契约，再由 Infrastructure 实现并在 `App.xaml.cs` 的 DI 容器注册。

## 构建、测试与运行

仓库内包含 .NET SDK（`.dotnet\dotnet.exe`，当前为 .NET 8）；`scripts/build.ps1` 会优先使用它，并设置仓库本地的 NuGet 缓存、DOTNET CLI 主页与 APPDATA。所有命令从仓库根目录执行：

```powershell
# 恢复、测试整个解决方案（脚本会优先选用仓库内 SDK）
.\scripts\build.ps1 -Configuration Debug
.\scripts\build.ps1 -Configuration Release

# 仅恢复 / 构建 / 运行全部测试
.\.dotnet\dotnet.exe restore .\RemoteDesktopManager.sln --configfile .\NuGet.Config
.\.dotnet\dotnet.exe build .\RemoteDesktopManager.sln --no-restore -c Debug
.\.dotnet\dotnet.exe test .\RemoteDesktopManager.sln --no-restore -c Debug

# 运行单个测试类或测试方法
.\.dotnet\dotnet.exe test .\tests\RemoteDesktopManager.Tests\RemoteDesktopManager.Tests.csproj --no-restore -c Debug --filter "FullyQualifiedName~RdpFileCodecTests"
.\.dotnet\dotnet.exe test .\tests\RemoteDesktopManager.Tests\RemoteDesktopManager.Tests.csproj --no-restore -c Debug --filter "FullyQualifiedName=RemoteDesktopManager.Tests.RdpFileCodecTests.ParseAndSerialize_RoundTripsKnownAndUnknownProperties"

# 启动 WPF 应用
.\.dotnet\dotnet.exe run --project .\src\RemoteDesktopManager.App\RemoteDesktopManager.App.csproj -c Debug

# 发布自包含 win-x64 版本（输出到 artifacts\publish\win-x64）
.\scripts\build.ps1 -Configuration Release -Publish

# 使用 Inno Setup 6 生成安装包（先执行发布）
& "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" .\installer\RemoteDesktopManager.iss
```

未配置独立的 linter。`Directory.Build.props` 启用了 `TreatWarningsAsErrors`、`Nullable`（各项目）和 `LangVersion=latest`；构建即是编译诊断门槛。可用 `dotnet format RemoteDesktopManager.sln --no-restore --verify-no-changes` 检查格式，但截至本文件创建时它会报告已有的空格格式问题（`AssemblyInfo.cs` 和 `MainWindow.xaml.cs`），与当前改动无关。

## 领域与平台约束

- 端点格式化、IPv6 方括号处理，以及 Credential Manager 的 `TERMSRV/` 目标名集中在 `Core/Validation/EndpointFormatter.cs`；不要在调用处重复解析端点。
- 存储模式由 `AppData.CurrentSchemaVersion` 管控。更改持久化模型时要同时考虑已有 `profiles.v1.json` 的兼容性、`JsonProfileStore` 的加载校验及 JSON 备份导入。
- `RdpFileCodec` 只序列化明确支持的选项和非冲突的未知属性；凭据不是 `RemoteProfile` 的一部分。连接流程由 `RdpConnectionLauncher` 激活已保存凭据、写入临时 UTF-16 `.rdp` 文件，随后启动 `mstsc.exe` 并在进程退出后删除文件。
- TCP 探测仅说明 RDP 端口是否可连接，不代表登录成功。不要将探测状态当作身份验证或会话可用性。
- 安装器版本在 `installer/RemoteDesktopManager.iss`，应用版本在 `RemoteDesktopManager.App.csproj`；发布版本时保持两处版本和安装器输出文件名一致。安装器为每用户、自包含 x64 安装，升级逻辑依赖固定 `AppId` 和注册表的 `InstallLocation`。
