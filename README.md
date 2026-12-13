<p align="center"><img src="Assets/logo.png" width="96" alt="Perchy logo"></p>

<h1 align="center">Perchy</h1>

<p align="center"><b>Your to-do list, always in view.</b><br>
A calm <b>Now · Next · Done</b> board that sits on top of your other apps,<br>so what you're doing never gets buried under windows.</p>

<p align="center"><a href="https://github.com/C33NIE/Perchy/releases/latest"><b>Download for Windows or Mac</b></a> · Free · No account needed</p>

<p align="center"><img src="docs/screenshots/board.png" width="300" alt="Perchy: the task you're on sits on a paper card, with the rest underneath"> &nbsp; <img src="docs/screenshots/board-wide.png" width="570" alt="Perchy in a wider window: Now and Done on the left, Next on the right"></p>

## Why Perchy?

Most to-do apps live in a tab you forget to open. Perchy perches in the corner of your screen, so what you need to do is right there while you work.

- **See what you're doing now.** The task you're on sits on its own paper card at the top. Everything else waits underneath in **Next**, and finished tasks fold away into **Done**.
- **Add a task in one line.** Type it and press Enter.
- **Keeps out of your way.** Perchy opens in the emptiest corner of your screen (or on your second monitor). On Windows it also fades and lets your clicks through while you work in a window under it. Rest your mouse on it to bring it back.
- **Stays on top**, or pin it behind your windows. It remembers where you put it.
- **Easy on the eyes.** Ten themes, light and dark, including two old-school ones: **Retro** (a 90s desktop) and **Notebook** (lined paper).
- **Works for small teams.** A manager can send a task straight onto someone's board.
- **Private.** No sign-up, no account, and your tasks are never sent to us.

## Download

Get it from the [Releases page](https://github.com/C33NIE/Perchy/releases/latest).

**Windows 10 or 11**
- **Perchy-Setup-….exe** (recommended): installs just for you, no admin needed. It can open Perchy when Windows starts.
- **Perchy-…-portable.zip**: no installing. Unzip it and run `Perchy.exe`.
- If Windows says "Windows protected your PC", click **More info**, then **Run anyway**. (Perchy isn't code-signed yet.)

**Mac (macOS 12 or later)**
- Pick the **…-mac-apple-silicon.dmg** for Macs with an M1, M2, M3 or M4 chip, or **…-mac-intel.dmg** for older Intel Macs. (Apple menu → **About This Mac** tells you which.)
- Open the file and drag **Perchy** into **Applications**.
- The first time only: open Perchy and click **Done** on the "Perchy Not Opened" message. Then go to **System Settings → Privacy & Security**, scroll down and click **Open Anyway**.
- Perchy lives in the menu bar: click the P icon at the top of your screen to show or hide it.

Updating is easy: install the new version over the old one. Your tasks are kept.

## Using Perchy

- **Add a task:** type in the box at the top and press Enter. Quick buttons appear while you type, for **Today**, **Tomorrow** and **Important**. **More…** adds a time or notes.
- **Add a task from anywhere:** on Windows press **Ctrl + Alt + N** in any app. On a Mac press **⌘N** in Perchy.
- **Start a task:** drag it up to **Now**, or hover over it and click ↑. You can have more than one on the go.
- **Finish a task:** tick the circle. The ring at the top shows how much of today is done.
- **Change a task:** click it to edit the date, time or notes.
- **Reminders:** you get a notification when a timed task is due. Overdue tasks turn red and today's turn amber.
- **Deleted something by mistake?** Click **Undo**.
- **Close the window** and Perchy keeps running in the tray (Windows) or menu bar (Mac). Click the icon to bring it back.
- **See what you've finished:** click **Done** at the bottom to unfold it.
- **Wider window?** Next moves into its own column beside Now and Done.
- **In the way?** Choose **Move to a free spot** from the tray menu or Settings. To turn fading off, switch off **Fade while I work under it** in Settings.

## For small teams

Perchy's team feature is made for a handful of people working together, such as a small business, a studio, a club or a project group (roughly 2 to 15 people). It's simple on purpose: there's no admin console or permission settings like big-company tools have.

A team is just a folder you already share in **OneDrive, Google Drive or Dropbox**. Perchy passes tasks through it, so there's no Perchy account and nothing to pay for. Windows and Mac users can be on the same team.

**If you're the manager**
1. Open Perchy and choose **I manage a team** (or go to **Settings → Start a new team**). Give the team a name, and pick the drive if you have more than one.
2. In the team panel, click **Show folder**, then share that folder with your people from OneDrive, Google Drive or Dropbox. Paste the folder's share link into the panel so it goes into the invite. (Dropbox teams can instead type each person's Dropbox email and click **Add with Dropbox**.)
3. Click **Copy invite** and send it to them by email or chat. It includes a short code like `K7Q2-9XMA`.

**If you're joining**
1. Copy the whole invite message you were sent.
2. Open Perchy, choose **My team uses it** and click **Join team**. The code fills in by itself. (You can also go to **Settings → Join your team** and type the code.)
3. If Perchy opens your drive's page, add the shared folder there (OneDrive: **Add shortcut to My files**). Perchy joins once it has synced. If you were added with Dropbox, just approve the sign-in instead.

**Sending a task:** type it, click **For:** and pick a name, then press Enter. It appears on their board marked **New**, with a notification. You'll see **Working on it** when they move it to Doing, and **Done** when they finish. They can decline a task, and you can edit or cancel what you've sent.

<p align="center"><img src="docs/screenshots/assigned-task.png" width="300" alt="A manager's Sent to team board"> <img src="docs/screenshots/team.png" width="300" alt="The team panel with an invite code"></p>
<p align="center"><img src="docs/screenshots/themes.png" width="260" alt="The Notebook theme"> <img src="docs/screenshots/retro.png" width="260" alt="The Retro theme"> <img src="docs/screenshots/settings.png" width="260" alt="Settings"></p>

## Questions

**Is it really free?** Yes. There are no ads, no subscription and no account.

**Where are my tasks saved?** Only on your own computer: `%LOCALAPPDATA%\DesktopDisplayBoard` on Windows and `~/Library/Application Support/Perchy` on a Mac. Team tasks also go into your shared team folder, and nowhere else.

**Does Perchy read my clipboard?** Only on the join screen, to spot a Perchy invite you copied.

**What happens if I uninstall?** Your tasks stay on your computer, so if you install Perchy again later they'll still be there.

**Found a bug or have an idea?** [Open an issue](https://github.com/C33NIE/Perchy/issues). I'd love to hear what's missing.

## License

Perchy is free and open source under the [MIT License](LICENSE).
