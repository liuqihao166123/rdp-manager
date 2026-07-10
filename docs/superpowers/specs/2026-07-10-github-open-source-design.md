# GitHub 开源与版本控制设计

- **日期：** 2026-07-10
- **范围：** 将当前 Windows RDP 管理器代码作为全新 Git 历史的基线，在当前 GitHub 账号下公开发布为 `RemoteDesktopManager`，并发布 `v1.1.8` 安装包。

## 决策

- 原 `.git` 目录为空，无法恢复此前提交历史；从当前工作目录建立新的 `main` 分支和首个提交。
- 使用 MIT License。
- GitHub 仓库公开可见，仓库名为 `RemoteDesktopManager`。
- 首次公开版本为 `v1.1.8`，创建带注释 tag 和 GitHub Release，上传新构建的 x64 Inno Setup 安装程序。
- 使用仅 Windows 的 GitHub Actions CI；每次 push 和 pull request 执行现有 Debug 构建/测试脚本。

## 提交范围

首个提交包含应用源码、测试、安装器源码、README、`CLAUDE.md`、MIT `LICENSE` 和 CI 工作流。不会提交：

- 工作区 SDK、NuGet 缓存、`bin/`、`obj/`、发布产物和安装器输出；
- `.claude/` 中的本机 Claude Code 状态或工作树；
- 用户配置、密码、Windows Credential Manager 凭据，或任何从其导出的内容。

`.gitignore` 会在原有规则上加入 `.claude/`，防止本机代理配置意外进入仓库。

## 验证与发布顺序

1. 检查 `gh` 登录状态、Git 用户身份、.NET SDK 和 Inno Setup 6。
2. 核对应用项目与 Inno Setup 脚本的版本均为 `1.1.8`。
3. 初始化新的 Git `main` 仓库，检查暂存内容只包含预期的可公开源码和文档，然后创建首个提交。
4. 在本地运行 Release 构建和全部测试，使用新发布输出重新生成 `RDP-Manager-Setup-1.1.8-x64.exe`。
5. 使用 GitHub CLI 创建公开仓库，添加 `origin`，推送 `main` 与带注释的 `v1.1.8` tag。
6. 创建 GitHub Release `v1.1.8`，上传安装程序；最后用 GitHub CLI 查询仓库可见性、远程地址、tag、Release 和上传资产。

若任一前置检查、构建、测试或打包失败，则停止后续对外发布操作并报告实际输出。创建或推送任何 GitHub 资源前会再次请求确认。
