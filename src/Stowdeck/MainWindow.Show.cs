using System.Windows;
using Stowdeck.Services;
using Stowdeck.ViewModels;

namespace Stowdeck;

/// <summary>
/// Show: brings an open session's window to the front. The window is found by a fresh read-only scan at the moment you
/// click, then <see cref="WindowGuard"/> restores and raises it. If it can't be found you're told so; Show never opens
/// anything.
/// </summary>
public partial class MainWindow
{
    /// <summary>A row's main button: Show when the session is open, Open when it's closed.</summary>
    private async void RowButton_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { DataContext: { } row }) await RowActionAsync(row);
    }

    /// <summary>What the row's button, Enter and a double-click all do.</summary>
    private Task RowActionAsync(object row) => row is IOpenableRow { IsOpen: true } open ? ShowRowAsync(open) : OpenRowAsync(row);

    private async Task ShowRowAsync(IOpenableRow row)
    {
        using var click = WindowGuard.Click();
        var label = row.MainLabel;
        var (pid, id) = (row.Pid, row.NameableSessionId);
        try
        {
            var (running, window) = await Task.Run(() =>
            {
                var now = _scanner.Scan();
                // This row's own process if it's still that session (a second copy has another), else wherever it runs now.
                var match = now.FirstOrDefault(r => r.Pid == pid && (id == null || Same(r.SessionId, id))) ?? (id == null ? null : now.FirstOrDefault(r => Same(r.SessionId, id)));
                return (match != null, match == null ? null : WindowFinder.Find(match.Pid));
            });
            var outcome = window == null ? (ShowOutcome?)null : WindowGuard.BringForward(window, id);
            if (outcome is ShowOutcome.Shown or ShowOutcome.KeptBehind) SetAllStatus(ShowText.Done(label, window!, outcome.Value));
            else
            {
                SetAllStatus(ShowText.NotShownStatus(label));
                MessageBox.Show(this, ShowText.NotShown(label, running, _launchGrace.IsPending(id)), "Stowdeck", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        catch (Exception ex)
        {
            App.Log(ex);
            SetAllStatus("Couldn't show it: " + ex.Message);
        }

        static bool Same(string? a, string? b) => a != null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>What Show says afterwards (kept apart from the window so it can be tested).</summary>
internal static class ShowText
{
    public static string Done(string label, FoundWindow window, ShowOutcome outcome)
    {
        if (outcome == ShowOutcome.KeptBehind) return $"Windows kept the window for “{label}” behind this one. Look for it in the taskbar.";
        return window.Tabs > 1 ? $"Its Windows Terminal window is in front. Look for the tab “{label}” ({window.Tabs} tabs)." : $"“{label}” is in front";
    }

    public static string NotShownStatus(string label) => $"Couldn't find the window for “{label}”";

    public static string NotShown(string label, bool running, bool justOpened) =>
        justOpened ? $"“{label}” is still starting, so its window can't be found yet. Try again in a few seconds."
        : !running ? $"“{label}” isn't running any more, so there's no window to show."
        : $"Couldn't find the window for “{label}”.\n\nIt's still running, but not in a PowerShell window or Windows Terminal tab that Stowdeck can recognise. It may be in an editor's built-in terminal, or hidden.\n\nNothing was opened.";
}
