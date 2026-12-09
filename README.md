<p align="center"><img src="Assets/logo.png" width="96" alt="TaskDock logo"></p>

# TaskDock

A to-do list that lives on your desktop and stays on top of every app, so your tasks are always in view. Managers can send tasks straight onto their team's boards.

<p align="center"><img src="docs/screenshots/board.png" width="300" alt="Board"> <img src="docs/screenshots/assigned-task.png" width="300" alt="A task assigned by a manager"></p>

## Download

Get the latest version from the [Releases page](https://github.com/C33NIE/TaskDock/releases/latest):

- **TaskDock-Setup-x.y.z.exe** — recommended. Installs just for you (no admin needed), adds a Start menu shortcut, and can open it when Windows starts.
- **TaskDock-x.y.z-portable.zip** — no install: unzip and run `TaskDock.exe`.

Works on Windows 10 and 11. If Windows shows "Windows protected your PC", click **More info → Run anyway** (the app isn't code-signed yet). Your tasks are kept when you update or uninstall.

## Features

- **Always on top** — pin it over other apps, or unpin it to sit behind them. It remembers where you put it.
- **Add in one line** — type, press Enter. While typing, one-click chips let you set **Today / Tomorrow**, **Important**, or (for managers) **For: someone**. **More…** adds a time or notes.
- **Click any task to open it** and change the date, time or notes. Tick the circle when it's done.
- Overdue tasks turn red and today's turn amber, and you get a reminder when a timed task is due.
- Drag the ≡ handle to reorder; deleting has an Undo.
- **8 themes**: Midnight, Daylight, Ocean, Sunset, Forest, Lavender, Mocha and Mint, plus adjustable transparency.
- **Tray icon & shortcut** — closing hides it to the tray; press **Ctrl + Alt + N** from any app to add a task.

## Teams: managers assigning work

The first time you open the app it asks **How will you use it?** — *Just for me*, *My team uses it*, or *I manage a team*.

**Managers**
1. Choose *I manage a team* (or **Settings → Start a new team**) and type a team name. The team folder is created in your OneDrive automatically (you pick a folder if there's no OneDrive/Google Drive/Dropbox).
2. In the team panel, click **Show folder** → right-click it → **Share** with your people.
3. Click **Copy invite** and paste it into an email or chat. It contains an 8-character code like `K7Q2-9XMA`.

**Team members**
1. Make sure the shared folder syncs to your PC (OneDrive: open the link → *Add shortcut to My files*).
2. Choose *My team uses it* (or **Settings → Join your team**) and type the invite code — or just click **Join** if the team is listed.

Then a manager types a task, picks **For: Ali**, and presses Enter. It shows up on Ali's board marked **NEW**, with a notification. When Ali ticks it off, the manager sees **Done** under **Assigned by me**. People can decline a task, and managers can edit or cancel it.

<p align="center"><img src="docs/screenshots/team.png" width="300" alt="Team panel"> <img src="docs/screenshots/themes.png" width="300" alt="Settings and themes"></p>

## Building

Open `DesktopDisplayBoard.sln` in Visual Studio 2022 (.NET Framework 4.8) and build.

To make a release locally (needs [Inno Setup 6](https://jrsoftware.org/isinfo.php)):

```
powershell -ExecutionPolicy Bypass -File tools\build-release.ps1 -Version 2.0.0
```

This writes the installer and portable zip to `dist\`.

### Publishing a release

Push a version tag and GitHub Actions builds everything and creates a **draft** release:

```
git tag v2.0.0
git push origin v2.0.0
```

Check the draft on the Releases page, then click **Publish release**.

Your data is stored in `%LOCALAPPDATA%\DesktopDisplayBoard`. To regenerate the logo/icon run `tools\make-logo.ps1`.
