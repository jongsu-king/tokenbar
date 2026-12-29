<h1 align="center">TokenBar</h1>

<p align="center">
  See how many tokens Claude Code and Codex have used, and when your limits reset,<br>
  in the Mac menu bar or the Windows tray.
</p>

<p align="center">
  <a href="https://github.com/jongsu-king/tokenbar/actions/workflows/build.yml"><img src="https://github.com/jongsu-king/tokenbar/actions/workflows/build.yml/badge.svg?branch=main" alt="Build status"></a>
  <a href="https://github.com/jongsu-king/tokenbar/releases/latest"><img src="https://img.shields.io/github/v/release/jongsu-king/tokenbar" alt="Latest release"></a>
  <a href="LICENSE"><img src="https://img.shields.io/github/license/jongsu-king/tokenbar" alt="MIT license"></a>
</p>

<p align="center">
  <a href="https://github.com/jongsu-king/tokenbar/releases/latest/download/TokenBar-mac.dmg"><b>Download for Mac</b></a>
  &nbsp;·&nbsp;
  <a href="https://github.com/jongsu-king/tokenbar/releases/latest/download/TokenBar-windows.exe"><b>Download for Windows</b></a>
</p>

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/mac-dark.png">
    <img src="docs/mac.png" width="320" alt="TokenBar on a Mac. 44.0M tokens used today, four limit reset times, and bars showing the share of each model and token type.">
  </picture>
  &nbsp;&nbsp;
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/windows-dark.png">
    <img src="docs/windows.png" width="320" alt="The same window on Windows.">
  </picture>
</p>

<p align="center"><sub>Mac on the left, Windows on the right. The pictures use made-up data.</sub></p>

## Contents

- [What it does](#what-it-does)
- [Install on a Mac](#install-on-a-mac)
- [Install on Windows](#install-on-windows)
- [Reading the window](#reading-the-window)
- [Settings](#settings)
- [How tokens are counted](#how-tokens-are-counted)
- [How reset times are found](#how-reset-times-are-found)
- [Privacy](#privacy)
- [Troubleshooting](#troubleshooting)
- [Questions](#questions)
- [Uninstall](#uninstall)
- [Build from source](#build-from-source)
- [How the project is laid out](#how-the-project-is-laid-out)
- [License](#license)

## What it does

- **Shows one number at all times.** The Mac menu bar reads, for example, `44.0M tokens`. The Windows tray icon shows the same number in short form, such as `44` over `M`.
- **Keeps up as you work.** The number changes within a few seconds of each response.
- **Covers four periods.** Today, the last 7 days, this month, and all time.
- **Tells you when limits reset.** The 5-hour and weekly limits of both Claude and Codex, with a countdown.
- **Breaks the total down** by model and by type: input, output, cache write and cache read.
- **Counts each response once.** The logs repeat most responses several times, so simply adding them up gives a total that is far too high.
- **Stays on your computer.** No account, no sign-in, no network connection.
- **Is small.** The Mac download is about 640 KB and the Windows app is a single 70 KB file. Neither needs anything else installed.

## Install on a Mac

You need macOS 14 Sonoma or later. The same download works on Apple silicon and Intel.

1. Download [TokenBar-mac.dmg](https://github.com/jongsu-king/tokenbar/releases/latest/download/TokenBar-mac.dmg) and open it.
2. Drag **TokenBar** onto the **Applications** folder.
3. Open TokenBar from Applications. macOS blocks it the first time, because the app is not notarized by Apple.
4. Open **System Settings > Privacy & Security**, scroll down to the message about TokenBar, and choose **Open Anyway**. You only do this once.
5. The number appears in the menu bar at the top of the screen. While the first count is running it may read `Counting tokens`.

To start TokenBar with your Mac, click the number and turn on **Settings > Open at login**.

## Install on Windows

You need Windows 11, or Windows 10 version 1903 or later.

1. Download [TokenBar-windows.exe](https://github.com/jongsu-king/tokenbar/releases/latest/download/TokenBar-windows.exe).
2. Move it to a folder where it can stay, such as `Documents`. There is no installer: this file is the whole app.
3. Run it. The file is not signed, so SmartScreen may show a warning. Choose **More info > Run anyway**.
4. The TokenBar window opens at the bottom right, and the number appears in the tray.
5. Windows hides new tray icons behind the **^** arrow. Drag the number from there onto the taskbar to keep it in view.

To start TokenBar with your PC, turn on **Settings > Start with Windows**. If you move the file later, turn this on again, because Windows remembers the old location.

### Check the download

Each release includes `SHA256SUMS.txt`. Compare it with the file you downloaded:

```bash
shasum -a 256 TokenBar-mac.dmg
```

```powershell
Get-FileHash TokenBar-windows.exe
```

## Reading the window

Click the number to open the window. Click anywhere else to close it.

| Part | What it shows |
|---|---|
| **Large number** | Tokens used in the chosen period, with the exact count below it. |
| **Today, 7 days, Month, All time** | The total for each period. Click one to choose it. The menu bar or tray then shows that period too. |
| **Limit resets** | When each limit resets and how long that is from now. Codex rows also show how much of the limit is used. |
| **By model** | The four models with the most tokens, and the rest added together. |
| **By type** | Input, output, cache write and cache read. |
| **Updated** | When TokenBar last read the logs. |

Hold the pointer over a row for the exact count or a short explanation.

**Periods** follow your computer's clock and time zone. *Today* starts at midnight. *7 days* is today and the six days before it. *Month* starts on the 1st. *All time* goes back to the oldest log TokenBar has read.

**Large numbers** are shortened: `K` is a thousand, `M` a million and `B` a billion.

## Settings

Open them from **Settings** at the bottom of the window. On Windows you can also right-click the tray icon.

| Setting | Default | What it does |
|---|---|---|
| **Menu bar number** (Mac) | Short | Shows `44.0M` or the full `44,027,500` in the menu bar. |
| **Count cache reads** | On | Includes cache reads in every total. See [why the number is so large](#why-is-the-number-so-large). |
| **Count Codex** | On | Includes Codex in the totals and the reset times. |
| **Open at login** (Mac), **Start with Windows** | Off | Starts TokenBar when you sign in to your computer. |
| **Quit TokenBar** | | Closes the app. Tokens you use while it is closed are counted the next time it opens. |

## How tokens are counted

Claude Code and Codex both write a log of every conversation to your disk. TokenBar reads the token counts in those logs.

| App | Folder on a Mac | Folder on Windows |
|---|---|---|
| Claude Code | `~/.claude/projects` | `%USERPROFILE%\.claude\projects` |
| Codex | `~/.codex/sessions`<br>`~/.codex/archived_sessions` | `%USERPROFILE%\.codex\sessions`<br>`%USERPROFILE%\.codex\archived_sessions` |

This includes Claude Code and Codex in a terminal, in an editor or in the desktop apps, as long as they write to these folders. Subagents are included.

### The four types

| Type | Meaning | Claude Code field | Codex field |
|---|---|---|---|
| **Input** | New text sent to the model | `input_tokens` | `input_tokens` minus the cached part |
| **Output** | Text the model wrote, including its thinking | `output_tokens` | `output_tokens` |
| **Cache write** | Conversation saved to the cache for next time | `cache_creation_input_tokens` | `cache_write_input_tokens` |
| **Cache read** | Earlier conversation read back from the cache | `cache_read_input_tokens` | `cached_input_tokens` |

The types do not overlap, so the total is the four added together. Codex reports cached tokens as part of its input, so TokenBar subtracts them first.

### Why each response is counted once

Claude Code writes one response as several log lines, and every line repeats the token count of the whole response. Resuming a conversation can also copy old lines into a new file. TokenBar uses the ID of each response (`message.id` for Claude Code, `response_id` for Codex) to count it only once. If a response appears first unfinished and later complete, the complete count is kept.

Error messages that Claude Code writes into the log itself are skipped.

### Speed

The first run reads every log. As a guide, 7 GB took about 12 seconds on an Apple silicon Mac. It starts with the newest files, so today's number appears first. After that TokenBar remembers its place in every file and reads only what is new, which takes about a tenth of a second.

TokenBar checks for changes when a log is written, at most every three seconds, and once a minute besides.

## How reset times are found

| Limit | Marked | Where the time comes from |
|---|---|---|
| **Codex** 5-hour and weekly | *12% used* | Codex logs the exact reset time and the share used with every response. TokenBar shows the latest. |
| **Claude 5-hour**, after you hit the limit | | Claude Code logs the exact reset time when a limit stops you. TokenBar shows that time. |
| **Claude 5-hour**, before that | *Estimated* | Five hours after the first response in the window, with the start rounded down to ten minutes. |
| **Claude weekly** | *Estimated* | The weekly reset falls on the same day and time every week, so TokenBar adds seven days at a time to the last one Claude Code logged. |

**Available now** means no window is open. A new one starts with your next message.

### How good is the Claude estimate?

Compared with 23 reset times that Claude Code had logged, the 5-hour estimate was exact for 15. For 2 more, the limit was hit by the very first message of a new window, before there was anything to estimate from. The other 6 were off by 50 to 130 minutes.

The likely reason is use that leaves no log on your computer. Claude on the web, on your phone and on other computers shares the same limit, so a window can start before TokenBar sees anything. If you only use Claude Code on one computer, expect the estimate to be closer.

Two more things to know:

- The Claude weekly row appears only after you have hit a weekly limit at least once. Until then there is no logged time to work from.
- TokenBar cannot show how much of a Claude limit you have used, because Claude Code does not log it. Run `/usage` in Claude Code to see it.

## Privacy

- **No network.** TokenBar makes no connections: no analytics, no update check, no crash reports.
- **No sign-in.** It does not read or use your Claude or Codex login.
- **Read only.** It never changes the logs.
- **Your words are not kept.** To find the token counts it reads through the log lines, but it stores only the items below.

What it stores, in a single SQLite file named `usage.sqlite`:

| Stored | Example |
|---|---|
| Response ID, time, app and model | `msg_01…`, `2026-12-15 09:03`, `claude`, `claude-opus-5-6` |
| The four token counts | `1200`, `21000`, `310000`, `5200000` |
| Limit reset times and the Codex share used | `2026-12-15 15:36`, `15` |
| Log file paths and how far each has been read | `~/.claude/projects/…/….jsonl` |

Log file paths contain the names of your project folders, so treat the file as private if those names are.

Where it is kept:

| | Location |
|---|---|
| Counts on a Mac | `~/Library/Application Support/TokenBar` |
| Counts on Windows | `%LOCALAPPDATA%\TokenBar` |
| Settings on a Mac | `~/Library/Preferences/local.tokenbar.plist` |
| Settings on Windows | `HKEY_CURRENT_USER\Software\TokenBar` |

## Troubleshooting

**The number is not in the Mac menu bar.** On a MacBook with a notch, macOS hides items that do not fit. Quit another menu bar app, or open TokenBar again from Applications to show its window.

**The number is not in the Windows tray.** Look behind the **^** arrow and drag it out. Running `TokenBar-windows.exe` again opens the window.

**It shows 0.** Check that the folders under [How tokens are counted](#how-tokens-are-counted) exist and contain `.jsonl` files. If you moved them with `CLAUDE_CONFIG_DIR` or `CODEX_HOME`, TokenBar does not find them yet.

**The total is lower than I expected.** Claude Code deletes old logs after a while, so *All time* starts at the oldest log that was still there when you first ran TokenBar. Counts taken after that are kept, even when the logs are deleted.

**The numbers differ from another tool.** Check that both count cache reads, count each response once, and use the same time zone for the start of the day.

**A reset time is wrong.** If it says *Estimated*, see [how good the estimate is](#how-good-is-the-claude-estimate). If it does not, please [open an issue](https://github.com/jongsu-king/tokenbar/issues).

**Start over.** Quit TokenBar, delete the counts folder listed under [Privacy](#privacy), and open it again. It reads all logs from the beginning. Counts from logs that have since been deleted are lost.

## Questions

### Why is the number so large?

Mostly because of cache reads. With every message, the whole conversation so far is sent to the model again, and most of it comes from the cache. In a long conversation this easily makes up more than 90% of the total. To see only new tokens, turn off **Settings > Count cache reads**.

### Does it count chats on claude.ai or ChatGPT?

No. Those conversations are not logged on your computer. The same goes for other computers and phones.

### Does it work with WSL?

Not yet. Claude Code or Codex running inside WSL keeps its logs in the Linux file system, where TokenBar does not look.

### Does it show what my usage costs?

No, only tokens and reset times.

### Does using TokenBar use up tokens?

No. It only reads files.

### Is there a Linux version?

No.

## Uninstall

**Mac**

1. Click the number, turn off **Settings > Open at login**, then choose **Quit TokenBar**.
2. Move TokenBar from Applications to the Trash.
3. To remove its data as well:

```bash
rm -r ~/Library/Application\ Support/TokenBar
defaults delete local.tokenbar
```

**Windows**

1. Right-click the tray icon, turn off **Start with Windows**, then choose **Quit TokenBar**.
2. Delete `TokenBar-windows.exe`.
3. To remove its data as well, run this in PowerShell:

```powershell
Remove-Item -Recurse "$env:LOCALAPPDATA\TokenBar"
Remove-Item "HKCU:\Software\TokenBar"
```

Neither touches your Claude Code or Codex logs.

## Build from source

```bash
git clone https://github.com/jongsu-king/tokenbar.git
cd tokenbar
```

**Mac.** You need Xcode or its command line tools. This makes `mac/build/TokenBar.app` for Apple silicon and Intel:

```bash
mac/build.sh
```

**Windows.** You need the .NET SDK. This makes `build\TokenBar.exe`:

```powershell
dotnet build windows -c Release -o build
```

### Test

`tests/home` holds made-up logs with the difficult cases built in: repeated lines, copied files, unfinished responses, error messages, and older Codex logs that leave out the model. `tests/expected.txt` holds the right totals, added up separately by `tests/make_fixture.py`. Both apps must match it exactly, twice in a row, so that nothing is counted again on the second run.

```bash
tests/check.sh mac/build/TokenBar.app/Contents/MacOS/TokenBar
```

On Windows, run the same script from Git Bash with `build/TokenBar.exe`.

GitHub Actions builds and tests both apps on every push. On Windows it also starts the real app, adds a log line while it runs, starts it a second time, and turns **Start with Windows** on and off.

### Command line

These options are for testing and setup. The app does not open its window or menu bar item when you use them.

| Option | What it does |
|---|---|
| `--dump <file>` | Counts the logs into the given SQLite file and prints the totals and reset times. |
| `--render <file.png>` | Draws the window to a picture. Add `--dark` for dark mode. |
| `--home <folder>` | With the two above: looks for `.claude` and `.codex` in this folder instead of your home folder. |
| `--now <unix time>` | With the two above: pretends it is this time. |
| `--open-at-login on\|off\|status` | Mac: changes or shows the setting. |
| `--start-with-windows on\|off\|status` | Windows: changes or shows the setting. |
| `--render-icon <file.png>` | Windows: draws the tray icon at several sizes. |

`--dump` prints one line per period, app and model, with input, output, cache write and cache read, and then one line per limit:

```text
today claude claude-opus-5-6 2900 107000 1010000 33400000
today codex gpt-6.3-astra 69000 14300 0 4600000
limit claude 5-hour 1797343200 - estimated
limit codex 5-hour 1797348960 15 reported
```

### Release

Change the version in `mac/build.sh`, `windows/TokenBar.csproj` and `windows/app.manifest`, then push a tag:

```bash
git tag v1.2.0
git push origin v1.2.0
```

GitHub Actions tests both apps and publishes the downloads with their checksums.

## How the project is laid out

```text
mac/
  Sources/UsageStore.swift    reads the logs, counts tokens, works out reset times
  Sources/UsageModel.swift    settings, watching the log folders, number formats
  Sources/PopoverView.swift   the window
  Sources/main.swift          the menu bar item and command line
  build.sh, icon.swift        builds the app and draws its icon
windows/
  UsageStore.cs               the same counting as UsageStore.swift
  Sqlite.cs                   talks to the SQLite that comes with Windows
  State.cs, Format.cs         settings and number formats
  Panel.cs                    the window
  Program.cs                  the tray icon and command line
tests/                        made-up logs, expected totals and the check script
docs/                         pictures for this page
```

The Mac app is written in Swift with AppKit and SwiftUI. The Windows app is written in C# with WPF and Windows Forms on .NET Framework 4.8, which comes with Windows. Neither uses third-party libraries.

The counting code exists twice, once per language. If you change one, change the other the same way. The shared test catches differences.

Bug reports and pull requests are welcome. If a count looks wrong, please describe the case or send a made-up log line that shows it. Do not post your real logs: they contain your conversations.

## License

[MIT](LICENSE). TokenBar is an independent project and is not affiliated with Anthropic or OpenAI.
