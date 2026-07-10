# GitHub Open-Source Release Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 将当前 RDP 管理器建立为具有新 `main` 历史的公开 GitHub 仓库 `RemoteDesktopManager`，并发布经重新构建验证的 `v1.1.8` Windows 安装程序。

**Architecture:** 空的 `.git` 目录不包含可恢复历史，因此将当前工作树视为首个开源快照。GitHub Actions 在 Windows runner 上调用仓库已有的 PowerShell 构建脚本，复用本地构建/测试步骤；安装器仍由 Inno Setup 从已发布的自包含 win-x64 输出生成。公开操作顺序固定为本地验证 → 首次提交 → 建库/推送 → tag → Release 上传，以避免公开半成品。

**Tech Stack:** Git、GitHub CLI (`gh`)、GitHub Actions、.NET SDK 8、PowerShell、WPF、xUnit、Inno Setup 6。

---

## 文件结构

- Modify: `.gitignore` — 保留现有缓存和构建产物规则，增加本机 `.claude/` 忽略规则。
- Create: `LICENSE` — MIT License，版权主体取自经验证的当前 GitHub 登录账号。
- Create: `.github/workflows/ci.yml` — Windows 上的 .NET 8 Debug 构建和 xUnit 测试。
- Create: `docs/superpowers/specs/2026-07-10-github-open-source-design.md` — 已批准的发布设计。
- Create: `docs/superpowers/plans/2026-07-10-github-open-source-release.md` — 本实施计划。
- Verify only: `src/RemoteDesktopManager.App/RemoteDesktopManager.App.csproj` 与 `installer/RemoteDesktopManager.iss` — 版本必须同为 `1.1.8`。
- Generate but do not commit: `artifacts/publish/win-x64/**` 和 `installer/Output/RDP-Manager-Setup-1.1.8-x64.exe` — 仅作为 GitHub Release 上传资产。

### Task 1: 核对本地发布前置条件

**Files:**
- Verify only: `.git/`, `.gitignore`, `src/RemoteDesktopManager.App/RemoteDesktopManager.App.csproj`, `installer/RemoteDesktopManager.iss`

- [ ] **Step 1: 确认空 Git 元数据无法恢复，并检查 GitHub CLI 登录账号**

Run:

```powershell
Get-ChildItem -Force .git
Test-Path .git\HEAD
Test-Path .git\objects
Get-Command git, gh
& gh auth status
& gh api user --jq '.login'
```

Expected: `.git\HEAD` 和 `.git\objects` 均为 `False`；`gh auth status` 显示已登录 GitHub 账号；最后一条命令打印唯一 GitHub 登录名。若 `gh` 未登录，停止并请用户运行 `! gh auth login`。

- [ ] **Step 2: 配置或确认首个提交的 Git 作者身份**

Run:

```powershell
& git config --global user.name
& git config --global user.email
```

Expected: 输出非空的姓名和邮箱。若任一为空，在显示候选设置值后请用户确认，再运行：

```powershell
& git config --global user.name '<已确认的显示名称>'
& git config --global user.email '<已确认的邮箱>'
```

- [ ] **Step 3: 核对版本和发布工具**

Run:

```powershell
Select-String -Path .\src\RemoteDesktopManager.App\RemoteDesktopManager.App.csproj -Pattern '<Version>1.1.8</Version>'
Select-String -Path .\installer\RemoteDesktopManager.iss -Pattern '#define MyAppVersion "1.1.8"'
& .\.dotnet\dotnet.exe --version
Test-Path "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
```

Expected: 两条 `Select-String` 都匹配、SDK 输出 `8.x`、Inno Setup 路径为 `True`。若版本不一致或 Inno Setup 缺失，停止；不创建 GitHub 仓库。

- [ ] **Step 4: 核对待公开内容不含构建缓存与已知密钥模式**

Run:

```powershell
Get-Content .\.gitignore
Get-ChildItem -Force -Name
Get-ChildItem -Recurse -File -Exclude *.dll,*.exe | Select-String -Pattern 'ghp_[A-Za-z0-9_]+|github_pat_[A-Za-z0-9_]+|AKIA[0-9A-Z]{16}|BEGIN (RSA |EC |OPENSSH )?PRIVATE KEY|client[_-]?secret|api[_-]?key' -CaseSensitive:$false
```

Expected: `.gitignore` 包含 `.dotnet/`、`.nuget/`、`.appdata/`、`.tools/`、`**/bin/`、`**/obj/`、`artifacts/` 与 `installer/Output/`；秘密扫描无输出。发现疑似密钥时停止并移除/轮换后再继续。

### Task 2: 准备开源元数据与 CI

**Files:**
- Modify: `.gitignore`
- Create: `LICENSE`
- Create: `.github/workflows/ci.yml`

- [ ] **Step 1: 添加本机 Claude Code 状态的忽略规则**

在 `.gitignore` 末尾追加：

```gitignore
# Local Claude Code settings and worktrees
.claude/
```

保留现有规则不变，以继续排除 `.dotnet/`、`.nuget/`、构建输出和安装器输出。

- [ ] **Step 2: 创建 MIT License**

创建 `LICENSE`，将 `<COPYRIGHT_OWNER>` 替换为 Task 1 Step 1 通过 `gh api user --jq '.login'` 获得的 GitHub 用户名：

```text
MIT License

Copyright (c) 2026 <COPYRIGHT_OWNER>

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

- [ ] **Step 3: 创建 Windows CI 工作流**

创建 `.github/workflows/ci.yml`：

```yaml
name: CI

on:
  push:
    branches: [main]
  pull_request:
    branches: [main]

permissions:
  contents: read

jobs:
  build-and-test:
    runs-on: windows-latest

    steps:
      - name: Checkout
        uses: actions/checkout@v4

      - name: Set up .NET
        uses: actions/setup-dotnet@v4
        with:
          dotnet-version: 8.0.x

      - name: Build and test
        shell: pwsh
        run: .\scripts\build.ps1 -Configuration Debug
```

- [ ] **Step 4: 检查新增文件与 `.gitignore` 内容**

Run:

```powershell
Get-Content .\.gitignore
Get-Content .\LICENSE
Get-Content .\.github\workflows\ci.yml
```

Expected: `.claude/` 已出现；LICENSE 的版权主体不是占位符；工作流只在 `windows-latest` 上执行，并调用 `scripts\build.ps1 -Configuration Debug`。

### Task 3: 初始化新 Git 历史并创建首个提交

**Files:**
- Modify: `.git/`（由 Git 创建的元数据）
- Stage: 所有未被 `.gitignore` 忽略的源码、测试、文档、安装器脚本和开源元数据

- [ ] **Step 1: 删除空的 `.git` 目录并初始化 `main`**

Run:

```powershell
Remove-Item -Recurse -Force .\.git
& git init --initial-branch=main
& git status --short --branch
```

Expected: Git 输出初始化成功，状态首行显示 `## main`，且所有项目文件为未跟踪状态。此命令创建全新的历史，不能也不会恢复旧提交。

- [ ] **Step 2: 检查忽略规则是否排除本机和构建目录**

Run:

```powershell
& git check-ignore -v .dotnet .dotnet-home .nuget .appdata .tools artifacts installer/Output .claude src/RemoteDesktopManager.App/bin src/RemoteDesktopManager.App/obj tests/RemoteDesktopManager.Tests/bin tests/RemoteDesktopManager.Tests/obj
```

Expected: 每个路径输出对应的 `.gitignore` 规则；命令退出码为 `0`。如果有路径没有被忽略，先修正 `.gitignore`，不要暂存。

- [ ] **Step 3: 暂存后审计首次提交的文件清单**

Run:

```powershell
& git add .
& git diff --cached --name-only
& git diff --cached --check
```

Expected: 清单包含 `src/`、`tests/`、`scripts/`、`installer/RemoteDesktopManager.iss`、README、LICENSE、`.github/workflows/ci.yml` 和 `docs/superpowers/`；不包含 `.dotnet/`、`.nuget/`、`.appdata/`、`.tools/`、`.claude/`、`bin/`、`obj/`、`artifacts/`、`installer/Output/`。空白检查无输出，退出码 `0`。

- [ ] **Step 4: 创建首个提交并核对提交内容**

Run:

```powershell
& git commit -m "chore: initialize open source repository"
& git status --short --branch
& git log --oneline --decorate -1
```

Expected: 提交成功；工作树无未跟踪或已修改文件；日志显示唯一的 `main` 初始提交。

### Task 4: 重新构建、测试并生成 v1.1.8 安装程序

**Files:**
- Generate but do not commit: `artifacts/publish/win-x64/**`
- Generate but do not commit: `installer/Output/RDP-Manager-Setup-1.1.8-x64.exe`

- [ ] **Step 1: 执行 Release 构建与完整测试**

Run:

```powershell
.\scripts\build.ps1 -Configuration Release -Publish
```

Expected: `restore`、全部 xUnit 测试和 self-contained win-x64 发布均成功。脚本在 `artifacts\publish\win-x64` 创建 `RemoteDesktopManager.exe`；测试失败时停止，不进行发布。

- [ ] **Step 2: 用新的发布输出编译 Inno Setup 安装程序**

Run:

```powershell
& "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" .\installer\RemoteDesktopManager.iss
Test-Path .\installer\Output\RDP-Manager-Setup-1.1.8-x64.exe
Get-Item .\installer\Output\RDP-Manager-Setup-1.1.8-x64.exe | Select-Object Name, Length, LastWriteTime
```

Expected: ISCC 返回 `0`；`Test-Path` 为 `True`；输出文件名精确为 `RDP-Manager-Setup-1.1.8-x64.exe`，长度大于零，时间戳为本次运行。

- [ ] **Step 3: 确认生成物未污染首个提交**

Run:

```powershell
& git status --short --ignored
& git status --short
```

Expected: 构建/安装器产物仅作为 ignored 文件出现；第二条命令无输出。若出现已跟踪修改，停止并审查后再决定是否修正。

### Task 5: 创建公开 GitHub 仓库并推送首个提交

**Files:**
- Modify: `.git/config`（由 Git/gh 写入远程地址）

- [ ] **Step 1: 检查目标仓库名称尚未被当前账号使用**

Run:

```powershell
$owner = & gh api user --jq '.login'
& gh repo view "$owner/RemoteDesktopManager" 2>$null
if ($LASTEXITCODE -eq 0) { throw "GitHub repository $owner/RemoteDesktopManager already exists; stop for an explicit user decision." }
```

Expected: `gh repo view` 返回非零，脚本不抛出异常。若仓库已存在，停止并让用户决定是连接既有仓库、使用其他名称，还是删除已有仓库；不要覆盖远程。

- [ ] **Step 2: 取得用户对不可逆公开操作的最终确认**

在创建远程仓库前，明确告知用户将要公开的仓库完整地址、会推送的初始提交内容，以及将上传的 Windows 安装程序；询问用户是否确认立即创建公开仓库并推送。收到明确确认前，不运行后续命令。

- [ ] **Step 3: 创建公开仓库、关联 origin，并推送 `main`**

Run:

```powershell
$owner = & gh api user --jq '.login'
& gh repo create "$owner/RemoteDesktopManager" --public --source=. --remote=origin --push --description "Windows RDP connection profile and status manager"
& git remote -v
& git branch --show-current
& git ls-remote --heads origin main
```

Expected: GitHub CLI 创建公开仓库并推送 `main`；`origin` 的 fetch/push URL 都为 `https://github.com/<owner>/RemoteDesktopManager.git`；当前分支为 `main`；远端存在 `refs/heads/main`。

### Task 6: 建立 v1.1.8 tag 与 GitHub Release

**Files:**
- Generate but do not commit: Git tag `v1.1.8`
- Upload: `installer/Output/RDP-Manager-Setup-1.1.8-x64.exe`

- [ ] **Step 1: 创建带注释的版本 tag 并推送**

Run:

```powershell
& git tag -a v1.1.8 -m "v1.1.8"
& git push origin v1.1.8
& git ls-remote --tags origin v1.1.8
```

Expected: 远端输出 `refs/tags/v1.1.8`。若本地已有同名 tag 或远端拒绝，停止；不要强制覆盖 tag。

- [ ] **Step 2: 创建 GitHub Release 并上传经本地构建的安装程序**

Run:

```powershell
& gh release create v1.1.8 .\installer\Output\RDP-Manager-Setup-1.1.8-x64.exe --repo "$owner/RemoteDesktopManager" --title "v1.1.8" --notes "首个开源版本。`RDP-Manager-Setup-1.1.8-x64.exe` 是面向 Windows 10/11 x64 的每用户安装程序。"
```

Expected: 命令输出 Release URL，且上传成功。若资产上传或 Release 创建失败，报告输出；不删除 tag 或仓库。

- [ ] **Step 3: 验证公开仓库、tag、Release 资产与 CI 触发**

Run:

```powershell
& gh repo view "$owner/RemoteDesktopManager" --json name,visibility,url,defaultBranchRef
& gh release view v1.1.8 --repo "$owner/RemoteDesktopManager" --json tagName,url,assets
& gh run list --repo "$owner/RemoteDesktopManager" --limit 1
& git status --short --branch
```

Expected: `visibility` 为 `PUBLIC`，默认分支为 `main`；Release 的 `tagName` 为 `v1.1.8`，`assets` 中有 `RDP-Manager-Setup-1.1.8-x64.exe`；有由 `main` 推送触发的 CI run；本地工作树为干净状态。

- [ ] **Step 4: 记录发布结果**

向用户报告：公开仓库 URL、Release URL、安装程序资产名与大小、首次提交 SHA、本地构建/测试结果、GitHub Actions run URL 和当前 CI 状态。若 CI 尚在运行，明确注明尚未完成，而不是声称成功。
