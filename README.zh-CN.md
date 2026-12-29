# Codex Pulse

[English](README.md) | [下载 Windows x64 便携版](https://github.com/BugsBunnyff/codex-pulse/releases/latest) | [客户端环境与迁移](CLIENT-SETUP.md)

独立的 Windows 悬浮窗。显示 Codex 当前会话的上下文、每周额度、Token 构成和会话健康度。只在本机读取数据，不会改动会话，也不会自动重启会话。本项目与 OpenAI 无隶属关系。

![标准模式](assets/standard.png)

![精简模式](assets/compact.png)

![详情与悬浮工具栏](assets/detail.png)

截图使用合成数据，仓库中可查看原图。便携包只含程序和说明文件。

## 使用

- 解压到可写目录。单独运行 `CodexPulse.exe`，或双击 `CodexWithPulse.exe` 同时启动 Microsoft Store 版 Codex 和悬浮窗。
- 拖动面板移动，点击数字区切换详情。悬浮显示工具栏。详情中的图钉切换置顶，对话图标选择会话，右下角刷新、退出。其他模式可用设置或右键菜单。
- 默认每 1.5 秒尝试匹配 Codex 当前文档标题，重名或匹配失败则回退到最近提问。手动锁定优先。窗口设置保存在程序旁的 `window.ini`。
- 使用当前用户 `.codex` 中的本地记录，显示可能滞后。上下文和周额度均按「已用（剩余）」表示；周额度按账号最近的七天窗口计算，不是按会话计算。缺失或过期显示横线。
- 提问轮次统计用户发起的轮次，包括排队问题，不包含目标自动续跑和子代理。Token 累计包含缓存输入，不是计费金额；缓存命中率按缓存输入 Token 占全部输入的比例计算。

## 健康度

心形图标是交接提醒，不代表模型能力评分。四项取最高等级；均未触发时为 Healthy。阈值包含边界值。

| 指标 | Fair | Degraded | Restart recommended |
| --- | ---: | ---: | ---: |
| 压缩后占用率 | 8% | 12% | 15% |
| 用户提问轮次 | 100 | 180 | 251 |
| 累计压缩次数 | 8 | 15 | 21 |
| 最近 20 轮内的压缩次数 | 2 | 3 | 5 |

满 20 轮后才按频率评级。压缩后占用率取压缩后第一条发生变化的用量除以当时窗口大小，不等于压缩降幅。新数据到达前可能显示上一次结果或等待中。悬浮可查看判定依据。

## 开发

Windows x64，.NET Framework 4.8。PowerShell 在仓库根目录运行 `.\Build.ps1`，输出在 `dist`。合成数据自测、压力测试及目录配置见[环境说明](CLIENT-SETUP.md)。

[MIT 许可证](LICENSE) | [Lucide 图标许可](THIRD-PARTY-NOTICES.md)
