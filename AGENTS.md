# 仓库指南

Windows 10/11 x64 专用的本地 RDP 配置管理器（.NET 8 + WPF）。应用不实现 RDP 协议：连接时生成临时 `.rdp` 并启动系统 `mstsc.exe`。

`CLAUDE.md` 是同一仓库的**深度参考**（已由 `opencode.json` 的 `instructions` 自动加载，无需另行读取），逐模块记录了凭据双目标名、崩溃补偿、`.rdp` 编解码过滤、卡片网格不变量、主题就地改写等易踩点。本文件只保留跨模块、影响工作方式的约定，细节不在此重复。

## 环境与命令

**仓库自带 SDK**（`.dotnet\dotnet.exe`，8.0.422），`scripts/build.ps1` 优先使用它，并把 `NUGET_PACKAGES`、`DOTNET_CLI_HOME`、`APPDATA` 重定向到仓库内的 `.nuget\packages`、`.dotnet-home`、`.appdata`。直接调 `dotnet` 会写入用户目录，请走脚本或手动设好这三个变量。所有命令从仓库根执行。

```powershell
.\scripts\build.ps1 -Configuration Debug            # restore + test（CI 用的就是这条）
.\.dotnet\dotnet.exe run --project .\src\RemoteDesktopManager.App\RemoteDesktopManager.App.csproj -c Debug
.\.dotnet\dotnet.exe test .\tests\RemoteDesktopManager.Tests\RemoteDesktopManager.Tests.csproj `
    --no-restore -c Debug --filter "FullyQualifiedName~RdpFileCodecTests"
.\scripts\build.ps1 -Configuration Release -Publish  # 输出 artifacts\publish\win-x64
& "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" .\installer\RemoteDesktopManager.iss
```

`build.ps1` 的三个反直觉点：`-Configuration` **默认 Release**；脚本只有 restore → test → 可选 publish，**没有独立 build 步骤**（编译由 test 隐式完成）；`-Publish` 的 publish 硬编码 `-c Release`，不受 `-Configuration` 影响。

## 质量门槛

无独立 linter。`Directory.Build.props` 开启 `TreatWarningsAsErrors`、`LangVersion=latest`、`Deterministic`，各项目单独开 `Nullable`/`ImplicitUsings`——**编译就是唯一门槛**。`dotnet format --verify-no-changes` 目前会报 8 处既有空格问题（`DataExchangeService.cs`、`WindowsCredentialService.cs`、`ImportConflictWindow.xaml.cs`），**不是可用门槛**，不要为让它通过而重排无关文件。当前基线：158 个测试全部通过。

## 结构与依赖方向

依赖方向 `App → Infrastructure → Core`（App 也直引 Core）；Core 不得引用 WPF 或 Infrastructure。新增基础设施能力：先在 `src/RemoteDesktopManager.Core/Services/Contracts.cs` 定义契约，再由 Infrastructure 实现，最后在 `App.xaml.cs`（组合根）注册。**已知例外**：`IProcessRunner` 定义在 `src/RemoteDesktopManager.Infrastructure/Rdp/RdpConnectionLauncher.cs:8`，因为签名暴露 `System.Diagnostics.Process`；再遇到签名依赖平台类型的接缝，沿用这种做法而不要把平台类型拉进 Core。

`MainViewModel.cs`（约 850 行）、`MainWindow.xaml`（约 760 行）、`App.xaml`（约 490 行样式资源）是三个最大文件，改动前务必先读 `CLAUDE.md` 对应章节。

## 目标框架陷阱

Core / Infrastructure 是 `net8.0`；App **和测试项目**都是 `net8.0-windows10.0.19041.0` 且 `UseWPF=true`。测试项目故意不用 bare `net8.0`（`WindowsCredentialServiceTests` 需要真实 Credential Store），新增测试必须保持同一 TFM。

## WPF 层硬约束

写新 UI 代码时最容易违反的四条（背景与其余不变量见 `CLAUDE.md`）：

- **新窗口必须在 `SourceInitialized` 里调 `App.ApplyWindowTheme(this)`**（现有六个窗口无一例外），否则标题栏不跟随深色模式。弹框统一用 `ThemedMessageBox`，代码里**没有一处**直接调用 `System.Windows.MessageBox`。
- **画刷资源一律不要在 XAML 里冻结**。主题是 `App.ApplyTheme` 就地改写资源对象实现的，`App.xaml.cs:150` 的 `SetGradient` 遇冻结画刷直接 `return`——**永久静默失效**，不会报错。
- 卡片可见性由 `ICollectionView` 过滤谓词决定（`Rows` 始终装载全部配置）。改分组/状态/搜索任一维度都只能走 `RefreshProfilesView()`，它是**唯一重算 `_trimmedSearchText` 的地方**（`MainViewModel.cs:815`），绕过它搜索词就是旧的。
- 校验上限集中在 `ProfileValidator` 的常量，改限制只改常量；但 `ProfileEditorWindow.xaml:133,146-147` 仍有 `MaxLength="2000"` 和"200–8192"字面量，需手工同步。

## 测试约定

- 全部**手写 Fake，没有 mock 框架**。`MainViewModelTests` 直接 `new MainViewModel(...)` 注入 `FakeStore`/`FixedProbe`/`FakeCredentialService`/`NoopLauncher`/真实 `DataExchangeService`/`FakeUpdateService`，不落临时文件。
- **不要创建 STA 线程或 Dispatcher 消息循环**。`DispatcherTimer` 在无消息泵线程上构造是安全的但不会触发；测试靠 `AppData.AutoRefreshSeconds = 0` 关掉自动刷新保证确定性，异步等待用轮询 + `Task.Yield()` 或 `TaskCompletionSource` 门闩。
- 需要真实 Windows API 的测试（`WindowsCredentialServiceTests`、`RdpConnectionLauncherTests`）用 `if (!OperatingSystem.IsWindows()) return;` 守卫（非 Windows 上算通过而非跳过），用随机 `Guid` profileId 和 `*.local` 假主机名隔离，并在 `try/finally` 里 `ClearAsync` 清理真实凭据库。
- HTTP 用自定义 `HttpMessageHandler`（`GitHubUpdateServiceTests.StubHandler`）伪造，真实 `HttpClient` 但从不出网。
- 命名 `Method_Scenario_ExpectedResult`，类型 `public sealed class <被测类型>Tests`，只用 `[Fact]`/`[Theory]`。断言消息与注释用中文。

## 安全红线

- 密码只进 Windows Credential Manager，**不得**进入 JSON、`.rdp`、日志或命令行。UI 到基础设施全程用 `char[]` 承载并在 `finally` 里 `Array.Clear`，**不要为了方便转成 `string`**。
- 凭据有**两个不同目标名**：应用自有副本 `RemoteDesktopManager/{profileId:D}`（唯一权威副本），mstsc 免密用的端点目标经 `EndpointFormatter.CredentialTarget` 生成——端口为 3389 时是不带端口的 `TERMSRV/{host}`，**并非总是 `TERMSRV/{host}:{port}`**。撤销逻辑绝不能动应用副本。
- `RdpFileCodec` 的 `CredentialKeys` 在解析和序列化**两端**都剔除密码类属性，新增属性支持时不要削弱这层过滤。
- `%LocalAppData%\RemoteDesktopManager` 是用户数据，不做破坏性迁移或卸载删除。
- 更新检查只打开经双重校验的 HTTPS Release 页，客户端不下载或执行安装包。

## 发布

版本必须**三处一致**：git tag、`src/RemoteDesktopManager.App/RemoteDesktopManager.App.csproj` 的唯一 `<Version>`、`installer/RemoteDesktopManager.iss` 的 `#define MyAppVersion`。`.\scripts\verify-release-version.ps1 -Tag vX.Y.Z` 强制校验，规则严格且大小写敏感：tag 必须匹配 `^v\d+\.\d+\.\d+$`（不支持预发布后缀，`V1.2.1` 会失败），并推导资产名 `RDP-Manager-Setup-<version>-x64.exe`。

`release.yml` 由 `v*.*.*` tag 触发，构建任务只有 `contents: read`、发布任务单独 `contents: write`；两个工作流的 Action **必须固定完整提交 SHA**，升级时同时改并确认新版 `action.yml` 已声明 `using: node24`。Inno Setup 从 `jrsoftware/issrc` 取固定版本并校验 SHA256 与 Authenticode 签名（签名者含 `O=Pyrsys B.V.`），不得退回浮动 Chocolatey 源。**对外推送发布标签前须由用户明确确认。**

## 检索与本地噪声

`.claude/`（内含大量 git worktree 副本）、`.worktrees/`、`.dotnet*/`、`.nuget/`、`.appdata/`、`artifacts/`、`docs/ui-preview/`、`scripts/capture-ui.ps1` 都被 `.gitignore` 排除。**全仓库递归搜索会命中 `.claude/worktrees/` 下几十份源码副本**，务必把搜索范围限定到 `src/`、`tests/`、`scripts/`、`installer/`。`scripts/capture-ui.ps1` 与 `docs/ui-preview/` 是本地设计辅助，**全新克隆里不存在**，不要在文档或 CI 里当作既定依赖；`capture-ui.ps1` 必须保持纯 ASCII（Windows PowerShell 5.1 按 ANSI/GBK 读 `.ps1`，非 ASCII 会破坏 param 块解析）。

`docs/superpowers/` 是历史设计文档与实施计划，反映决策动机而非当前代码状态。

## 提交与 PR

沿用 `feat:` / `fix:` / `chore:` / `ci:` / `docs:` 前缀加中文简述，例如 `feat: 主题偏好为跟随系统时实时响应系统切换`。PR 需写明改动、测试结果，可见 UI 改动附截图，并显式说明安装器、凭据存储或用户数据迁移相关变更。提交前本地跑 `.\scripts\build.ps1 -Configuration Debug` 即可复现 CI。
