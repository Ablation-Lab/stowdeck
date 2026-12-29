using System.Windows;
using System.Windows.Input;
using Stowdeck.Models;
using Stowdeck.Services;
using Stowdeck.ViewModels;

namespace Stowdeck;

/// <summary>A session that can be ticked in the group box.</summary>
public sealed class GroupCandidate : Observable
{
    private bool _isChecked;
    public required GroupMember Member { get; init; }
    public required string Label { get; init; }
    /// <summary>The group it's in now, when that's another one: ticking it moves it.</summary>
    public string? OtherGroup { get; init; }
    public string Tooltip { get; init; } = "";
    public bool IsChecked { get => _isChecked; set => Set(ref _isChecked, value); }
    public override string ToString() => $"{Label}, {Detail}";
    public string Detail => (OtherGroup == null ? "" : $"in {OtherGroup} · ") + Fmt.FolderName(Member.Folder);
}

/// <summary>
/// The New group box, which also edits a group: its name, its colour, the sessions in it, and the folder rule. The rule is
/// off until you tick it, and its text always names exactly the folders it would cover.
/// </summary>
public partial class GroupWindow : Window
{
    public sealed class ColourChoice(string key) : Observable
    {
        private bool _isChecked;
        public string Key => key;
        public string Name => GroupColours.NameOf(key);
        public bool IsChecked { get => _isChecked; set => Set(ref _isChecked, value); }
    }

    private readonly IReadOnlyList<GroupCandidate> _candidates;
    private readonly HashSet<GroupCandidate> _tickedAtFirst;
    private readonly (string Name, string Colour) _atFirst;
    private readonly List<ColourChoice> _colours;
    private readonly IReadOnlyList<string> _ruleBefore;
    private readonly Func<string, string?> _ruleElsewhere;

    public string GroupName => SessionGroup.CleanName(NameBox.Text) ?? "";
    public string Colour => _colours.First(c => c.IsChecked).Key;
    public IReadOnlyList<GroupCandidate> Ticked => _candidates.Where(c => c.IsChecked).ToList();
    /// <summary>What you changed since the box opened. Only that is saved: the group may have been changed elsewhere meanwhile.</summary>
    public GroupEdit Changes => new(
        GroupName == _atFirst.Name ? null : GroupName,
        Colour == _atFirst.Colour ? null : Colour,
        Ticked.Where(c => !_tickedAtFirst.Contains(c)).Select(c => c.Member).ToList(),
        _tickedAtFirst.Where(c => !c.IsChecked).Select(c => c.Member).ToList(),
        AddedFolders, RemovedFolders);
    /// <summary>The folders whose new sessions join by themselves (none when the box isn't ticked).</summary>
    public IReadOnlyList<string> Folders => RuleBox.IsChecked == true ? RuleFolders() : Array.Empty<string>();

    /// <summary>What saving would add to and take from the rule as it was when the box opened.</summary>
    public IReadOnlyList<string> AddedFolders => Folders.Where(f => !_ruleBefore.Any(b => FolderPath.Same(b, f))).ToList();
    public IReadOnlyList<string> RemovedFolders => _ruleBefore.Where(b => !Folders.Any(f => FolderPath.Same(b, f))).ToList();

    /// <param name="group">The group to edit, or null for a new one.</param>
    /// <param name="ruleElsewhere">The name of another group whose rule covers a folder already.</param>
    /// <param name="terminals">How many terminals will be added as well.</param>
    public GroupWindow(SessionGroup? group, IReadOnlyList<GroupCandidate> candidates, string nextColour, Func<string, string?> ruleElsewhere, int terminals = 0)
    {
        InitializeComponent();
        Title = group == null ? "New group" : "Edit group";
        SaveButton.Content = group == null ? "Create group" : "Save changes";
        NameBox.Text = group?.Name ?? "";
        _colours = GroupColours.Keys.Select(k => new ColourChoice(k)).ToList();
        _colours.First(c => c.Key == GroupColours.Resolve(group?.Colour ?? nextColour)).IsChecked = true;
        ColourList.ItemsSource = _colours;
        _atFirst = (GroupName, Colour);
        _candidates = candidates;
        _tickedAtFirst = candidates.Where(c => c.IsChecked).ToHashSet();
        foreach (var c in _candidates) c.PropertyChanged += (_, _) => ShowRule();
        SessionList.ItemsSource = _candidates;
        NoSessions.Visibility = _candidates.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _ruleBefore = group?.Folders.Select(f => f.Path).ToList() ?? new List<string>();
        _ruleElsewhere = ruleElsewhere;
        RuleBox.IsChecked = _ruleBefore.Count > 0;
        if (terminals > 0)
        {
            TerminalsText.Text = terminals == 1 ? "The selected terminal is added as well." : $"The {terminals} selected terminals are added as well.";
            TerminalsText.Visibility = Visibility.Visible;
        }
        ShowRule();
        UpdateSave();
        Loaded += (_, _) => { NameBox.Focus(); NameBox.SelectAll(); };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Theme.ApplyTitleBar(this);
    }

    /// <summary>
    /// With a rule already: its folders, plus those of sessions ticked since. Without one: the folders of everything ticked.
    /// So opening the box and saving it never changes a rule by itself.
    /// </summary>
    private List<string> RuleFolders()
    {
        var ticked = Ticked.Where(c => _ruleBefore.Count == 0 || !_tickedAtFirst.Contains(c)).Select(c => c.Member.Folder);
        return _ruleBefore.Concat(ticked).Select(FolderPath.Normalise).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private void ShowRule()
    {
        var folders = RuleFolders();
        RuleBox.IsEnabled = folders.Count > 0;
        var names = folders.Select(Fmt.FolderName).ToList();
        RuleText.Text = names.Count switch
        {
            0 => "When they start in the same folder as a ticked session",
            1 => $"When they start in {names[0]}",
            _ => $"When they start in {string.Join(", ", names.Take(names.Count - 1))} or {names[^1]}",
        };
        RuleBox.ToolTip = folders.Count == 0 ? null : string.Join("\n", folders);
        var taken = folders.Select(f => (Folder: Fmt.FolderName(f), Group: _ruleElsewhere(f))).Where(x => x.Group != null).ToList();
        RuleNote.Text = "Only exactly there, not in folders inside it." +
                        (taken.Count == 0 ? "" : $" New sessions in {taken[0].Folder} go to {taken[0].Group} now; this changes that.");
    }

    private void NameBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) => UpdateSave();

    private void UpdateSave()
    {
        SaveButton.IsEnabled = GroupName.Length > 0;
        SaveButton.ToolTip = SaveButton.IsEnabled ? null : "Give the group a name first";
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (GroupName.Length > 0) DialogResult = true;
    }
}
