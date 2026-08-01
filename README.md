# RDP 管理器

面向 Windows 10/11 x64 的本地远程桌面配置与在线状态管理工具。应用使用系统自带 `mstsc.exe` 发起连接，密码仅存储在当前用户的 Windows Credential Manager 中。

## 功能

- 远程桌面配置增删改查、分组、标签、搜索与排序
- 卡片网格布局，单张卡片直接展示状态、账号、分组、标签与操作入口
- 侧栏分组可展开查看成员，并显示各分组的在线/总数
- 状态筛选（全部/在线/离线），与分组和搜索三重叠加
- 启动检测、单项刷新、最多 8 路并发批量检测
- 同一主机保存多个账号，并在连接前激活选中凭据
- 显示、本地资源、体验、认证和 RD Gateway 高级选项
- JSON 完整备份，以及 `.rdp` 批量导入导出和未知属性保留
- 启动后静默检测 GitHub 最新稳定版本，也可从侧栏手动检测、查看发布说明或忽略当前版本
- 深色/浅色主题带过渡动画、键盘操作和高 DPI 支持
- 霓虹青紫视觉系统、统计概览卡、呼吸状态灯、卡片交错入场与悬浮动效

## 应用图标

应用图标由双屏、连接心跳线和绿色在线状态点组成，对应“远程桌面管理 + 连通性检测”的核心场景。透明 PNG 与多尺寸 ICO 位于 `src\RemoteDesktopManager.App\Assets`，并同时用于程序窗口、可执行文件及安装包。

## 开发构建

仓库可使用工作区内的 `.dotnet` SDK，也可使用系统安装的 .NET 8 SDK：

```powershell
.\scripts\build.ps1 -Configuration Debug
.\scripts\build.ps1 -Configuration Release -Publish
```

发布输出位于 `artifacts\publish\win-x64`。安装包使用 Inno Setup 6 编译：

```powershell
& "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" .\installer\RemoteDesktopManager.iss
```

安装包为每用户、自包含 x64 应用，不要求管理员权限。用户数据位于 `%LocalAppData%\RemoteDesktopManager`；卸载应用默认保留配置和 Windows 凭据，避免意外删除用户数据。

发布前须同步 `src\RemoteDesktopManager.App\RemoteDesktopManager.App.csproj` 与 `installer\RemoteDesktopManager.iss` 中的版本，并校验版本与标签一致：

```powershell
.\scripts\verify-release-version.ps1 -Tag v1.2.0
git tag v1.2.0
git push origin v1.2.0
```

以上标签命令仅为发布示例，本任务不会执行。推送版本标签后，Release 工作流会构建、测试并发布自包含应用，使用固定版本且经过哈希与签名校验的 Inno Setup 生成安装包，并上传正式 GitHub Release。

安装新版时会通过固定的应用标识扫描已安装版本，并验证候选目录中确实存在主程序。扫描依次参考应用最近运行位置、Inno 应用路径、安装位置和程序图标路径，陈旧记录不会被采信。交互安装会显示当前版本、新版本和验证后的原安装目录；如果仍不正确，可选择“否”手动指定实际旧目录。确认后锁定该目录并覆盖更新，静默安装也只会使用验证通过的目录。连接配置与 Windows 凭据不位于程序安装目录，因此升级时不会丢失。

## 键盘操作

- `Ctrl+N`：新增连接
- `Ctrl+F`：聚焦搜索
- `F5`：刷新全部状态
- `Enter`：连接当前条目
- `Delete`：删除当前条目（需确认）

## 安全边界

- 密码不会进入 JSON、`.rdp`、日志或命令行。
- 在线状态只表示目标 RDP TCP 端口可连接，不代表账号登录成功。
- Windows 安全策略或 Credential Guard 可能要求在 mstsc 中再次输入凭据。
- 更新功能只打开经过目标仓库域名和路径双重校验的 HTTPS Release 页面，不自动下载或执行安装包。
