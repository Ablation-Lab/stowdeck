using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Data;
using Stowdeck.Models;
using Stowdeck.Services;
using Stowdeck.ViewModels;

namespace Stowdeck;

/// <summary>
/// The Snapshots tab: the list, the selected snapshot under its groups with what's open and closed now, and opening one
/// session, one group or everything that's closed.
/// </summary>
public partial class MainWindow
{
    private int _snapshotDetailsVersion, _snapshotListVersion;
    private List<SnapshotRow> _snapshotRows = new();

    private Snapshot? SelectedSnapshot => (SnapshotList.SelectedItem as SnapshotListItem)?.File.Snapshot;

    internal async Task LoadSnapshotsAsync(string? selectPath = null, bool refreshRunning = false)
    {
        selectPath ??= (SnapshotList.SelectedItem as SnapshotListItem)?.File.Path;
        int version = ++_snapshotListVersion;
        List<SnapshotFile> files;
        bool failed = false;
        // Off the UI thread: reads and parses every snapshot file (the folder may be slow or on a network drive).
        try { files = await Task.Run(() => _snapshots.List()); }
        catch (Exception ex)
        {
            App.Log(ex);
            files = new();
            failed = true;
            _snapshotStatus = "Couldn't read snapshots: " + ex.Message;
        }
        if (version != _snapshotListVersion) return; // a newer load has started
        var items = files.Select(f => new SnapshotListItem { File = f }).ToList();
        CollectionViewSource.GetDefaultView(items).Filter = o => o is SnapshotListItem i && SnapshotMatches(i);
        foreach (var i in items) i.ShowSearch(_query.IsEmpty ? null : _query);
        SnapshotList.ItemsSource = items;
        SnapshotsEmpty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SnapshotList.SelectedItem = SnapshotList.Items.OfType<SnapshotListItem>().FirstOrDefault(i => string.Equals(i.File.Path, selectPath, StringComparison.OrdinalIgnoreCase))
                                    ?? SnapshotList.Items.OfType<SnapshotListItem>().FirstOrDefault();
        if (!failed)
        {
            _snapshotStatus = SnapshotListItem.Count(items.Count, "snapshot");
            UpdateNotes(files);
            Updated(TabSnapshots);
        }
        UpdateStatus();

        if (refreshRunning)
        {
            try { _runningIds = await ScanRunningIdsAsync(); }
            catch (Exception ex) { App.Log(ex); }
        }
        await ShowSnapshotDetailsAsync();
    }

    private async void SnapshotList_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e) =>
        await ShowSnapshotDetailsAsync();

    private async Task ShowSnapshotDetailsAsync()
    {
        using var noLaunches = LaunchGuard.Background();
        int version = ++_snapshotDetailsVersion;
        var item = SnapshotList.SelectedItem as SnapshotListItem;
        var snap = item?.File.Snapshot;
        RenameButton.IsEnabled = snap != null;
        DeleteButton.IsEnabled = item != null;
        SnapshotActions.Visibility = item == null ? Visibility.Collapsed : Visibility.Visible;
        SnapshotNote.Text = snap?.Note ?? "";
        SnapshotNote.Visibility = string.IsNullOrWhiteSpace(snap?.Note) ? Visibility.Collapsed : Visibility.Visible;
        SnapshotTitle.Text = snap?.Name ?? (item == null ? " " : Path.GetFileName(item.File.Path));

        if (snap == null)
        {
            _snapshotRows = new();
            SnapshotSessions.ItemsSource = null;
            SnapshotMeta.Text = item?.File.Error ?? " ";
            UpdateSnapshotState();
            return;
        }

        var running = _runningIds;
        var (sessions, terminals) = (snap.Sessions.Where(s => !s.IsOtherKind).ToList(), snap.ValidTerminals); // something else is never opened as a Claude session
        // Folder and file checks can block on unreachable network paths: do them off the UI thread.
        var rows = await Task.Run(() =>
        {
            int days = CleanupNotice.ReadDays();
            var list = new List<SnapshotRow>();
            foreach (var s in sessions)
            {
                bool hasId = SessionStore.IsValidSessionId(s.SessionId), open = hasId && running.Contains(s.SessionId!);
                var file = hasId ? _store.FindFile(s.SessionId!, s.ProjectDir) : null;
                list.Add(new SnapshotSessionRow
                {
                    Session = s,
                    FolderMissing = !FolderProbe.Exists(s.ProjectDir),
                    FileGone = hasId && file == null,
                    IsRunning = open,
                    Nickname = _names.Get(s.SessionId), // null: falls back to the name saved with the snapshot
                    CleanupWarning = open ? null : CleanupNotice.ForFile(file, days, DateTimeOffset.Now),
                });
            }
            var live = terminals.Count == 0 ? new List<TerminalSession>() : _terminalScanner.Scan();
            foreach (var (t, now) in terminals.Zip(GroupRules.MatchLive(terminals, live, l => TerminalCommands.ToSnapshot(l))))
                list.Add(new SnapshotTerminalRow { Terminal = t, FolderMissing = !FolderProbe.Exists(t.ProjectDir), IsRunning = now != null, Pid = now?.RootPid, ProcessCreated = now?.RootCreated });
            return list;
        });
        if (version != _snapshotDetailsVersion) return; // selection changed meanwhile

        _snapshotRows = rows;
        SnapshotSessions.ItemsSource = SnapshotListing.Arrange(rows);
        ShowSnapshotSearch();
        UpdateSnapshotState();
        UpdateGitBadges();
    }

    /// <summary>The header line, each group's counts and the main button, from what's open right now.</summary>
    private void UpdateSnapshotState()
    {
        if (SelectedSnapshot is { } snap) SnapshotMeta.Text = SnapshotListing.Describe(snap.CreatedAt, _snapshotRows);
        foreach (var h in SnapshotSessions.Items.OfType<SnapshotHeadingRow>()) h.Refresh();
        (OpenSnapshotButton.Content, OpenSnapshotButton.IsEnabled) = SnapshotListing.MainButton(_snapshotRows);
    }

    /// <summary>The timed refresh: what's open may have changed. The rows stay, so selection and scrolling do too.</summary>
    private async Task RefreshSnapshotStateAsync(HashSet<string> running)
    {
        var rows = _snapshotRows;
        var terminals = rows.OfType<SnapshotTerminalRow>().ToList();
        if (terminals.Count > 0)
        {
            var live = await Task.Run(() => _terminalScanner.Scan());
            foreach (var (row, now) in terminals.Zip(GroupRules.MatchLive(terminals.Select(t => t.Terminal), live, l => TerminalCommands.ToSnapshot(l))))
                (row.Pid, row.ProcessCreated, row.IsRunning) = (now?.RootPid, now?.RootCreated, now != null);
        }
        foreach (var row in rows.OfType<SnapshotSessionRow>()) row.IsRunning = row.NameableSessionId is { } id && running.Contains(id);
        UpdateSnapshotState();
        Updated(TabSnapshots);
    }

    // ------------------------------------------------------------ search

    private bool SnapshotMatches(SnapshotListItem item)
    {
        if (_query.IsEmpty) return true;
        var names = _names.All;
        return SessionSearch.Match(_query, item.SearchFields(id => id == null ? null : names.GetValueOrDefault(id)).ToList()).IsMatch;
    }

    /// <summary>Filters the list and marks the words in it and in the selected snapshot. Everything in that one stays listed.</summary>
    private void SearchSnapshots()
    {
        if (SnapshotList.ItemsSource is not List<SnapshotListItem> items) return;
        foreach (var i in items) i.ShowSearch(_query.IsEmpty ? null : _query);
        var selected = SnapshotList.SelectedItem;
        CollectionViewSource.GetDefaultView(items).Refresh();
        if (selected == null || !SnapshotList.Items.Contains(selected)) SnapshotList.SelectedItem = SnapshotList.Items.OfType<SnapshotListItem>().FirstOrDefault();
        ShowSnapshotSearch();
        SnapshotsNoMatch.Visibility = !_query.IsEmpty && items.Count > 0 && SnapshotList.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowSnapshotSearch()
    {
        var query = _query.IsEmpty ? null : _query;
        foreach (var r in _snapshotRows) r.ShowSearch(query);
        foreach (var h in SnapshotSessions.Items.OfType<SnapshotHeadingRow>()) h.ShowSearch(query);
    }

    // ------------------------------------------------------------ opening

    private async void OpenSnapshot_Click(object sender, RoutedEventArgs e) => await OpenFromSnapshotAsync(_snapshotRows, "this snapshot");

    private async void OpenSnapshotGroup_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { DataContext: SnapshotHeadingRow h }) await OpenFromSnapshotAsync(h.Rows, "this group");
    }

    /// <summary>
    /// Opens what's closed among these rows. Nothing in a terminal is ever run again without being listed: each one and its
    /// exact command is shown first, and only the ticked ones open.
    /// </summary>
    internal async Task OpenFromSnapshotAsync(IReadOnlyList<SnapshotRow> from, string what)
    {
        if (_launching) { SetAllStatus("Still opening the previous sessions\u2026"); return; }
        var rows = from.Where(r => r.WillOpen).ToList();
        var items = rows.Select(r => r.ToLaunchItem()).OfType<LaunchItem>().ToList();
        var terminals = rows.OfType<SnapshotTerminalRow>().Select(r => r.Terminal).ToList();
        if (terminals.Count > 0)
        {
            if (await ConfirmTerminalsAsync(terminals, items.Count, what) is not { } confirmed) return;
            items.AddRange(confirmed);
        }
        if (await ReopenAsync(items, LaunchGuard.OpenSnapshot) == null) return;
        try
        {
            _runningIds = await ScanRunningIdsAsync();
            await RefreshSnapshotStateAsync(_runningIds);
        }
        catch (Exception ex) { App.Log(ex); } // the next timed refresh shows it
    }

    // ------------------------------------------------------------ saving, renaming, deleting

    private async void SaveSnapshot_Click(object sender, RoutedEventArgs e)
    {
        await RefreshCurrentAsync();
        await SaveSnapshotFromCurrentAsync();
    }

    private async void RenameSnapshot_Click(object sender, RoutedEventArgs e)
    {
        if (SnapshotList.SelectedItem is not SnapshotListItem { File.Snapshot: { } snap } item) return;
        var dlg = new InputDialog("Rename snapshot", "New name:", snap.Name) { Owner = this };
        if (dlg.ShowDialog() != true || string.IsNullOrWhiteSpace(dlg.Value) || dlg.Value.Trim() == snap.Name) return;
        string? path = null;
        try
        {
            path = _snapshots.Rename(item.File, dlg.Value);
        }
        catch (Exception ex)
        {
            App.Log(ex);
            Ask(Message.Note("Couldn't rename the snapshot", ex.Message));
        }
        await LoadSnapshotsAsync(path);
    }

    private async void DeleteSnapshot_Click(object sender, RoutedEventArgs e)
    {
        if (SnapshotList.SelectedItem is not SnapshotListItem item) return;
        if (Ask(Message.Confirm($"Delete the snapshot “{item.Name}”?", "Its file goes to the Recycle Bin. The sessions in it aren't touched.", "Delete snapshot", safe: true)) != 0) return;
        try
        {
            _snapshots.Delete(item.File);
        }
        catch (Exception ex)
        {
            App.Log(ex);
            Ask(Message.Note("Couldn't delete the snapshot", ex.Message));
        }
        await LoadSnapshotsAsync();
    }

    private void OpenSnapshotFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            using var action = LaunchGuard.UserAction(LaunchGuard.OpenSnapshotsFolder);
            Directory.CreateDirectory(_snapshots.Dir);
            // Full path: a bare "explorer.exe" is searched for in the app and current folders first.
            var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            using var _ = LaunchGuard.Start(new ProcessStartInfo(explorer, Launcher.WinQuote(_snapshots.Dir)) { UseShellExecute = false },
                "Explorer: snapshots folder");
        }
        catch (Exception ex)
        {
            App.Log(ex);
        }
    }
}
