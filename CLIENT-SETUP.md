# Codex Pulse 客户端环境与迁移 / Client setup

## 只使用悬浮窗 / Run the panel

Windows x64 + .NET Framework 4.8. Extract the ZIP to a writable folder and run CodexPulse.exe. Git, GitHub CLI and API keys are not required. Do not copy account credentials or session files.

1. 在目标 Windows x64 电脑安装并登录 Codex，发送一条测试问题。确认当前用户目录下已有 `%USERPROFILE%\.codex\sessions`。程序按此默认位置读取，不支持自定义会话根目录。
2. 将 `CodexPulse-portable.zip` 解压到 **空的** `%USERPROFILE%\.codex\CodexPulse` 或其他独立可写目录。请勿覆盖整个 `.codex`。程序依赖系统 .NET Framework 4.8，无需 Node.js、Python、Git 或 GitHub 账号。
3. 双击 `CodexPulse.exe` 单独启动，或用 `CodexWithPulse.exe` 同时打开 Microsoft Store 版 Codex。后者依赖应用标识 `OpenAI.Codex_2p2nqsd0c76g0!App`，不匹配时分别启动。不会修改系统自启动项。
4. 观察标题和轮次。窗口标题无法唯一匹配时，可手动选择会话。没有本地额度记录时显示横线。程序本身不向外发送统计数据。
5. 新机器建议重新选会话和置顶状态。退出后重命名程序旁的 `window.ini` 即可重置窗口。它可能包含选中的本地会话 ID 和旧显示器坐标。

## 一起打包哪些文件 / What to transfer

- 只使用：带走发行版 ZIP 即可，其中含两个 EXE、双语说明、本文、许可证及图标声明。ZIP 不含聊天、源码、GitHub CLI 或任何登录凭据。
- 继续开发：另行克隆项目或复制源码归档。GitHub CLI 仅发布时需要，建议在目标机从官方发行页单独获取。
- 不打包整个 `.codex`、`auth.json`、`sessions`、`session_index.jsonl`、`window.ini`、日志、测试输出、旧版本备份、SSH 私钥、Git 凭据或 GitHub CLI 的账号配置。目标机器独立登录。
- 可用 `Get-FileHash .\CodexPulse-portable.zip -Algorithm SHA256` 核对发行页提供的摘要。

## 维护者环境 / Maintainer setup

下列为推荐布局；这些路径不是运行时必需配置。选用其他盘符时同步调整命令。

| 用途 | 推荐目录 |
| --- | --- |
| 本地程序与本文 | `%USERPROFILE%\.codex\CodexPulse\` |
| GitHub CLI，Windows x64 | `D:\software\GitHub CLI\gh.exe` |
| 独立源码仓库 | `D:\workbench\codex-pulse\` |
| 编译、自测和打包输出 | 仓库内 `dist\` |

安装 Git for Windows；从 [GitHub CLI 官方发行页](https://github.com/cli/cli/releases/latest) 获取 Windows amd64 ZIP，将其中的 gh.exe 放到上表目录。把该目录加入用户 PATH 后重新打开终端，或者使用绝对路径。不要把原机的登录文件带到新电脑。以下命令在 PowerShell 中执行：

```powershell
git --version
$gh = 'D:\software\GitHub CLI\gh.exe'
& $gh --version
& $gh auth login --hostname github.com --git-protocol https --web
& $gh api user --jq .login
git clone https://github.com/BugsBunnyff/codex-pulse.git D:\workbench\codex-pulse
Set-Location D:\workbench\codex-pulse
.\Build.ps1
$check = Start-Process .\dist\CodexPulse.exe -ArgumentList '--check' -WindowStyle Hidden -PassThru -Wait
$check.ExitCode
$stress = Start-Process .\dist\CodexPulse.exe -ArgumentList '--stress' -WindowStyle Hidden -PassThru -Wait
$stress.ExitCode
```

公共仓库只读克隆无需登录。授权时确认浏览器账号，若已有 Git Credential Manager，可保留原有 Git 凭据管理方式。网络需能访问 github.com 与 api.github.com；如需代理，使用目标机自己的网络设置，不硬编码原机代理地址。

退出码 0 表示通过。测试使用合成会话，详情见 dist 下 check.txt、stress.txt；出错查看 startup.log。运行版和源码版共享单实例限制，切换程序前先退出另一份。
