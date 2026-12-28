using System.Windows.Automation;

namespace Stowdeck.Services;

/// <summary>
/// The names of the tabs in a Windows Terminal window, from left to right, by UI Automation, as a screen reader finds them. It only reads:
/// no tab is selected and no window gets the focus or comes forward. What's in the terminals isn't looked at. It can take a while when
/// that window is busy, so only <see cref="TabOrder"/> calls it, with its time limit.
/// </summary>
internal static class TabStrip
{
    /// <summary>Null when there's no row of tabs. Throws when the window is closing or can't be read.</summary>
    public static IReadOnlyList<string?>? Read(IntPtr window)
    {
        if (Find(AutomationElement.FromHandle(window), 4) is not { } strip) return null;
        var ask = new CacheRequest();
        ask.Add(AutomationElement.NameProperty);
        using (ask.Activate())
            return strip.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TabItem))
                .Cast<AutomationElement>().Select(e => (string?)e.Cached.Name).ToList(); // also those there's no room for
    }

    /// <summary>The row of tabs is a few steps down, beside the terminal and never in it.</summary>
    private static AutomationElement? Find(AutomationElement from, int steps)
    {
        var below = new List<AutomationElement>();
        for (var e = TreeWalker.RawViewWalker.GetFirstChild(from); e != null; e = TreeWalker.RawViewWalker.GetNextSibling(e))
        {
            if (e.Current.ControlType == ControlType.Tab) return e;
            if (e.Current.ClassName != "TermControl") below.Add(e);
        }
        return steps > 1 ? below.Select(e => Find(e, steps - 1)).FirstOrDefault(e => e != null) : null;
    }
}
