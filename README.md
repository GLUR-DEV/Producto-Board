# Task Board

A three-column task board (TODO, DOING, DONE) built with Windows Forms on .NET 10.

## Features
- Create, edit, and delete cards with title, description, due date, and priority.
- Drag cards between TODO, DOING, and DONE columns or reorder them within a column.
- Moving a card to DONE sets the completed date; moving it out clears it.
- Save and open boards as indented JSON files.
- Shows sample cards on first launch.
- Dark theme with a custom title bar and dark scrollbars.

## Installation
The project targets .NET 10 on Windows. Build and run with the .NET SDK:

```bash
dotnet build TaskBoard.csproj
dotnet run --project TaskBoard.csproj
```

The output is a Windows executable named `TaskBoard`. The `.gitignore` excludes `bin/`, `obj/`, `.vs/`, and `*.user`.

## Usage

### New card
Choose File > New card or press Ctrl+N. Enter the title, description, due date, and priority in the "New card" dialog, then select Save. The card is added to the TODO column and the board is marked unsaved.

### Edit a card
Select a card, press F2, or double-click it. You can also right-click a card and choose Edit card. The "Edit card" dialog opens with the card's current values. Saving updates the card in place.

### Delete a card
Select a card and press Delete, or right-click it and choose Delete card. Confirm the deletion. The card is removed and the board is marked unsaved.

### Move a card
Drag a card to another column or to a new position in the same column. A dashed "Drop card here" slot shows where it will land. Moving a card into DONE records today's date as the completed date; moving it out clears the completed date.

### Save the board
Choose File > Save or press Ctrl+S. If no file has been chosen yet, a save dialog opens with the name `board.json`. The board is written as indented JSON. The window title shows an asterisk while changes are unsaved.

### Open a board
Choose File > Open or press Ctrl+O. If you have unsaved changes, you are asked to save them first. Select a JSON board file. The columns and cards are reloaded.

### Exit
Choose File > Exit or press Alt+F4. Unsaved changes prompt a save dialog.

### View
Choose View > Status bar to show or hide the status bar at the bottom of the window.

### Help
Choose Help > About to show the application description.

## Settings
The only user setting is the status bar visibility, toggled from View > Status bar. It is shown by default and is not saved between sessions.

## Development

Run:
```bash
dotnet run --project TaskBoard.csproj
```

Build:
```bash
dotnet build TaskBoard.csproj
```

The project uses `Microsoft.NET.Sdk`, targets `net10.0-windows`, and enables Windows Forms. It also sets `EnableWindowsTargeting` so it can be built on non-Windows machines for CI. The default font is Segoe UI, 9pt, and high DPI mode is system aware.

## Project structure
- `Models/TaskItem.cs` — card data model, priority and status enums, JSON save/load, and sample data.
- `Program.cs` — application entry point that starts `MainForm`.
- `TaskBoard.csproj` — .NET 10 Windows Forms project file.
- `Theme.cs` — dark theme colors, fonts, and native helpers for the title bar and controls.
- `Views/CardEditorForm.cs` — new and edit card dialog.
- `Views/MainForm.cs` — main window, menu bar, status bar, columns, and file commands.
- `Widgets/CardControl.cs` — individual card with select, edit, and drag behavior.
- `Widgets/ColumnPanel.cs` — board column with header, card list, drop zone, and optional add button.
- `Widgets/DarkChrome.cs` — dark menu and toolbar renderer and the splitter control.
- `Widgets/SmallWidgets.cs` — "Drop card here" zone and rounded button.
