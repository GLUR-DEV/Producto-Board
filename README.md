# Task Board

A three-column task board (TODO, DOING, DONE) built with Windows Forms on .NET 10.

## Features
- Create, edit, and delete cards with title, category, description, resource links (up to 5), GitHub link, due date, and priority.
- Drag cards between TODO, DOING, and DONE columns or reorder them within a column.
- Moving a card to DONE sets the completed date; moving it out clears it.
- Import and export boards.
- Dark theme with a custom title bar and dark scrollbars.
- Click a card's GitHub link or resource links to open them (web links in the browser, files and folders with their default app; programs ask for confirmation first).
- A card can be a "same day / daily" card: due the day it is created, shown as "Due today".
- A TODO or DOING card whose due date is before today is shown as "Overdue" followed by the due date; daily templates and DONE cards never are.
- A local sync server (`TaskBoard.Server`) serves pairing, sync, and events endpoints on localhost and the device's tailnet name, so paired devices can sync the board.
- Pairing uses a one-time code shown as XXXXX-XXXXX, valid for 5 minutes, and issues a bearer token; attempts are rate-limited.
- Overwritten values and rejected records are logged in `sync-log.json` and kept for 30 days.
- A phone takes the PC's time during sync, so a wrong phone clock does not decide conflicts.
- The phone app (TaskBoard.Mobile) runs on Android 10 (API 29) and newer, phones only, in portrait orientation. Its Board tab shows the three columns TODO, DOING, and DONE in the shared sort order, each with its count, plus a status chip and Sync now; its Settings tab shows the app version, any start-up warning, pairing controls (PC name, code, and phone name, Scan QR code, Pair, and Unpair, plus pairing status; unpairing keeps the board on the phone), and categories (add and remove; cards that use a removed category keep it). A `taskboard://pair` link fills in the pairing fields and opens Settings.
- On the phone, swipe a card sideways to move it forward or back between columns, and tap a card to open its editor. Tap + at the bottom of a column to add a new card.
- On the phone, a deleted card waits a few seconds before being removed; tap Undo to bring it back while it can still be undone.
- On the phone, tap a resource link or a GitHub link to open it in the browser or in the app.

## Installation
The project targets .NET 10 on Windows. Build and run with the .NET SDK:

```bash
dotnet build src/TaskBoard.Desktop/TaskBoard.Desktop.csproj
dotnet run --project src/TaskBoard.Desktop/TaskBoard.Desktop.csproj
```

The output is a Windows executable named `TaskBoard`. The `.gitignore` excludes `bin/`, `obj/`, `.vs/`, and `*.user`.

## Usage

### New card
Choose File > New card or press Ctrl+N. Enter the title, description, resource links, due date, and priority in the "New card" dialog, then select Save. The card is added to the TODO column, scrolled into view, and the board is marked unsaved.

### Edit a card
Select a card, press F2, or double-click it. You can also right-click a card and choose Edit card. The "Edit card" dialog opens with the card's current values, including resource links. Saving updates the card in place and scrolls it into view.

### Delete a card
Select a card and press Delete, or right-click it and choose Delete card. Confirm the deletion. The card is removed and the board is marked unsaved.

### Move a card
Drag a card to another column or to a new position in the same column. The target column highlights while dragging. Moving a card into DONE records today's date as the completed date; moving it out clears the completed date.

### Import a board
Choose File > Import... to import a board.

### Export a board
Choose File > Export... to export a board.

### Sync
Choose File > Sync... to open the sync window. Turn "Sync server on" to start the local server on the chosen port (default 47820). The window shows the server status and the last phone sync time, detects Tailscale, and shows the `tailscale serve` command to expose the server on your tailnet. Use "Pair a phone" to show a one-time code, with a QR code when a tailnet name is detected. Paired phones are listed with their last-seen time and can be revoked. The last 50 sync events are shown under "Sync activity".

### Exit
Choose File > Exit to always quit the app. If the latest changes could not be saved, you are asked whether to close anyway. Closing the window with the close button or Alt+F4 hides the app in the tray instead when "Minimize to tray" is on; reopen it from the tray icon.

### View
Choose View > Status bar to show or hide the status bar at the bottom of the window. When the sync server is on, the status bar shows its status and the last phone sync time.

### Help
Choose Help > About to show the application version.

## Settings
Choose File > Settings to open the settings dialog. It lets you turn "Run on startup" on or off and choose whether closing the window hides the app in the tray ("Minimize to tray"). It also lets you set when daily tasks are added to TODO: the frequency, the weekdays, and the time of day. Use "Change daily tasks" to open the daily task list. The app remembers categories you use and offers them in the card editor. The status bar is toggled from View > Status bar; it is shown by default and is not saved between sessions.

## Development

Run:
```bash
dotnet run --project src/TaskBoard.Desktop/TaskBoard.Desktop.csproj
```

Build:
```bash
dotnet build src/TaskBoard.Desktop/TaskBoard.Desktop.csproj
```

The project uses `Microsoft.NET.Sdk`, targets `net10.0-windows`, and enables Windows Forms. It also sets `EnableWindowsTargeting` so it can be built on non-Windows machines for CI. The default font is Segoe UI, 9pt, and high DPI mode is system aware.

## Project structure
- `src/TaskBoard.Core/BoardMerger.cs` — merges local and incoming board documents, resolving field conflicts by timestamp and logging overwrites.
- `src/TaskBoard.Core/SortRules.cs` — shared sort order for card columns and daily tasks.
- `src/TaskBoard.Desktop/Models/ResourceOpener.cs` — resource links: web links and file or folder paths, validation and opening.
- `src/TaskBoard.Desktop/Models/TaskItem.cs` — card data model, priority and status enums.
- `src/TaskBoard.Desktop/Program.cs` — application entry point that starts `MainForm`; only one copy can run at a time, and a second copy asks the running copy to show itself.
- `src/TaskBoard.Desktop/ServerController.cs` — starts and stops the sync server inside the desktop app; exposes status, last sync, pairing, and the sync log.
- `src/TaskBoard.Desktop/SingleInstance.cs` — enforces single-instance behavior; a second copy signals the running copy to come to the front.
- `src/TaskBoard.Desktop/Tailscale.cs` — detects Tailscale and reads the device's DNS name.
- `src/TaskBoard.Desktop/TaskBoard.Desktop.csproj` — .NET 10 Windows Forms project file; references TaskBoard.Server and ASP.NET Core.
- `src/TaskBoard.Desktop/Theme.cs` — dark theme colors, fonts, and native helpers for the title bar and controls.
- `src/TaskBoard.Desktop/Views/CardEditorForm.cs` — new and edit card dialog.
- `src/TaskBoard.Desktop/Views/MainForm.cs` — main window, menu bar, status bar, columns, and file commands; File > Sync opens the sync window.
- `src/TaskBoard.Desktop/Views/SyncForm.cs` — File > Sync window: server on/off, port, Tailscale, pairing, paired phones, and sync activity.
- `src/TaskBoard.Desktop/Widgets/CardControl.cs` — individual card with select, edit, and drag behavior.
- `src/TaskBoard.Desktop/Widgets/ColumnPanel.cs` — board column with header, card list, drop highlight, and optional add button.
- `src/TaskBoard.Desktop/Widgets/DarkChrome.cs` — dark menu and toolbar renderer and the splitter control.
- `src/TaskBoard.Desktop/Widgets/SmallWidgets.cs` — rounded button.
- `src/TaskBoard.Core/SyncLog.cs` — sync log of overwritten values and rejected records, kept 30 days.
- `src/TaskBoard.Core/SyncClient.cs` — sync client: pairing, sync loop, event stream, backoff, and sync state.
- `src/TaskBoard.Core/SyncTransport.cs` — sync transport: `ISyncTransport` and HTTP client to the PC's pairing, sync, ping, and events endpoints.
- `src/TaskBoard.Server/TaskBoard.Server.csproj` — ASP.NET Core server project targeting .NET 10.
- `src/TaskBoard.Server/Pairing.cs` — device pairing: one-time codes, bearer tokens, rate limiting, and revocation.
- `src/TaskBoard.Server/SyncServer.cs` — `/api/v1/ping`, `/api/v1/pair`, `/api/v1/sync`, and `/api/v1/events` endpoints.
- `src/TaskBoard.Mobile/TaskBoard.Mobile.csproj` — mobile client project.
