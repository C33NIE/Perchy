<p align="center"><img src="Assets/logo.png" width="96" alt="Perchy logo"></p>

# Perchy

A calm to-do board that lives on your desktop and stays on top of every app: **To do → Doing → Done**, always in view. Managers can send tasks straight onto their team's boards. Free for Windows and Mac.

<p align="center"><img src="docs/screenshots/board.png" width="720" alt="The Perchy board: To do, Doing and Done columns"></p>

## Download

Get the latest version from the [Releases page](https://github.com/C33NIE/Perchy/releases/latest).

**Windows 10 / 11**
- **Perchy-Setup-x.y.z.exe** — recommended. Installs just for you (no admin needed), adds a Start menu shortcut, and can open it when Windows starts.
- **Perchy-x.y.z-portable.zip** — no install: unzip and run `Perchy.exe`.

If Windows shows "Windows protected your PC", click **More info → Run anyway** (the app isn't code-signed yet).

**Mac (macOS 12 or later)**
- **Perchy-x.y.z-mac-apple-silicon.dmg** for Macs with an M1/M2/M3/M4 chip, or **…-mac-intel.dmg** for older Intel Macs (Apple menu → About This Mac tells you which).
- Open the .dmg and drag **Perchy** into **Applications**.
- The first time only: open Perchy, click **Done** on the "Perchy Not Opened" message, then go to **System Settings → Privacy & Security**, scroll down and click **Open Anyway**. (Apple shows this for apps that aren't from the App Store or notarized yet.)
- Perchy lives in the menu bar (the ✓ icon at the top of the screen) — click it to show or hide the board.

Your tasks are kept when you update or uninstall. Windows and Mac people can be in the same team.

## Features

- **A simple board** — three columns: To do, Doing and Done. Drag a card across, or use its → button. Make the window narrow and it shows one column at a time.
- **Always on top** — pin it over other apps, or unpin it to sit behind them. It remembers where you put it.
- **Add in one line** — type, press Enter. While typing, one-click chips let you set **Today / Tomorrow**, **Important**, or (for managers) **For: someone**. **More…** adds a time or notes.
- **Click any task to open it** and change the date, time or notes. Tick the circle when it's done.
- Overdue tasks turn red and today's turn amber, and you get a reminder when a timed task is due.
- Drag cards to reorder them; deleting has an Undo.
- **Easy on the eyes** — 8 calm themes (Midnight, Daylight, Ocean, Sunset, Forest, Lavender, Mocha, Mint), plus adjustable transparency.
- **Tray / menu-bar icon** — closing hides it there. On Windows press **Ctrl + Alt + N** from any app to add a task; on Mac press **⌘N** in Perchy.

## Teams: managers assigning work

The first time you open the app it asks **How will you use it?** — *Just for me*, *My team uses it*, or *I manage a team*.

**Managers**
1. Choose *I manage a team* (or **Settings → Start a new team**) and type a team name. The team folder is created in your OneDrive, Google Drive or Dropbox automatically (you pick a folder if there's no OneDrive/Google Drive/Dropbox).
2. In the team panel, click **Show folder** → right-click it → **Share** with your people.
3. Click **Copy invite** and paste it into an email or chat. It contains an 8-character code like `K7Q2-9XMA`.

**Team members**
1. Make sure the shared folder syncs to your computer (OneDrive: open the link → *Add shortcut to My files*).
2. Choose *My team uses it* (or **Settings → Join your team**) and type the invite code — or just click **Join** if the team is listed.

Perchy only uses that shared folder to pass tasks around, so there are no accounts, no server and nothing to pay for. Then a manager types a task, picks **For: Ali**, and presses Enter. It shows up on Ali's board marked **NEW**, with a notification. When Ali drags it to **Doing**, the manager sees **Working on it**; when Ali finishes it, it moves to **Done** on the manager's **Sent to team** board. People can decline a task, and managers can edit or cancel it.

<p align="center"><img src="docs/screenshots/assigned-task.png" width="400" alt="A manager's Sent to team board"> <img src="docs/screenshots/team.png" width="400" alt="Team panel with invite code"></p>
<p align="center"><img src="docs/screenshots/themes.png" width="400" alt="Daylight theme"> <img src="docs/screenshots/settings.png" width="400" alt="Settings"></p>

## Building

Perchy is one app for Windows and Mac: `Perchy.Desktop/` ([Avalonia](https://avaloniaui.net), .NET 8). `dotnet run --project Perchy.Desktop` runs it. On a Mac, `tools/build-mac.sh 2.2.0 arm64` makes `Perchy.app` and a .dmg in `dist/`. The task and team code lives in `Models/` and `Services/`.

(The older Windows-only version, `DesktopDisplayBoard.csproj` on .NET Framework 4.8, is kept for reference and is no longer shipped. Both read the same data and team folders.)

**Test**: `dotnet run --project Perchy.Tests -- <folder>` runs a manager-and-employee team test and saves screenshots.
**Promo video**: `dotnet run --project Perchy.Tests -- <folder> --video`, then `python tools/make-video.py <folder> perchy.mp4` (needs Pillow and ffmpeg).

To make a Windows release locally (needs the .NET 8 SDK and [Inno Setup 6](https://jrsoftware.org/isinfo.php)):

```
powershell -ExecutionPolicy Bypass -File tools\build-release.ps1 -Version 2.1.0
```

### Publishing a release

Push a version tag and GitHub Actions builds the Windows installer, the portable zip and both Mac disk images (testing on a Mac along the way), then creates a **draft** release:

```
git tag v2.2.0
git push origin v2.2.0
```

Check the draft on the Releases page, then click **Publish release**.

Your data is stored in `%LOCALAPPDATA%\DesktopDisplayBoard` on Windows and `~/Library/Application Support/Perchy` on Mac. To regenerate the logo/icon run `tools\make-logo.ps1`.
