<img src="assets/logo.svg" width="72" alt="">

# Locus

A small, native Windows kanban board for people who run many projects at once.

## Build

Nothing to install. Windows 10 and 11 include the compiler and the .NET Framework.

    .\build.cmd          # run the tests and build build\Locus.exe
    .\build.cmd -Run     # the same, then open the app

For development, `Locus.exe` accepts `--data FOLDER` to use separate data and `--theme light` or `--theme dark`.

## Use

Press `Ctrl+Alt+Space` anywhere and type a task, for example `Fix login bug #locus @urgent`.

- `#` sets the project and `@` adds a tag. Names that don't exist yet are created.
- `Tab` or `Enter` picks a suggestion. `Enter` saves the task and `Esc` cancels.
- Clicking elsewhere hides the window but keeps what you typed.

On the board, drag cards between columns and projects, or onto a project in the sidebar. Click a card to edit it.
Drag projects in the sidebar to change their order. Done shows the last 7 days; search finds everything.

| Shortcut | Action |
|---|---|
| `Ctrl+K` | Find a project or task |
| `Ctrl+1` to `Ctrl+9` | Open a project |
| `Ctrl+0` | All projects |
| `Ctrl+D` | Doing now |
| `Ctrl+N` | New task in the current project |
| Arrow keys | Move between cards |
| `Ctrl` + arrow keys | Move the card, or the project in the sidebar |
| `Enter`, `Delete` | Edit or delete the card |
| `Ctrl+Z` | Undo a delete or archive |

Closing the board leaves Locus in the tray. To quit, right-click the tray icon.

## Layout

| Path | Contents |
|---|---|
| `src/Core` | Data model, capture parser, board rules and storage. No UI code. |
| `src/App` | WPF app. The build embeds the XAML files in the exe. |
| `assets` | Logo, and the icon made from it by `make-icon.ps1`. |
| `tests` | Console test program. Each public static method is a test. |

The built-in compiler supports C# 5, so newer syntax such as `?.` and `$"..."` won't compile.

Tasks are stored in `%APPDATA%\Locus\locus.json`. The previous save is kept as `locus.backup.json`.

## Design principles

- Clean, modern and intuitive: generous spacing and no toolbars.
- Colour has a meaning: each project has its own, and so does each column.
- Projects come first. The home screen shows every project on one board.
- Everything works from the keyboard.
- Smallest footprint possible: one exe, no third-party packages.

## Status

- [x] Core: data model, storage, `#project @tag` parser, tests, build script
- [x] Window shell with light and dark themes
- [x] Capture: tray icon, `Ctrl+Alt+Space`, input window with suggestions
- [x] Logo and colours
- [x] Board: project rows, editing, drag and drop, `Ctrl+K`, search, undo
- [ ] Polish: animation, settings, start with Windows
