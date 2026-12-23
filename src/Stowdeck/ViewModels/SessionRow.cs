using System.Windows;
using System.Windows.Media;
using Stowdeck.Models;
using Stowdeck.Services;

namespace Stowdeck.ViewModels;

/// <summary>
/// The columns of the Current and Recent lists: status dot or tick box, session, folder, model, status, buttons. The
/// widths are the same for every row, so the left edges line up. In a narrow window the folder column goes first, then
/// the context line; the session's name and its status always stay.
/// </summary>
public sealed class RowColumns : Observable
{
    internal const double FolderFrom = 800, ContextFrom = 660, WideFrom = 1240;
    private double _width = double.NaN;

    public GridLength Folder { get; private set; } = new(154);
    public GridLength Model { get; private set; } = new(134);
    public GridLength Status { get; private set; } = new(100);
    public Visibility FolderVisibility { get; private set; } = Visibility.Visible;
    public Visibility ContextVisibility { get; private set; } = Visibility.Visible;

    /// <summary>Fits the columns to the window's width (called when it's resized).</summary>
    public void Fit(double windowWidth)
    {
        if (windowWidth == _width) return;
        _width = windowWidth;
        bool folder = windowWidth >= FolderFrom, context = windowWidth >= ContextFrom, wide = windowWidth >= WideFrom;
        Folder = new GridLength(!folder ? 0 : wide ? 230 : 154);
        Model = new GridLength(context ? 134 : 116);
        FolderVisibility = folder ? Visibility.Visible : Visibility.Collapsed;
        ContextVisibility = context ? Visibility.Visible : Visibility.Collapsed;
        Raise(string.Empty);
    }
}

/// <summary>What a row on the Current or Recent tab shows. One template draws them all, so they can't drift apart.</summary>
public abstract class SessionRow : Observable, INameableRow, IProjectRow, ISearchableRow, IOpenableRow
{
    private string? _nickname;

    // ------------------------------------------------------------ the session

    /// <summary>What the transcript says (null before the first message, or when the file has gone).</summary>
    protected abstract SessionInfo? Session { get; }
    protected abstract string? Title { get; }
    public abstract string? NameableSessionId { get; }
    public abstract string? ProjectFolder { get; }
    /// <summary>Checked off the UI thread, through <see cref="Services.FolderProbe"/>.</summary>
    public bool FolderMissing { get; set; }

    public string? Nickname
    {
        get => _nickname;
        set { _nickname = value; Raise(string.Empty); }
    }

    public string MainLabel => Fmt.MainLabel(Nickname, Title, ProjectFolder);
    public string SecondaryText => Fmt.SecondaryText(Nickname, Title, ProjectFolder);
    public string FolderName => Fmt.FolderName(ProjectFolder);
    public string FolderTooltip => ProjectFolder ?? "The folder isn't known";
    public Visibility MissingVisibility => FolderMissing ? Visibility.Visible : Visibility.Collapsed;
    public Visibility GitTextVisibility => FolderMissing ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>The second line: usually your last message, without a leading "Terminal: …" line.</summary>
    public abstract string Summary { get; }

    // ------------------------------------------------------------ model

    public string ModelText => Session?.Model?.Label ?? "";
    public string ContextText => Session?.Model?.Context ?? "";
    /// <summary>Null (no tooltip) when no reply has been read yet: the column is blank then.</summary>
    public string? ModelTooltip => Session?.Model?.Describe(Fmt.When);

    // ------------------------------------------------------------ status

    public abstract string StatusText { get; }
    /// <summary>How long it has been like that, or when it was last active.</summary>
    public abstract string StatusDetail { get; }
    public abstract Brush StatusBrush { get; }
    /// <summary>Waiting for you: the row is tinted.</summary>
    public virtual bool NeedsYou => false;
    /// <summary>Closed: the row's text is grey.</summary>
    public virtual bool IsDimmed => false;
    public virtual Visibility DotVisibility => Visibility.Collapsed;
    /// <summary>A filled dot for working and needs you; a hollow ring otherwise.</summary>
    public virtual Brush DotFill => Brushes.Transparent;
    public virtual Visibility TickVisibility => Visibility.Collapsed;

    /// <summary>After a light/dark switch: the status colours come from the new palette.</summary>
    public void RefreshTheme()
    {
        Raise(nameof(StatusBrush));
        Raise(nameof(DotFill));
    }

    // ------------------------------------------------------------ showing and opening

    public abstract bool IsOpen { get; }
    public virtual int? Pid => null;
    /// <summary>The row's one button: Show for an open session, Open for a closed one.</summary>
    public string ButtonText => IsOpen ? "Show" : "Open";
    public bool CanPress => IsOpen || CanOpen;
    public string ButtonTooltip => IsOpen ? "Bring this session's window to the front" : OpenTooltip;
    public abstract bool CanOpen { get; }
    public abstract string OpenTooltip { get; }
    public abstract LaunchItem? ToLaunchItem();
    public abstract string Tooltip { get; }

    public GitBadge Git { get; } = new();

    // ------------------------------------------------------------ search

    public RowSearch Search { get; } = new();
    public bool IsSearchMatch => Search.IsMatch;
    public string? SearchSessionId => NameableSessionId;
    public string? TranscriptPath => Session?.FilePath;

    public virtual IEnumerable<SearchField> SearchFields() =>
        SearchFieldsFor.Session(MainLabel, SecondaryText, Nickname, Title, ProjectFolder, Session?.GitBranch, Git)
            // The part of the last message the row leaves out is still searched, as part of the full message.
            .Append(new SearchField("Last message", Session?.LastPrompt is { } p && PromptText.Shown(p) != p ? p : null, Shown: false));

    public void ShowSearch(SearchQuery? query, SearchMatch match, bool inConversations)
    {
        if (Search.Apply(query, match, inConversations)) Raise(nameof(IsSearchMatch));
    }
}
