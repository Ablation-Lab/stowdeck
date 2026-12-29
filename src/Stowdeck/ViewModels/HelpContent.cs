namespace Stowdeck.ViewModels;

/// <summary>A group of points in a help section, optionally under a small heading and numbered (for steps).</summary>
public sealed record HelpBlock(string? Heading, IReadOnlyList<string> Points, bool Numbered = false);

/// <summary>One page of the in-app help. <see cref="Id"/> matches a tab, so Help can open on the tab you're on.</summary>
public sealed record HelpSection(string Id, string Title, string Summary, IReadOnlyList<HelpBlock> Blocks)
{
    public override string ToString() => Title;
}

/// <summary>
/// The text of the Help window (the ? button, or F1). Words between ** are shown in bold: use it for button and
/// tab names. Keep this in step with the README, which has the full detail.
/// </summary>
public static class HelpContent
{
    public const string Overview = "overview", Current = "current", Groups = "groups", Recent = "recent", Snapshots = "snapshots", Terminals = "terminals", Tools = "tools";

    private static readonly HelpBlock Search = new("Search", new[]
    {
        "Type in the search box (or press **Ctrl+F**) to filter Current, Recent and Snapshots as you type. It looks at names, project folders, groups, git branches and the notes in your snapshots.",
        "Every word must match, in any of those, and case doesn't matter: **promo build** finds a session named Promo on the branch release-build. Matches are highlighted, and one you can't see on the row (the full folder path, the branch, a note) is spelled out under it.",
        "Tick **Search conversations** to also search what was said in each Claude Code session. Stowdeck reads the conversation files in the background (it never changes them) and shows **Searching…** meanwhile, with a snippet of the conversation under each match.",
        "**Esc** clears the search and **Down** moves into the results. The search stays when the list refreshes or you switch tabs, until you clear it.",
    });

    public static readonly IReadOnlyList<HelpSection> Sections = new HelpSection[]
    {
        new(Overview, "Getting started",
            "Stowdeck shows which Claude Code sessions are running, keeps them in groups, saves sets of them as snapshots, and opens them again later, each resuming the same conversation.",
            new HelpBlock[]
            {
                new("The tabs", new[]
                {
                    "**Current:** the Claude Code sessions running right now, under their groups.",
                    "**Recent:** sessions from the last day to the last month, running or not.",
                    "**Snapshots:** saved sets of sessions (and terminals) to open again in one go.",
                    "**Terminals:** your other terminal sessions: other CLI agents, programs such as dev servers, and plain shells.",
                }),
                new("Good to know", new[]
                {
                    "Every row has one button: **Show** brings an open session's window to the front, **Open** opens a closed one.",
                    "Everything else is in the row's **⋯** menu. Right-clicking the row opens the same menu.",
                    "Hover over any row to see its full folder, session ID and last message.",
                    "Nothing opens or comes forward unless you ask. Stowdeck only reads Claude Code's files; it never changes them.",
                    "Lists refresh every 10 seconds while the window is showing. **F5** or the round arrow at the top refreshes now.",
                }),
            }),

        new(Current, "Current tab",
            "The Claude Code sessions running right now, matched to their conversations, and the closed ones in your groups.",
            new HelpBlock[]
            {
                new("Reading a row", new[]
                {
                    "**Dot:** amber is working, blue needs you, a hollow ring is idle. Closed sessions have none.",
                    "**Bold label:** your name for the session, or its title, or the folder name if the title is missing. **Second line:** the last message you sent.",
                    "**Folder:** the project folder, and whether it has uncommitted or unpushed git work.",
                    "**Model:** the model and effort of the latest reply, and how much context it was given. A change of model shows after the next reply. Hover for the exact figures.",
                    "**Status:** what it's doing, and for how long.",
                }),
                new("Statuses", new[]
                {
                    "**working:** Claude is busy. **needs you:** it's waiting for you, for example at a permission prompt. **idle:** waiting for your next message.",
                    "**starting:** just launched. **unmatched:** a claude process that isn't in Claude Code's session list (for example at the folder-trust prompt), so it can't be saved or put in a group.",
                }),
                new("Buttons", new[]
                {
                    "**Show** (or Enter, or a double-click) brings the session's window to the front. With several Windows Terminal tabs in that window, a message says which one to look for.",
                    "**New group…** keeps sessions together (see Groups). **Save snapshot…** saves the running sessions (see Snapshots). **New session…** starts a fresh Claude Code session in a folder you pick.",
                    "**Open a second copy…** in the row's menu asks first: two windows on one conversation can mix up its history.",
                }),
                Search,
            }),

        new(Groups, "Groups",
            "A group is a named, coloured set of sessions and terminals. It lasts until you delete it, and a session is in one group at most.",
            new HelpBlock[]
            {
                new("Make a group", new[]
                {
                    "Select sessions on the Current tab (Ctrl-click and Shift-click select several), then click **New group…**.",
                    "Name it, pick a colour and check the ticked sessions.",
                    "Optionally tick **When they start in …**, so new sessions in exactly those folders join by themselves.",
                    "Click **Create group**.",
                }, Numbered: true),
                new("Change it", new[]
                {
                    "Right-click a row on Current, Recent or Terminals and point to **Move to group**. It works on every selected row. **Take out of group** is there too.",
                    "The **⋯** on a heading has **Rename and edit…**, **Move up**, **Move down** and **Delete group…**. Deleting a group never touches its sessions.",
                    "A group you choose by hand beats a folder rule, and a session you take out isn't added back by one.",
                }),
                new("On the Current tab", new[]
                {
                    "Click a heading to fold it. **Open 2 closed** opens what's closed in the group, and **Save** saves the group as a snapshot.",
                    "Closed sessions stay listed in grey. Ones a folder rule added leave 7 days after they close.",
                    "**Can't resume** means Claude Code has deleted the conversation file. **Remove** takes the session out of the group.",
                    "Claude Code deletes conversations that haven't been used for a while (30 days, unless you've changed cleanupPeriodDays). Sessions in groups and snapshots warn you from 5 days before.",
                }),
                new("In Windows Terminal", new[]
                {
                    "Each group opens in its own window, with a tab per session in the group's colour. Open another session from the group and it joins that window. With PowerShell windows, each session has its own window as usual.",
                }),
            }),

        new(Recent, "Recent tab",
            "Sessions from Claude Code's history, newest first, including ones that have been closed.",
            new HelpBlock[]
            {
                new("Open past sessions", new[]
                {
                    "Next to **Active in the last:**, choose how far back to look: 24 hours, 3 days, 7 days or 30 days.",
                    "Tick the sessions you want (or select rows and press Space). **Select all from today** ticks today's; **Clear** unticks all.",
                    "Click **Open selected**. Each resumes its conversation.",
                }, Numbered: true),
                new("Also", new[]
                {
                    "If some of them are already open, you can open just the closed ones, open all anyway, or cancel.",
                    "**Save snapshot…** keeps the ticked sessions for later instead. Ticked sessions the search hides stay ticked, and the count says so.",
                    "**folder missing** means the project folder has gone, so that session can't be opened.",
                }),
                Search,
            }),

        new(Snapshots, "Snapshots tab",
            "A snapshot is a named set of sessions, for example everything open at the end of the day, that you can open again with one click.",
            new HelpBlock[]
            {
                new("Save a snapshot", new[]
                {
                    "Click **Save snapshot…** on any tab, or **Save** on a group's heading.",
                    "Untick anything you don't want. Running sessions are ticked; recent ones are listed unticked.",
                    "Check the name (it starts as the names of the groups in it), add notes if you like, and click **Save snapshot**. The sessions are saved in the order of their Windows Terminal tabs, and open again in that order.",
                }, Numbered: true),
                new("Open it later", new[]
                {
                    "Pick a snapshot on the left. The right side lists its sessions under their groups, each open or closed.",
                    "Click **Open 2 closed** to open everything that's closed, the button on a heading for one group, or **Open** on one row. Sessions that are already open are left alone.",
                    "If terminals are among them, a box lists each one and the exact command it would run first.",
                }, Numbered: true),
                new("Manage", new[]
                {
                    "**Rename…** and **Delete** (to the Recycle Bin) are above the sessions. **Open folder** shows the snapshot files.",
                    "**Can't resume** means the conversation file has gone. Those sessions aren't counted or opened.",
                    "Snapshots are readable JSON files in %APPDATA%\\Stowdeck\\snapshots.",
                }),
                Search,
            }),

        new(Terminals, "Terminals tab",
            "Terminal sessions that aren't Claude Code: other CLI agents (Codex CLI, Gemini CLI, Aider, Copilot CLI and others), programs such as npm run dev, and plain shells.",
            new HelpBlock[]
            {
                new("Reading a row", new[]
                {
                    "**Bold label:** the agent's name if it's recognised, otherwise the shell (PowerShell, Command Prompt, Bash), with its group beside it.",
                    "**Second line:** the command running in it (hover for the full text); “(at the prompt)” means idle.",
                    "**Right-hand side:** the folder, how long it's been open, and its type: agent, program or shell.",
                }),
                new("Keep them", new[]
                {
                    "**Move to group** in a row's menu puts it in a group. It then shows under that heading on Current too.",
                    "Tick the terminals you want and click **Save snapshot…**. They're saved alongside your running Claude Code sessions. Terminals you've ticked here are also offered when you save from the other tabs.",
                    "A command that looks like it contains a password or token is marked in the Save box, because snapshots store commands as plain text.",
                }),
                new("Opening a saved one", new[]
                {
                    "It opens in a new window or tab in its folder. For each one, choose: run the command again, resume the agent (when supported), or open the shell only.",
                    "Nothing runs until you've seen the exact command. Commands that look destructive (deleting, git push, reset --hard…) and ones still running now start unticked.",
                }),
                new("Limits", new[]
                {
                    "An idle PowerShell shows the folder it started in: PowerShell doesn't report later cd commands. A running program's folder is accurate.",
                    "Terminals run as administrator show \"folder unknown\". Folders inside WSL can't be seen.",
                    "Claude Code sessions aren't listed here: they're on the Current tab.",
                }),
            }),

        new("open", "Showing, opening and naming",
            "The same actions work on the Current, Recent and Snapshots tabs.",
            new HelpBlock[]
            {
                new("Show an open session", new[]
                {
                    "Click **Show**, double-click the row, or select it and press Enter. Its window comes to the front, restored if it was minimised.",
                    "If the window can't be found (it may be in an editor's built-in terminal), you're told, and nothing is opened instead.",
                }),
                new("Open a closed one", new[]
                {
                    "Click **Open**, double-click the row, or select it and press Enter.",
                    "It opens in its project folder and resumes the same conversation, as a PowerShell window or Windows Terminal tab (see Settings).",
                    "If it can't be opened (its folder or conversation file has gone, say), a message tells you why.",
                }),
                new("Name a session", new[]
                {
                    "Choose **Rename…** in the row's menu, or select it and press F2.",
                    "The name shows on every tab and becomes the window or tab title. **Clear name** goes back to the session's own title. **Copy name** copies it.",
                }),
                new("Start a new session", new[]
                {
                    "Click **New session…**, pick a recent folder or **Browse…** for one, optionally give it a name, and click **Start**.",
                    "**Model** and **Effort** are up to Claude Code unless you choose them here. You can change both in the session with /model and /effort.",
                }),
            }),

        new(Tools, "Project tools and git",
            "The last part of a row's **⋯** menu is for its project folder. Under the folder, the row says when there's work that isn't committed or pushed.",
            new HelpBlock[]
            {
                new("The items", new[]
                {
                    "Only what applies to that project is listed.",
                    "**Open folder:** the project in File Explorer.",
                    "**VS Code:** the project in VS Code (shown only if VS Code is installed).",
                    "**GitHub:** the repository's page in your browser (shown only if the folder has a GitHub remote).",
                    "**Remotion Studio:** for projects whose package.json uses Remotion. Runs npm.cmd run dev, or npx.cmd remotion studio if the dev script doesn't start Studio.",
                    "**Dev server:** for other projects with a dev script in package.json. Runs npm.cmd run dev.",
                    "Remotion Studio and Dev server open as a PowerShell window or Windows Terminal tab, as set in Settings. If one is already running for that project, you're offered its address in your browser instead of a second copy.",
                }),
                new("Uncommitted and unpushed", new[]
                {
                    "**± uncommitted:** the project's git repository has changed, staged or new files. **± unpushed:** some commits (or the whole branch) aren't pushed yet.",
                    "Hover over it for the details: counts, the first few files, and how far ahead the branch is.",
                    "It's checked in the background and refreshed about once a minute, so it can lag a little behind your last commit.",
                }),
                new("Good to know", new[]
                {
                    "Folders whose path has & | < > ^ or % can't run npm (cmd.exe would misread them), and neither can projects whose .npmrc points npm somewhere else.",
                    "A dev server is recognised as running when it was started with npm run dev, from anywhere. One started another way (npx vite, pnpm, yarn) isn't.",
                }),
            }),

        new("settings", "Settings and shortcuts",
            "Click the gear button at the top right. Changes apply straight away.",
            new HelpBlock[]
            {
                new("Settings", new[]
                {
                    "**Theme:** **System** follows Windows' light or dark app mode, live; or choose **Light** or **Dark**. The sun/moon button at the top switches between light and dark in one click.",
                    "**Open sessions in:** a separate PowerShell window each, or Windows Terminal tabs, with a window for each group.",
                    "**Start with Windows:** Stowdeck starts in the system tray when you sign in.",
                    "**Start menu shortcut:** adds Stowdeck to the Start menu.",
                }),
                new("Keyboard", new[]
                {
                    "**Ctrl+1** to **Ctrl+4:** the four tabs. **F5:** refresh. **F1:** this help. **Ctrl+F:** the search box; in it, **Esc** clears the search and **Down** moves to the first result.",
                    "On a row: **Enter** shows or opens it, **F2** renames it, **Ctrl+C** copies its name, and **Space** ticks it (Recent and Terminals). **Ctrl** and **Shift** with a click or the arrow keys select several.",
                    "On a group's heading: **Enter** or **Space** folds it, **Left** and **Right** fold and unfold, **F2** edits it and **Del** deletes it (you're asked first).",
                }),
                new("Bottom line", new[]
                {
                    "It shows the version and build, and the .NET version it runs on, followed by the newest Windows Desktop Runtime installed. It turns red with **update available** when your copy of the repository has newer app changes than the installed app: run install.cmd again.",
                    "The .NET part turns red when the runtime it uses is out of date or out of support. Hover over it for details.",
                }),
            }),

        new("safety", "Safety and your files",
            "Stowdeck is careful about what it starts and what it touches.",
            new HelpBlock[]
            {
                new(null, new[]
                {
                    "**Only on your click:** windows open only from Open, Open selected, Open n closed, New session, a project tool and Open folder. Every launch is logged in %APPDATA%\\Stowdeck\\logs.",
                    "**Read-only:** Claude Code's files and processes, and the terminals on the Terminals tab, are only ever read, never changed or closed.",
                    "**Show does two things only:** it restores a session's window if it's minimised, and brings it to the front. It works only when you click it (or press Enter, or double-click), and each use is logged. Stowdeck never types into, closes, moves or resizes another program's window.",
                    "**Your data:** groups, snapshots, settings and session names live in %APPDATA%\\Stowdeck.",
                    "**More detail:** README.md in the Stowdeck repository covers everything, including the command line, the Claude Code skill and plugin, and the MCP connector for Claude Desktop.",
                }),
            }),
    };

    /// <summary>The section to open first: the one for the given tab, else Getting started.</summary>
    public static HelpSection For(string? id) => Sections.FirstOrDefault(s => s.Id == id) ?? Sections[0];

    /// <summary>Splits text on ** into (text, bold) runs.</summary>
    public static IReadOnlyList<(string Text, bool Bold)> Runs(string text)
    {
        var parts = text.Split("**");
        var runs = new List<(string, bool)>();
        for (int i = 0; i < parts.Length; i++)
            if (parts[i].Length > 0) runs.Add((parts[i], i % 2 == 1 && i < parts.Length - (parts.Length % 2 == 0 ? 1 : 0)));
        return runs;
    }
}
