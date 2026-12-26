# QuotaPulse: Codex usage monitor for Windows 11

QuotaPulse is a free, open-source Windows 11 taskbar widget that shows how much of your **5-hour and weekly Codex limits** you have left. Click the widget to compare usage graphs, check reset times and see credits and banked resets when your account reports them.

[Website and interactive preview](https://cmontianofiberhome-tech.github.io/QuotaPulse/) | [Download for Windows x64](https://github.com/cmontianofiberhome-tech/QuotaPulse/releases/latest/download/QuotaPulse.exe) | [Setup and checksum](#download-for-windows-11-x64)

**Independent community project.** Not affiliated with, sponsored by, or endorsed by OpenAI. QuotaPulse uses the [documented Codex App Server](https://learn.chatgpt.com/docs/app-server#6-rate-limits-chatgpt). It does not scrape a webpage or bundle the CLI.

## Screenshots

Both screenshots use fictional data. The taskbar shows what's **remaining**. Click the widget to see the dashboard, including the history graph and how much you've **used**.

<p align="center">
  <a href="docs/images/taskbar.png"><img src="docs/images/taskbar.png" width="224" alt="QuotaPulse taskbar widget showing 68% remaining for five hours and 84% for the week"></a>
</p>

<p align="center">
  <a href="docs/images/dashboard.png"><img src="docs/images/dashboard.png" width="400" alt="QuotaPulse dashboard with a five-hour graph, weekly and five-hour usage bars, reset times, credits and banked resets"></a>
</p>

## New in v1.1.0

The dashboard puts the remaining percentages and history chart together. Mint tracks the **5-hour** window and blue tracks **weekly**. The bars under **Usage limits** show the percentage **used**, with each reset time alongside. The taskbar still shows **remaining** quota, with amber and red warnings in automatic color mode.

The taller stacked widget has right-aligned percentages and clearer progress bars. The dashboard includes a full-width range selector, direct links to reset history and preferences, and a prominent Refresh button.

## What it does

- Displays both windows when available, or the weekly window on its own.
- Tracks up to seven days of readings. Choose 5h, 24h or 7d and toggle the weekly and 5-hour lines independently.
- Shows a cached reading as stale when a refresh fails. Missing balances are not presented as zero.
- Offers weekly reset notifications, optional sound and a history of the last 100 detected resets.
- Supports Minimal, Circular and Bar styles, threshold or accent colors, panel transparency, and keyboard navigation.

## Download for Windows 11 x64

1. Install the [official Codex CLI](https://developers.openai.com/codex/cli/) if you don't already have it.
2. Download [QuotaPulse.exe](https://github.com/cmontianofiberhome-tech/QuotaPulse/releases/latest/download/QuotaPulse.exe) and keep it in a folder of your choice. No setup wizard or administrator access is required.
3. Open the EXE and right-click its notification-area icon to **Sign in with ChatGPT**. Complete sign-in in your browser.

The portable EXE is unsigned. Windows may display a warning. To verify the download, run `Get-FileHash .\QuotaPulse.exe -Algorithm SHA256` in the download folder and compare it with the checksum on the [release page](https://github.com/cmontianofiberhome-tech/QuotaPulse/releases/latest). If in doubt, build from source instead.

**Updating from v1.0.0?** Quit QuotaPulse from the notification area, replace the old EXE in the same folder and open it again. The data folder is unchanged. You do not need to copy, delete or share your sign-in profile.

## Build and run

Target: Windows 11 x64, Windows PowerShell 5.1 and .NET Framework 4.8. The build uses the in-box 64-bit C# compiler. Install the [official Codex CLI](https://developers.openai.com/codex/cli/) separately and use a ChatGPT account that supports Codex.

Run from the project root in PowerShell:

```powershell
.\build.ps1
.\bin\QuotaPulse.exe
```

If automatic CLI discovery fails, supply the absolute path of a trusted local installation:

```powershell
.\bin\QuotaPulse.exe --codex "C:\path\to\codex.exe"
```

1. Click the taskbar indicator or notification-area icon. If needed, open the overflow menu.
2. Choose **Sign in with ChatGPT** from the right-click menu and complete sign-in in your browser. The app uses a separate local CLI profile.
3. Use **Refresh** for an immediate reading. **Preferences** changes the polling interval (1-1440 minutes, default 30) and notification settings.
4. Click the checked **Weekly** or **5-hour** label to hide that line. The last selected line stays visible unless you switch to the other one. The time range and line selection are saved independently.

Closing the dashboard leaves the widget running. Choose **Quit** to stop it. No installer or automatic startup task is created. To start at sign-in, optionally add a shortcut to the built executable in your own Windows Startup folder.

## Data and privacy

QuotaPulse runs the Codex App Server locally over standard input/output. The CLI handles account authentication and communicates with OpenAI. QuotaPulse requests account status and rate limits, not chat messages or model generations. The app does not redeem resets or buy credits. Opening analytics is an optional browser action.

Do not share the contents of `%LOCALAPPDATA%\QuotaPulse`. This directory includes **sensitive sign-in data**, local settings, cached readings, history and diagnostic logs. See [Privacy and security](SECURITY.md).

## Limitations

- The primary Windows taskbar is the target. Explorer changes can affect the embedded indicator; use the tray icon as a fallback.
- The dashboard requires a weekly bucket. Short-window data, credits and reset counts depend on what the account reports. A missing short window is not inferred from the plan name.
- History starts with successful observations, not the start of your subscription. Gaps and polling intervals limit which resets can be detected. Nothing is backfilled from an account's past activity.
- The portable binary requires .NET Framework 4.8 and a separate Codex installation. The CLI is not included.

## Development

```powershell
.\tests\run.ps1
```

The offline checks compile a separate candidate build, exercise parsing and storage, and render Windows Forms using synthetic fixtures. They need a Windows desktop environment, not an account or a running CLI. Generated files in `candidate\` and `bin\` are not part of the repository. See [Contributing](CONTRIBUTING.md).

## License

[MIT](LICENSE) for this project's code. The separately installed CLI and online service are not distributed under this project's license.
