<img src="assets/logo.svg" width="72" alt="">

# Locus

A small, native Windows kanban board for people who run many projects at once.

## Install

Run `LocusSetup.exe`. It installs Locus in Program Files for all users and adds it to the Start menu. To update, run a newer one.
To uninstall, use **Apps & features** in the Windows settings. Your tasks stay in `%APPDATA%\Locus`.

## Build

Nothing to install. Windows 10 and 11 include the compiler and the .NET Framework.

    .\build.cmd          # run the tests, and build build\Locus.exe and build\LocusSetup.exe
    .\build.cmd -Run     # the same, then open the app

For development, `Locus.exe` accepts `--data FOLDER` to use separate data and `--theme light` or `--theme dark`.

## Use

Press `Ctrl+Alt+Space` anywhere and type a task, for example `Fix login bug @locus #web !`.

- `@` sets the project and `#` adds a tag. Names that don't exist yet are created.
- `!` means high priority and `!!` means urgent, as a word of its own.
- `Ctrl+Enter` saves the task to the backlog. `Ctrl+V` attaches a copied image, such as a screenshot.
- `Tab` or `Enter` picks a suggestion. `Enter` saves the task and `Esc` cancels.
- Clicking elsewhere hides the window but keeps what you typed.

The board has a column for To do, Doing and Done. Next to them is the backlog, for tasks that aren't clear yet. It is a narrow strip until you open it, and you can drop cards on it either way. Backlog tasks don't count as open. In All projects, each column groups its cards by project. Projects without tasks are only in the sidebar.

Drag a card to another column to change its status; it keeps its project. To change the project, drop the card on a project's name, in a column or in the sidebar. Click a card to edit it, or use its `…` button or a right-click for more options.
A task can also have a checklist, a priority and images. Click the card to edit them. Paste images with `Ctrl+V`, there or on a selected card.

The Overview shows where your time and work went in the last 7 days, 30 days or 12 weeks:

- The time you tracked and the tasks you finished, compared with as many days before. Next to them are the open tasks, and how long a task typically takes from adding it to finishing it.
- A chart of the time, and one of the tasks you added and finished. Point at a bar for the details.
- One row per project, with its time and finished tasks in these days and its tasks on the board now. A date in yellow means that the project has open tasks, but nothing changed for two weeks.
- The tasks that took the most time. Click one to open it.

Each project can have notes and links to its website, repository or folder. The links are in the header of the project. Locus asks before it opens a link to a program.

Drag projects in the sidebar to change their order. Pinned projects stay on top. Done shows the last 7 days; search finds everything.

### Time tracking

Press `Ctrl+T` to start the timer, and again to stop it. On a selected card it starts for that task, also when it was running for another one. Anywhere else it starts without a task, and you can say later what it was for.

- The timer is also in the taskbar, next to the tray icons. The button starts and stops it. Click the time to say what you are doing, or right-click to go on with something recent. You can turn it off in the settings.
- The History shows seven days at a time: a bar per day, and all entries below. Click an entry to change its title, task, project, day or times, also while it runs. **Add time** adds one by hand.
- When the timer runs but you don't touch the keyboard or mouse for 10 minutes, or lock the computer for 2, Locus asks what to do with that time when you are back. You can keep it or remove it; without an answer it stays. Locus only asks Windows when the last input was, not what it was. You can turn this off in the settings.
- When the computer sleeps for more than 5 minutes, the entry ends where the sleep began. After a restart of Locus within 5 minutes, the timer goes on.
- Time stays with its project when the task moves to another one, and stays in the History when the task is deleted.
- Entries of less than 10 seconds with nothing filled in are dropped.

### Countdown

Press `Ctrl+M` for a countdown with an alarm. Pick a time, such as 10 min or 1 hour, or click the time and type your own: `25` is minutes, and `1:30`, `1h 20m` and `45s` work too. `Enter` starts it.

- Choose the alarm (chime, bell, marimba, digital, gong or a sound file of your own), and what you hear while the time passes: nothing, a ticking clock, wind, rain, waves or a fire. Each has its own volume. Click a sound to hear it.
- While it runs, you can pause it or add time. The time left is in the sidebar, and in the taskbar next to the timer.
- At the end a message comes up above the other windows, also when the board is closed. Stop the alarm there, add 5 minutes, or repeat. After 2 minutes the sound stops, but the message stays.
- Locus must be running for the alarm to ring; the tray is enough. After a restart, the countdown goes on.
- The computer doesn't go to sleep by itself while a countdown runs. If you put it to sleep, the alarm rings when it wakes up. More than 5 minutes late, only the message appears.
- If your own sound file is gone or can't be played, Locus plays the chime.

| Shortcut | Action |
|---|---|
| `Ctrl+K` | Find a project or task |
| `Ctrl+1` to `Ctrl+9` | Open a project |
| `Ctrl+0` | All projects |
| `Ctrl+D` | Doing now |
| `Ctrl+P` | Overview |
| `Ctrl+H` | History |
| `Ctrl+M` | Countdown |
| `Ctrl+T` | Start or stop the timer, or switch it to the selected card |
| `Ctrl+B` | Open or close the backlog |
| `Ctrl+N` | New task in the current project |
| Arrow keys | Move between cards |
| `Ctrl` + arrow keys | Move the card, or the project in the sidebar |
| `Enter`, `Delete` | Edit or delete the card or time entry |
| `Ctrl+V` | Add a copied image to the card |
| `Ctrl+Z` | Undo a delete or archive |
| `Ctrl+,` | Settings |

Closing the board leaves Locus in the tray. To quit, right-click the tray icon.

## Make it yours

In the settings:

- **Color theme**: pick one of eight colors or your own. It sets the accent and gives the surfaces a slight tint.
- **Background**: the default, any color, or a picture. A slider sets how much of the picture shows.
- **Appearance**: light, dark, or the same as Windows. A background color decides this by itself, so that text stays readable.

Locus keeps its own copy of the picture, so you can move or delete the original.

## Layout

| Path | Contents |
|---|---|
| `src/Core` | Data model, capture parser, board rules and storage. No UI code. |
| `src/App` | WPF app. The build embeds the XAML files in the exe. |
| `src/Setup` | The setup program. It contains `Locus.exe` and is also the uninstaller. |
| `assets` | Logo, and the icon made from it by `make-icon.ps1`. |
| `tests` | Console test program. Each public static method is a test. |

The built-in compiler supports C# 5, so newer syntax such as `?.` and `$"..."` won't compile.

Everything is in `%APPDATA%\Locus`:

| Name | Contents |
|---|---|
| `locus.db` | Projects, tasks and time entries, in an SQLite database. Locus uses the SQLite that is part of Windows. |
| `backups` | A copy of `locus.db` from before the first change of a day. The last 7 are kept. If `locus.db` is damaged, Locus opens the newest good one. |
| `images` | Pasted images. When Locus starts, it deletes those that no task, backup or old file uses. |
| `settings.json`, `background.jpg` | Settings and the countdown, and the background picture if you chose one. |
| `before-sqlite` | Your tasks as an older version saved them, in JSON. Locus moved them to `locus.db` and doesn't need this folder any more. |

To go back to a backup, quit Locus and replace `locus.db` with the copy.

## Design principles

- Clean, modern and intuitive: flat surfaces, slightly rounded corners and quiet text. No glows, and no gradients except the fading line in the logo.
- The sidebar, the header and the columns are separate bordered panels on the window background. A picture shows between them and a little through them. The Overview and the History have no gaps, so more of it shows through them, but less through their cards, to keep the text readable.
- Cards are neutral and sit in a bordered column per status. Color comes from the project dots, status rings and tags (tinted, with a border in the same color), plus a small burst when a task is finished.
- One set of line icons, in `Styles.xaml`, drawn as thick as the status rings.
- Neutral by default, with one accent. The user's theme and background bring the color. `Palette.cs` works out the rest.
- Projects come first. The home screen shows every project on one board.
- Everything works from the keyboard.
- Smallest footprint possible: one exe, no third-party packages. The sounds are worked out while they play, in `Sounds.cs`.

## Status

- [x] Core: data model, storage, `@project #tag` parser, tests, build script
- [x] Window shell with light and dark themes
- [x] Capture: tray icon, `Ctrl+Alt+Space`, input window with suggestions
- [x] Logo and colours
- [x] Board: project rows, editing, drag and drop, `Ctrl+K`, search, undo
- [x] Polish: flat look, animation, settings, start with Windows
- [x] Color themes and custom backgrounds
- [x] Backlog, priorities, checklists and pasted images
- [x] Overview, pinned projects, project notes and links
- [x] Tasks in an SQLite database, with daily backups
- [x] Time tracking, with a timer in the taskbar and a history
- [x] Statistics about time and tasks in the Overview
- [x] Countdown with an alarm, and sounds while the time passes
