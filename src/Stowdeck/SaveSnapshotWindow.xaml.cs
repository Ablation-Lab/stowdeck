using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;
using Stowdeck.Models;
using Stowdeck.Services;
using Stowdeck.ViewModels;

namespace Stowdeck;

public partial class SaveSnapshotWindow : Window
{
    private readonly List<SaveCandidate> _candidates;
    private readonly DateTimeOffset _now = DateTimeOffset.Now;
    private readonly Func<List<SaveCandidate>, Task<List<SaveCandidate>>>? _inOrder;
    private string _suggested;
    private bool _saving;

    public Snapshot? Result { get; private set; }

    /// <param name="inOrder">Puts what's ticked in the order it's saved in. Without it, that's the order of the list.</param>
    public SaveSnapshotWindow(List<SaveCandidate> candidates, Func<List<SaveCandidate>, Task<List<SaveCandidate>>>? inOrder = null)
    {
        InitializeComponent();
        _inOrder = inOrder;
        _candidates = candidates;
        foreach (var c in _candidates) c.PropertyChanged += Candidate_PropertyChanged;
        List.ItemsSource = _candidates;
        NameBox.Text = _suggested = Suggest();
        Loaded += (_, _) => { NameBox.Focus(); NameBox.SelectAll(); };
        UpdateCount();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Theme.ApplyTitleBar(this);
    }

    private void Candidate_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SaveCandidate.IsChecked)) UpdateCount();
    }

    private void UpdateCount()
    {
        int n = _candidates.Count(c => c.IsChecked);
        CountText.Text = $"{n} of {_candidates.Count} selected";
        SaveButton.IsEnabled = n > 0;
        if (NameBox.Text != _suggested) return; // you've typed your own
        NameBox.Text = _suggested = Suggest();
    }

    /// <summary>Named after the groups of what's ticked, or the date.</summary>
    private string Suggest() => SessionQueries.SuggestedSnapshotName(_candidates.Where(c => c.IsChecked).Select(c => c.Group).ToList(), _now);

    private void SnapshotNoteBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) =>
        SnapshotNotePlaceholder.Visibility = SnapshotNoteBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

    private void All_Click(object sender, RoutedEventArgs e) { foreach (var c in _candidates) c.IsChecked = true; }
    private void None_Click(object sender, RoutedEventArgs e) { foreach (var c in _candidates) c.IsChecked = false; }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_saving) return;
        var name = NameBox.Text.Trim();
        if (name.Length == 0)
        {
            NameBox.Focus();
            return;
        }
        var picked = _candidates.Where(c => c.IsChecked).ToList();
        if (picked.Count == 0) return;

        // The main window waits behind this one, so nobody closes the app before it's saved
        _saving = true;
        var note = SnapshotNoteBox.Text;
        if (_inOrder != null) picked = await _inOrder(picked);
        if (!IsVisible) return; // cancelled meanwhile
        Result = SnapshotSaving.Build(name, note, picked, DateTimeOffset.Now);
        DialogResult = true;
    }
}
