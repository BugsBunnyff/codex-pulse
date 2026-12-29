# Codex Pulse

[简体中文](README.zh-CN.md) | [Download for Windows x64](https://github.com/BugsBunnyff/codex-pulse/releases/latest) | [Setup and migration](CLIENT-SETUP.md)

A small, independent Windows panel for Codex. Watch context usage and weekly limits without leaving your editor, and see when a long chat might benefit from a handoff. The panel works locally and does not restart or modify your chats.

![Standard view](assets/standard.png)

![Compact view](assets/compact.png)

![Detailed view with hover toolbar](assets/detail.png)

Screenshots use synthetic data. The portable ZIP contains the programs and documentation; screenshots are in the repository.

## Quick start

Windows x64, .NET Framework 4.8. Run CodexWithPulse.exe to open the Microsoft Store Codex app and the panel together. Run CodexPulse.exe to open the panel alone. Launching Codex using its original icon does not launch the panel. No network access or API key is needed.

To use the panel on another PC, extract CodexPulse-portable.zip to a writable folder. The package contains both programs and this guide. It reads local sessions on that PC and does not transfer chat history, preferences or credentials. If the Codex app ID differs, start the panel separately.

## Controls

- Drag to move. Click the panel or chevron to toggle details. Hover to reveal the toolbar on the right. Controls are vertical in standard and detail views, horizontal in compact mode. In details, click the pin to toggle Always on top (filled means on). Click the conversation icon to switch sessions or return to automatic selection. In other modes, use Settings.
- Compact mode shows three numeric metrics. Standard mode adds the model, reasoning effort, activity and compaction count. Hover over an icon for its label.
- Details show the session title, compaction statistics, token breakdown and input cache hit rate. Hover for token counts, cached input or the local quota reset time.
- Right-click to select a session or return to automatic selection. In details, Refresh and Exit are at the bottom of the toolbar. In other modes, they are in Settings. The panel saves position, compact mode, pin and selection in window.ini. To reset, close the panel and remove that file.
- Automatic selection checks the Codex document title every 1.5 seconds. If it cannot uniquely match a local session, the latest user turn determines the selection. A manual selection takes precedence.

## Metrics

Values come from the current user's .codex/sessions and session_index.jsonl. The panel reads the latest saved events, not live internal client state. Missing or expired data is shown as a dash.

- Context used (remaining): estimated from the latest context token count divided by the model context window. Parentheses show the remaining percentage.
- User turns: user-initiated and queued turns, excluding automatic goal continuations and subagents. Additional messages and tool calls within a turn do not count separately. The most recent 512 turn IDs are checked for duplicates.
- Weekly limit (remaining): the latest account-wide seven-day window (10,080 minutes). The first percentage is used, the second is remaining.
- Compactions: number of compacted events. Last context reduction compares the last usage before compaction with the first changed usage afterwards. New input or a model switch may affect the estimate.
- Total tokens: cumulative session usage, not current context size or cost. Blue represents input (including cached input), orange represents output. Percentages use input plus output. Very small nonzero segments occupy at least three logical pixels for visibility. Input cache hit rate is cached input divided by total input, not the share of requests with a cache hit.
- Activity reflects start, completion and abort events. After ten minutes without data an active session shows Unknown.

## Session health

The heart icon is a local handoff reminder, not a model performance score. Its color and label show the highest level reached by any signal. Nothing restarts automatically. Hover over the heart for all four readings. Details show the signals responsible for the current level.

| Signal | Fair | Degraded | Restart recommended |
| --- | ---: | ---: | ---: |
| Context used immediately after the latest compaction | 8% | 12% | 15% |
| User turns | 100 | 180 | 251 |
| Compactions | 8 | 15 | 21 |
| Compactions in the last 20 user turns | 2 | 3 | 5 |

Thresholds are inclusive. Below all thresholds the label is Healthy. Frequency is not rated before 20 turns. Compactions during a turn count individually. The rolling count only advances on a new user turn.

Post-compaction usage is the first changed token count after a compaction divided by the context window at that point. It is an estimate, not the reduction percentage. Until the next sample arrives the previous reading is marked as previous, or Pending if none exists. Missing readings do not trigger a warning. Starting a new chat is a suggestion, not an automatic action.

## Maintenance

The panel reads appended data incrementally and checks the directory every 30 seconds, or every 3 seconds without file notifications. It keeps counters and bounded turn history rather than chat content. Refreshes do not overlap.

Build on Windows x64 with .NET Framework 4.8. No package restore is required. From the repository root in PowerShell:

```powershell
.\Build.ps1
Start-Process .\dist\CodexPulse.exe -ArgumentList '--check' -Wait -PassThru
Start-Process .\dist\CodexPulse.exe -ArgumentList '--stress' -Wait -PassThru
```

Both tests use synthetic data, including for screenshots. Check the exit code and see `dist/check.txt`, `dist/stress.txt` or `dist/startup.log` for diagnostics. The stress test adds 100,000 synthetic records and 5,000 redraws. The normal app writes no screenshots.

## License

MIT. See [LICENSE](LICENSE) and [Lucide notices](THIRD-PARTY-NOTICES.md). This project is not affiliated with or endorsed by OpenAI.

Design references: [CodexBar](https://github.com/steipete/CodexBar) and [Claude HUD](https://github.com/jarrodwatts/claude-hud).
