using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Stowdeck;

/// <summary>A question or message: a heading that says it in a few words, the detail, and buttons named by what they do.</summary>
/// <param name="Default">The button Enter presses (it has the focus when the box opens).</param>
/// <param name="Cancel">The button Esc and the close button stand for.</param>
internal sealed record Message(string Heading, string Body, IReadOnlyList<string> Buttons, int Default = 0, int Cancel = -1)
{
    public const string CloseText = "Close";

    /// <summary>Something to tell you, with nothing to decide.</summary>
    public static Message Note(string heading, string body = "") => new(heading, body, new[] { CloseText });

    /// <summary>Do it or not. <paramref name="safe"/>: Enter cancels, for anything that can't simply be undone.</summary>
    public static Message Confirm(string heading, string body, string action, bool safe = false) => new(heading, body, new[] { action, "Cancel" }, safe ? 1 : 0, 1);
}

/// <summary>
/// Stowdeck's own message box. It follows the theme, and works with the keyboard: Enter for the default button, Esc to
/// cancel, Tab and the arrow keys between buttons.
/// </summary>
public partial class MessageWindow : Window
{
    private int _answer;

    internal MessageWindow(Message message)
    {
        InitializeComponent();
        Title = "Stowdeck";
        Heading.Text = message.Heading;
        Body.Text = message.Body;
        Body.Visibility = message.Body.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(this, message.Heading);
        AutomationProperties.SetHelpText(this, message.Body);
        int cancel = message.Cancel >= 0 ? message.Cancel : message.Buttons.Count == 1 ? 0 : -1;
        _answer = cancel;
        for (int i = 0; i < message.Buttons.Count; i++)
        {
            int answer = i;
            var button = new Button { Content = message.Buttons[i], MinWidth = 76, IsDefault = i == message.Default, IsCancel = i == cancel };
            if (i == message.Default) button.SetResourceReference(StyleProperty, "PrimaryButton");
            button.Click += (_, _) => { _answer = answer; Close(); };
            Buttons.Children.Add(button);
            if (i == message.Default) Loaded += (_, _) => button.Focus();
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Theme.ApplyTitleBar(this);
    }

    /// <summary>Shows the box and waits. Returns the number of the button pressed (the cancel one for Esc or the close button).</summary>
    internal static int Ask(Window? owner, Message message)
    {
        var box = new MessageWindow(message);
        if (owner is { IsVisible: true }) box.Owner = owner;
        else box.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        box.ShowDialog();
        return box._answer;
    }
}
