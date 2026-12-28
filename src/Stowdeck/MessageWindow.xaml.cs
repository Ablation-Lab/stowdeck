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

/// <summary>The questions asked before a session that's already open is opened again.</summary>
internal static class OpenQuestions
{
    public const int OpenClosed = 0, OpenAll = 1, Cancel = 2;
    private const string Why = "Opening one again gives you two windows on the same conversation, which can mix up its history.";

    public static Message SecondCopy(string name) =>
        new($"“{name}” is already open", Why + "\n\nTo go to the window it's in, use Show.", new[] { "Open a second copy", "Cancel" }, Default: 1, Cancel: 1);

    /// <summary>Another app opened it moments ago (or the connector did), and it can't be seen running yet.</summary>
    public static Message BeingOpened(string name, string by) =>
        new($"“{name}” is probably still starting", $"{by} opened it less than a minute ago.\n\n{Why}", new[] { "Open a second copy", "Cancel" }, Default: 1, Cancel: 1);

    public static Message SomeAlreadyOpen(IReadOnlyList<string> open, int total)
    {
        var names = string.Join("\n", open.Take(12).Select(n => "•  " + n)) + (open.Count > 12 ? $"\n…and {open.Count - 12} more" : "");
        return new(open.Count == total ? $"All {total} of these are already open" : $"{open.Count} of these {total} {(open.Count == 1 ? "is" : "are")} already open", names + "\n\n" + Why,
            new[] { "Open the closed ones", "Open all anyway", "Cancel" }, Default: OpenClosed, Cancel: Cancel);
    }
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

    /// <summary>Tests set this, so a question nobody expected fails the test instead of appearing on the screen.</summary>
    internal static Func<Message, int>? InTests { get; set; }

    /// <summary>Shows the box and waits. Returns the number of the button pressed (the cancel one for Esc or the close button).</summary>
    internal static int Ask(Window? owner, Message message)
    {
        if (InTests is { } answer) return answer(message);
        var box = new MessageWindow(message);
        if (owner is { IsVisible: true }) box.Owner = owner;
        else box.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        box.ShowDialog();
        return box._answer;
    }
}
