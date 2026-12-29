# TokenBar

Shows how many tokens Claude Code and Codex have used on this computer, in the Mac menu bar or the Windows tray.

<p>
  <img src="docs/mac.png" width="300" alt="TokenBar on a Mac: tokens used today, limit resets, and shares by model and type">
  <img src="docs/windows.png" width="300" alt="The same window on Windows">
</p>

Click the number to see:

- totals for today, the last 7 days, this month and all time (the one you pick also shows in the bar)
- when the Claude and Codex limits reset
- shares by model and by type (input, output, cache write, cache read)

The pictures use made-up data.

## Install

Download from [Releases](../../releases/latest).

**Mac** (macOS 14 or later): open `TokenBar-mac.dmg` and drag TokenBar to Applications. The app is not notarized by Apple, so the first time macOS blocks it: open System Settings > Privacy & Security and choose Open Anyway. To start it with your Mac, turn on Settings > Open at login.

**Windows** (10 or 11): run `TokenBar-windows.exe`. There is nothing to install. The exe is not signed, so SmartScreen may ask: choose More info > Run anyway. Windows hides new tray icons behind the ^ arrow; drag the number onto the taskbar to keep it in view. Running the exe again opens the window. To start it with your PC, turn on Settings > Start with Windows.

## What it counts

TokenBar reads the logs that Claude Code (`~/.claude/projects`) and Codex (`~/.codex`) already keep. A response is often logged several times, so each one is counted once by its ID. The first run reads everything; after that only new lines.

- **Most of the total is usually cache reads**: earlier conversation sent again with each message. Turn off Settings > Count cache reads to leave them out.
- **Not counted**: chats on claude.ai or ChatGPT, other computers, and Claude Code inside WSL. They leave no logs where TokenBar looks.
- Totals stay even after old logs are deleted.

## Limit resets

| Limit | Where the time comes from |
|---|---|
| Codex | Codex logs the reset time and used share with every response. |
| Claude, 5-hour | Exact once you have hit the limit in the current window. Before that it is marked *Estimated*: five hours after your first message, rounded down to ten minutes. If you also use Claude on the web or another computer, the window may have started earlier, and the estimate can be an hour or two off. |
| Claude, weekly | Worked out from the last weekly reset Claude logged. It appears after you have hit a weekly limit once. |

## Privacy

TokenBar makes no network connections and does not touch your Claude or Codex sign-in. It keeps counts, model names, response IDs and log file paths in one file: `~/Library/Application Support/TokenBar` on a Mac, `%LOCALAPPDATA%\TokenBar` on Windows. It never stores what you wrote.

## Build

```bash
mac/build.sh                              # Mac, needs Xcode
dotnet build windows -c Release -o build  # Windows, needs the .NET SDK
tests/check.sh <path to TokenBar>         # counts made-up logs and compares with known totals
```

Not affiliated with Anthropic or OpenAI. MIT license.
