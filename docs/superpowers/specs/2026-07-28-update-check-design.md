# GitHub Releases 检测更新功能设计

**日期：** 2026-07-28  
**状态：** 已确认  
**目标版本：** 1.2.0

## 1. 背景与目标

RDP 管理器当前使用 Inno Setup 生成每用户、自包含的 Windows x64 安装包，安装器已能识别旧版本安装目录并覆盖升级，但应用本身无法告知用户 GitHub 上存在新版本。

本功能以 GitHub Releases 为权威更新源，为应用增加：

- 启动后后台静默检测最新稳定版；
- 侧栏常驻“检测更新”入口；
- 新版详情、发布说明与忽略当前版本；
- 使用系统默认浏览器打开可信的 GitHub Release 页面；
- 基于 Git tag 自动构建并发布安装包的 GitHub Actions 工作流。

第一版不在应用内下载或执行安装包，不支持预发布通道，不设计静默安装和数字签名体系。

## 2. 已确认的产品决策

| 决策项 | 结论 |
|---|---|
| 权威更新源 | GitHub Releases |
| 检查时机 | 启动后静默检查 + 手动检查 |
| 更新动作 | 打开对应 GitHub Release 页面 |
| 发布通道 | 仅正式稳定 Release，忽略 draft 和 prerelease |
| 重复提示 | 可“忽略此版本”，更高版本仍提示 |
| UI 入口 | 主窗口左侧工具区常驻入口，位于“主题”下方 |

## 3. 架构与职责边界

保持现有依赖方向 `App → Infrastructure → Core`。

### 3.1 Core

新增与平台无关的更新契约和结果模型：

```csharp
public interface IUpdateService
{
    Task<UpdateCheckResult> CheckLatestAsync(
        Version currentVersion,
        CancellationToken cancellationToken = default);
}
```

`UpdateCheckResult` 表达三类业务结果：

- `UpdateAvailable`：远端稳定版本严格高于当前版本，并携带 `UpdateInfo`；
- `UpToDate`：远端版本等于或低于当前版本；
- `Failed`：网络、协议、响应或版本格式错误，并携带面向用户的简短错误信息。

`UpdateInfo` 至少包含：

- 规范化后的 `Version`；
- Release 标题；
- 发布说明纯文本；
- 发布日期；
- 经验证的发布页 `Uri`。

Core 不引用 `HttpClient`、GitHub DTO、WPF 或 Infrastructure 类型。

### 3.2 Infrastructure

新增 `GitHubUpdateService`，负责：

- 请求固定 API：  
  `https://api.github.com/repos/liuqihao166123/rdp-manager/releases/latest`；
- 发送明确的 `User-Agent`；
- 使用约 8 秒网络超时并支持调用方取消；
- 限制响应体大小，避免异常响应占用过多内存；
- 解析 `tag_name`、`html_url`、`name`、`body`、`published_at`、`draft`、`prerelease`；
- 解析并比较语义稳定版本；
- 校验 Release URL；
- 把 HTTP 和 JSON 细节转换为稳定的领域结果。

为保持可测试性，通过 DI 注入 `HttpClient`（或可控的 HTTP 消息处理器），测试不访问真实 GitHub 网络。

### 3.3 App

- 在 `App.xaml.cs` 注册 `HttpClient` 与 `IUpdateService`；
- `MainViewModel` 管理检查状态、侧栏文案、最新成功结果和忽略版本；
- `MainWindow` 负责显示更新详情对话框，并通过系统默认浏览器打开发布页；
- 新增专用 `UpdateWindow`，不让 `MainWindow.xaml.cs` 承担发布说明布局；
- 现有 `CancelBackgroundWork` 扩展为取消更新检查；
- 更新检查不复用全局 `IsBusy`，不阻塞配置编辑、状态刷新和 RDP 连接。

## 4. 界面与用户体验

### 4.1 侧栏入口

在现有“自动检测”和“主题”下方新增第三个 `SidebarUtilityButton`：

| 状态 | 文案与行为 |
|---|---|
| 默认 | `检测更新`，点击执行手动检查 |
| 检查中 | `正在检测更新…`，按钮禁用 |
| 已是最新版 | 短暂显示 `当前已是最新版`，随后恢复默认文案 |
| 发现新版 | `发现新版本 1.2.0`，使用强调色；点击重新打开详情 |
| 自动检查失败 | 保持默认状态，不弹窗、不修改全局 Notice |
| 手动检查失败 | 明确提示网络或响应错误，并允许重试 |

入口遵循现有动态浅色/深色资源、Fluent 图标、焦点与键盘可访问性模式。

### 4.2 启动自动检查

1. 先完成主窗口显示和本地配置初始化；
2. 窗口显示后异步发起检查，不阻塞启动；
3. 若无更新或检查失败，保持静默；
4. 若有更新且该版本未被忽略，显示更新详情对话框；
5. 若该版本已被忽略，不自动弹窗，但侧栏仍可显示发现的新版本；
6. 更高版本不会被旧的忽略值屏蔽。

### 4.3 更新详情对话框

显示：

- 当前版本；
- 最新版本；
- Release 标题；
- 发布日期；
- 发布说明（纯文本、可滚动、不可执行 Markdown/HTML）。

操作：

- **打开发布页**：校验 URL 后使用默认浏览器打开；
- **稍后提醒**：关闭窗口，不写配置；
- **忽略此版本**：保存规范化后的远端版本并关闭窗口。

手动检查无视忽略值：用户主动检查时始终可查看当前最新版本和详情。

## 5. 数据流与持久化

### 5.1 当前版本来源

当前应用版本使用应用程序集版本：

```csharp
typeof(App).Assembly.GetName().Version
```

比较前规范化为三段显示版本，例如 `1.1.9.0 → 1.1.9`。

### 5.2 忽略版本

在 `AppData` 新增可选字段：

```csharp
public string? IgnoredUpdateVersion { get; set; }
```

这是向后兼容的可选字段，无需提升 `CurrentSchemaVersion`：

- 旧 `profiles.v1.json` 缺失时默认为 `null`；
- 仅保存规范化版本号，不保存发布正文、URL 或网络错误；
- 导入/导出完整 JSON 备份时随 `AppData` 自然往返。

## 6. 版本规则

- GitHub Release tag 推荐统一为 `v主版本.次版本.补丁`，例如 `v1.2.0`；
- 客户端接受 `v1.2.0` 和 `1.2.0`；
- 接受三段或四段纯数字稳定版本；
- 不接受含预发布后缀、非数字段或歧义格式；
- 使用 `System.Version` 进行数值比较，禁止字符串排序；
- 仅远端严格大于当前版本时返回 `UpdateAvailable`；
- 远端相同或更低时返回 `UpToDate`；
- tag 格式异常视为更新源错误，不猜测版本。

## 7. 网络、错误与并发处理

- 更新请求只访问固定 GitHub API HTTPS 地址；
- 单次请求约 8 秒超时；
- 维护独立的更新检查 `CancellationTokenSource`；
- 再次触发检查时不并发发送重复请求；
- 窗口关闭时取消未完成检查；
- 自动检查失败完全静默；
- 手动检查把失败归纳为简短的用户消息，不显示响应体、调用栈或隐私信息；
- 404（仓库尚无 Release）、403/429（限流）、超时、无网络、无效 JSON、无效 tag、无效 URL 均返回 `Failed`；
- 网络错误不得影响配置 CRUD、凭据处理、RDP 连接或应用启动。

## 8. 安全边界

### 8.1 固定来源

返回的发布页 URI 必须同时满足：

- 协议严格为 `https`；
- 主机严格为 `github.com`；
- 路径位于 `/liuqihao166123/rdp-manager/releases/` 下。

不信任 API 返回的任意外部 URL。

### 8.2 内容处理

- Release 正文只按纯文本呈现；
- 不加载远程 HTML、图片、脚本或 Markdown WebView；
- 限制 API 响应大小和发布说明显示长度；
- 不持久化 Release 正文或网络错误；
- 不在日志、命令行或配置中加入任何凭据。

### 8.3 安装边界

第一版不下载、不校验、不执行安装包。应用仅打开可信 GitHub Release 页面，由用户在浏览器中选择并运行安装包。这避免应用承担远程可执行文件下载、哈希信任、临时文件和自动执行的额外安全责任。

## 9. GitHub Release 发布工作流

新增 `.github/workflows/release.yml`：

1. 在推送 `v*.*.*` tag 时触发；
2. 校验 tag、`RemoteDesktopManager.App.csproj` 和 `installer/RemoteDesktopManager.iss` 三处版本一致；
3. 在 `windows-latest` 上安装 .NET 8 与 Inno Setup 6；
4. 执行 Release 构建和全部测试；
5. 发布自包含 `win-x64`；
6. 编译 Inno Setup 安装包；
7. 校验输出文件名为 `RDP-Manager-Setup-<version>-x64.exe`；
8. 创建正式 GitHub Release 并上传安装包。

工作流权限仅使用：

```yaml
permissions:
  contents: write
```

使用 GitHub 自动提供的 `GITHUB_TOKEN`，不引入长期个人访问令牌。

首次上线检测更新功能后，应补建当前稳定版本的 Release（例如 `v1.2.0`），否则 `/releases/latest` 会返回无可用 Release。发布说明成为客户端展示内容，应保持清晰、简洁且不含不可信 HTML。

## 10. 测试策略

### 10.1 版本与服务测试

- `v1.2.0`、`1.2.0` 解析成功；
- 三段与四段稳定版本规范化；
- `1.10.0 > 1.9.0`；
- 相同与更低远端版本返回 `UpToDate`；
- 预发布/无效 tag 返回 `Failed`；
- draft 或 prerelease 响应被拒绝；
- 404、403、429、超时、取消、无效 JSON 返回预期结果；
- 响应体与发布说明长度限制有效；
- 请求包含 GitHub 所需 `User-Agent`；
- 非 HTTPS、非 `github.com`、非目标仓库 Release URL 被拒绝。

### 10.2 ViewModel 测试

- 自动检查失败不弹窗、不覆盖 Notice；
- 启动检查发现新版时请求展示详情；
- 被忽略版本不会自动弹窗；
- 更高版本仍会自动提示；
- 手动检查无视忽略值；
- 手动检查对最新版、有更新、失败均给出明确反馈；
- 检查中禁止重复并发；
- 关闭窗口取消更新检查；
- 忽略版本成功写入 `AppData` 并持久化。

### 10.3 UI 与发布工作流验证

- 侧栏各状态文案、禁用状态和深浅主题资源正确；
- 发布说明为纯文本且长文本可滚动；
- 三个对话框操作符合设计；
- 版本不一致时 Release 工作流立即失败；
- 安装包名称与 tag 一致；
- Release 资产是自包含 Windows x64 安装包。

## 11. 验收标准

- 无网络时应用启动、配置管理和 RDP 连接完全正常；
- 启动自动检查只在发现未忽略的新稳定版本时弹窗；
- 手动检查始终明确反馈结果；
- 用户可以打开可信 Release 页面、稍后提醒或忽略当前版本；
- 忽略旧版本不影响更高版本提醒；
- 版本比较对 `1.10.0` 等情况正确；
- 客户端不下载或执行远程可执行文件；
- 推送一致的版本 tag 能自动生成正式 Release 与安装包；
- Debug/Release 构建均为 0 警告，全部测试通过。

## 12. 明确不在本期范围内

- 应用内下载、下载进度、断点续传；
- 自动或静默启动安装器；
- 预发布/Beta 更新通道；
- 增量更新；
- 安装包代码签名和独立哈希清单；
- 自建更新 API/CDN；
- 定时轮询或后台常驻服务。
