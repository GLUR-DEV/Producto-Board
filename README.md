# Task Board

A three-column task board (TODO, DOING, DONE) built with Windows Forms on .NET 10.

## Features
- Create, edit, and delete cards with title, category, description, resource links (up to 5), GitHub link, due date, and priority.
- Drag cards between TODO, DOING, and DONE columns or reorder them within a column.
- Moving a card to DONE sets the completed date; moving it out clears it.
- Save and open boards as indented JSON files.
- Shows sample cards on first launch.
- Dark theme with a custom title bar and dark scrollbars.
- Click a card's GitHub link or resource links to open them (web links in the browser, files and folders with their default app; programs ask for confirmation first).
- A card can be a "same day / daily" card: due the day it is created, shown as "Due today".
- Daily tasks: cards on a schedule you set are copied into TODO each run; older copies are removed first.

## Installation
The project targets .NET 10 on Windows. Build and run with the .NET SDK:

```bash
dotnet build src/TaskBoard.Desktop/TaskBoard.Desktop.csproj
dotnet run --project src/TaskBoard.Desktop/TaskBoard.Desktop.csproj
```

The output is a Windows executable named `TaskBoard`. The `.gitignore` excludes `bin/`, `obj/`, `.vs/`, and `*.user`.

## Usage

### New card
Choose File > New card or press Ctrl+N. Enter the title, description, resource links, due date, and priority in the "New card" dialog, then select Save. The card is added to the TODO column and the board is marked unsaved.

### Edit a card
Select a card, press F2, or double-click it. You can also right-click a card and choose Edit card. The "Edit card" dialog opens with the card's current values, including resource links. Saving updates the card in place.

### Delete a card
Select a card and press Delete, or right-click it and choose Delete card. Confirm the deletion. The card is removed and the board is marked unsaved.

### Move a card
Drag a card to another column or to a new position in the same column. A dashed "Drop card here" slot shows where it will land. Moving a card into DONE records today's date as the completed date; moving it out clears the completed date.

### Save the board
Choose File > Save or press Ctrl+S. If no file has been chosen yet, a save dialog opens with the name `board.json`. The board is written as indented JSON. The window title shows an asterisk while changes are unsaved. The board is also saved automatically 500 ms after the last change; after a save failure it retries every 30 s.

### Open a board
Choose File > Open or press Ctrl+O. If you have unsaved changes, you are asked to save them first. Select a JSON board file. The columns and cards are reloaded.

### Exit
Choose File > Exit to always quit the app. Unsaved changes prompt a save dialog. Closing the window with the close button or Alt+F4 hides the app in the tray instead when "Minimize to tray" is on; reopen it from the tray icon.

### View
Choose View > Status bar to show or hide the status bar at the bottom of the window.

### Help
Choose Help > About to show the application version and description.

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
- `src/TaskBoard.Desktop/Models/ResourceLink.cs` — resource links: web links and file or folder paths, validation and opening.
- `src/TaskBoard.Desktop/Models/TaskItem.cs` — card data model, priority and status enums, JSON save/load, and sample data.
- `src/TaskBoard.Desktop/Program.cs` — application entry point that starts `MainForm`.
- `src/TaskBoard.Desktop/TaskBoard.Desktop.csproj` — .NET 10 Windows Forms project file.
- `src/TaskBoard.Desktop/Theme.cs` — dark theme colors, fonts, and native helpers for the title bar and controls.
- `src/TaskBoard.Desktop/Views/CardEditorForm.cs` — new and edit card dialog.
- `src/TaskBoard.Desktop/Views/MainForm.cs` — main window, menu bar, status bar, columns, and file commands.
- `src/TaskBoard.Desktop/Widgets/CardControl.cs` — individual card with select, edit, and drag behavior.
- `src/TaskBoard.Desktop/Widgets/ColumnPanel.cs` — board column with header, card list, drop zone, and optional add button.
- `src/TaskBoard.Desktop/Widgets/DarkChrome.cs` — dark menu and toolbar renderer and the splitter control.
- `src/TaskBoard.Desktop/Widgets/SmallWidgets.cs` — "Drop card here" zone and rounded button.
