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

The board has a column for To do, Doing and Done. In All projects, each column groups its cards by project. Projects without tasks are only in the sidebar.

Drag a card to another column to change its status; it keeps its project. To change the project, drop the card on a project's name, in a column or in the sidebar. Click a card to edit it, or use its `…` button or a right-click for more options.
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
| `assets` | Logo, and the icon made from it by `make-icon.ps1`. |
| `tests` | Console test program. Each public static method is a test. |

The built-in compiler supports C# 5, so newer syntax such as `?.` and `$"..."` won't compile.

Tasks are stored in `%APPDATA%\Locus\locus.json`. The previous save is kept as `locus.backup.json`.
The same folder holds `settings.json` and, if you chose a picture, `background.jpg`.

## Design principles

- Clean, modern and intuitive: flat surfaces, slightly rounded corners and quiet text. No glows, and no gradients except the fading line in the logo.
- The sidebar, the header and the columns are separate bordered panels on the window background. A picture shows between them and a little through them.
- Cards are neutral and sit in a bordered column per status. Color comes from the project dots, status rings and tags (tinted, with a border in the same color), plus a small burst when a task is finished.
- One set of line icons, in `Styles.xaml`, drawn as thick as the status rings.
- Neutral by default, with one accent. The user's theme and background bring the color. `Palette.cs` works out the rest.
- Projects come first. The home screen shows every project on one board.
- Everything works from the keyboard.
- Smallest footprint possible: one exe, no third-party packages.

## Status

- [x] Core: data model, storage, `#project @tag` parser, tests, build script
- [x] Window shell with light and dark themes
- [x] Capture: tray icon, `Ctrl+Alt+Space`, input window with suggestions
- [x] Logo and colours
- [x] Board: project rows, editing, drag and drop, `Ctrl+K`, search, undo
- [x] Polish: flat look, animation, settings, start with Windows
- [x] Color themes and custom backgrounds
