using System.Windows;
using Stowdeck.Services;

namespace Stowdeck.ViewModels;

/// <summary>A row for something that's either open now (its button is Show) or can be opened (Open).</summary>
public interface IOpenableRow
{
    string MainLabel { get; }
    string? NameableSessionId { get; }
    bool IsOpen { get; }
    /// <summary>The process it's running in, when the row knows (Show checks it again before doing anything).</summary>
    int? Pid { get; }
    bool CanOpen { get; }
    string OpenTooltip { get; }
    LaunchItem? ToLaunchItem();
}

/// <summary>A row for a terminal that isn't Claude Code: on Terminals, in a group on Current, or in a snapshot.</summary>
public interface ITerminalRow : IOpenableRow
{
    /// <summary>When its process started, so a process that got the same PID later isn't taken for it.</summary>
    long? ProcessCreated { get; }
}

/// <summary>A row with a project folder: its menu has the project's tools, and git work shows under the folder.</summary>
public interface IProjectRow
{
    /// <summary>The project folder, or null when none is recorded.</summary>
    string? ProjectFolder { get; }
    bool FolderMissing { get; }
    GitBadge Git { get; }
}

/// <summary>The badge's state for one row; set from the background git check (see <see cref="GitStatusCache"/>).</summary>
public sealed class GitBadge : Observable
{
    private GitState? _state;

    public GitState? State
    {
        get => _state;
        set
        {
            if (ReferenceEquals(_state, value) || Equals(_state, value)) return;
            _state = value;
            Raise(string.Empty);
        }
    }

    public Visibility Visibility => _state?.HasWork == true ? Visibility.Visible : Visibility.Collapsed;
    public string Text => _state?.BadgeText ?? "";
    public string Tooltip => _state?.Describe() ?? "";
}
