using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using Stowdeck.Models;
using Stowdeck.Services;
using Stowdeck.ViewModels;

namespace Stowdeck;

/// <summary>
/// The search box above the Current, Recent and Snapshots lists. It filters them as you type: sessions by name, folder,
/// group, git branch and snapshot notes, and snapshots by what's in them (every word must match, case-insensitively), and with "Search conversations" also by
/// the conversation text, which is indexed in the background. The search stays (through refreshes, tab changes
/// and window changes) until you clear it.
/// </summary>
public partial class MainWindow
{
    private SearchQuery _query = SearchQuery.Empty;
    private readonly DispatcherTimer _searchDelay = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private readonly ConversationIndex _conversations = new();
    /// <summary>Conversation matches for <see cref="_conversationHitsFor"/>, by transcript path.</summary>
    private Dictionary<string, IReadOnlyDictionary<string, string>> _conversationHits = new(StringComparer.OrdinalIgnoreCase);
    private SearchQuery? _conversationHitsFor;
    private CancellationTokenSource? _conversationCts;
    private bool _conversationSearching;
    /// <summary>Notes saved with each session in your snapshots, by session ID.</summary>
    private Dictionary<string, List<string>> _sessionNotes = new(StringComparer.OrdinalIgnoreCase);
    private static readonly IReadOnlyDictionary<string, string> NoHits = new Dictionary<string, string>();

    private bool SearchConversations => SearchConversationsBox.IsChecked == true;

    private void InitSearch()
    {
        // Rows stay in their collections (so the timed refresh keeps updating them in place); the lists' views
        // hide the ones the search or a folded group leaves out, and re-check a row whenever its IsListed changes.
        LiveFilter(_currentItems);
        LiveFilter(_recentRows);
        _searchDelay.Tick += (_, _) =>
        {
            _searchDelay.Stop();
            ApplyQuery();
        };
        Closed += (_, _) => _conversationCts?.Cancel();
    }

    private static void LiveFilter(System.Collections.IEnumerable rows)
    {
        var view = (ListCollectionView)CollectionViewSource.GetDefaultView(rows);
        view.Filter = o => o switch { IListRow r => r.IsListed, SessionRow r => r.IsListed, _ => true };
        view.LiveFilteringProperties.Add(nameof(IListRow.IsListed));
        view.IsLiveFiltering = true;
    }

    private IEnumerable<ISearchableRow> SearchRows() => _currentItems.OfType<ISearchableRow>().Concat(_recentRows);

    // ------------------------------------------------------------ typing, clearing, keys

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        bool empty = SearchBox.Text.Length == 0;
        SearchPlaceholder.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        SearchClearButton.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        _searchDelay.Stop();
        if (empty) ApplyQuery(); // clearing shows everything straight away
        else _searchDelay.Start(); // otherwise wait for a pause in typing
    }

    internal void ApplyQuery()
    {
        var query = SearchQuery.Parse(SearchBox.Text);
        if (query.Equals(_query)) return;
        _query = query;
        EvaluateSearch();
        StartConversationSearch(quiet: false);
    }

    private void ClearSearch()
    {
        _searchDelay.Stop();
        SearchBox.Text = ""; // TextChanged applies it
    }

    private void ClearSearch_Click(object sender, RoutedEventArgs e)
    {
        ClearSearch();
        SearchBox.Focus();
    }

    /// <summary>Ctrl+F: to the search box, on every tab that has one.</summary>
    private void FocusSearch()
    {
        if (TabTerminals.IsChecked == true) return; // that tab has no search box
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    /// <summary>Esc clears the search; Down moves to the first result; Enter searches without waiting.</summary>
    private void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && SearchBox.Text.Length > 0)
        {
            ClearSearch();
            e.Handled = true;
        }
        else if (e.Key == Key.Down)
        {
            e.Handled = FocusFirstResult();
        }
        else if (e.Key == Key.Enter)
        {
            _searchDelay.Stop();
            ApplyQuery();
            e.Handled = true;
        }
    }

    private bool FocusFirstResult()
    {
        _searchDelay.Stop();
        ApplyQuery(); // the results for what's typed now
        var list = TabCurrent.IsChecked == true ? CurrentList : TabSnapshots.IsChecked == true ? SnapshotList : RecentList;
        if (list.Items.Count == 0) return false; // Items is the filtered view: only matching rows
        list.SelectedIndex = 0;
        list.ScrollIntoView(list.Items[0]);
        list.UpdateLayout();
        if (list.ItemContainerGenerator.ContainerFromIndex(0) is ListBoxItem item) item.Focus();
        else list.Focus();
        return true;
    }

    // ------------------------------------------------------------ matching

    /// <summary>
    /// Checks every row against the search (in-memory text only, so it's instant). Conversation matches come from
    /// the last background search for this query; until that's done only the other fields count.
    /// </summary>
    private void EvaluateSearch()
    {
        bool conversations = SearchConversations && !_query.IsEmpty;
        var hits = conversations && _query.Equals(_conversationHitsFor) ? _conversationHits : null;
        foreach (var row in SearchRows())
        {
            if (_query.IsEmpty)
            {
                row.ShowSearch(null, SearchMatch.Everything, false);
                continue;
            }
            var fields = row.SearchFields().ToList();
            if (row.SearchSessionId is { } id && _sessionNotes.TryGetValue(id, out var notes))
                fields.AddRange(notes.Select(n => new SearchField("Note", n, Shown: false)));
            IReadOnlyDictionary<string, string>? conversation = null;
            if (hits != null) conversation = row.TranscriptPath != null && hits.TryGetValue(row.TranscriptPath, out var h) ? h : NoHits;
            row.ShowSearch(_query, SessionSearch.Match(_query, fields, conversation), conversations);
        }
        // A group shows when anything in it matches (its rows are also found by the group's name); an empty one by its name.
        var query = _query.IsEmpty ? null : _query;
        foreach (var h in Headings.ToList())
        {
            var rows = _currentItems.OfType<SessionRow>().Where(r => r.GroupId == h.Id).ToList();
            h.ShowSearch(query, query == null || rows.Any(r => r.IsSearchMatch) ||
                                (rows.Count == 0 && SessionSearch.Match(query, new[] { new SearchField("Group", h.Name, true) }).IsMatch));
        }
        SearchSnapshots();
        UpdateSearchUi();
    }

    private void UpdateSearchHint() => SearchPlaceholder.Text = TabSnapshots.IsChecked == true ? "Search snapshots (Ctrl+F)" : "Search sessions (Ctrl+F)";

    /// <summary>After the Current or Recent list was refreshed: new and changed rows get the search too.</summary>
    private void SearchAfterRefresh()
    {
        if (_query.IsEmpty)
        {
            UpdateSearchUi();
            return;
        }
        EvaluateSearch();
        StartConversationSearch(quiet: true); // picks up what was said since (only new lines are read)
    }

    /// <summary>
    /// Updates the conversation index and searches it, off the UI thread. A newer search cancels this one.
    /// <paramref name="quiet"/> (the timed refresh) shows no "Searching…" and doesn't interrupt a full search.
    /// </summary>
    private async void StartConversationSearch(bool quiet)
    {
        if (!SearchConversations || _query.IsEmpty)
        {
            _conversationCts?.Cancel();
            _conversationCts = null;
            SetSearching(false);
            return;
        }
        if (quiet && _conversationSearching) return;

        _conversationCts?.Cancel();
        var cts = new CancellationTokenSource();
        _conversationCts = cts;
        var query = _query;
        var files = SearchRows().Select(r => r.TranscriptPath).OfType<string>().ToList(); // read on the UI thread
        if (!quiet) SetSearching(true);
        try
        {
            var hits = await Task.Run(() => _conversations.Search(query, files, cts.Token), cts.Token);
            if (cts != _conversationCts) return;
            _conversationHits = hits;
            _conversationHitsFor = query;
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            App.Log(ex);
            return;
        }
        finally
        {
            if (cts == _conversationCts) SetSearching(false);
        }
        EvaluateSearch();
    }

    private void SetSearching(bool on)
    {
        _conversationSearching = on;
        SearchingText.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        UpdateSearchUi();
    }

    private void SearchConversations_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        if (!SearchConversations)
        {
            _conversationCts?.Cancel();
            _conversationCts = null;
            _conversationHits = new(StringComparer.OrdinalIgnoreCase);
            _conversationHitsFor = null;
            SetSearching(false);
            _ = Task.Run(_conversations.Clear); // frees the memory once a cancelled search has let go
        }
        EvaluateSearch();
        StartConversationSearch(quiet: false);
    }

    // ------------------------------------------------------------ notes from snapshots

    private async Task LoadNotesAsync()
    {
        try
        {
            var files = await Task.Run(() => _snapshots.List());
            UpdateNotes(files);
        }
        catch (Exception ex)
        {
            App.Log(ex);
        }
    }

    /// <summary>The notes you saved with each session, from every snapshot (searchable as "Note").</summary>
    private void UpdateNotes(IEnumerable<SnapshotFile> files)
    {
        var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var session in files.Select(f => f.Snapshot).OfType<Snapshot>().SelectMany(s => s.Sessions))
        {
            if (session.SessionId is not { } id || string.IsNullOrWhiteSpace(session.Note)) continue;
            if (!map.TryGetValue(id, out var list)) map[id] = list = new List<string>();
            var note = session.Note.Trim();
            if (!list.Contains(note, StringComparer.Ordinal)) list.Add(note);
        }
        _sessionNotes = map;
        if (!_query.IsEmpty) EvaluateSearch();
    }

    // ------------------------------------------------------------ what the window shows

    private void UpdateSearchUi()
    {
        bool searching = !_query.IsEmpty && !_conversationSearching; // don't say "no match" while still looking
        CurrentNoMatch.Visibility = searching && _currentItems.Count > 0 && !_currentItems.Any(r => r.IsListed)
            ? Visibility.Visible : Visibility.Collapsed;
        RecentNoMatch.Visibility = searching && _recentRows.Count > 0 && !_recentRows.Any(r => r.IsSearchMatch)
            ? Visibility.Visible : Visibility.Collapsed;
        UpdateRecentSelection();
        ShowGroupState();
        UpdateStatus();
    }

    /// <summary>" · 3 of 40 match" on the Current and Recent tabs while searching.</summary>
    private string SearchStatus()
    {
        if (_query.IsEmpty) return "";
        if (TabSnapshots.IsChecked == true) return $" · {SnapshotList.Items.Count} match{(SnapshotList.Items.Count == 1 ? "es" : "")}";
        IReadOnlyCollection<ISearchableRow>? rows = TabCurrent.IsChecked == true ? _currentItems.OfType<ISearchableRow>().ToList()
            : TabRecent.IsChecked == true ? _recentRows : null;
        if (rows == null || rows.Count == 0) return "";
        int n = rows.Count(r => r.IsSearchMatch);
        return $" · {n} of {rows.Count} match{(n == 1 ? "es" : "")}";
    }

    /// <summary>Ticked Recent rows the search hides (they're still reopened or saved with the others).</summary>
    private int HiddenTicked() => _query.IsEmpty ? 0 : _recentRows.Count(r => r.IsChecked && !r.IsSearchMatch);
}
