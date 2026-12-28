using System.Windows;
using System.Windows.Interop;
using Stowdeck.Services;

namespace Stowdeck;

public partial class InputDialog : Window
{
    private readonly bool _mayBeEmpty;
    public string Value => ValueBox.Text;
    internal bool CanSave => _mayBeEmpty || ValueBox.Text.Trim().Length > 0;

    /// <param name="mayBeEmpty">Whether OK also takes an empty box; otherwise it does nothing then.</param>
    public InputDialog(string title, string prompt, string initial, bool mayBeEmpty = false)
    {
        InitializeComponent();
        _mayBeEmpty = mayBeEmpty;
        Title = title;
        PromptText.Text = prompt;
        ValueBox.Text = initial;
        Loaded += (_, _) => { ValueBox.Focus(); ValueBox.SelectAll(); };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Theme.ApplyTitleBar(this);
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (CanSave) DialogResult = true;
    }
}
