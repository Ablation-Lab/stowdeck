using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Stowdeck.Services;
using Stowdeck.ViewModels;

namespace Stowdeck;

/// <summary>What surrounds the lists: the tabs, the counts at the top, short messages, the keyboard, and remembering the window.</summary>
public partial class MainWindow
{
    private readonly WindowMemory? _memory;
    private readonly DispatcherTimer _noticeTimer = new();
    /// <summary>When each tab's list was last brought up to date (the refresh button's tooltip).</summary>
    private readonly Dictionary<RadioButton, DateTime> _updated = new();
    private int _running, _working, _needsYou, _unmatched;
    private string? _currentError;

    private IEnumerable<(RadioButton Tab, string Name)> Tabs => new[] { (TabCurrent, "current"), (TabRecent, "recent"), (TabSnapshots, "snapshots"), (TabTerminals, "terminals") };
    private IEnumerable<(RadioButton Range, int Days)> Ranges => new[] { (Win24h, 1), (Win3d, 3), (Win7d, 7), (Win30d, 30) };
    private RadioButton ActiveTab => Tabs.First(t => t.Tab.IsChecked == true).Tab;

    // ------------------------------------------------------------ the window itself

    /// <summary>Puts the window where it was, on the tab and time range it was on. Before it's shown, so nothing jumps.</summary>
    private void RecallWindow()
    {
        if (_memory == null) return;
        var saved = _memory.Load();
        var (position, size) = WindowMemory.Place(saved, Screens(), new Size(Width, Height), new Size(MinWidth, MinHeight));
        (Width, Height) = (size.Width, size.Height);
        if (position is { } p)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            (Left, Top) = (p.X, p.Y);
        }
        if (saved.Maximised) WindowState = WindowState.Maximized;
        if (Tabs.FirstOrDefault(t => t.Name == saved.Tab).Tab is { } tab) tab.IsChecked = true;
        if (Ranges.FirstOrDefault(r => r.Days == saved.RecentDays).Range is { } range) range.IsChecked = true;
        Closing += (_, _) => RememberWindow();
    }

    private void RememberWindow()
    {
        var before = _memory!.Load();
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
        bool known = !bounds.IsEmpty && bounds.Width > 0 && double.IsFinite(bounds.Left); // not if it was never shown (started in the tray)
        _memory.Save(new WindowMemory.State
        {
            Left = known ? bounds.Left : before.Left, Top = known ? bounds.Top : before.Top,
            Width = known ? bounds.Width : before.Width, Height = known ? bounds.Height : before.Height,
            Maximised = known ? WindowState == WindowState.Maximized : before.Maximised,
            Tab = Tabs.First(t => t.Tab == ActiveTab).Name,
            RecentDays = Ranges.First(r => r.Range.IsChecked == true).Days,
        });
    }

    /// <summary>Every screen's area without the taskbar, the main one first, in the units the window uses.</summary>
    private static List<Rect> Screens()
    {
        try
        {
            var all = System.Windows.Forms.Screen.AllScreens.OrderByDescending(s => s.Primary).ToList();
            double scale = all[0].Bounds.Width / SystemParameters.PrimaryScreenWidth;
            if (!(scale > 0)) scale = 1;
            return all.Select(s => new Rect(s.WorkingArea.X / scale, s.WorkingArea.Y / scale, s.WorkingArea.Width / scale, s.WorkingArea.Height / scale)).ToList();
        }
        catch (Exception ex)
        {
            App.Log(ex);
            return new List<Rect> { SystemParameters.WorkArea };
        }
    }

    // ------------------------------------------------------------ tabs

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) ShowTab();
    }

    private void ShowTab()
    {
        bool cur = TabCurrent.IsChecked == true, rec = TabRecent.IsChecked == true, snap = TabSnapshots.IsChecked == true, term = TabTerminals.IsChecked == true;
        static Visibility On(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
        PanelCurrent.Visibility = BarCurrent.Visibility = On(cur);
        PanelRecent.Visibility = BarRecent.Visibility = RecentSelectionText.Visibility = On(rec);
        PanelSnapshots.Visibility = BarSnapshots.Visibility = On(snap);
        PanelTerminals.Visibility = BarTerminals.Visibility = On(term);
        SearchBar.Visibility = On(!term);                // one search for the three lists
        SearchConversationsBox.Visibility = On(!snap);   // snapshots are searched by what's in their files
        UpdateSearchHint();
        ShowGroupState();
        _ = RefreshTabAsync(quiet: _recentLoaded);
        UpdateStatus();
    }

    /// <summary>Brings the list you're looking at up to date.</summary>
    private Task RefreshTabAsync(bool quiet) =>
        TabCurrent.IsChecked == true ? RefreshCurrentAsync()
        : TabRecent.IsChecked == true ? LoadRecentAsync(quiet)
        : TabSnapshots.IsChecked == true ? LoadSnapshotsAsync(refreshRunning: true)
        : RefreshTerminalsAsync();

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshTabAsync(quiet: true);

    private void Updated(RadioButton tab)
    {
        _updated[tab] = DateTime.Now;
        ShowUpdated();
    }

    private void ShowUpdated() =>
        RefreshButton.ToolTip = "Refresh (F5)" + (_updated.TryGetValue(ActiveTab, out var at) ? $"\nUpdated at {at:HH:mm:ss}. " : "\n") + "It also refreshes by itself every 10 seconds.";

    // ------------------------------------------------------------ counts

    /// <summary>The counts beside the buttons: what's running on Current, how many there are on the other tabs.</summary>
    private void UpdateStatus()
    {
        bool cur = TabCurrent.IsChecked == true;
        var error = cur ? _currentError : null;
        CountText.Text = error ?? (cur ? $"{_running} running"
            : TabRecent.IsChecked == true ? _recentStatus
            : TabTerminals.IsChecked == true ? _terminalStatus
            : _snapshotStatus);
        CountText.SetResourceReference(ForegroundProperty, error == null ? "Muted" : "Warn");
        CountWorking.Text = cur && error == null && _working > 0 ? $"{_working} working" : "";
        CountNeedsYou.Text = cur && error == null && _needsYou > 0 ? $"{_needsYou} need{(_needsYou == 1 ? "s" : "")} you" : "";
        // A narrow window has room for one: what needs you, else what's working, else how many there are.
        bool one = _columns.ContextVisibility != Visibility.Visible;
        CountNeedsYou.Visibility = CountNeedsYou.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        CountWorking.Visibility = CountWorking.Text.Length > 0 && !(one && CountNeedsYou.Text.Length > 0) ? Visibility.Visible : Visibility.Collapsed;
        CountText.Visibility = one && CountWorking.Text.Length + CountNeedsYou.Text.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
        CountText.Margin = new Thickness(0, 0, CountWorking.Text.Length + CountNeedsYou.Text.Length > 0 ? 14 : 0, 0); // a gap only when another follows
        Counts.ToolTip = !cur || error != null ? null : string.Join("\n", new[] { $"{_running} running", CountWorking.Text, CountNeedsYou.Text,
            _unmatched > 0 ? $"{_unmatched} not matched to a session" : "" }.Where(x => x.Length > 0));
        MatchText.Text = SearchStatus();
        ShowUpdated();
    }

    // ------------------------------------------------------------ short messages

    /// <summary>Says what just happened, over the bottom of the list, for as long as it takes to read.</summary>
    private void SetAllStatus(string status)
    {
        NoticeText.Text = status;
        Notice.Visibility = Visibility.Visible;
        _noticeTimer.Stop();
        _noticeTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(4 + status.Length / 12.0, 5, 14));
        _noticeTimer.Start();
    }

    private void HideNotice()
    {
        _noticeTimer.Stop();
        Notice.Visibility = Visibility.Collapsed;
    }

    private void Notice_Click(object sender, MouseButtonEventArgs e) => HideNotice();

    // ------------------------------------------------------------ keyboard

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (!e.Handled && WindowKey(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers)) e.Handled = true;
        else base.OnPreviewKeyDown(e);
    }

    /// <summary>F1 help, F5 refresh, Ctrl+1 to Ctrl+4 for the tabs, Ctrl+F for the search box.</summary>
    internal bool WindowKey(Key key, ModifierKeys modifiers)
    {
        if (modifiers == ModifierKeys.None)
        {
            if (key == Key.F1) { ShowHelp(); return true; }
            if (key == Key.F5) { _ = RefreshTabAsync(quiet: true); return true; }
            return false;
        }
        if (modifiers != ModifierKeys.Control) return false;
        if (key == Key.F) { FocusSearch(); return true; }
        int tab = key is >= Key.D1 and <= Key.D4 ? key - Key.D1 : key is >= Key.NumPad1 and <= Key.NumPad4 ? key - Key.NumPad1 : -1;
        if (tab < 0) return false;
        Tabs.ElementAt(tab).Tab.IsChecked = true;
        return true;
    }

    /// <summary>Opens the help on the topic for the tab you're on.</summary>
    private void ShowHelp()
    {
        var topic = TabRecent.IsChecked == true ? HelpContent.Recent
            : TabSnapshots.IsChecked == true ? HelpContent.Snapshots
            : TabTerminals.IsChecked == true ? HelpContent.Terminals
            : HelpContent.Current;
        new HelpWindow(topic) { Owner = this }.ShowDialog();
    }
}
