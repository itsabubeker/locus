# Feature plan

Two features, in this order:

1. **Move the data to SQLite.** Nothing changes on screen. *Done.*
2. **Time tracking** that works with or without a task, with entries that can be edited. *Done.*

SQLite comes first because time entries keep growing, get edited, and need totals by day, project and task. That is slow and complicated with files that are rewritten as a whole.

This is for Windows 10 only.

## 1. SQLite

### Decisions

- **Use the SQLite in Windows** (`winsqlite3.dll`). Locus stays one exe without packages.
- **Write for version 3.29,** the one in Windows 10 LTSC 2021. It has upserts, partial indexes, window functions and `VACUUM INTO`. It doesn't have `RETURNING`, `STRICT` tables, `DROP COLUMN` or FTS5.
- **One file, `locus.db`,** in the same folder as now. Use a rollback journal with full sync: with 1,000 tasks a save takes about 5 ms, against 24 ms for JSON. The journal is emptied instead of deleted after each save (`TRUNCATE`), which was faster. Write-ahead logging is faster, but it keeps recent changes in a second file, and copying only `locus.db` would lose them.
- **Projects and tasks stay in memory,** as now. The board, search and undo keep working the same way.
- **`Store` keeps its `Load` and `Save`.** `Save` compares the document with what it wrote last, and writes only the rows that differ, in one transaction. `Workspace` and its tests don't change. After a failed save, the next one still includes the missed changes.
- **Time entries are not kept in memory.** The app asks the database for the days it shows.
- **`settings.json` stays.** It is small, and it is needed before the database opens.

### Tables

| Table | Columns |
|---|---|
| `projects` | `id`, `position`, `name`, `color`, `collapsed`, `archived`, `pinned`, `notes`, `created_at`, `last_used_at` |
| `project_links` | `project_id`, `position`, `link` |
| `tasks` | `id`, `position`, `project_id`, `title`, `notes`, `status`, `priority`, `created_at`, `completed_at` |
| `task_tags` | `task_id`, `position`, `tag` |
| `task_steps` | `task_id`, `position`, `text`, `done` |
| `task_images` | `task_id`, `position`, `file` |
| `time_entries` | Added in part 2. |

- Times are whole numbers: milliseconds since 1970, in UTC. That makes calculating easy.
- `position` keeps the order of the lists, which is the order on the board. There is space between the numbers, so moving a card writes one row and not every row below it.
- `PRAGMA user_version` holds the version of the tables. Each upgrade is one numbered step in a transaction. A database from a newer Locus is not opened, as now.
- Foreign keys are on. SQLite turns them off by default, for every connection.

### Moving the existing data

On the first start with the new version:

1. Read `locus.json` with the current code, including its repairs and the backup if the file is damaged.
2. Write everything to a new file, `locus.db.new`, in one transaction.
3. Read it back and compare it with the original.
4. Rename it to `locus.db`.
5. Move `locus.json` and `locus.backup.json` to the folder `before-sqlite`. If they stayed, an older Locus would open them and there would be two versions of the tasks.

If anything fails before step 4, the JSON files are untouched and the next start tries again. If only step 5 fails, `locus.db` is used from then on.

### Backups and damage

- Before the first save of a day, `VACUUM INTO` writes a copy to `backups`. The last 7 are kept.
- When the database is damaged, Locus keeps the damaged file, opens the newest good backup and says so, as it does now.
- Cleaning up unused images checks the database, its backups, damaged files and the files in `before-sqlite`.

### Steps

- [x] `Database.cs`: open, run, read, transactions, and errors with a clear message
- [x] Tables and the upgrade steps, in `DocumentTables.cs`
- [x] `Store`: load, and save only what changed
- [x] Move the existing data
- [x] Backups, damaged files and the image clean-up
- [x] README: where the data is

### Done when

- All current tests pass on the new `Store`.
- New tests cover: every field survives saving and loading, reordering, a failed save, moving old data, a move that was interrupted, a damaged database, and images that are still in use.
- A copy of real data looks the same before and after.
- With 1,000 tasks, starting and saving are no slower than now.

## 2. Time tracking

### What it does

**Timer**

- Start and stop it without choosing anything. A task, a title and a project are all optional.
- One timer runs at a time.
- It isn't tied to the task: finishing, moving or deleting the task doesn't stop it.
- `Ctrl+T` on a selected card starts it for that task. Anywhere else it starts without one. When the timer runs, it stops it, or switches to the selected card if that is another task.

**Taskbar widget**

- Compact, left of the tray icons: a round button and the running time. While stopped, it shows today's total.
- The button starts and stops. Clicking the time opens the current entry, to say what it is about.
- Right-click: recent tasks and tasks in Doing, History, and "Hide from taskbar".
- A switch in Settings turns it off. The timer works without it.

**Entries**

- Every entry can be changed, also while it runs: title, project, task, date, start and end.
- The title and the project belong to the entry. Choosing a task fills in its project, and its title is shown while the entry has none of its own. Both can be replaced.
- Entries can be added by hand and deleted, with undo.
- An entry with nothing filled in is shown as "No title". That is fine, and it can be filled in later.

**History page**

- Entries by day, newest first, with a total per day. Click one to edit it.
- Seven days at a time, with a bar per day in the colors of the projects, and the total per project.
- It needs the same solid background as the Overview. In the trial it had none, so the background picture showed straight through. Its content was missing the `ShelfBodyPanel` border.

### Data

| Column of `time_entries` | Meaning |
|---|---|
| `id` | |
| `title` | The user's own title, or null |
| `project_id` | Null means no project |
| `task_id` | Null means no task. It stays when the task is deleted, for undo. |
| `started_at` | |
| `ended_at` | Null while it runs. An index allows only one such row. |
| `seen_at` | When it was last seen running. Updated once a minute. |

Rules:

- **Sleep and crashes:** if the timer wasn't seen for more than 5 minutes, the entry ends at `seen_at`. A shorter sleep still counts.
- **Nobody there:** after 10 minutes without input, or 2 minutes locked, Locus asks whether to keep that time. It only asks, because reading and meetings have no input either. Removing it ends the entry where the absence began, and a new one goes on from where it ended.
- **Quitting** works the same way: after a quick restart, such as an update, the timer goes on.
- **Deleting a task** copies its title to its entries, if they have none. Undo connects them again.
- **Deleting a project** leaves its entries without a project.
- **Midnight:** an entry is stored once. Totals split it at local midnight.
- **Overlaps** are allowed, because entries can be edited. Both count.
- **End before start** can't be saved. An end up to 12 hours after the start can be on the next day.

### What the trial showed

A first version was built on JSON files and then set aside. These findings still apply:

- The widget has to be a window **inside** the taskbar. One on top of it disappears behind it when the Start menu opens.
- Windows doesn't allow creating a window there. Create it as a child of a window of Locus, then move it with `SetParent`.
- It needs its own thread. Otherwise the taskbar can freeze while Locus is busy.
- Explorer can refuse the window, and it is lost when Explorer restarts. Try again every 2 seconds, and create it again after `TaskbarCreated`.
- Test at 125% scaling, and with small and normal taskbar buttons.
- Limits: only the main screen, and only a taskbar at the top or bottom. The widget covers the last app buttons when the taskbar is full.

### Steps

- [x] Table, rules and totals, with tests
- [x] Start and stop: `Ctrl+T`, card menu, tray menu
- [x] History page
- [x] Entry editor, and adding by hand
- [x] Taskbar widget and its switch
- [x] Question after an absence, and its switch
- [x] README

### Done when

- The timer can be started and stopped from the taskbar without ever choosing a task.
- Every field of an entry can be changed, and the totals follow at once.
- Tests cover each rule above.
- In the tray with the timer running, Locus uses almost no processor time. The trial used 16 ms in 10 seconds.

## Later

- Totals per calendar week, month and task
- Hours in the Overview and on cards
- Filters in History
- Export of tasks and time to JSON or CSV

## Open questions

The plan uses the first answer until decided otherwise.

1. When a task moves to another project, does its recorded time move too? **No:** the time was spent on the old project.
2. Are very short entries dropped? **Yes, under 10 seconds** and with nothing filled in, as wrong clicks.
