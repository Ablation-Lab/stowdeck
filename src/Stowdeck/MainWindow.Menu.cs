using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Stowdeck.Services;
using Stowdeck.ViewModels;

namespace Stowdeck;

/// <summary>
/// The menu behind a row's ⋯ button, and the same one on right-click: show or open, name, copy, and what applies to the
/// project's folder (File Explorer, VS Code, GitHub, Remotion Studio, dev server).
/// </summary>
public partial class MainWindow
{
    private bool _menuOpening;

    private async void RowMenu_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { DataContext: { } row } button) await OpenRowMenuAsync(row, button, atMouse: false);
    }

    /// <summary>Right-click, or the keyboard's menu key (which has no mouse position: the menu opens at the row).</summary>
    private async void Row_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { DataContext: { } row } item) await OpenRowMenuAsync(row, item, atMouse: e.CursorLeft >= 0);
    }

    private async Task OpenRowMenuAsync(object row, FrameworkElement anchor, bool atMouse)
    {
        if (_menuOpening) return;
        _menuOpening = true;
        try
        {
            // What applies to the folder: small local reads, off the UI thread.
            var dir = FolderOf(row);
            var (tools, vsCode) = await Task.Run(() =>
            {
                if (string.IsNullOrWhiteSpace(dir) || !FolderProbe.Exists(dir)) return (new List<ProjectTool>(), (string?)null);
                var code = ProjectTools.FindVSCode();
                return (ProjectTools.For(dir, code), code);
            });
            var menu = row is GroupHeadingRow heading ? BuildGroupMenu(heading) : BuildRowMenu(row, tools, vsCode, SelectedWith(row, anchor));
            if (menu.Items.Count == 0) return;
            menu.PlacementTarget = anchor;
            menu.Placement = atMouse ? PlacementMode.MousePoint : PlacementMode.Bottom;
            menu.IsOpen = true;
        }
        catch (Exception ex)
        {
            App.Log(ex);
            SetAllStatus("Couldn't open the menu: " + ex.Message);
        }
        finally
        {
            _menuOpening = false;
        }
    }

    private static string? FolderOf(object row) => row is TerminalRow t ? t.Session.Folder : (row as IProjectRow)?.ProjectFolder;

    /// <summary>The rows the menu is for: the whole selection when the row is part of it, otherwise just that row (which becomes the selection).</summary>
    private static List<object> SelectedWith(object row, FrameworkElement anchor)
    {
        DependencyObject? d = anchor;
        while (d is not (null or ListBox)) d = System.Windows.Media.VisualTreeHelper.GetParent(d);
        if (d is not ListBox list) return new List<object> { row };
        if (!list.SelectedItems.Contains(row)) list.SelectedItem = row;
        return InListOrder(list).Where(r => r is not GroupHeadingRow).ToList();
    }

    internal ContextMenu BuildRowMenu(object row, IReadOnlyList<ProjectTool> tools, string? vsCode, IReadOnlyList<object>? selected = null)
    {
        var menu = new ContextMenu();
        bool groupable = row is SessionRow or TerminalRow;
        if (selected is { Count: > 1 })
        {
            if (groupable) AddMoveMenu(menu, selected);
            AddItem(menu, $"Copy {selected.Count} names", "Ctrl+C", () => CopyNames(selected.OfType<IOpenableRow>().Select(x => x.MainLabel).ToList()));
            return menu;
        }
        if (row is IOpenableRow r)
        {
            if (r.IsOpen)
            {
                AddItem(menu, "Show window", "Enter", () => _ = ShowRowAsync(r));
                if (row is not (TerminalRow or GroupTerminalRow)) AddItem(menu, "Open a second copy…", "", () => _ = OpenRowAsync(r), r.CanOpen, r.CanOpen ? "Two windows on one conversation can mix up its history, so you're asked first" : r.OpenTooltip);
            }
            else if (row is CurrentRow { FileGone: true } gone) AddItem(menu, "Remove from group", "", () => RemoveFromGroup(gone));
            else AddItem(menu, "Open", "Enter", () => _ = OpenRowAsync(r), r.CanOpen, r.OpenTooltip);
        }
        Divide(menu);
        if (groupable) AddMoveMenu(menu, new[] { row });
        if (row is INameableRow n && row is not GroupTerminalRow)
        {
            AddItem(menu, "Rename…", "F2", () => RenameRow(row), n.NameableSessionId != null);
            if (n.NameableSessionId is { } id && _names.Get(id) != null) AddItem(menu, "Clear name", "", () => SetNickname(id, null), tip: "Go back to the session's own title");
        }
        if (row is IOpenableRow named) AddItem(menu, "Copy name", "Ctrl+C", () => CopyNames(new[] { named.MainLabel }));
        Divide(menu);
        if (FolderOf(row) is { Length: > 0 } dir)
        {
            // What it runs, for the two that run something.
            foreach (var tool in tools) AddItem(menu, tool.Title, tool.Kind is ToolKind.RemotionStudio or ToolKind.DevServer ? tool.Detail ?? "" : "", () => _ = RunToolAsync(tool, dir, vsCode));
            if (tools.Count == 0) AddItem(menu, "The folder can't be found", "", () => { }, enabled: false);
        }
        if (menu.Items.Count > 0 && menu.Items[^1] is Separator) menu.Items.RemoveAt(menu.Items.Count - 1);
        return menu;
    }

    private static MenuItem AddItem(ItemsControl menu, string text, string keys, Action run, bool enabled = true, string? tip = null)
    {
        // A TextBlock, not a string: an underscore in a name would be read as an access key.
        var item = new MenuItem { Header = new TextBlock { Text = text }, InputGestureText = keys, IsEnabled = enabled, ToolTip = string.IsNullOrEmpty(tip) ? null : tip };
        System.Windows.Automation.AutomationProperties.SetName(item, text + (keys.Length > 0 ? ", " + keys : ""));
        ToolTipService.SetShowOnDisabled(item, true);
        item.Click += (_, _) => run();
        menu.Items.Add(item);
        return item;
    }

    private static void Divide(ItemsControl menu)
    {
        if (menu.Items.Count > 0 && menu.Items[^1] is not Separator) menu.Items.Add(new Separator());
    }

    /// <summary>Copies the names of the given rows, one to a line.</summary>
    private void CopyNames(IReadOnlyCollection<string> names)
    {
        if (names.Count == 0) return;
        try
        {
            Clipboard.SetText(string.Join("\r\n", names));
            SetAllStatus(names.Count == 1 ? $"Copied “{names.First()}”" : $"Copied {names.Count} names");
        }
        catch (Exception ex) // another program can hold the clipboard open for a moment
        {
            App.Log(ex);
            SetAllStatus("Couldn't copy: another program is using the clipboard. Try again.");
        }
    }
}
