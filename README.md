A small Windows app (C# / .NET 10 WPF) that keeps your Claude Code sessions in named, coloured groups, saves your whole set as a snapshot and opens it again in one click, each in its own PowerShell window or Windows Terminal tab, resuming the same conversation. It shows your recent sessions and the ones running now, and has a Terminals tab for your other terminal windows (other CLI agents, dev servers, plain shells), so they can go in a snapshot too. It comes with a Claude Code plugin: a skill and commands Claude can use itself to list your sessions, save a snapshot and open the app.

## A quick look

<p align="center">
  <a href="docs/screenshots/current.png"><img src="docs/screenshots/current.png" alt="The Current tab: two coloured groups, Apps and Research. Each session shows its name, last message, folder, model, effort, context in use and status, with a Show or Open button. New session, New group and Save snapshot are at the bottom right." width="100%"></a><br>
  <sub><b>Current</b>: the sessions running now, and everything in your named, coloured groups, open or closed.</sub>
</p>

<table>
  <tr>
    <td width="50%" valign="top">
      <a href="docs/screenshots/snapshots.png"><img src="docs/screenshots/snapshots.png" alt="The Snapshots tab: four saved snapshots on the left, and the selected snapshot's sessions on the right, in the same groups, with a Show or Open button for each and Open 1 closed at the bottom right"></a><br>
      <sub><b>Snapshots</b>: save a set of sessions and open the closed ones again in one click.</sub><br><br>
      <a href="docs/screenshots/terminals.png"><img src="docs/screenshots/terminals.png" alt="The Terminals tab: a PowerShell window running a server, one at the prompt and a Codex CLI session, each with its folder and how long it has been open"></a><br>
      <sub><b>Terminals</b>: other agents, dev servers and shells, which can go in a group or a snapshot too.</sub>
    </td>
    <td width="50%" valign="top">
      <a href="docs/screenshots/recent-light.png"><img src="docs/screenshots/recent-light.png" alt="The Recent tab in light mode: a search box, 24 hours, 3 days, 7 days and 30 days buttons, and a list of sessions with tick boxes, folders, models and when each was last used"></a><br>
      <sub><b>Recent</b>, in light mode: sessions from the last 24 hours to 30 days, ready to tick and open.</sub><br><br>
      <a href="docs/screenshots/current-search.png"><img src="docs/screenshots/current-search.png" alt="The Current tab with a search for weather: one of 11 rows matches, a session with weather highlighted in its name and folder"></a><br>
      <sub><b>Search</b>: Current, Recent and Snapshots filter as you type, with the match highlighted.</sub>
    </td>
  </tr>
</table>

<table>
  <tr>
    <td width="33%" valign="top">
      <a href="docs/screenshots/new-group.png"><img src="docs/screenshots/new-group.png" alt="The New group box: a name, six colours, a list of sessions to tick and an option to add new sessions from the same folders"></a><br>
      <sub><b>New group</b>: a name, a colour and which sessions belong.</sub>
    </td>
    <td width="33%" valign="top">
      <a href="docs/screenshots/help.png"><img src="docs/screenshots/help.png" alt="The Stowdeck help window, open on Groups"></a><br>
      <sub><b>Help</b>: the <b>?</b> button or F1 explains each tab.</sub>
    </td>
    <td width="33%" valign="top">
      <a href="docs/screenshots/settings.png"><img src="docs/screenshots/settings.png" alt="Part of the Settings window: the theme, and whether sessions open in PowerShell windows or Windows Terminal tabs"></a><br>
      <sub><b>Settings</b>: the theme and where sessions open, among others.</sub>
    </td>
  </tr>
</table>

The session names, messages and folders in these screenshots are made-up examples.

## What it does

| Feature | What you get | Where |
|---|---|---|
| **See what's running** | Every running Claude Code session with its title, folder, last message, model, effort, context in use and status (*working*, *needs you*, *idle*…), refreshed every 10 seconds. | [Current tab](#current-tab-whats-running-now) |
| **Groups** | Keep sessions and terminals together under a name and a colour. A group stays until you delete it, lists its closed sessions too, and can take in new sessions from a folder by itself. | [Groups](#groups) |
| **Show** | Bring an open session's window to the front, restoring it if it's minimised. | [Showing an open session](#showing-an-open-session) |
| **Open past sessions** | Sessions from the last 24 hours to 30 days, newest first. Tick some and open them, each resuming its conversation. | [Recent tab](#recent-tab-open-past-sessions) |
| **Snapshots** | Save a set of sessions (and terminals) with a name and notes, for example at the end of the day, and later open one group or everything that's closed. | [Snapshots](#snapshots-save-and-open-a-set-of-sessions) |
| **Other terminals** | Lists terminal sessions that aren't Claude Code (Codex CLI, Gemini CLI, Aider, Copilot CLI, `npm run dev`, plain shells) with their folder, command and uptime, so you can save them in a snapshot too. | [Terminals tab](#terminals-tab-other-agents-programs-and-shells) |
| **Safe opening of saved terminals** | A saved terminal opens in its folder. Its command runs again only after you've seen the exact text, and commands that look destructive start unticked with a warning. | [Opening saved terminals](#opening-saved-terminals) |
| **Search** | Filter Current, Recent and Snapshots as you type, by name, folder, group, git branch and notes, and optionally inside the conversations, with the matches highlighted. | [Searching](#searching) |
| **Clean-up warning** | Sessions in groups and snapshots say when Claude Code is about to delete their conversation. | [Clean-up warning](#clean-up-warning) |
| **Names** | Give a session your own name. It's shown on every tab and becomes its window or tab title. | [Naming sessions](#naming-sessions) |
| **New session** | Start a fresh Claude Code session in a recent or chosen folder, optionally with a name, a model and an effort level. | [Starting a new session](#starting-a-new-session) |
| **Project tools** | Each row's **⋯** menu (or a right-click) opens the project's folder, VS Code, GitHub page, Remotion Studio or dev server, showing only what applies. A running Studio or dev server is offered in your browser instead of a second copy. | [Project tools](#project-tools-folder-editor-github-page-or-dev-server) |
| **Uncommitted work** | A project's folder says when it has uncommitted or unpushed git work, with the details on hover. Checked in the background, so the list never waits. | [Uncommitted and unpushed work](#uncommitted-and-unpushed-work) |
| **Built-in help** | A **?** button next to Settings (or F1) explains each tab and how to use it, opening on the tab you're on. | [Using Stowdeck](#using-stowdeck) |
| **Light and dark mode** | Follows Windows' light or dark app mode, or pick Light or Dark. The sun/moon button at the top switches in one click. | [Light and dark mode](#light-and-dark-mode) |
| **Windows integration** | PowerShell windows or Windows Terminal tabs (one window per group), Start with Windows (in the tray), a Start menu shortcut. | [Settings](#settings) |
| **Version footer** | Shows the build, warns when your clone has newer app changes than your installed copy, and checks the .NET runtime. | [Reading the version footer](#reading-the-version-footer) |
| **Command line and skill** | List running, recent and saved sessions or save a snapshot from a terminal, or just ask Claude Code. | [Command line](#command-line), [Claude Code skill](#claude-code-skill) |
| **Claude Code plugin** | The skill plus `/stowdeck:` commands to list running and recent sessions, list snapshots, save a snapshot with a note, and open the app. | [Claude Code plugin](#claude-code-plugin) |
| **MCP connector** | A local MCP server for Claude Desktop and Claude Code with the same actions as tools, plus resuming one session. Plain-text results, no network. | [MCP connector](#mcp-connector-claude-desktop-and-claude-code) |
| **Safety** | Opens and shows windows only when you click, all of it logged, no command injection, read-only towards Claude Code and towards the processes it inspects. | [Safety](#safety) |

## Install / Update

Used this app under its old name? Your settings and snapshots move over by themselves: see [The name](#the-name).

You need Windows 10 or 11 (64-bit). No admin rights are needed.

### Download

The [latest release](https://github.com/Ablation-Lab/stowdeck/releases/latest) offers the same app in three ways. None of them needs .NET installed: it's built in.

- **`Stowdeck-<version>-setup.exe`, the installer: the one for most people.**
  - It installs Stowdeck for you only, with no admin password, into `%LOCALAPPDATA%\Programs\Stowdeck`. That's the folder `install.cmd` uses, so it upgrades a copy installed that way in place.
  - It adds a Start menu shortcut, a desktop shortcut if you tick it, and an entry in **Settings > Apps** to uninstall it. At the end you can start Stowdeck straight away.
  - To update, run the newer installer. Close Stowdeck first (tray icon > **Exit**): setup won't run while it's open. Start with Windows keeps working.
  - Uninstalling removes the app, its shortcuts and its Start with Windows entry, and keeps your settings, session names, groups and snapshots in `%APPDATA%\Stowdeck`.
- **`Stowdeck-<version>-portable.zip`, to run it without installing.**
  - Unblock the zip first (right-click it > **Properties** > tick **Unblock**), unzip it, then double-click `Stowdeck.exe`.
  - `README-portable.txt` inside explains where your data is kept and how to update and remove it.
- **`Stowdeck.exe`, the single exe.**
  - The same self-contained file on its own. Put it in `%LOCALAPPDATA%\Programs\Stowdeck` (create the folder) and run it.
  - To add a Start menu shortcut, run `Stowdeck.exe --install-shortcut` in that folder.

All three keep their data in `%APPDATA%\Stowdeck`, and only one copy of Stowdeck runs at a time. The Claude Code plugin and skill look for the app in `%LOCALAPPDATA%\Programs\Stowdeck`, where the installer puts it.

**SmartScreen:** the downloads aren't code-signed, so the first time you run one, Windows SmartScreen may say "Windows protected your PC". Choose **More info**, then **Run anyway**. The release page lists each file's SHA-256 if you want to check your download.

With the zip or the single exe, Settings says the copy isn't installed. That's expected, and you can ignore it. To update either one, close Stowdeck (tray icon > **Exit**), then replace the exe with the newer one. The version footer doesn't check for new releases.

### Or build from source

Building from source needs the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

1. Get this repository onto your PC, for example with `git clone`.
2. In the repository folder, double-click **install.cmd**.
3. If Stowdeck is already running, you're asked whether to close it. It's closed cleanly, never killed, and the install carries on.
4. The installer builds the app and installs it for you only, in `%LOCALAPPDATA%\Programs\Stowdeck`. It also adds a Start menu shortcut and installs the [Claude Code skill](#claude-code-skill) into `%USERPROFILE%\.claude\skills\stowdeck` (or under `CLAUDE_CONFIG_DIR` if you've set it). That's the only thing the installer puts in Claude Code's folder, and it replaces the `SKILL.md` and `stowdeck.ps1` of any skill already in a folder with that name.
5. At the end, you're asked whether to open Stowdeck. The window then waits for a key press, so you can read what happened, including any error.


**Open it:** Start menu > **Stowdeck**.

**Start it when you sign in:** in Stowdeck, click the gear button and tick **Start with Windows**. If Start with Windows already points at a different copy of the app, the installer offers to switch it to the installed one.

**Options:** to use these, run `install.cmd` from a terminal in the repository folder, followed by the switch:
- `install.cmd -NoSkill` skips the Claude Code skill.
- `install.cmd -NoStartMenu` skips the Start menu shortcut.
- `install.cmd -Destination D:\Tools\Stowdeck` installs to another folder you own. If you use the skill or the plugin, add that folder to your `PATH` so they can find it.

**Update:** pull the latest changes (for example `git pull`), then double-click **install.cmd** again. It offers to close the running copy first. The version footer doesn't look online: it compares your installed copy with your local clone, so it turns red with **update available** after you've pulled newer app changes (commits under `src/Stowdeck`) and haven't reinstalled yet.

**Please don't:**
- **Copy the build folder by hand** (`src\Stowdeck\bin\...`). Every build replaces it, so a copy running from there blocks updates, and the app will tell you it isn't installed.
- **Install under Program Files.** That needs admin rights and updates would fail, so the installer refuses.

**Uninstall:**
1. In Stowdeck's Settings, untick **Start with Windows** and **Start menu shortcut**. This removes the startup entry (under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`) and the shortcut (`%APPDATA%\Microsoft\Windows\Start Menu\Programs\Stowdeck.lnk`).
2. Close Stowdeck: right-click its tray icon and choose **Exit**, or close the window.
3. Delete the app folder, `%LOCALAPPDATA%\Programs\Stowdeck`.
4. Delete the skill folder, `%USERPROFILE%\.claude\skills\stowdeck`.
5. Optionally, delete `%APPDATA%\Stowdeck`, which holds your snapshots, groups, session names, settings, logs and cache (the `cache` folder holds Microsoft's .NET release information for the footer). Keep it if you use Stowdeck Building: it keeps its names and groups there too.

**Developing:** run `dotnet build`, then `dotnet test`. The development build is at `src\Stowdeck\bin\Debug\net10.0-windows\win-x64\Stowdeck.exe`. For everyday use, install it with `install.cmd`. You can also run `install.ps1` directly (`powershell -ExecutionPolicy Bypass -File install.ps1`). Without `-Interactive` it doesn't prompt; it stops with a message if Stowdeck is running. To build the three release downloads (installer, portable zip and single exe) into `installer\out`, run `powershell -ExecutionPolicy Bypass -File installer\build.ps1` on a clean working tree; it needs [Inno Setup 6](https://jrsoftware.org/isinfo.php) and prints each file's size and SHA-256. To test install, upgrade and uninstall without touching your own install, build test installers with `installer\build.ps1 -UpgradeTest` (they go in `installer\out\test`) and run `installer\test-upgrade.ps1`.

## Using Stowdeck

Open **Stowdeck** from the Start menu. The window has four tabs at the top, **Current**, **Recent**, **Snapshots** and **Terminals** (**Ctrl+1** to **Ctrl+4**). Beside them are the counts, a refresh button (**F5**), the light/dark button, a **?** for built-in help (**F1**) and a gear for Settings. The help opens on the topic for the tab you're on. The bottom bar is the same on every tab: the version on the left, then **New session…** and that tab's own buttons. Each row has one button, **Show** or **Open**, and a **⋯** menu with everything else; right-clicking the row opens the same menu. Hover over any row to see its full folder path, session ID and last message. Stowdeck remembers the window's size and position, the tab you were on and Recent's time range.

### Current tab: what's running now

1. Open the **Current** tab. It's the one shown the first time the app starts.
2. Read each row:
   - **Dot:** amber while Claude is working, blue when it needs you (the row is tinted too), a hollow grey ring when it's idle. A closed session has none.
   - **Bold label:** your name for the session if you've given it one (see [Naming sessions](#naming-sessions)). Otherwise it's the session's own title, or the folder name if that title is missing or generic (such as "Continuing previous session").
   - **Second line:** the last message you sent in that session. If a message starts with a line like `Terminal: my-app (Stowdeck)`, that line is left out here but kept in the tooltip and in search.
   - **Folder:** the project folder, with [uncommitted or unpushed work](#uncommitted-and-unpushed-work) under it.
   - **Model:** the model and effort level of the latest reply, such as "Opus 5.6 · high", and under it how much context that reply was given, such as "312k context". See [Model, effort and context](#model-effort-and-context).
   - **Status:** *working*, *needs you* (waiting for you, for example at a permission prompt), *idle*, *shell* (running a background shell command, such as a dev server), *starting* (just launched) or *unmatched*, and for how long. Rarely, it's *unknown* or another word: a status Claude Code reported that Stowdeck doesn't recognise, shown as reported.
3. An *unmatched* row is a `claude` process that isn't in Claude Code's session registry, for example one sitting at the "trust this folder" prompt. It's shown so nothing is hidden, but it has no session ID, so it can't be saved as a resumable session or put in a group.
4. The list refreshes itself every 10 seconds while this tab is showing and the window isn't minimised. Click the refresh button or press **F5** to update it straight away; its tooltip says when it last did. A refresh never moves a row: outside groups the newest start comes first, and in a group sessions stay in the order they were added.
5. To go to a session's window, see [Showing an open session](#showing-an-open-session). To keep sessions together, see [Groups](#groups).

In a narrow window the folder column goes first, then the context line. The name and status always stay.

### Model, effort and context

- **Model:** from the latest reply in the main conversation. Subagents' replies and messages Claude Code writes itself don't count. The name is worked out from the model's ID, so new models work without an update, and an ID of an unfamiliar shape is shown as it is.
- **Effort:** the level Claude Code recorded on that same reply. If it recorded none, only the model is shown. It's never filled in from your settings.
- **Context:** the reply's input tokens, including the cached ones. There's no percentage, because the size of the model's context window isn't in the file.
- Hover over the column for the full model ID, the time of that reply and the exact token count. As it describes the latest reply, a change of model shows after the next one.
- The column is blank until there's a reply, and for a very large conversation whose last 1 MB has no reply in it.

### Groups

A group is a named, coloured set of sessions and terminals. It stays until you delete it, and a session is in one group at most.

**Make a group**
1. On the **Current** tab, select the sessions you want (**Ctrl**-click and **Shift**-click select several). You can also skip this and tick them in step 3.
2. Click **New group…**.
3. Give it a name, pick a colour, and check the ticked sessions.
4. Optionally, tick **When they start in …** under **Add new sessions by themselves**. New sessions that start in exactly those folders, not in folders inside them, then join the group. Sessions that were there before aren't pulled in.
5. Click **Create group**.

**Move sessions and terminals**
- Right-click a row (or click **⋯**), point to **Move to group** and choose one, **New group…** or **Take out of group**. With several rows selected, it moves them all. It works on the **Current**, **Recent** and **Terminals** tabs.
- A group you choose by hand always beats a folder rule, and a session you take out by hand isn't added back by one.
- A terminal in a group shows under its heading on **Current** as well as on **Terminals**. Opening it again shows the exact command first, as for a [saved terminal](#opening-saved-terminals).

**On the Current tab**
- Groups come in your order, then **Not in a group**. Each heading shows what's open and closed. Click it to fold it: it then lists its sessions' names, and says how many are working or need you. **Fold all groups** folds or unfolds every group.
- Closed sessions stay listed in grey with an **Open** button. **Open 2 closed** on the heading opens all of them. Sessions a folder rule added leave the list when they've been closed for 7 days; ones you added by hand stay.
- If a closed session's conversation file has gone, the row says **Can't resume: its conversation file has gone** and its button is **Remove**, which takes it out of the group.
- **Save** saves just that group as a [snapshot](#snapshots-save-and-open-a-set-of-sessions).
- The heading's **⋯** menu has **Rename and edit…**, **Move up**, **Move down** and **Delete group…**. Deleting a group asks first, and never touches its sessions: open windows stay open and every conversation is kept.
- When a session continues under a new ID, the new one takes its place in the group, and keeps the name you gave it.

**In Windows Terminal,** each group opens in its own window, with a tab per session in the group's colour. See [Settings](#settings).

Groups are kept in `%APPDATA%\Stowdeck\groups.json`. If that file can't be read, Stowdeck says so, goes on showing the groups it read before, and leaves the file as it is until you've corrected or moved it. If just one group in it can't be used, that one is left out, with a message, and stays in the file.

### Showing an open session

1. Find the session's row on the Current, Recent or Snapshots tab.
2. Click **Show**, double-click the row, or select it and press Enter. Its window comes to the front, restored if it was minimised.
3. If it's one of several tabs in a Windows Terminal window, that window comes to the front and a message names the tab to look for. Stowdeck doesn't switch tabs: Windows Terminal gives no dependable way to tell which tab is which.

If the window can't be found, for example because the session runs in an editor's built-in terminal, you're told so and nothing is opened. What Show can and can't do to a window is under [Safety](#safety).

### Clean-up warning

When it starts, Claude Code deletes conversations that haven't been used for a while: 30 days, unless `cleanupPeriodDays` in your Claude settings says otherwise. From 5 days before that, closed and idle sessions in groups, and closed ones in snapshots, say so, for example "Claude Code may delete this conversation in 3 days". To keep one, open it and send a message, or raise `cleanupPeriodDays`. Stowdeck only reads that setting (from the `settings.json` in your Claude folder); it never changes it. It goes by when the conversation file last changed.

### Opening a session

The same steps work on the Current, Recent and Snapshots tabs.

1. Find the closed session's row.
2. Click **Open**, double-click the row, or select it and press Enter.
3. The session opens in its project folder and runs `claude --resume <session-id>`, so you're back in the same conversation. It opens as a PowerShell window or a Windows Terminal tab, depending on [Settings](#settings). If you've named the session, the window or tab is titled with that name.

To open a second window on a session that's already open, choose **Open a second copy…** in its **⋯** menu. You're asked first, and Enter cancels, because two windows writing to one conversation can mix up its history. You're asked too if the session was opened less than a minute ago, here, through Claude or by Stowdeck Building, and can't be seen running yet.

When a session is skipped, a message lists it with the reason. The reasons are:
- No folder was recorded for it.
- Its folder no longer exists.
- Its conversation file has gone, so it can't be resumed.
- Its conversation file belongs to a different folder than the one recorded.
- The folder path can't be used safely: it contains a double quote or a control character, isn't a full path, isn't a valid path, or contains invalid Unicode.
- The session ID isn't a valid ID (for example, in a hand-edited snapshot).
- The folder is a network (`\\server\…`) path and Claude Code is installed through npm (`claude.cmd`), which can't start in network folders.
- It was opened less than a minute ago by Stowdeck, Claude or Stowdeck Building, or while Stowdeck was asking you something.
- Another program was busy with Stowdeck's files for two seconds, so it wasn't clear whether it's being opened already. Try again.

If **Windows Terminal tab** is chosen but Terminal isn't installed, sessions open as PowerShell windows instead, and a message says so.

A snapshot entry saved without a session ID opens a new Claude Code session in that folder.

### Naming sessions

Give any session your own name, so it's easy to spot, for example "Login fix" instead of "Continuing previous session".

1. Right-click the session's row (on the Current, Recent or Snapshots tab), or click its **⋯** button, and choose **Rename…**. Or select the row and press F2.
2. Type a name and click **OK**.
3. The name becomes the row's bold label on every tab. The session's own title moves to the tooltip (hover over the row).
4. When you open the session, its window or tab is titled with the name. To keep it there, Claude Code's own title updates are switched off for that window, so it doesn't show Claude's busy indicator in the title. Unnamed sessions keep Claude's live title.
5. To go back to the session's own title, right-click the row and choose **Clear name**, or rename it to an empty name.

**Copy name** in the same menu (or **Ctrl+C**) copies the names of the selected rows.

Names are stored only in Stowdeck's own file, `%APPDATA%\Stowdeck\nicknames.json`, keyed by session ID. Claude Code's files are never changed. A snapshot keeps the name each session had when you saved it. A row needs a session ID to be named, so *unmatched* rows can't be.

If that file can't be read, because it's damaged or another program has it open, Stowdeck says so above the list on the Current tab. It goes on showing the names it read before, and never writes over the file. When a conversation goes on under a new ID, your name for it goes along.

Names you give a session inside Claude Code itself (its rename command, or `claude --name`) are already shown as that session's title.

### Starting a new session

1. Click **New session…** in the bottom bar.
2. Pick the project folder:
   - Click one under **Recent project folders** (folders of running and recent sessions), or
   - Click **Browse…** to choose any folder, or type its full path.
3. Optionally, type a **Name**.
4. Optionally, choose a **Model** (Fable, Opus, Sonnet or Haiku: the latest of each, as Claude Code picks it) and an **Effort** (Low to Max). **Default** leaves it to Claude Code. If the model doesn't have the effort level you chose, Claude Code uses the next lower one it does. If Windows has an environment variable `CLAUDE_CODE_EFFORT_LEVEL`, it wins, and the box says so. Set in Claude Code's own settings it wins too, but the box doesn't know about that.
5. Click **Start**. A fresh Claude Code session starts in that folder, as a PowerShell window or Windows Terminal tab depending on [Settings](#settings).
6. If you gave a name, the window or tab is titled with it, and the session has it as soon as it appears under **Current** (usually within a few seconds). If it hasn't appeared after five minutes, Stowdeck says so: it may be waiting for an answer in its window.

If the folder doesn't exist, the dialog says so and nothing starts.

### Recent tab: open past sessions

1. Open the **Recent** tab. It lists sessions from Claude Code's session files, newest first, including ones that are no longer running.
2. Next to **Active in the last:**, choose how far back to look: **24 hours**, **3 days**, **7 days** or **30 days**.
3. Tick the sessions you want. You can also select rows and press Space, or click **Select all from today**, which ticks today's sessions and unticks the rest. **Clear** unticks everything.
4. Click **Open selected (n)**. Each ticked session opens as in [Opening a session](#opening-a-session).
   - If some are already open, you're asked what to do: **Open the closed ones** (what Enter does), **Open all anyway**, which gives you second copies, or **Cancel**.
   - If more than 10 would open, you're asked to confirm first.
5. To keep this selection for later instead, click **Save snapshot…** (see below).

Each row shows the folder, the model and context, whether the session is running or closed, and when it was last active. A running session's button is **Show**.

### Searching

The search box on the **Current**, **Recent** and **Snapshots** tabs filters the list as you type (**Ctrl+F** jumps to it).

- **What finds a session:** its name (your name for it, or its title), its project folder, its group, its git branch (the one Claude Code recorded for the session, and the folder's branch now), and the notes you saved with it in snapshots.
- **What finds a snapshot:** its name and note, and the names, folders, notes and groups of everything in it.
- **How:** case doesn't matter, and every word must match, each in any of those. `promo build` finds a session named "Promo" on the branch `release-build`.
- **Results:** the matching words are highlighted, and the number of matches shows beside the box. A match you can't see on the row, such as the full folder path, the branch or a note, is spelled out on a line under it.
- **Groups:** a group with no match is hidden, and a folded one with a match is opened to show it. Clear the search and it's folded again.
- **Search conversations:** tick it to also search what was said in each Claude Code session: what you typed and Claude's replies, not tool output, thinking or subagents. A snippet from the conversation shows under each such match. The first search reads the conversation files in the background while **Searching…** shows; after that only what was added since is read. The files are opened read-only and never changed, the text is kept in memory only (never written to disk or logged), and it's freed when you untick the box.
- **Keys:** **Esc** in the box clears the search, and **Down** moves to the first result.
- **Nothing matches:** the list says so, with a **Clear** button.
- **It stays:** the search is kept when the list refreshes, when you switch tabs or change Recent's time range, until you clear it. On the Recent tab, ticked sessions that the search hides stay ticked, and the count says how many are hidden.

### Snapshots: save and open a set of sessions

**Save a snapshot**
1. Click **Save snapshot…** on any tab. The **Save snapshot** box opens. (On the Recent tab, tick the sessions first. To save one group, click **Save** on its heading on the Current tab.)
2. Running sessions are already ticked, apart from *unmatched* or *starting* ones, which have no session ID to resume. Sessions that were active in the last 24 hours but aren't running are listed too, unticked. Untick anything you don't want, or use **All** and **None**.
3. Check the **Name**. It starts as the name of the group, or up to two groups and how many sessions are in neither, such as "Apps, Research and 7 more". It follows what you tick until you type your own. With no groups it's the date and time, such as "Snapshot Tue 3 Nov 18:40".
4. Optionally, add a **Note** for the whole snapshot, and a note under any ticked session, such as "waiting on council results".
5. Click **Save snapshot**. The app switches to the Snapshots tab and selects the new snapshot.

Terminals you've ticked on the [Terminals tab](#terminals-tab-other-agents-programs-and-shells) are listed too, already ticked. Saving from the Terminals tab itself lists every terminal that can be saved, with your ticked ones ticked. A terminal whose command looks like it contains a password or token is marked **may contain a password or token**, because the command is stored in the snapshot file as plain text.

**What gets saved**
- For each session: its session ID, project folder, your name for it (if any), its title, last message, last-active time, your note, and its group's id, name and colour.
- For each terminal: its label, type (agent, program or shell), folder, shell, group, and the command line of the program running in it. They go in a separate `terminals` list, each entry marked `"kind": "terminal"`, so an older Stowdeck never mistakes one for a Claude session. Entries without `"kind": "terminal"`, or that can't be read, are ignored without affecting the rest of the snapshot.
- For the snapshot: its name, when it was saved and its note.
- One readable JSON file per snapshot, in `%APPDATA%\Stowdeck\snapshots\`, named like `2026-11-03_184000_end-of-day.json`. On the Snapshots tab, **Open folder** opens this folder.
- A running session with no messages yet is saved without a session ID. Opening it starts a new session in that folder.
- The order: sessions are saved window by window, in the order of their Windows Terminal tabs, and open again in that order. The box still lists the newest first. A tab that can't be told for sure, for example because you renamed it, goes by when its shell was started. Closed sessions come last. Terminals keep the order of their tabs too, but open after the sessions.

Stowdeck 2.2 can read snapshots saved by 2.3, and keeps their groups if it renames one. Snapshots from before 2.3 have no groups, so they show as a plain list.

**Open a snapshot**
1. Open the **Snapshots** tab.
2. Click a snapshot in the list on the left. The right side shows its sessions under their groups, each marked *open* or *closed*, and the line at the top sums it up, such as "8 sessions in 3 groups: 5 open now, 2 closed, 1 can't be resumed".
3. Click **Open 2 closed** at the bottom right to open everything that's closed, the button on a group's heading to open that group, or **Open** on one row. Sessions that are already open are left alone. When everything is open, the main button says so and is greyed out.
4. Each session opens in its own PowerShell window, or as a tab in its group's Windows Terminal window, depending on [Settings](#settings), and resumes the same Claude Code conversation. If more than 10 would open, you're asked to confirm first.

- **Can't resume:** a session whose conversation file has gone says so in red, and isn't counted or opened. The same goes for one whose folder has gone.
- If the closed ones include terminals, the **Open terminals** box first lists each one and the exact command it would run. Only the ticked ones open. See [Opening saved terminals](#opening-saved-terminals).

**Manage snapshots**
- **Rename:** select a snapshot, click **Rename…** above its sessions, type the new name and click **OK**. The file is renamed to match.
- **Delete:** select a snapshot, click **Delete** and confirm. The file goes to the Recycle Bin, and the sessions in it aren't touched.

### Terminals tab: other agents, programs and shells

The **Terminals** tab lists the terminal sessions that aren't Claude Code: other CLI agents (Codex CLI, Gemini CLI, Aider, GitHub Copilot CLI and others), programs such as `npm run dev`, and plain shells. Claude Code sessions are left out, because they have their own tabs, and so is Stowdeck itself.

1. Click the **Terminals** tab.
2. Read each row:
   - **Bold label:** the agent's name if Stowdeck recognises it, otherwise the shell ("PowerShell", "Command Prompt", "Bash") or, for a tab that runs a program directly, the program. Its [group](#groups), if it's in one, is beside it.
   - **Grey text on the right:** the folder. Hover over it for the full path.
   - **Second line:** the command running in it, shortened (for example `npm run dev`). Hover over it for the full command line. *(at the prompt)* means the shell is idle.
   - **Right-hand side:** how long the terminal has been open, and its type: *agent*, *program* or *shell*.
3. Hover over a row for the details: the shell, whether it's a Windows Terminal tab or a console window, when the command started, and the process IDs.
4. The list refreshes every 10 seconds while the tab is showing.
5. To save terminals, tick them and click **Save snapshot…**. The Save snapshot dialog opens with those terminals ticked, alongside your running Claude Code sessions. Rows whose folder is unknown can't be ticked. Terminals you've ticked here are also offered when you save from the Current or Snapshots tab.
6. The **⋯** menu (or a right-click) has **Show window**, **Move to group**, **Copy name** and the [project tools](#project-tools-folder-editor-github-page-or-dev-server). Double-clicking a row, or Enter, shows its window.

**What it can and can't see**
- **Found:** Windows Terminal tabs and panes, and classic console windows. A tab is recognised by the hidden window Windows Terminal gives each tab; a console window counts only if it's visible, so the hidden consoles of background tools don't appear.
- **Folder:** for a running program, its own folder, which is reliable. For an idle Command Prompt, its current folder. For an idle PowerShell, only the folder it *started* in, because PowerShell's `cd` doesn't change what Windows reports. Those rows say so in the tooltip, and the snapshot records it. Git Bash and other shells are treated like PowerShell.
- **WSL:** the Linux folder and the programs running inside WSL can't be seen from Windows.
- **Window titles aren't used:** Windows Terminal only exposes the active tab's title, so it can't be matched to the other tabs.
- **Elevated terminals** (Run as administrator) show "folder unknown" and no command, because a normal app can't read them.
- **Several programs at once:** the row shows a recognised agent if there is one, otherwise the most recently started program.
- **Only what runs in that terminal counts.** Windowed programs started from it (`notepad`, `code .`) aren't its command. A new console started from it (`start cmd`) is listed as its own row.
- **Agents** are recognised by their exe name, or by the script that node or python runs. So `npm i -g @openai/codex` is a program, not Codex.
- **Other terminal apps** (VS Code's terminal and so on) aren't listed. Hosts are listed in `KnownAgents.TerminalHosts`.

**Adding an agent:** agents are recognised by one list, `KnownAgents.Agents` in `src/Stowdeck/Services/KnownAgents.cs`. Add one line with the name, the exe name and, for npm-installed agents, the package name as it appears in node's command line, for example `@openai/codex`.

### Opening saved terminals

A terminal saved in a snapshot, or closed in a group, opens in a new PowerShell window or Windows Terminal tab (the same [setting](#settings) as Claude sessions), in its folder. Nothing that would run a command starts without the **Open terminals** box first.

1. Click **Open** on a terminal's row, or **Open n closed** on its group or snapshot.
2. The **Open terminals** box lists each terminal with the exact command that will run, built from the same values that are launched. A terminal that's still running right now (the same command or agent in the same folder) says so and starts unticked, because opening it would start a second copy.
3. For each terminal, choose:
   - **Run the command again:** starts the same program with the same arguments.
   - **Resume …'s last conversation:** shown only for an agent with a resume option Stowdeck has verified. At the moment no agent has one: none of them was installed where this version was built, so none could be checked against the agent's own `--help`. To add one after checking it, give the agent a `Resume:` entry in `KnownAgents.Agents`.
   - **Open … only:** just the shell, in the folder.
4. Commands that look destructive are shown with a red warning and left **unticked**. Tick one only if you mean to run it. Switching a row to a destructive choice unticks it again. The check covers:
   - delete, format and wipe commands: `rm` (and `rm -rf`), `del`, `rd`, `format`, `Remove-Item`, `Clear-Content`, `diskpart`, `dd of=`, `robocopy /mir`;
   - git commands that lose work: `git push`, `git reset --hard`, `git checkout -- .`, `git restore`, `git clean`, `git stash drop`, `git branch -D`, `git rebase`;
   - `shutdown`, `taskkill`, `Stop-Process`, `reg delete`, `docker … prune`, `kubectl delete`, `terraform destroy` and similar;
   - code you can't read: PowerShell `-EncodedCommand` and `Invoke-Expression`.

   It also sees through `cmd` escapes such as `d^el` and full paths such as `C:\…\git.exe push`. It's a heuristic over the command line: it can't see inside scripts or batch files, and `npm run dev` runs whatever the project's `package.json` says today.
5. Tick the terminals to open, then click **Open**.

An idle Command Prompt or PowerShell has nothing to run, so its own **Open** button opens it straight away. Opening a whole group or snapshot always shows the box.

**What re-running means**
- The program is started with its full path and its original arguments, passed to Windows exactly as saved. Nothing is re-typed into a shell. A command that went through `cmd /c` (PowerShell does this for `npm` and other `.cmd` files) runs through `cmd /c` again, as before.
- The environment is the new window's, not the old one's. For example, an activated Python virtual environment or variables set by hand in the old shell aren't there.
- Only an `.exe` given by a plain local full path is ever run: not a network or device path, not one with `..` in it. A saved command that's anything else, or that contains line breaks, control or escape characters, or invisible characters that could make it look different from what runs (such as right-to-left overrides or zero-width spaces), or is longer than 4,000 characters, isn't offered. The dialog says why and offers the shell only.

### Project tools: folder, editor, GitHub page or dev server

The last part of every row's **⋯** menu (or right-click menu) is what you can do with that row's project folder. It shows only the items that apply to that project, and clicking an item does it straight away. If the row's folder is missing, it says so instead.

| Item | Shown when | What it does |
|---|---|---|
| **Open folder** | Always | Opens the project folder in File Explorer. |
| **VS Code** | VS Code is installed | Opens the project folder in VS Code. |
| **GitHub** | The folder's git repository has a `github.com` remote | Opens the repository's page in your browser. |
| **Remotion Studio** | `package.json` lists `remotion` or an `@remotion/` package | Starts Remotion Studio for the project. |
| **Dev server** | `package.json` has a `dev` script (other than one that starts Remotion Studio) | Runs `npm.cmd run dev` in the project folder. |

For Remotion Studio and Dev server, the grey text on the right says what it runs.

**Open folder**
1. Click **⋯** on the row.
2. Click **Open folder**. File Explorer opens on the project folder.

**VS Code**
1. Click **⋯** on the row. If **VS Code** isn't listed, Stowdeck didn't find it: it looks in VS Code's usual install folders (per user and per machine), its App Paths registration, and `code.cmd` on your `PATH`.
2. Click **VS Code**. The project opens in VS Code, or VS Code switches to it if it's already open.

**GitHub**
1. Click **⋯** on the row. **GitHub** is listed when the repository has a GitHub remote (`origin` is preferred).
2. Click **GitHub**. The repository's page opens in your default browser.

**Remotion Studio**
1. Click **⋯** on a row whose project uses [Remotion](https://www.remotion.dev/).
2. Click **Remotion Studio**. Studio starts in a new PowerShell window or Windows Terminal tab (per [Settings](#settings)), in the project folder. It runs `npm.cmd run dev` when the project's `dev` script starts Studio, otherwise `npx.cmd remotion studio` (for example, when the project only uses Remotion's player and its `dev` script is `next dev`).
3. If Studio is already running for that project, you're told so and offered its address (for example `http://localhost:3000/`). Click **Open in browser** to go there; a second copy isn't started.

**Dev server**
1. Click **⋯** on a row whose project has a `dev` script in `package.json`.
2. Click **Dev server**. `npm.cmd run dev` starts in a new PowerShell window or Windows Terminal tab, in the project folder.
3. If the dev server is already running for that project, you're told so and offered its address. Click **Open in browser** to go there; a second copy isn't started.

**Good to know**
- Remotion Studio and Dev server use `npm.cmd` and `npx.cmd`, not `npm` and `npx`: those run `npm.ps1`, which PowerShell's script execution policy can block. They're taken from the Node.js install folder (`%ProgramFiles%\nodejs`) or from a full path on `PATH`, never from the project folder.
- Only two npm commands are ever run, `npm.cmd run dev` and `npx.cmd remotion studio`, and only in that row's folder. `npm run dev` runs whatever the project's `dev` script says, which is why the menu shows it.
- Some folders can't run npm, and you're told why:
  - a path containing `&`, `|`, `<`, `>`, `^` or `%`, because `cmd.exe` (which runs npm's `.cmd` files) reads the folder path unquoted in places, so `demo&calc` would start calc;
  - a project whose `.npmrc` sets `prefix`, `globalconfig` or `userconfig`, because `npm.cmd` asks npm for its prefix first and would then run an npm from there instead of the installed one;
  - network (UNC) folders, where `cmd.exe` silently starts in `C:\Windows` instead.
- Each item checks the folder again when you click it, so a folder that has gone since the list was shown isn't opened. The path must also be in Windows' normal form: a folder name ending in a dot or space (Windows would quietly open the folder without it), `.`/`..` segments or forward slashes are refused.
- **VS Code** starts without any `ELECTRON_*` or `NODE_OPTIONS` variables Stowdeck may have inherited (for example when started from a VS Code terminal), since those could change how VS Code starts.
- If you start Studio or the dev server again within 30 seconds (before it's listening, so it can't be detected yet), you're asked before a second copy starts. If it's running but has no address yet, you're told to try again in a moment.
- "Already running" for Remotion Studio means a `node` process running Remotion's `studio` (or older `preview`) command whose working folder is the project, or a folder inside it if Remotion comes from the project's own `node_modules`. For Dev server it means an `npm run dev` process, started from anywhere, whose working folder (or that of one of its own processes) is the project. The address is the lowest port listened on by the processes running in the project, read from Windows' TCP table, so with `npm run dev --workspaces` at a monorepo root each project is offered its own port. A Studio in a subfolder that has its own `package.json` belongs to that subfolder, not the parent project. A server in a similarly named folder (`demo-2` for `demo`) doesn't count.

### Uncommitted and unpushed work

A row whose project folder is in a git repository with work that isn't saved to GitHub (or another remote) says so in grey under the folder:

- **± uncommitted:** files are changed, staged, new (untracked) or in conflict.
- **± unpushed:** the branch is ahead of its upstream, or it has never been pushed although the repository has a remote.
- **± uncommitted, unpushed:** both.

Hover over it for the details: how many files are staged, modified, untracked or in conflict, the first few file names, how many commits are unpushed, the branch, and when it was checked.

The check runs `git status --porcelain=v2 --branch -z --ignore-submodules=all --untracked-files=normal` in the background, at most two at a time, and keeps each result for a minute, so the list never waits for it and it can lag a little behind your last commit. It runs with optional locks off, so it never changes your files or git's own records, with `core.fsmonitor` off, and with fetching off. Git can't start any other program while it checks: Windows allows it one process. So Git LFS doesn't run either, and Stowdeck compares the files that are kept in it by itself. It doesn't follow links for that: a file behind a linked folder counts as modified as soon as its date is another. Of the `GIT_…` variables Stowdeck was started with, git gets only those that say where your own settings are.

Good to know:
- New files always count, also in a project whose settings tell `git status` not to show them (`status.showUntrackedFiles`).
- `git status` can look into a folder that the project names, also one on another computer. That happens with a folder inside the project that has a `.git` of its own, and with odd names in the project's own list of files. Nothing is started through it, and any `git status` in that project does the same.

Some repositories aren't checked, and are looked at again only every ten minutes:
- network folders, and repositories whose git folder (for a worktree, the one its `.git` file points to) isn't local;
- repositories whose own config holds more than the usual settings. In the sections that `git status` uses (`core`, `diff`, `extensions`, `filter`, `lfs`) only settings on a fixed list are accepted, and of the filters only Git LFS's standard one. `include`/`includeIf`, `core.worktree`, `core.excludesFile`, `core.attributesFile` and object alternates aren't accepted either, nor is a config file that isn't written the way git writes it;
- repositories that aren't whole, such as an empty `.git` folder. Skipped repositories are noted once per check in the launch log (`GITSKIP`);
- a `.git` folder at a drive root or directly in your user folder (usually a dotfiles repository, not the project's);
- a check that fails or takes more than 10 seconds. A partly cloned project (`git clone --filter`) can lose its badge this way: what isn't on this PC isn't fetched for it;
- a check in which git wanted to start another program, such as a filter from your own git settings (`BLOCKED` in the launch log). That lasts until you commit, or until your own `git status` finds the files unchanged.

### Settings

1. Click the gear button at the top right.
2. Under **Theme**, choose **System**, **Light** or **Dark** (see [Light and dark mode](#light-and-dark-mode)).
3. Choose how sessions open under **Open sessions in**. This applies to everything Stowdeck opens: sessions, terminals, **Remotion Studio** and **Dev server**.
   - **PowerShell window** (the default): each session opens in its own Windows PowerShell window, in a group or not.
   - **Windows Terminal tab:** each group opens in its own Windows Terminal window, with a tab per session in the group's colour. Open another session from the group while that window is open and it joins it. Sessions outside groups that you open together share one window. This option is greyed out if Terminal isn't installed.
4. Optionally, tick **Start with Windows**. Stowdeck then starts in the system tray when you sign in. Click the tray icon to open it, or right-click it and choose **Exit**. It's off by default.
5. Optionally, tick **Start menu shortcut** to add Stowdeck to your Start menu. The installer already does this.
6. Click **Close**. Changes take effect immediately, so there's no Save button.

**Running from** shows which copy of the app you're using. **Start with Windows** and **Start menu shortcut** point at that copy. If it says Start with Windows "currently starts a different copy", untick and tick the box to point it at this one.

If you're running a copy that wasn't installed, such as the build folder, Settings shows a **This copy isn't installed** notice at the top. Click **Open repo folder** and double-click **install.cmd** there.

Starting Stowdeck while it's already open brings the existing window forward, including from the tray.

### Light and dark mode

- **System** (the default) follows Windows' app mode (**Settings > Personalisation > Colours > Choose your app mode**), and switches as soon as you change it in Windows.
- **Light** or **Dark** keeps Stowdeck in that mode whatever Windows uses. Choose it under **Theme** in Settings.
- **The sun/moon button** at the top right of the main window, next to **?**, switches between light and dark in one click: a sun in dark mode, a moon in light mode, and the tooltip says which mode it switches to. A click sets **Light** or **Dark**, so Stowdeck stops following Windows until you choose **System** again in Settings.
- Your choice is kept in `settings.json` (see [Settings file](#settings-file)) and applies from the next start too.
- Everything follows the theme: every window and message box, the title bars, lists, group colours, search highlights, tooltips, menus, the tray icon's menu and the footer. Both themes keep text at a contrast of at least 4.5:1 (WCAG AA), and keyboard focus shows as an orange ring, rows included.

### Reading the version footer

The bottom left of the window shows a line like this:

`v2.3.0 · build d51f86f · 23 Dec 2026 · .NET 10.0.16 (installed 10.0.16)`

- **App part** (`v2.3.0 · build d51f86f · 23 Dec 2026`): the app's version, the commit it was built from, and the build date. A `+` after the commit means the build had uncommitted changes.
  - **Grey:** up to date, or the check couldn't run.
  - **Red with "update available":** your local clone has newer commits to the app than this copy was built from, typically right after a `git pull`. Hover to see how many, and where: "Double-click install.cmd in … to update". It never checks GitHub, so it can't tell you about changes you haven't pulled.
- **Runtime part** (`.NET 10.0.16 (installed 10.0.16)`): the .NET version the app is actually running on, then the newest Windows Desktop Runtime of that version installed on the PC (what Stowdeck needs; it starts on that one next time). A self-contained copy says *self-contained* instead. Hover for details:
  - **Running on:** the version, and whether the app uses the PC's shared .NET (*framework-dependent*) or carries its own (*self-contained*).
  - **Installed on this PC:** every .NET and Windows Desktop runtime found on the machine.
  - **Latest patch and support:** the newest patch for that .NET version, and when Microsoft's support for it ends.
  - **Grey:** up to date, or the check couldn't run (for example, offline).
  - **Red:** Microsoft has released a newer patch for this .NET version (the tooltip names it and says whether it has security fixes), or this .NET version is out of support. For a self-contained copy, updating means rebuilding Stowdeck, not installing a new runtime.

Each part has its own colour, so you can tell which one is out of date. Both checks run once at startup in the background and never slow down opening the app.

## Reference

### Command line

The same exe has command-line options. It never opens the window when you use them:

```text
Stowdeck.exe --list [--json] [--no-messages] [--hide-temp]   running sessions
Stowdeck.exe --recent [--days N] [--json] [--no-messages] [--hide-temp]   sessions active in the last N days (default 1)
Stowdeck.exe --snapshots [--json]                    saved snapshots (with how many terminals each has)
Stowdeck.exe --snapshot ["note"] [--name "name"] [--json]   save the running sessions
Stowdeck.exe --install-shortcut                      add the Start menu shortcut
Stowdeck.exe --mcp                                   run the MCP connector (started by Claude Desktop or Claude Code)
Stowdeck.exe --help | --version
```

- `--list` and `--recent` also show each session's model, effort level (if one was recorded) and group. In `--json` they're the fields `model` (the full ID), `effort` and `group`, left out when there's nothing to show.
- `--no-messages` leaves out each session's first and last messages, so the output has only titles, names, groups, folders, models, times, statuses and session IDs. The skill, the plugin and the MCP connector always use it.
- `--hide-temp` leaves out untitled sessions in temp folders (your Windows temp folders and anything in them, or any folder named `Temp` or `tmp`), which are usually short throwaway runs from scripts and tools, and ends with a line saying how many were hidden. A session with a title or a name you gave it is always listed. The skill, the plugin and the MCP connector use it unless you ask for all sessions. The app's own lists always show everything.

- `--snapshot` uses the same rules as the Save box. Matched sessions are saved with their groups, and unmatched or still-starting processes are skipped and listed. Without `--name` it's named after the groups in it, or the date. The order is that of your tabs, as in the app.
- Exit codes: 0 means OK, 1 means nothing to do or an error, and 2 means a usage error.
- PowerShell doesn't wait for GUI apps, so pipe the output: `Stowdeck.exe --list | Out-Host`.
- `STOWDECK_SNAPSHOTS` sets a different snapshots folder, and `STOWDECK_DATA_DIR` a different folder for all of Stowdeck's own files (for trying a build without touching yours).

### Claude Code skill

`plugin/skills/stowdeck/` lets you ask Claude Code things like:
- "open Stowdeck"
- "list my running sessions"
- "what did I work on today?"
- "save a snapshot of my sessions with the note waiting on council results"

It runs the command-line options above through `stowdeck.ps1`, which finds `Stowdeck.exe` in this order:
1. `%LOCALAPPDATA%\Programs\Stowdeck\Stowdeck.exe`, where `install.cmd` puts it.
2. `PATH`, for a copy installed somewhere else.

It always lists sessions with `--no-messages`, so Claude sees titles, names, groups, folders, models and times, not what was said. It also uses `--hide-temp` unless you ask for all sessions (or for throwaway or temp-folder ones). Opening sessions stays in the app, because that opens new windows. The skill pre-approves nothing, so Claude Code shows you each command and asks before it runs, unless your own permission settings already allow it.

`install.cmd` installs the skill for you. To install it by hand, copy the folder:

```powershell
Copy-Item -Recurse -Force plugin\skills\stowdeck "$env:USERPROFILE\.claude\skills\"
```

That gives you `~/.claude/skills/stowdeck/SKILL.md` (on Windows, `%USERPROFILE%\.claude\skills\stowdeck\SKILL.md`). Use `%CLAUDE_CONFIG_DIR%\skills\` instead if you've set `CLAUDE_CONFIG_DIR`. Claude Code picks the skill up without a restart (if the `skills` folder didn't exist when the session started, type `/reload-skills`). The [plugin](#claude-code-plugin) includes the same skill.

**claude.ai:** the skill doesn't work there. It drives the Stowdeck app on your Windows computer, and skills uploaded to claude.ai run in Anthropic's sandbox, which can't reach your computer. Use it in Claude Code, or use the [MCP connector](#mcp-connector-claude-desktop-and-claude-code) in Claude Desktop.

### Claude Code plugin

The `plugin` folder is a Claude Code plugin. It bundles the [skill](#claude-code-skill) and adds five commands, so Claude Code can see and save your sessions from any project. The repository is also a plugin marketplace that lists it.

| Command | What it does |
|---|---|
| `/stowdeck:running [all]` | Lists the Claude Code sessions running now, with their status. |
| `/stowdeck:recent [days] [all]` | Lists sessions from today, or from the last N days (1 to 365). |
| `/stowdeck:snapshots` | Lists your saved snapshots. |
| `/stowdeck:snapshot [note]` | Saves the running sessions as a snapshot, with an optional note. |
| `/stowdeck:open` | Opens the Stowdeck window. |

The listing commands leave out untitled sessions in temp folders (short throwaway runs) and say how many they hid. Add `all` to include them, for example `/stowdeck:recent 3 all`.

**Install the plugin**
1. Install Stowdeck 2.0.0 or later, with the installer from [Download](#download) or with `install.cmd` (see [Install / Update](#install--update)). Earlier versions, under the app's old name, aren't found by the plugin (see [The name](#the-name)).
2. In Claude Code, add the marketplace. From your clone:
   ```text
   /plugin marketplace add C:\path\to\stowdeck
   ```
   or from GitHub:
   ```text
   /plugin marketplace add Ablation-Lab/stowdeck
   ```
3. Install the plugin:
   ```text
   /plugin install stowdeck@stowdeck
   ```
   On Claude Code 2.1.275 or later you can do steps 2 and 3 in one go: `/plugin install stowdeck --marketplace Ablation-Lab/stowdeck`.
4. Start a new Claude Code session. Type `/stowdeck:` to see the commands.

From a terminal, `claude plugin marketplace add <path or Ablation-Lab/stowdeck>` and `claude plugin install stowdeck@stowdeck` do the same. To update it later, run `/plugin marketplace update stowdeck` (after pulling, if you added your local clone), then choose **Update now** for the plugin on the **Installed** tab of `/plugin`, or run `claude plugin update stowdeck@stowdeck` from a terminal. Auto-update is off by default for marketplaces other than Anthropic's; you can turn it on under `/plugin` > **Marketplaces**.

The plugin includes the skill, so you don't need the copy `install.cmd` puts in `%USERPROFILE%\.claude\skills` as well. If you use the plugin, install the app with `install.cmd -NoSkill`, or delete that folder, so Claude Code doesn't see the skill twice. What the plugin runs, reads and writes, and its privacy notes, are in the [plugin's README](plugin/README.md#privacy).

**Use the plugin**
1. In any Claude Code session, type `/stowdeck:running`. Claude runs Stowdeck and replies with one line per running session: folder, name or title, status, and when it was last active.
2. Type `/stowdeck:recent 3` to see what you worked on in the last three days.
3. If the reply says untitled sessions in temp folders were hidden, type `/stowdeck:recent 3 all` to see them too.
4. At the end of the day, type `/stowdeck:snapshot waiting on review` to save your running sessions with that note.
5. Later, type `/stowdeck:open` and open the snapshot from the **Snapshots** tab.

You can also just ask, as with the skill: "which sessions are waiting for me?" or "save my sessions with the note end of day".

**What it can do**
- The commands run only the bundled `stowdeck.ps1`, with fixed options. They pre-approve nothing, so Claude Code shows you each command and asks before it runs.
- `/stowdeck:snapshot` and `/stowdeck:open` run only when you type them. Claude can't run them on its own.
- A snapshot note is passed as one single-quoted argument. The command tells Claude to change any apostrophes in it to ʼ (which no shell treats as a quote), straight double quotes to ”, and line breaks to spaces first, so a note can't end the quotes and add options or commands, in Bash or PowerShell.
- Results show titles, names, groups, folders, models, times, statuses and session IDs, never what was said in a conversation. The listing commands use `--no-messages`.
- Every command file and the skill list the same five commands, and say that `snapshot` and `open` exist even though Claude can't run them itself.

### MCP connector (Claude Desktop and Claude Code)

`Stowdeck.exe --mcp` is a small local [MCP](https://modelcontextprotocol.io) server. Claude Desktop or Claude Code starts it in the background and talks to it through its standard input and output. It opens no network port and connects to nothing.

| Tool | What it does | Changes anything? |
|---|---|---|
| `list_running_sessions` | The Claude Code sessions running now: status, folder, last active, name or title, model and effort, group, session ID. Optional `include_temp`. | No |
| `list_recent_sessions` | Sessions from the last N days (1 to 365, default 1), newest first, with the same details, and whether each is running. Optional `include_temp`. | No |
| `list_snapshots` | Saved snapshots: name, date, how many sessions and terminals, note. | No |
| `save_snapshot` | Saves the running sessions as a snapshot, with an optional name and note. | Writes one snapshot file |
| `open_app` | Opens the Stowdeck window (an open one comes to the front). | Opens a window |
| `open_session` | Resumes one session, by its session ID, in a new PowerShell window or Windows Terminal tab. | Opens a window |

Results are plain text with titles, names, groups, folders, models, times, statuses and session IDs, never what was said in a conversation. The two list tools leave out untitled sessions in temp folders (short throwaway runs) and say how many they hid, unless `include_temp` is true.

**Install it in Claude Desktop**
1. Install Stowdeck 2.0.0 or later, with the installer from [Download](#download) or with `install.cmd`.
2. In Claude Desktop, open **Settings** > **Developer** > **Edit Config**. This opens `%APPDATA%\Claude\claude_desktop_config.json` (create it if it doesn't exist).
3. Add Stowdeck under `mcpServers`, with your user name in the path. If the file already has other servers, add this entry next to them:
   ```json
   {
     "mcpServers": {
       "stowdeck": {
         "command": "C:\\Users\\YOUR-NAME\\AppData\\Local\\Programs\\Stowdeck\\Stowdeck.exe",
         "args": ["--mcp"]
       }
     }
   }
   ```
4. Save the file and restart Claude Desktop. **stowdeck** then appears in the connectors (tools) menu of a new chat.

**Install it in Claude Code**
1. Install Stowdeck 2.0.0 or later, with the installer from [Download](#download) or with `install.cmd`.
2. In PowerShell, add it for all your projects:
   ```powershell
   claude mcp add --scope user stowdeck -- "$env:LOCALAPPDATA\Programs\Stowdeck\Stowdeck.exe" --mcp
   ```
3. Start a new Claude Code session and run `/mcp` to check that **stowdeck** is connected.

To remove it: delete the entry from `claude_desktop_config.json`, or run `claude mcp remove --scope user stowdeck`.

**Updating:** `install.cmd` pauses any running connectors while it replaces the app (they lock `Stowdeck.exe`), using a stop signal of their own. Afterwards, restart Claude Desktop, or run `/mcp` in Claude Code, to reconnect.

**Use the connector**
1. In a new chat, ask "Which Claude Code sessions are running?" Claude calls `list_running_sessions` and summarises the result.
2. Ask "What did I work on in the last 3 days?" for `list_recent_sessions`. Add "including the throwaway temp ones" to see untitled temp-folder sessions too.
3. Ask "Save my sessions as a snapshot with the note waiting on review". Claude asks your permission to use `save_snapshot`, then confirms what was saved.
4. Ask "Open the session about the release notes". Claude finds its session ID with `list_recent_sessions`, asks your permission for `open_session`, and the session opens in a new window in its own folder.
5. Ask "Open Stowdeck" for `open_app`, then open a whole snapshot from the **Snapshots** tab.

**What it can do**
- The three list tools are marked read-only. Claude Desktop and Claude Code ask you before using `save_snapshot`, `open_app` or `open_session`, unless you've chosen to always allow them.
- `open_session` takes only a session ID, which must be a GUID. The folder comes from Claude Code's own record of that conversation, never from the request, and it's checked the same way **Open** checks it: the conversation must belong to that folder, and the folder must still exist. A session that's already running, or was opened less than a minute ago, isn't opened a second time.
- `open_session` and `open_app` go through the same gatekeeper and launch code as the app's **Open** button, and are logged in the [launch log](#safety) as `MCP: open session` or `MCP: open app`.
- Notes and names are cleaned of control and invisible characters and capped (1,000 and 80 characters). Arguments the tools don't define are refused.
- Opening a whole snapshot or group, and anything to do with other terminals, stays in the app.

### Version and update checks

- **Version:** the version is set in one place, `<Version>` in `src/Stowdeck/Stowdeck.csproj`. Bump it with each change: patch for fixes, minor for features, major for breaking changes. The commit, build date and source repository are embedded automatically when you build. `Stowdeck.exe --version` prints the same line as the footer.
- **App check:** compares the build commit with `HEAD` of the local repository the app was built from. It's offline and local only: nothing is fetched, so the footer turns red only once you've pulled newer commits. You can set a different repository as `sourceRepo` in `%APPDATA%\Stowdeck\settings.json`. Only commits that touch `src/Stowdeck` count, so README, test or installer changes don't. A repository under your user profile is embedded in the exe as `%USERPROFILE%\…`, so a copy you pass on doesn't carry your user name. It runs only `git rev-list` and `git rev-parse`, with optional locks off, hidden, with short timeouts, and logged. It never pulls, builds or installs.
- **Runtime check:**
  - The installed runtimes are read from the dotnet install folders and the registered install location. No `dotnet.exe` is run.
  - The latest-patch and support information comes from Microsoft's official release metadata (`releases-index.json`, then the channel's `releases.json`). It uses HTTPS and Microsoft's hosts only, with a short timeout, and is cached for 24 hours in `%APPDATA%\Stowdeck\cache`.
  - The tooltip warns when support ends within 30 days. Nothing is ever installed or updated.

### Settings file

`%APPDATA%\Stowdeck\settings.json` stores **Open sessions in**, **Theme** (`System`, `Light` or `Dark`) and the optional `sourceRepo`. Your session names are in `nicknames.json` in the same folder, your groups in `groups.json`, and the window's size, position, tab and time range in `window.json`. Start with Windows is a per-user entry under `HKCU\…\CurrentVersion\Run`, and the Start menu shortcut is `Stowdeck.lnk` in your own Start menu folder. Neither is stored in the settings file.

### How it works

| What | Where it comes from |
|---|---|
| Running sessions | `%USERPROFILE%\.claude\sessions\<pid>.json`, Claude Code's live registry (pid, sessionId, cwd, busy/idle/waiting status, process start time). Each entry is checked against the live process table: the PID must be alive and its start time must match, because a killed process leaves its entry behind. |
| Unregistered processes | `claude.exe` processes with no registry entry are still shown as *unmatched*, with their folder read from the process when Windows allows it. Elevated processes show "folder unknown". |
| Session details | `%USERPROFILE%\.claude\projects\<encoded-folder>\<sessionId>.jsonl`. The app reads the `cwd`, `timestamp`, user messages, the model, effort and input token counts of replies, and the `ai-title`, `custom-title`, `last-prompt` and `continued-in` records. Files are append-only, so each one is parsed incrementally and cached. For a transcript over 8 MB, the first look reads only the first 256 KB and the last 1 MB. |
| Folder checks | Done off the UI thread and cached, so an offline network drive can't freeze the window. |
| Opening sessions | **PowerShell window:** `conhost.exe powershell -NoExit -EncodedCommand …`. Starting through conhost keeps it a real PowerShell window even when Windows' default terminal is Windows Terminal. **Windows Terminal tab:** `wt -w <window> new-tab -d <folder> powershell -NoExit -EncodedCommand …`. A group's window is `stowdeck-g-` and the group's id, and its tabs get `--tabColor` with one of six fixed colours. Both run `claude --resume <id>` in the session's folder. A new session runs `claude --session-id <id>`, with an ID Stowdeck makes, and `--model` and `--effort` if you chose them. |
| Opening a session once | Before anything is opened, its session ID is marked with a small file in `%APPDATA%\Stowdeck\opening`. The window, the MCP connector and Stowdeck Building all look for it first. A mark counts for a minute, or until the session is seen running. |
| Sharing names and groups | `nicknames.json` and `groups.json` can be changed by more than one program. Each change is made while holding `shared.lock` in the same folder, from reading the file to swapping in the new one. If the lock isn't free within two seconds, nothing is changed and you're told. While its window is open or in the tray, Stowdeck says which folder it uses in a small piece of named memory, `Local\Stowdeck.Sign`. |
| Groups | `%APPDATA%\Stowdeck\groups.json`: each group's id, name, colour, order, folder rules, session IDs and terminals. Written to a temporary file first and then swapped in. Unknown fields and entries that can't be used are written back as they were, and a change is made to the file as it is now, so your own edits aren't lost. |
| Showing a window | The console window owned by the session's own process or the nearest one above it. For a Windows Terminal tab, that's a hidden window whose owner is the Terminal window the tab is in. |
| Snapshots | Readable JSON in `%APPDATA%\Stowdeck\snapshots\`, with an optional note for the whole snapshot and per-session notes. For the order, the names of the tabs in each Windows Terminal window that's open are read by UI Automation, as a screen reader does, for at most 1.5 seconds. They're only compared, never saved or logged. |
| Terminal sessions | One process-list snapshot (PID, parent, exe name), one pass over the desktop's console windows (class and owner only), then query-only handles on each terminal's own processes for the command line, start time and folder. Parent links are checked against start times, so a reused process ID can't attach a program to the wrong terminal. A scan takes a few milliseconds. |
| Project tools | Which items apply comes from small local reads: `package.json` and the repository's `.git\config` (no git process). **Open folder**, **GitHub** and a running server's address go through `explorer.exe`, and **VS Code** starts `Code.exe`, each by full path with the folder or address as the only argument. **Remotion Studio** and **Dev server** use the same window or tab as Claude sessions: the script enters the project folder (or stops), then runs `npm.cmd run dev` or `npx.cmd remotion studio` by full path. "Already running" comes from the process list, command lines, start times, working folders and Windows' TCP listener table (`GetExtendedTcpTable`); nothing connects to the server. |
| MCP connector | `Stowdeck.exe --mcp` reads JSON-RPC messages, one per line, from its standard input and writes the replies to its standard output. The list tools reuse the command line's own output with `--no-messages`. `open_session` and `open_app` use the same launch code as **Open**. Its standard input and output handles aren't passed on to the windows it opens. |
| Uncommitted and unpushed work | A hidden, read-only `git status` per repository, with fixed options, off the UI thread, at most two at a time, cached for a minute. Git runs in a Windows job that allows one process. Files in Git LFS that git calls modified are compared with what's committed by Stowdeck itself (`git check-attr` says which they are). |
| Opening saved terminals | The same window or tab as Claude sessions. The script enters the folder, then starts the saved program through .NET's process API with the saved arguments as one string, so neither PowerShell nor Stowdeck parses them. |

`CLAUDE_CONFIG_DIR` is respected if set.

### Safety

- **Launches only on request.**
  - Every process Stowdeck starts goes through one gatekeeper (`LaunchGuard`), which refuses anything outside an explicit click on **Open**, **Open selected**, **Open n closed** (on a group or a snapshot), **New session** (its **Start** button), a project tool in a row's **⋯** menu (or **Yes** to open a running server's address), **Open folder**, or an MCP `open_app` or `open_session` call that Claude Desktop or Claude Code asked you to approve.
  - The gatekeeper stops Stowdeck's own code from launching things by accident (for example from a timer). It isn't a security boundary: it doesn't protect against other software running as you.
  - Background work has no such permission, so it can never launch anything. That covers auto-refresh, session detection, the tray and the command line.
  - Shell execution (URIs such as `ms-settings:`, documents, verbs) is refused, and so is `wt.exe` without a `new-tab` command. A test fails if any other code calls `Process.Start`.
  - The only background processes are read-only `git` queries, run under the same rules: the version check described above, and `git status` for the [uncommitted-work check](#uncommitted-and-unpushed-work). Both run hidden, with optional locks, `core.fsmonitor` and fetching off and a timeout, in a Windows job that allows one process, so git can't start another program. (`git --exec-path` runs before that, outside any project, to find git itself: for each git in the `PATH` until one can be used.) Only `rev-list`, `rev-parse`, `status` and `check-attr` with fixed arguments are allowed, and `status` doesn't run at all in a repository whose own config holds more than the usual settings (see [which repositories aren't checked](#uncommitted-and-unpushed-work)). Its repeated checks are logged only when they fail or time out, so the log stays readable.
  - The browser is only ever opened on a running server's `http://localhost:<port>/` address or a `https://github.com/owner/repo` page. Any other address is refused.
- **Launch log.** Every launch, every refused attempt, each user action, and app start and exit are logged with a timestamp and the calling source line. The logs are in `%APPDATA%\Stowdeck\logs\launches-yyyy-MM-dd.log` and kept for 14 days. If a window ever opens that you didn't ask for, check the log for that time: no `LAUNCH` line means Stowdeck didn't open it.
  - **What's in it:** the program started and the first 300 characters of its arguments (which can include a full folder path and, for Windows Terminal, the tab title, so your session name), a purpose line with the folder names of the sessions opened, and, for the version check, the repository folder and git arguments. The session scripts themselves are base64, cut off at 300 characters. Snapshot notes are never logged.
  - `COMMAND` lines for saved terminals that were opened: the label, folder and the full command that ran (at most 4,000 characters), with likely passwords, tokens and keys replaced by `***`. The snapshot file itself stores the command unredacted, so it can be re-run, which is why the Save box marks commands that look like they contain one.
  - Every log line is one line: line breaks, control characters and invisible characters in a label, folder or command are written as `\uXXXX`, so nothing can forge or hide a log entry.
  - Also logged: `DEBUG` lines when a registry entry is rejected because its process start time doesn't match (once per process, to make a future registry format change visible) and for each saved snapshot (how many windows, tabs and terminals its order was made from), and `ENV` lines naming (never showing the values of) unrecognised `CLAUDE*` variables passed on to a launched session.
- **Read-only detection.** The Terminals tab only reads: a process list, window classes and owners, command lines, start times and folders through query-only handles, and the headers of exe files on disk (to tell windowed programs from console ones). It never kills, signals, modifies or injects into any process.
- **Other programs' windows: only Show, and only two things.** **Show** is the one place Stowdeck acts on another program's window. All it can do is restore the window if it's minimised and bring it to the front. It never types into, closes, moves or resizes a window.
  - It has its own small gatekeeper (`WindowGuard`), separate from the one for launches. Each click on **Show** (or Enter, or a double-click) gives permission for one window, once. Background work has no permission, so it's refused.
  - The window is found when you click, by a read-only look at window classes and owners. Just before it's shown, the gatekeeper checks that it's still the same PowerShell or Windows Terminal window, belonging to the same process.
  - Every use and every refusal is written to the launch log as a `SHOW` or `BLOCKED` line, with the session ID.
  - If the window can't be found, Stowdeck says so. **Show** never opens anything instead. A test fails if any other code calls a Windows function that acts on a window.
  - Saving a snapshot reads the names of Windows Terminal's tabs, for their order. It never selects a tab or brings a window forward.
- **The plugin and MCP connector.** They're read-only except for saving a snapshot and opening the app or a session, and they never show conversation text, only titles, names, groups, folders, models, times, statuses and session IDs. The connector runs only while Claude Desktop or Claude Code has it open, talks to them over standard input and output, and opens no network port. See [Claude Code plugin](#claude-code-plugin) and [MCP connector](#mcp-connector-claude-desktop-and-claude-code).
- **Read-only towards Claude Code.** Session files and registry entries are opened read-only with full sharing. Processes are opened with query/read rights only. The app never writes to, deletes from or kills anything in Claude Code's files or processes. The one exception is the installer (not the app), which adds the skill folder described under [Install](#install--update).
- **No command injection.**
  - Folder names, session names, titles and notes are never parsed as commands.
  - A group's name never reaches a command line. A launch knows only the group's id, which must be exactly 8 characters from a-z and 0-9, and its colour, which is always one of six fixed values. A test opens a group called `"; calc & $(calc)` and checks every process that would start.
  - Each window or tab runs a base64 `-EncodedCommand` script. Its only dynamic values are single-quoted PowerShell literals, with every quote character doubled (including Unicode ‘ ’ quotes), and a session ID that must parse as a GUID. The model and effort for a new session are words from two fixed lists. A session name reaches the window title only as such a literal.
  - Windows Terminal tab titles are reduced to letters, digits, spaces and harmless punctuation, never `;`, `%`, quotes or backslashes. A title starting with `-` gets a `_` in front, so wt can't read it as one of its options.
  - A folder containing `;` or `%` is not passed to `-d` at all, because wt splits on `;` and expands `%VAR%`.
  - Session names are cleaned of control and invisible characters and capped at 80 characters. Notes are never passed to any process.
  - A reopened terminal's program and arguments go into the script as two such literals and are handed to Windows unchanged, never to PowerShell's own command parsing. A test runs a generated script with `$(...)`, quotes and backticks in the arguments and checks they arrive byte for byte.
  - A terminal command never runs without being shown first, and opening a group or snapshot always lists its terminals. Commands that look destructive start unticked with a warning. An idle shell opens without the dialog only if nothing was saved to run and it's Windows PowerShell (the window itself) or `cmd.exe`/`wsl.exe` from `System32`. Any other shell path saved in a snapshot (which can be hand-edited) is shown in the dialog first.
  - Labels from a snapshot file are cleaned of control, escape and invisible characters before they're shown or written to the console, so a label can't send terminal escape sequences.
- **The right folder, the right claude.**
  - If the script can't enter the folder, it stops instead of starting claude somewhere else.
  - `claude` is resolved to a full path, and relative `PATH` entries are ignored, so a repository can't plant its own `claude.cmd`.
  - `NoDefaultCurrentDirectoryInExePath` is set in each window, so npm's `claude.cmd` shim can't pick up a `node.exe` from the project folder.
  - A conversation is only resumed in the folder it belongs to.
  - Remotion Studio and Dev server run only `npm.cmd run dev` or `npx.cmd remotion studio`, with the tool taken by full path from outside the project. The folder is checked again just before launching. Folders that `cmd.exe` would misread (`& | < > ^ %` in the path, or a network path) and projects whose `.npmrc` redirects npm are refused. A test runs the generated script against a folder named with spaces, straight and curly quotes, `;`, brackets, `$(...)` and a backtick and checks the tool ran in exactly that folder, and that nothing runs if the folder can't be entered.
- If Stowdeck itself was started from inside a Claude Code session, it inherited nine session-scoped variables that would stop the new `claude` from starting normally. They're removed before launching, unless you've set them permanently (user or machine environment): `CLAUDECODE`, `CLAUDE_PID`, `CLAUDE_CODE_ENTRYPOINT`, `CLAUDE_CODE_CHILD_SESSION`, `CLAUDE_CODE_SESSION_ID`, `CLAUDE_CODE_SESSION_ATTENDED`, `CLAUDE_CODE_MESSAGING_SOCKET`, `CLAUDE_CODE_MESSAGING_TOKEN` and `CLAUDE_CODE_SSE_PORT`. Every other `CLAUDE*` variable (such as `CLAUDE_CONFIG_DIR` or `CLAUDE_CODE_USE_BEDROCK`) is passed through, and the names of non-permanent ones are written to the launch log.

### Limits

- Claude Code's registry and file formats are internal and could change in a future version. If they do, the Current tab falls back to listing *unmatched* processes.
- Node-based installs (`node.exe … claude-code`) are matched through the registry only. They won't appear as *unmatched* when unregistered.
- The Terminals tab has its own limits: see [What it can and can't see](#terminals-tab-other-agents-programs-and-shells).
- Project tools: a Studio or dev server running as administrator, or a Studio whose working folder can't be read and whose Remotion isn't in the project's `node_modules`, isn't recognised as running. A dev server started without `npm run dev` (for example `npx vite`, `pnpm dev` or `yarn dev`) isn't either. **GitHub** recognises `github.com` remotes only, not GitHub Enterprise or other hosts.
- Uncommitted and unpushed work needs Git for Windows (`git.exe` on `PATH` or in its usual install folder; Cygwin's and MSYS2's own are passed over). Without it, nothing is shown.
- **Show** finds PowerShell (console) windows and Windows Terminal windows. It can't find a session in an editor's built-in terminal, a window hidden in the notification area, or one running as administrator.
- `claude.exe` is found in `%USERPROFILE%\.local\bin`, then on `PATH`, then as npm's `claude.cmd`. If none of these exist, the windows run `claude` and rely on `PATH`.

## How it compares

A few other open-source projects help with Claude Code sessions on Windows, and each focuses on something different, so pick the one that fits how you work:

- [Irfan-Gowani/claude-session-manager](https://github.com/Irfan-Gowani/claude-session-manager) is a desktop app focused on watching your running sessions live: one tile per project with its activity and context-window use, and buttons to focus, launch, resume or stop sessions.
- [nukIeer/claude-session-manager](https://github.com/nukIeer/claude-session-manager) is a set of PowerShell scripts that save your open sessions in the background (hourly by default) and reopen them after a reboot, each in its own terminal.
- Stowdeck focuses on your whole setup: you keep sessions in groups, save a named set of them with notes, including other terminal windows, and open it again in one click. It also comes with a Claude Code plugin, so Claude can list your sessions and save a snapshot itself.

## The name

Stowdeck used to be called SessionKeeper. It was renamed because an unrelated company holds a trademark for that name. Version 2.0.0 is the first under the new name, and nothing else about the app changed.

If you used it under its old name, here's what happens when you update:

- **Close SessionKeeper first** (tray icon > **Exit**). If you set it up as a plugin or an MCP connector, remove those too (see below), or Claude keeps starting the old app, and anything it saves goes to the old folder.
- **Settings and snapshots move over by themselves.** The first time Stowdeck runs (the window, the command line, the plugin or the MCP connector), it copies the files in `%APPDATA%\SessionKeeper` into `%APPDATA%\Stowdeck`. That covers your settings, session names, snapshots, logs and cache. If you named sessions or changed settings in Stowdeck before the move, those are merged with the old ones; any other file Stowdeck already has is kept as it is. It then renames the original to `%APPDATA%\SessionKeeper.backup` as a backup, and never deletes it. `moved-from-SessionKeeper.txt` in the new folder says where the backup is.
  - If SessionKeeper is still running, the move waits. When you open the Stowdeck window, it offers to close SessionKeeper and move straight away; otherwise the move happens the next time Stowdeck starts with SessionKeeper closed. The same goes for a move that fails: nothing is lost, and it's tried again on the next start.
  - Once the move is done, it isn't done again. If the old app runs again later, anything it saves stays in `%APPDATA%\SessionKeeper`.
  - If you set `SESSIONKEEPER_SNAPSHOTS` to keep snapshots in another folder, Stowdeck still uses it. You can rename it to `STOWDECK_SNAPSHOTS` when you like.
- **Start with Windows and the Start menu shortcut move over too.** When the Stowdeck window first opens, and when `install.cmd` runs, the old `SessionKeeper` startup entry is replaced with a `Stowdeck` one, but only if it was on (an entry you turned off in Task Manager is removed, and nothing is added). The old `SessionKeeper.lnk` shortcut is replaced with `Stowdeck.lnk`. A taskbar pin isn't moved: unpin SessionKeeper and pin Stowdeck.
- **`install.cmd` tidies up the rest.** It offers to close a running SessionKeeper and its MCP connectors. It removes the old skill copy in `%USERPROFILE%\.claude\skills\session-keeper`, unless you use `-NoSkill`. It leaves the old app folder, `%LOCALAPPDATA%\Programs\SessionKeeper`, for you to delete.
- **The plugin has a new name.** If you installed the old one, run `/plugin uninstall session-keeper@session-keeper` and `/plugin marketplace remove session-keeper`, then install `stowdeck` as in [Claude Code plugin](#claude-code-plugin). Its commands are now `/stowdeck:…`.
- **The MCP connector** is now `Stowdeck.exe --mcp`. In Claude Code, run `claude mcp remove --scope user sessionkeeper`, then the `claude mcp add` command in [MCP connector](#mcp-connector-claude-desktop-and-claude-code). In Claude Desktop, replace the `sessionkeeper` entry in `claude_desktop_config.json` with the `stowdeck` one, then restart it.

## Licence

[MIT](LICENSE). Stowdeck is an unofficial community project from Ablation Lab. It isn't made, endorsed or supported by Anthropic.
