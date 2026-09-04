# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## 通用规则

- 回答问题、解决问题时，用中文回复。
- `AGENTS.md` 是跨模块的工作约定摘要：构建命令与 `build.ps1` 陷阱、质量门槛、依赖方向、目标框架、WPF 层硬约束、测试约定、安全红线、发布版本校验、检索范围，以及提交信息与 PR 约定（`feat:`/`fix:`/`chore:` 前缀、UI 改动附截图、显式说明安装器与凭据/用户数据相关变更）。本文件则是逐模块的深度参考——**约定查 `AGENTS.md`，某个模块的具体行为与不变量查本文件**。
- 仓库根的 `opencode.json` 通过 `instructions` 把本文件一并载入上下文（`AGENTS.md` 存在时 CLAUDE.md 不会被自动当作 fallback 加载，所以这条配置是必需的）。

## 项目概览

这是仅支持 Windows 10/11 x64 的本地 WPF RDP 配置管理器。它不实现 RDP 协议：连接时生成临时 `.rdp` 文件并启动系统的 `mstsc.exe`。配置保存在当前用户的 `%LocalAppData%\RemoteDesktopManager\profiles.v1.json`，密码只保存于 Windows Credential Manager，不得进入 JSON、`.rdp` 文件、日志或命令行。

解决方案 `RemoteDesktopManager.sln` 包含四个项目：

- `src/RemoteDesktopManager.Core`（`net8.0`）：无 UI/平台实现的领域模型、验证、服务契约以及 `.rdp` 编解码器。`RemoteProfile.ExtraProperties` 用于保留未知的 `.rdp` 属性；修改导入/导出逻辑时必须维持这种往返保留行为。
- `src/RemoteDesktopManager.Infrastructure`（`net8.0`）：`Core` 契约的实现。包括原子 JSON 持久化、3 秒 TCP 端口探测、Win32 Credential Manager 互操作、临时 `.rdp` 文件与 `mstsc.exe` 启动、JSON/`.rdp` 导入导出，以及 GitHub 更新检查。
- `src/RemoteDesktopManager.App`：.NET 8 WPF `WinExe`（`net8.0-windows10.0.19041.0`，`AssemblyName=RemoteDesktopManager`）。`App.xaml.cs` 是组合根，注册单例服务、ViewModel 和主窗口，并在 `OnStartup` 里做三件与 DI 无关的事：清理遗留临时 `.rdp`、`RecordCurrentInstallLocation()` 把安装目录写入 `HKCU\Software\RemoteDesktopManager`（供安装器升级探测，会跳过 `artifacts`/`bin`/`obj` 等构建输出目录）、应用主题。`MainViewModel`（约 830 行，最大的单个类）协调配置 CRUD、导入导出、连接、状态刷新与更新检查，最多同时执行 8 个 TCP 探测；`MainWindow.xaml.cs` 承担窗口层编排（对话框、文件选择、快捷键、卡片鼠标交互、批量导入的冲突分流）。界面使用 XAML + CommunityToolkit.Mvvm，`MainWindow.xaml`（约 760 行）与 `App.xaml`（约 490 行，样式与画刷资源）是两个最大的 XAML 文件。
- `tests/RemoteDesktopManager.Tests`：xUnit 测试，引用全部三个生产项目，TFM 为 `net8.0-windows10.0.19041.0`（而非 bare `net8.0`，也不同于 Core/Infrastructure），因为 `WindowsCredentialServiceTests` 需要真实的 Windows Credential Store 且项目启用了 `UseWPF`；新增测试须保持相同 TFM。

核心依赖方向是 `App → Infrastructure → Core`，其中 App 也直接引用 Core；Core 不应引用 WPF 或 Infrastructure。新增基础设施能力时先在 `Core/Services/Contracts.cs` 定义契约，再由 Infrastructure 实现并在 `App.xaml.cs` 的 DI 容器注册。**已知例外**：`IProcessRunner` 定义在 `Infrastructure/Rdp/RdpConnectionLauncher.cs` 而非 Core，因为它的签名暴露 `System.Diagnostics.Process`；如需类似的、签名依赖平台类型的接缝，沿用这一做法而不要把平台类型拉进 Core。

`docs/superpowers/` 下是历史设计文档与实施计划（开源发布、更新检查），可用于了解既有决策的动机，但不代表当前代码状态。

## 构建、测试与运行

仓库内包含 .NET SDK（`.dotnet\dotnet.exe`，当前为 8.0.422）；`scripts/build.ps1` 会优先使用它，并把 NuGet 缓存、DOTNET CLI 主页与 APPDATA 重定向到仓库本地目录（`.nuget\packages`、`.dotnet-home`、`.appdata`）。所有命令从仓库根目录执行：

```powershell
# 恢复并测试整个解决方案（脚本会优先选用仓库内 SDK）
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

关于 `build.ps1` 的几个易踩点：`-Configuration` 默认值是 `Release`；脚本只执行 restore → test（**没有独立的 build 步骤**，编译由 test 隐式完成）→ 可选的 publish；`-Publish` 的 publish 步骤**硬编码 `-c Release`**，不受 `-Configuration` 影响，所以 `-Configuration Debug -Publish` 会用 Debug 跑测试、用 Release 出包。publish 为自包含 win-x64 + ReadyToRun、非单文件。

未配置独立的 linter。`Directory.Build.props` 启用了 `TreatWarningsAsErrors`、`LangVersion=latest` 和 `Deterministic`，各生产/测试项目单独启用 `Nullable` 与 `ImplicitUsings`；构建即是编译诊断门槛。`dotnet format RemoteDesktopManager.sln --no-restore --verify-no-changes` 目前会报告若干既有的空格格式问题（与你的改动无关），因此它不是可用的门槛——不要为了让它通过而顺手重排无关文件。

CI（`.github/workflows/ci.yml`）在 `windows-latest` 上对 `main` 的 push/PR 运行 `.\scripts\build.ps1 -Configuration Debug`。提交前本地跑同一脚本即可复现 CI 结果。

`AGENTS.md` 要求 UI 改动附截图。本机可能存在 `scripts/capture-ui.ps1`（启动 Debug 版应用、用 `PrintWindow` 截取应用自身窗口、再结束进程，输出到 `artifacts\ui-shots`），但它和 `docs/ui-preview/` 都被 `.gitignore` 排除，属于本地设计辅助而非产品的一部分，**全新克隆里不会有**，所以不要在文档或 CI 里把它当作既定依赖。它必须保持纯 ASCII——Windows PowerShell 5.1 按 ANSI/GBK 读取 `.ps1`，非 ASCII 字节会破坏 param 块解析。用它截图前需先构建 Debug 版（它读 `bin\Debug\...\RemoteDesktopManager.exe`）。

## 领域与平台约束

### 端点与凭据

- 端点格式化、IPv6 方括号处理，以及 Credential Manager 的 `TERMSRV/` 目标名集中在 `Core/Validation/EndpointFormatter.cs`；不要在调用处重复解析端点。`Format` 会归一化主机名（去方括号、去尾点、转小写）并在端口为 3389 时省略端口。
- **凭据使用两个不同的目标名，区分它们是理解该模块的关键**：应用自有副本存于 `RemoteDesktopManager/{profileId:D}`（长期保存，唯一权威副本，按 profile 索引，只有 `SaveAsync` 会写它）；端点目标是 mstsc 免密登录识别的名字（临时写入，连接结束后撤销）。端点目标经由 `Format` 生成，所以**并不总是 `TERMSRV/{host:port}`**——端口是 3389 时它是不带端口的 `TERMSRV/{host}`。`ActivateForEndpointAsync` 把应用副本复制到端点目标；`RevokeEndpointAsync` 只可能删端点目标，绝不动应用副本；`ClearAsync` 先条件撤销端点目标再无条件删应用副本。
- `RevokeEndpointAsync` 仅当端点条目的用户名（`OrdinalIgnoreCase`）**和密码（逐字符 `SequenceEqual`，非恒定时间）都仍与应用自有副本一致**时才删除，避免误删用户自己在 mstsc 里手工保存的同端点凭据。副作用：应用副本已不存在时端点凭据不会被清理，而 `CleanupOrphanedCredentialsAsync` 事后照样会清空待撤销文件，因此这种孤儿**不会被重试**。
- `WindowsCredentialService` 用 `char[]` 承载读出的密码并在 `Dispose`/`finally` 中 `Array.Clear`（所有读取点都用 `using var`），写入时还会逐字节清零非托管 blob 再 `FreeCoTaskMem`。密码在 UI 层同样以 `char[]` 流转（`ProfileEditorViewModel.SetPassword`/`TakePassword`/`Dispose`，由 `MainWindow.OpenEditorAsync` 的 `finally` 保证清零），**不要为了方便把密码转成 `string`**。凭据持久化范围是 `CRED_PERSIST_LOCAL_MACHINE`，密码上限 512 字节（256 个 UTF-16 字符）。
- `SaveProfileAsync` **就地修改调用方传入的 `RemoteProfile`**，并在 `finally` 里 `Array.Clear` 密码。注意空密码**不会**清除已存的凭据——要清除得走 `ClearAsync`。

### 连接与崩溃补偿

- 连接流程由 `RdpConnectionLauncher` 激活已保存凭据、写入临时 UTF-16（小端带 BOM）`.rdp` 文件，随后启动 `mstsc.exe`（`AdminSession` 时追加 `/admin`）；进程退出后再等 1 秒才删除临时文件并撤销端点凭据，避免密码等价物长期驻留 Credential Manager。
- 撤销有两条路径，改动其一时必须同时考虑另一条：正常路径是 `CleanupWhenExitedAsync`（等待 mstsc 退出后撤销），它是**即发即忘**（`_ = ...`），所以撤销结果不可观测，且应用先退出时这次撤销就丢了；崩溃路径依赖 `%LocalAppData%\RemoteDesktopManager\Temp\pending-revocations.json`——启动 mstsc **之前**（也在写 `.rdp` 文件之前）先落盘待撤销记录，下次启动时由 `MainViewModel.InitializeAsync` 调用 `CleanupOrphanedCredentialsAsync` 补偿。注意补偿挂在 `MainViewModel` 的加载路径上，**不在** `App.OnStartup`；`App.OnStartup` 只调用静态的 `CleanupOrphanedTempFiles()` 清理遗留的 `.rdp` 文件。

### 存储与迁移

- 存储模式由 `AppData.CurrentSchemaVersion`（当前为 1）管控。更改持久化模型时要同时考虑已有 `profiles.v1.json` 的兼容性、`JsonProfileStore.Migrate` 的加载校验及 JSON 备份导入。新增可选字段时给 C# 属性初始化器提供默认值即可向后兼容旧文件。
- `Migrate` 不只是校验，它会**就地修正**：未知 `Theme` 归到 `"System"`、负的 `AutoRefreshSeconds` 归零，并且即使只是读取也会把 `SchemaVersion` 盖成当前值。
- `LoadAsync` 遇到损坏或版本不符时不抛异常，而是把原文件改名为 `profiles.v1.json.corrupt-{yyyyMMdd-HHmmss}.json`（重名时追加 `-2`、`-3`）隔离、返回空 `AppData`，并通过 `IProfileStore.LastRecoveryNotice` 暴露提示供 UI 展示（`InitializeAsync` 会优先显示它）。catch 过滤器**只有 `JsonException` 和 `InvalidDataException`**——取消、`IOException`、`UnauthorizedAccessException` 都照常向上抛，不算损坏。`SaveAsync` 走 `.tmp`（`FileOptions.WriteThrough`）+ `File.Move(overwrite: true)` 的原子写，并在 `finally` 里清掉残留 `.tmp`。

### `.rdp` 编解码与导入导出

- `RdpFileCodec` 只序列化明确支持的选项（`KnownKeys`，正好 40 项）和非冲突的未知属性；"冲突"的判定就是两个 HashSet 过滤——`KnownKeys` 与 `CredentialKeys`。`CredentialKeys`（`password`、`password51`、`savedpassword` 等）在**解析和序列化两端都被剔除**，这是密码等价物既不进 JSON 也不会再被导出的根本保障；新增属性支持时不要削弱这层过滤。凭据不是 `RemoteProfile` 的一部分。解析侧还有两个不对称之处：`ExtraProperties` 的类型接受 `b`，但 `Serialize` 只会输出 `i`/`s`；重复键以最后一个为准，空 `s` 值写出时被丢弃。
- `ImportRdpAsync` 是**全有或全无**：任一文件超过 64 KB 或解析失败会中止整批并丢弃已解析结果。`ImportJsonAsync` 上限 10 MB 且要求 `SchemaVersion` 精确等于当前版本；它对 `Host` 为空的条目是**整批拒绝而非跳过**（`throw` 中止导入，错误文案为"已中止导入"）。`ExportRdpAsync` 会用 `Path.GetInvalidFileNameChars()` 清洗文件名、空白时回退 `远程桌面`，并把目标目录中已有的 `*.rdp` 基名一并纳入去重集合（追加 ` (2)`、` (3)`…），以免覆盖用户已有文件。
- `.rdp` 批量导入的冲突检测由 `MainViewModel.FindConflict` 驱动：冲突键是 `EndpointFormatter.NormalizeHost`（处理尾点与大小写）+ **端口** + 不区分大小写的用户名，三者全部相等才算冲突。`ImportConflictWindow` 展示冲突列表供逐行选择覆盖/保留副本/跳过，随后 `MainWindow.ImportRdpAsync` 汇总为一次 `MergeImportedProfilesBatchAsync` 调用（单次保存 + 单次列表重建；`MergeImportedProfileAsync` 是其单条版本）。替换路径保留原 `Id`、`GroupId`、`CreatedAt`（配置保持原有分组），但 `UpdatedAt` 不保留（导入值胜出）；保留副本路径分配新 `Guid` 和时间戳。两条路径共享一个兜底：若替换目标的索引已失效，就降级为插入并分配新 `Guid` 与新时间戳。
- `ReplaceDataAsync`（JSON 恢复）会先逐个 `ExistsAsync` + `ClearAsync` 清理现有 profile 在凭据管理器中的记录，再替换数据，避免孤儿凭据残留；导入不会带入密码。

### 状态探测与列表

- TCP 探测仅说明 RDP 端口是否可连接，不代表登录成功。不要将探测状态当作身份验证或会话可用性。超时（3 秒）与 `ConnectionRefused`/`TimedOut`/`HostUnreachable`/`NetworkUnreachable` 映射为 `Offline`；DNS 失败等其余 socket 错误映射为 `Error`。
- `MainViewModel` 的批量检测用 `_refreshCts` 字段防重入：`RefreshAllInternalAsync` 每次调用**新建**一个 CTS，先 `Cancel()` 上一个，结束时只在 `ReferenceEquals` 成立时清空字段（避免清掉后来者的 CTS）。`RefreshManyAsync`（刷新所选）同样纳入这套守卫：它用 `CreateLinkedTokenSource` 链接调用方 token 后接管 `_refreshCts`，因此"刷新所选"与批量检测互相取消（后到者胜），窗口关闭时也会被 `CancelBackgroundWork` 取消；它自行消化 `OperationCanceledException`，且被取代的批次不覆盖新批次的 `IsBusy`/`Notice`（`ReferenceEquals` 所有权判定）。
- 计数用内部 `StatusBucket`（Online / Offline / Neither）做**增量**维护——`Error` 归入 Offline，`Checking` 和 `Unknown` 归入 Neither，不影响在线/离线数字。`_onlineCount`/`_offlineCount` 是无锁的增量字段，其正确性**完全依赖所有 `await` 续体都回到 WPF Dispatcher 上**；`RecountStatuses` 是唯一的全量重算入口。自动刷新定时器间隔取 `Math.Max(15, AutoRefreshSeconds)`，防止意外的超短轮询；`IsBusy` 时跳过计时器触发；后台静默轮询期间不更新 `IsBusy`、`Notice` 和取消通知。**持久化值与生效值会分叉**：`SetAutoRefreshAsync` 只钳到 ≥0，定时器另外有 15 秒下限，而 `AutoRefreshLabel` 显示的是持久化值。
- 搜索过滤同时匹配 `Name`、`Endpoint`、`Username`、`GroupName`、`Tags` 和 `Notes`，经 200 ms `DispatcherTimer` 防抖后触发（`Endpoint` 用 `OrdinalIgnoreCase`，其余五项用 `CurrentCultureIgnoreCase`）。窗口关闭时 `CancelBackgroundWork` 停止全部计时与检测。
- `RebuildRows` 有三条容易被破坏的不变量：跨重建**保留各行的状态快照**（否则每次保存都会把已检测结果清成 Unknown）、**保留当前分组选择**（区分"全部主机"、"未分组"和具体分组三种情况），以及**保留展开的分组**（重建前展开的分组若仍存在且 `CanExpand` 则继续展开）。分组计数用一次 `GroupBy` 加一次 `Count(p => p.GroupId is null)`，而非按组重复 `Count()`。`GroupFilterItem` 构造时在线数为 0，随后由同方法末尾的 `RefreshGroupOnlineCounts()` 回填，因此 `RebuildRows` 返回时计数已经正确。
- `RefreshOneAsync` 在**取到并发信号量之前**就把行设成 `Checking`，但会在进入前保存原快照，`OperationCanceledException` 时恢复该快照再向上传播——排队或探测中被取消的行回到检测前状态，不会停留在 `Checking`。
- 校验上限集中在 `Core/Validation/ProfileValidator.cs` 的常量：`MaxNameLength=50`、`MaxTagCount=20`、`MaxTagLength=20`、`MaxNotesLength=2000`、`MinDesktopDimension=200`、`MaxDesktopDimension=8192`；`ProfileEditorViewModel` 的实时计数与提示文案复用同一组常量，改限制时只应改常量，不要在 UI 层另写字面量。`NormalizeTags` 只做去空白/去重（`OrdinalIgnoreCase`），超限交由 `Validate` 报错而非静默截断。**注意**：编辑器 XAML 里仍有少量字面量（备注 `MaxLength="2000"`、宽高提示文案"200–8192"），与常量各自维护，改常量时需同步检查。

### 卡片网格与筛选层

界面是卡片网格（`MainWindow.xaml` 约 760 行，`App.xaml` 约 490 行样式资源），不是数据表格。理解这一层的关键是：`Rows` 始终装载全部配置，可见性由 `ICollectionView` 的过滤谓词决定，两者不要混淆。

- `ProfilesView` 是 `CollectionViewSource.GetDefaultView(Rows)`，过滤谓词 `Filter` 把**分组 + 状态 + 搜索三者叠加**。改动任一维度都必须走 `RefreshProfilesView()` 这个唯一入口——它同时负责刷新视图、重算 `FilteredCount`、重新分配卡片入场动画的 `StaggerDelay`，**并且是唯一重算 `_trimmedSearchText` 的地方**（不调它，过滤谓词用的搜索词就是旧的），绕过它会让计数与空态提示和实际显示不一致。
- 状态筛选是 `MainViewModel` 私有的 `StatusFilter` 枚举，通过 `ShowAll`/`ShowOnlineOnly`/`ShowOfflineOnly` 三个互斥布尔属性供 `RadioButton` 双向绑定；判定复用 `Bucket()`，因此**`Error` 与 `Offline` 同归"离线"**，与统计卡口径一致。`ApplyStatus` 里的重新过滤有**双重条件**：bucket 没变直接 early-return，且只在 `_statusFilter != All` 时才 `RefreshProfilesView()`——不是"bucket 变了就无条件刷新"。
- 空态有两种，不要合并：`HasNoProfiles`（一条配置都没有）与 `HasNoFilteredProfiles`（有配置但当前筛选无结果），`HasVisibleProfiles` 供网格与空态占位互斥显示。
- 侧栏分组可展开查看成员，展开是**互斥**的（`ToggleGroupExpansion` 先收起全部再展开目标），只有 `CanExpand`（非"全部主机"且 `Count > 0`）的项能展开；成员列表由 `RefreshExpandedMembers` 填充到 `GroupFilterItem.Members`。`GroupFilterItem` 是可变 `ObservableObject` 而非 record，因为 `IsExpanded`/`OnlineCount` 要通知 UI，且 `SelectedGroup` 绑定依赖**引用相等**——重建后必须重新指向新实例。徽标文案 `CountText` 是"在线/总数"，分组识别色取自 5 色 `palette` 循环的资源键。
- `ScopeSubtitle` 读的是 `SelectedGroup.Count`，那是**构造时冻结的值**：分组总数只在整次 `RebuildRows` 时变化，探测结果不会更新它（在线数走 `OnlineCount`，是可变的）。
- 侧栏展开箭头的点击处理必须在 **Preview（隧道）阶段** `e.Handled = true`，否则 `ListBoxItem` 会把该分组一并选中——展开与选中是两个独立操作。
- 多选状态在卡片自身的 `ProfileRowViewModel.IsSelected` 上：普通点击单选、`Ctrl` 点击切换、双击直接连接。所有批量操作（删除、清除凭据、刷新所选、导出 `.rdp`）都经 `MainWindow.GetSelectedRows()` 取集合，它在无多选时**回退到 `SelectedProfile`**；新增批量操作请复用它而不要另写选中逻辑。
- 卡片入场动画在 `Card_OnLoaded` 里用代码启动（`BeginAnimation`），而非 XAML `EventTrigger`——因为触发器内的 `Binding` 无法冻结，拿不到每张卡片不同的延迟。交错延迟只对前 15 张生效（`Math.Min(i, 14) * 38` ms），避免主机很多时最后一张等太久。`StaggerDelay` 是**不带变更通知**的普通自动属性，重新赋值只影响尚未套用模板的卡片。
- 统计卡与标题栏文案是一组派生只读属性，没有字段，只能靠手动 `OnPropertyChanged`，而通知点**分散在三处**，新增派生文案时要挂到对的地方：`NotifyCounts()` 负责计数类以及 `LastCheckedText`/`LastCheckedSummary`；`ApplyStatus` 另外单独通知这两个检测时间属性（因此它们在两处都有）；而 `ScopeTitle`、`ScopeSubtitle`、`MonitorLabel` **不在 `NotifyCounts()` 里**，由 `SelectedGroup` setter、`RebuildRows` 末尾、`InitializeAsync` 和 `SetAutoRefreshAsync` 分别通知。
- `RebuildRows` 会**刷两次视图**：`SelectedGroup` 赋值一定改变引用，其 setter 内部就调了 `RefreshProfilesView()`，方法末尾又调一次。这是已知的冗余，不是需要"修复"的 bug，但改这一带的代码时别以为只刷了一次。

### 主题

- 主题不是 XAML 资源字典切换，而是 `App.ApplyTheme` 在代码中就地改写资源对象：23 次 `SetColor`（`SolidColorBrush`）、2 次 `SetGradient`（`AccentGradientBrush`、`CheckedFillBrush`，逐个改写首尾 `GradientStop`）以及 `GlowOpacity`（double，浅色下降到 0.42 以免背景光晕显脏）。新增颜色需在此处同时给出浅色与深色取值；深色是设计基线，浅色是等价映射。外部调用入口是 `App.ApplyThemePreference(preference)`（`Dark`/`Light`/其余按系统），它再转调 `ApplyTheme(bool dark)`。
- 主题切换带 320 ms `ColorAnimation` 过渡，由静态 `_themeApplied` 门控：首次应用直接赋值，之后才动画，避免启动时出现一次无意义渐变（颜色未变化时两个 setter 都会 early-return，也不会触发动画）。
- **画刷资源一律不要在 XAML 里冻结，两个 setter 对冻结的处理并不一样**：`SetColor` 遇到冻结或类型不符会**整体替换**资源；而 `SetGradient` 直接 `return`，冻结的渐变是**永久静默失效**，永远不会被替换（`GradientStops.Count < 2` 时同样静默跳过）。
- 替换分支还有个连带后果：`ApplyWindowTheme` 是把画刷**实例**赋给 `Background`/`Foreground`（用 `FindResource`，不是 `SetResourceReference`），所以主题生效靠的是 `SetColor` 就地改色；一旦走了替换分支，已经打开的窗口会留着旧画刷。
- 每个新窗口都要让标题栏跟随深色模式：在 `SourceInitialized` 中调用 `App.ApplyWindowTheme(this)`（现有六个窗口都用 `SourceInitialized`；它在 `handle == IntPtr.Zero` 时会静默跳过标题栏）。它通过 `DwmSetWindowAttribute` 设置沉浸式深色标题栏，先试 attribute 20 再回退旧版 19。
- `ApplyTheme` 在 `MainWindow` 存在之前就会跑一次，所以它内部遍历 `Current.Windows` 的循环在启动时是空转——每个窗口都得靠自己的 `SourceInitialized` 钩子。`IsSystemDark` 每次调用都重读 `AppsUseLightTheme` 且**失败时按浅色处理**；`MainWindow` 在 `SourceInitialized` 里挂钩 `WM_SETTINGCHANGE`（`lParam` 为 `ImmersiveColorSet` 且偏好为 `System` 时转调 `ApplyThemePreference`），因此"跟随系统"模式下系统主题切换会被实时跟随。
- 对话框统一用 `ThemedMessageBox` 而非 `System.Windows.MessageBox`，否则弹窗不跟随主题。`AppData.Theme` 只接受 `System`/`Light`/`Dark`，在 `SetThemeAsync` 与 `JsonProfileStore.Migrate` 两处校验。

### 更新检查

- 更新检测固定请求目标 GitHub 仓库的 `/releases/latest`，只采用最新稳定版（`draft`/`prerelease` 为 true 或字段缺失都视为失败）。tag 只接受剥离单个小写 `v` 前缀后的 3–4 段数字版本（`NumberStyles.None`）。响应体上限 256 KB（同时校验 `Content-Length` 与流式读取两道）、release notes 超过 20000 字符截断；服务自身不设超时，超时由 `App.xaml.cs` 注入的 `HttpClient.Timeout`（8 秒）控制。失败一律返回带中文消息的 `UpdateCheckResult.Failure`（响应体内容不进入错误消息）。**"从不抛异常"只对网络/解析类失败成立**：`ArgumentNullException.ThrowIfNull(currentVersion)` 会抛，调用方 token 触发时 `OperationCanceledException` 是故意向上传播的，`HttpClient` 的 `ObjectDisposedException`/`InvalidOperationException` 等也未被捕获。启动时的自动检测失败保持静默，手动检测必须反馈结果。
- 手动更新检查是**忙则丢弃**而非排队：`_updateGate.WaitAsync(0)` 拿不到就直接返回 `null`；被忽略版本的抑制逻辑会**先**设好 `AvailableUpdate`/`UpdateLabel` 再返回 `null`。
- Release URL 要经过**两次**独立校验：`GitHubUpdateService.TryValidateReleaseUri` 解析响应后校验 scheme/host/路径前缀，`UpdateReleasePageLauncher.IsTrusted` 在打开浏览器前再校验一次并额外拒绝 UserInfo、非默认 authority 和路径中的 `%`。客户端不得下载或执行安装包。注意受信路径前缀在两处**各写了一份**且比较方式不同（`OrdinalIgnoreCase` vs `Ordinal`），改仓库名时两处都要改。

### 发布与安装器

- 安装器版本在 `installer/RemoteDesktopManager.iss` 的 `#define MyAppVersion`，应用版本在 `RemoteDesktopManager.App.csproj` 的**唯一** `<Version>` 元素；发布标签、两处版本和安装器输出文件名必须一致。`scripts/verify-release-version.ps1 -Tag vX.Y.Z` 是这条约束的强制校验，规则很严格：tag 必须匹配 `^v\d+\.\d+\.\d+$`（大小写敏感，`V1.2.1` 会失败，不支持预发布后缀）、csproj 中恰好一个大小写精确的 `Version` 元素、iss 中恰好一行大小写精确的 `#define MyAppVersion "X.Y.Z"`；它同时推导出资产名 `RDP-Manager-Setup-<version>-x64.exe`。**对外推送发布标签前须由用户明确确认。**
- Release 工作流（tag `v*.*.*` 触发）中的 Action 必须固定完整提交 SHA，构建任务仅授予 `contents: read`、发布任务单独授予 `contents: write`；Inno Setup 必须从 `jrsoftware/issrc` 使用官方固定版本并校验 SHA256 与 Authenticode 签名（签名者需含 `O=Pyrsys B.V.`），不得退回浮动 Chocolatey 安装。`ci.yml` 的 Action 同样固定到完整 SHA，升级时两个工作流一起改，并确认新版本的 `action.yml` 已声明 `using: node24`（GitHub 已弃用 Node 20）。
- 安装器为每用户（`PrivilegesRequired=lowest`，不需管理员）、自包含 x64 安装，`DefaultDirName` 是动态的 `{code:GetInstallDirectory}`，回退到 `{localappdata}\Programs\RemoteDesktopManager`。升级逻辑依赖固定 `AppId` 与多来源探测（`HKCU\Software\RemoteDesktopManager` 的 `InstallLocation`、Inno 卸载键的 `Inno Setup: App Path`/`InstallLocation`/`DisplayIcon`、默认目录），每个候选都必须验证目录下真实存在 `RemoteDesktopManager.exe` 才采信；静默安装遇到有记录但无主程序时直接终止而非猜测目录。用户数据与凭据不在安装目录，升级不会丢失。

## 测试约定

- 全部使用手写 Fake，**没有 mock 框架**。`MainViewModelTests` 直接 `new MainViewModel(...)`，注入内存 `FakeStore`、固定状态的 `FixedProbe`、`FakeCredentialService`、`NoopLauncher`、**真实的** `DataExchangeService` 和 `FakeUpdateService`；不使用临时文件。
- 测试**不创建 STA 线程或 Dispatcher 消息循环**。`MainViewModel` 内部的 `DispatcherTimer` 在无消息泵的线程上构造是安全的，但计时器不会触发；测试靠把 `AppData.AutoRefreshSeconds = 0` 关掉自动刷新来保证确定性，异步等待用轮询 + `Task.Yield()` 或 `TaskCompletionSource` 门闩，不要引入 Dispatcher 泵。
- 需要真实 Windows API 的测试（`WindowsCredentialServiceTests`、`RdpConnectionLauncherTests`）用 `if (!OperatingSystem.IsWindows()) return;` 早返回作为守卫（注意：非 Windows 上算通过而非跳过），并以随机 `Guid` profileId 和 `*.local` 假主机名隔离，在 `try/finally` 中调 `ClearAsync` 清理真实凭据库。新增此类测试须沿用这套隔离与清理方式。
- HTTP 通过自定义 `HttpMessageHandler`（`GitHubUpdateServiceTests.StubHandler`）伪造，配合手写 Stream/HttpContent 验证边界（超限、IO 失败、禁止缓冲以证明走了 `ResponseHeadersRead`），真实 `HttpClient` 但从不出网。
- 命名为 `Method_Scenario_ExpectedResult`，测试类 `public sealed class <被测类型>Tests`，只用 `[Fact]`/`[Theory]`（未使用 `[Collection]`/`[Trait]`/fixture）。需要临时目录的类各自用 `IDisposable` 或 `try/finally` 清理 `%TEMP%` 下的 per-test 目录。断言消息与注释用中文。
- 卡片网格层的基础逻辑（状态筛选含 Error 归离线口径、`ToggleGroupExpansion` 互斥展开与重建保留、`RefreshGroupOnlineCounts` 徽标计数、交错延迟封顶、取消恢复快照）已由 `MainViewModelTests` 的 `HostStatusProbe`/`SuccessThenHangProbe`/`HangOnSecondProbe` Fake 覆盖；这层逻辑不依赖 Dispatcher 泵（`ProfilesView` 过滤是同步的），新增行为时按同样方式补测。
