# Task Board

A three-column task board (TODO, DOING, DONE) for Windows, with an Android phone app that syncs with it over your own Tailscale network. The desktop app uses Windows Forms, the phone app uses .NET MAUI, and both run on .NET 10.

Current version: 1.7.0

## Features

### Both apps
- Create, edit, and delete cards with a title, category, description, priority, due date, up to 5 resource links, a GitHub repository (`owner/repo`), and a project folder on the PC where the card's prompts are run. A new card starts with the project folder of its category until you enter another.
- Break a card or daily task into up to 50 steps, each with an optional prompt to copy into another tool or run in Claude Code on the PC. Cards show their progress, such as "2/5 steps", and "Queued" while a prompt waits for the PC.
- Save up to 20 phrases of your own to add to the end of prompts. There are three to start with, besides the set phrases for Scope, Code, and Audit, and they sync between the PC and the phone.
- Open a card to view it and work on its steps: add, edit, reorder, and delete them, and tick them off. Step changes are saved at once. Ticking the last open step of a card that is not in DONE offers to move it there.
- Cards in TODO and DOING are grouped by priority and sorted by due date, then title, until you put them in another order. DONE shows the most recently completed card first and can be put in any order. The order is the same on the PC and the phone.
- On cards with a GitHub repository, a step can have a version and be marked Scope, Code, or Audit, which creates its prompt.
- Moving a card to DONE sets the completed date; moving it out clears it.
- A "same day / daily" card is due the day it is created and shows "Due today". A TODO or DOING card past its due date shows "Overdue" and the date.
- Daily tasks: a list of tasks that the PC copies to TODO on a schedule you choose. Each run replaces the cards of the run before. These cards show "Daily" instead of a due date and are never overdue.
- Autorun: send a step's prompt to Claude Code on the PC in the background, get a notification when it is done, and answer Claude from the PC or the phone. It is off until you turn it on.
- Categories you use are remembered and offered in the card editor.
- Medication: today's doses, all medication, and a year of history, synced between the PC and the phone. Only the phone reminds you.
- Changes are saved automatically.

### Desktop only
- Import and export boards as JSON files.
- Run on startup, and minimize to the system tray.
- A built-in sync server that phones pair with.
- Delete all medication everywhere from Settings.
- Run a step's prompt in Claude Code, including prompts queued from the phone.
- See the branch, latest tag, and uncommitted changes of a card's Git repository.

### Phone only
- Swipe cards between columns, and undo a delete for 5 seconds.
- Queue a step's prompt for the PC to run.
- Pair by QR code, link, or typed code.
- Works offline: changes are kept and synced when the PC can be reached.
- Optional background sync, with notifications for new cards and sync problems.
- Medication reminders, and a warning when a medication runs low.
- A home screen widget with the cards of one column.

## Requirements
- **Desktop:** Windows and .NET 10. Running prompts also needs Visual Studio Code with the Claude Code extension, signed in. Putting a prompt into a chat that is already open also needs DevAssist 1.1.0 or newer, turned on in that Visual Studio Code window.
- **Git info on cards:** Git for Windows.
- **Phone:** Android 10 (API 29) or newer. Phones only, portrait only.
- **Sync:** Tailscale on the PC and the phone, signed in to the same account.

## Install the phone app
1. On the phone, open the [Releases page](https://github.com/GLUR-DEV/Producto-Board/releases) and download the APK from the newest version that has one.
2. Open the file. Android asks once whether your browser may install apps.

**To update,** install the newer APK over the old one. Your board and pairing are kept. Android refuses the update if the two were signed with different keys, which is the case for every APK built before 1.2.0. Then sync first, uninstall the old app, install the new one, and pair again.

## Desktop app

### Cards
- **New card:** File > New card, Ctrl+N, or the add button in TODO. New cards go to TODO.
- **View:** click a card to see its details and steps. The card's own fields are read-only there.
- **Steps:** in the card view, type a step and choose Add step. Tick a step when it is done. Drag the dots before a step to move it (Esc cancels), or press Alt+Up or Alt+Down. Its "..." menu edits, moves, or deletes it (deleting asks first) and adds a prompt. The Prompt button shows a step's prompt, with Copy, Edit, and Run buttons.
- **Version and type:** on a card with a GitHub repository, a new step has a box for a version (like 1.4 or 1.4.1, optional) and a list with Scope, Code, Audit, and None. The first three create a prompt from the version and step text, the set phrase for that type, and your phrases that are on by default.
- **The step editor keeps these the same:**
  - The type in the list, the box ticked under "Type", and the set phrase in the prompt. Choosing another type swaps the phrase; None takes only that phrase out. If you change or delete the phrase in the prompt, the type becomes None. A step from an older version keeps its type until you edit its prompt or type.
  - The step's version and text, and the first line of the prompt. You can edit either. If you delete that line or replace the whole prompt, the step keeps its text, and the two are separate until they match again. On a card without a repository, this works for the text only.
- **Prompts:** Add prompt starts with the step's text and the phrases that are on by default. In the step editor, tick saved phrases to add them to the end of the prompt, or save a new phrase.
- **Run a prompt:** if the card's project is already open in Visual Studio Code, Run puts the prompt into the Claude Code chat that is open there. Otherwise it opens the project folder with the prompt in a new chat. A folder chosen when running is saved on the card, and the step shows when its prompt was last run.
- **New chat:** right-click a Run button and choose "Run in a new Claude tab" to start a new chat instead. Without DevAssist in an open window, the prompt also opens in a new tab, and a message explains this once until Task Board restarts.
- **Several windows:** if more than one Visual Studio Code window fits the project equally well, you choose which to use. The choice is remembered for that card until Task Board restarts.
- **Queued prompts:** prompts queued on the phone are listed in a window on the PC, where you can run each one, dismiss it, or leave it for later. A queued step's button reads "Queued", and its "..." menu can remove it from the queue.
- **Autorun:** see [Autorun](#autorun).
- **Edit:** select a card and press F2, or right-click it and choose Edit card.
- **Delete:** select a card and press Delete, or right-click it and choose Delete card, then confirm.
- **Move and order:** drag a card to a place in its own or another column; a line shows where it lands. Alt+Up and Alt+Down, or its right-click menu, move the selected card one place. In TODO and DOING a card stays among the cards of its priority. This also works in the daily task list, and daily cards are added in that order.
- **Automatic places:** a new card, and one whose priority or due date you change, goes before the first card of its priority that is due later. Imported cards also find their own place.
- **Open links:** click a resource link, the GitHub link, or the project folder on a card or in its view. A long folder path is shortened in the middle on the card. Web links open in the browser, and files and folders open with their default app. Programs and scripts ask for confirmation first.
- **Git info:** a card shows the branch, the latest tag, and the number of uncommitted files of the repository in its project folder, and its view lists them in full. If the folder is not a Git repository on this PC, the card shows the default branch and latest tag of its GitHub repository instead.
  - The project folder is read again when you return to Task Board, and every minute while the board is open. GitHub is asked at most every 10 minutes.
  - Git only reads: nothing is fetched or changed. In a project folder, the latest tag is the nearest one behind the current commit. On GitHub, it is the highest version.
  - A private GitHub repository needs Git to be signed in to GitHub already. Task Board never asks for a sign-in.

### Daily tasks
Choose File > Settings to set how often daily tasks are added (Daily, Weekdays, Weekly, or Custom), on which days, and at what time. "Change daily tasks" opens the list, where you can add, edit, and delete them.

At the set time the PC removes the older copies from every column, including DONE and those of daily tasks you have deleted, and adds new ones to TODO. Each copy gets the daily task's steps and prompts, all unticked; steps are ticked and their prompts run on the copies, not on the daily task itself. Changes to a copy, ticked steps, and queued prompts go with it, and an autorun of one of its steps is stopped.

- **Missed runs:** if Task Board was closed or the PC was off or asleep at the set time, the tasks are added as soon as it runs again, even on a later day. Several missed runs add one set of cards. The status bar says when they were added late.
- **Open windows:** a run waits while a card or dialog is open on the PC.
- **Changes:** new, edited, and deleted daily tasks take effect at the next run. A new schedule starts at its next set time; a time that has already passed that day is not made up.

### Medication
Choose View > Medication, or press Ctrl+M. The window stays open next to the board. Names and doses are only shown there, never on the board or in the tray.
- **Today:** open doses have Taken and Skip buttons, and medication taken as needed has Take. Click a dose to correct it, or to answer one that is not due yet.
- **All medication:** click one to edit it. Its "..." menu, also on right-click, has Refilled, Pause, Stop taking it, and Delete. What is left turns red when it runs low.
- **History:** a year by day, for all medication or one. Click a line to correct it.
- **Times** are typed with am or pm, such as "8:30 pm", or as "20:30". A time that could be morning or evening is not accepted.
- **Reminders** come from the phone, and only for medication it has synced. The PC never reminds you.
- **"No answer yet"** means that a dose's time has passed, but the phone has not synced since, so it may have an answer. After the next sync it shows Taken, Skipped, or Missed.
- Times follow the clock of the PC, so set the PC and the phone to the same time zone.

### Autorun
Run only fills in a prompt: you still send it yourself, and approve what Claude does. Autorun sends it for you, in the background, without opening Visual Studio Code.

**Turn it on:** choose File > Settings, then "Autorun...". Both switches start off, and each asks you to confirm that you understand what Claude may do.
- **Autorun on this PC** shows an Autorun button beside Run.
- **Autorun prompts from the phone** lets every paired phone start prompts on this PC, answer Claude, and stop runs. It can only be changed here. The PC checks it again before each run.
- **Model for every autorun** is Claude Code's own setting, or Fable, Opus, Sonnet, or Haiku.

**What Claude may do:**

| Step type | Files | Commands |
|---|---|---|
| Code, or no type | Changes, moves, and deletes files in the project folder without asking | Those that your Claude Code settings allow, and simple file commands |
| Scope or Audit | No editing tools, unless you turn on "Allow edits" for an answer | Those that your Claude Code settings allow |

- Any other command is refused. The run goes on without it, and the result lists what was refused. To let Claude build and test, allow those commands in Claude Code first, for example `Bash(dotnet build:*)` and `Bash(dotnet test:*)` under `permissions.allow` in the project's `.claude/settings.json`.
- An allowed command can change files too, also in a Scope or Audit step.
- Nothing is committed, undone, or ticked for you. If there were uncommitted changes before the run, the result says so. It also lists the files that are uncommitted afterwards.
- The folder must be trusted in Visual Studio Code.

**How it runs:**
- Each run is a new conversation. Runs in the same project folder wait for each other, and up to three projects run at the same time.
- A run stops after 60 minutes, or when you choose Stop on the PC or the phone. Changes made so far stay.
- The PC stays awake during a run. Closing Task Board to the tray leaves runs going. File > Exit asks first, then stops them. After a crash or shutdown the step shows "Interrupted".
- The PC notifies you when a run ends. Click the notification to open the step. Claude Notifier stays quiet for these runs.
- Runs count towards the limits of your Claude plan.

**Result and answers:** open a step's prompt to see the state of its last run, the conversation, and a box to answer in. An answer continues the same conversation. "Allow edits" counts for one answer. A new run replaces the conversation, and only the last 20,000 characters are kept; Claude Code keeps all of it.

### Import and export
- **File > Import...** adds cards and daily tasks as copies, and can replace the daily schedule. You choose which parts to import.
- **File > Export...** saves the board to a JSON file. Medication and autorun conversations are never included.
- An older version of the app refuses to import a board file made with support for medication.

### Settings, tray, and closing
- File > Settings also has "Run on startup" and "Minimize to tray when closed".
- "Autorun..." in File > Settings is described under [Autorun](#autorun).
- "Saved phrases..." in File > Settings adds, changes, and removes your own phrases, and sets which are on by default. You can change the text of the set phrases for Scope, Code, and Audit, and "Restore original" in the "..." menu brings the first wording back. They cannot be renamed or removed.
- When there is medication, File > Settings shows how many there are, without showing any of them. "Delete it everywhere..." deletes all medication and its history after you confirm; the phone deletes it the next time it syncs and stops reminding you.
- With the tray option on, closing the window hides the app in the tray. File > Exit always quits.
- View > Status bar shows or hides the status bar. It is always shown when the app starts.
- Help > About shows the version.

## Phone app

### Board
- TODO, DOING, and DONE are tabs, each with its card count. Swipe from the tab bar or a screen edge, or tap a tab, to change column.
- Swipe a card right to move it forward and left to move it back. Drag the handle at its right to move it up or down among the cards of its priority, or anywhere in DONE. The daily tasks can be put in order the same way.
- Tap a card to view it and its steps, or tap + to add one. Tap Edit in the view to change the card.
- In the card view, type a step and tap Add. On a card with a GitHub repository you can also set its version and choose Scope, Code, Audit, or None, as on the PC. Tap a step to tick it. Drag the handle at its right to move it. Its "..." menu edits, moves, or deletes it (deleting asks first) and adds a prompt. The Prompt button shows a step's prompt, with Copy, Edit, and "Run on PC" buttons, and when it was last run.
- "Run on PC" queues the prompt for the PC, which gets it at the next sync. The step's button then reads "Queued"; tap "Queued - cancel" to take it back.
- **Autorun** sends the prompt to Claude Code on the PC and runs it there. The button only shows when "Autorun prompts from the phone" is on, on the PC. Before anything is sent, the app shows the project folder and whether Claude may edit files. A card without a project folder cannot be sent.
  - The phone stays connected until the run ends, with a permanent notification, also when background sync is off. Then it notifies you; tap the notification to open the step. A locked phone shows only the result, such as "Prompt finished", not what it was about.
  - The opened prompt shows the state, the conversation, and a box to answer in, as on the PC. Stop ends the run.
  - A prompt that reaches the PC more than an hour late, for example because the PC was off, is not run. It waits in the PC's list of queued prompts. A late answer has to be sent again.
- Add prompt starts with the step's text and the phrases that are on by default. In the step editor, tick saved phrases to add them to the end of the prompt, or save a new phrase.
- Delete is a button in the editor. Undo is offered for 5 seconds; leaving the app during that time keeps the card.
- Tap a web or GitHub link in the card view, or use its Open button in the editor; you are asked whether to use the browser or stay in the app. File and folder paths can be seen and edited but not opened.
- The status chip shows the sync state. Tap it for help or details when something is wrong. Pull down or tap Sync now to sync at once.
- The medication button in the board's toolbar opens your medication. You can have up to 50 medications, each with up to 12 reminder times.
- Medication reminders come from the phone itself, so they work without the PC and with background sync off. They are planned again after the phone restarts or the app is updated. Tapping a medication notification opens your medication.
- When the board holds medication added on the PC, on another phone, or before the app was installed again, the app asks whether to remind you on this phone.

### Settings
Open Settings from the board's toolbar. It has:
- pairing, unpairing, and the phone's name
- background sync and live sync
- medication reminders on this phone, and the time to be told when medication runs low (10:00 AM by default)
- the daily schedule, and "Change daily tasks" to add, edit, and delete daily tasks
- "Change saved phrases" to add, change, and remove your own phrases, set which are on by default, and change or restore the text of the set phrases
- whether autorun is on for this phone (it is changed on the PC)
- categories, to add or remove (cards that use a removed category keep it)
- help with Tailscale

The phone changes the daily tasks and schedule, but only the PC adds them to TODO.

### Home screen widget
Long-press the home screen, choose Widgets, and add the Task Board widget. Then choose its column and how solid its background is (40% to 100%). You can add several, each with its own column.
- **Size:** drag its edges to resize it. The smallest shows the number of cards and how many are overdue, a wider one lists the titles, and a taller one adds the date and steps.
- **Tap** a card to open it, the top bar to open its column, or + to add a card. If an editor is open in the app, it stays open and the tap does nothing else. Nothing can be changed from the widget itself.
- **DONE** lists the first 20 cards. The last row opens the app for the rest.
- **Up to date:** it follows the phone's board, so changes from the PC show after the next sync. After a day without a sync, it shows when the phone last synced.
- **Change it later:** on Android 12 and newer, long-press the widget and choose its settings. On older versions, remove it and add it again.
- **Lock screen:** on Android 16 and newer the widget asks not to be offered for the lock screen. Medication is never shown on it.

### Background sync
The phone always syncs while the app is open. To sync while it is closed, turn on these switches in Settings (both start off):
- **Sync in the background** syncs about every 15 minutes. Android asks whether to allow notifications (Android 13 and newer) and whether the app may always run in the background. Sync still works if you refuse, but you get no notifications, or Android may delay or stop it.
- **Live sync** syncs changes as they happen. It needs background sync to be on, uses more battery, and shows a permanent notification. It starts again by itself after the phone restarts, which can take a minute or two.

While the app is closed, it notifies you when:
- the PC adds daily tasks to TODO
- other new cards arrive from the PC
- syncing needs you: the phone must be paired again, an app needs updating, the board is too large, or the PC has been out of reach for a day

Each kind can be silenced separately in Android's settings. Turning off "Sync in the background" stops all of it. Notifications about prompts that you sent with Autorun do not depend on it, and also show while the app is open.

## Set up sync
1. Install Tailscale on the PC and the phone, and sign in to the same account on both.
2. On the PC, choose File > Sync... and turn "Sync server on". The default port is 47820.
3. Run the `tailscale serve` command shown in that window. The server itself listens only on the PC, and this command makes it reachable on your tailnet.
4. Choose "Pair a phone" to show a one-time code, valid for 5 minutes, with a QR code when the PC's tailnet name is known.
5. On the phone, open Settings and scan the QR code, or type the PC name and code and tap Pair.

The Sync window also lists paired phones, which you can revoke, and the last 50 sync events.

**Good to know**
- A phone pairs with one PC at a time. When you pair with a different PC, you choose whether to merge the phone's cards or wipe its board and medication first. Unpairing keeps the board on the phone.
- The PC and the phone must use the same sync protocol. Version 1.7.0 and later does not sync with earlier versions, so update both.
- Edits are merged field by field, so changes to different fields of the same card are both kept. If both sides change the same field, the later change wins. Steps are merged one by one in the same way, so steps added or ticked on either side are kept.
- Each medication and dose record is merged as a whole, and the later change wins, except that removing a medication wins over any edit. If a medication changed on another device while you were editing it, saving asks whether to load the newer version or save yours.
- The phone takes the PC's time during sync, so a wrong phone clock does not decide conflicts.
- Replaced values and rejected records are logged on the PC in `sync-log.json` for 30 days. Replaced medication values are not logged.

## Where data is kept
- **PC:** `%AppData%\TaskBoard`. `board.json` holds the board, including medication, and `settings.json` holds this PC's settings, which are never synced.
- **Phone:** the app's private folder. The pairing token is kept in Android's secure storage. Uninstalling the app deletes the phone's board and medication.

## Development

Install the .NET 10 SDK. The phone app also needs the MAUI Android workload, a JDK, and the Android SDK:

```bash
dotnet workload install maui-android
```

Run the desktop app:

```bash
dotnet run --project src/TaskBoard.Desktop/TaskBoard.Desktop.csproj
```

Build and test everything except the phone app:

```bash
dotnet build TaskBoard.NoMobile.slnf -c Release
dotnet test TaskBoard.NoMobile.slnf -c Release --no-build
```

Build the phone app and start it on a connected device or emulator:

```bash
dotnet build src/TaskBoard.Mobile/TaskBoard.Mobile.csproj -f net10.0-android -t:Run
```

Build an APK:

```bash
dotnet publish src/TaskBoard.Mobile/TaskBoard.Mobile.csproj -f net10.0-android -c Release -o output/apk
```

An APK installs over an earlier one only if both were signed with the same key. A local build uses your debug key.

### CI
GitHub Actions (`.github/workflows/ci.yml`) runs on pushes to `main` or `master`, on version tags (`v*`), and on pull requests. It builds and tests the Windows projects, and builds the signed APK as the `task-board-apk` artifact, which GitHub deletes after 90 days.

The APK is signed with the project's own key when these repository secrets are set: `ANDROID_KEYSTORE_BASE64`, `ANDROID_KEY_ALIAS`, `ANDROID_KEY_PASSWORD`, and `ANDROID_KEYSTORE_PASSWORD`. Without them a branch build uses a new debug key each time, and a version tag build fails. Keep a backup of the keystore and its password: without them no later APK can update an installed one.

### Release
1. Raise the versions as described below, commit, and push.
2. When CI passes, download `task-board-apk` and try that APK on a phone.
3. Tag the commit, push the tag, and attach the APK to the GitHub release.

### Versions
The version for all projects is in `Directory.Build.props`. For each phone release, also raise `ApplicationVersion` in `TaskBoard.Mobile.csproj` by one.

## Project structure

| Folder | Contents |
|---|---|
| `src/TaskBoard.Core` | Shared by both apps: board data, saving, merging, sorting, the daily schedule, medication, and the sync client |
| `src/TaskBoard.Core/ViewModels` | The phone app's screen logic and the card view's, step editor's, saved phrases', and medication logic for both apps, kept here so it can be tested without a phone |
| `src/TaskBoard.Desktop` | Windows Forms app: windows, card controls, theme, tray, and the sync server's controls |
| `src/TaskBoard.Mobile` | .NET MAUI Android app: pages, swipe handling, background sync, the home screen widget, medication reminders, notifications, link opening, and token storage |
| `src/TaskBoard.Server` | ASP.NET Core sync server, hosted inside the desktop app: pairing and the `/api/v1` endpoints |
| `tests/TaskBoard.Core.Tests` | Tests for board data, merging, and the schedule |
| `tests/TaskBoard.Server.Tests` | Tests for pairing, the server, and the sync client |
| `tests/TaskBoard.ViewModels.Tests` | Tests for the screen logic, pairing, and sync control |

Good places to start:
- `BoardStore.cs` (Core): the one owner of the board; every change goes through it.
- `BoardMerger.cs` (Core): the merge rules.
- `SyncClient.cs` (Core) and `SyncServer.cs` (Server): the two ends of sync.
- `MainForm.Board.cs` (Desktop): what the desktop does with cards and daily tasks.
- `BackgroundSync.cs` (Mobile, `Platforms/Android`): starts and stops the periodic job and the live sync service.
- `WidgetBoard.cs` (Core) and `BoardWidget.cs` (Mobile, `Platforms/Android`): what the home screen widget shows, and how it is drawn.
- `Autorun.cs` (Core): the order, limits, and checks of autoruns. `ClaudeRunner.cs` (Desktop) starts Claude Code for it.
- `SyncNotices.cs` (Core): decides what the phone notifies you about.
- `MauiProgram.cs` (Mobile): how the phone app is put together.
