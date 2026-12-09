using System.Windows;
using System.Windows.Forms;
using Drawing = System.Drawing;

namespace Stowdeck;

/// <summary>
/// Colours for the tray icon's menu. It's a Windows Forms menu, so it doesn't use the WPF styles: it gets the same
/// palette (Raised, Text, Hover, Border) through its own colour table, and is restyled when the theme changes.
/// </summary>
internal static class TrayMenu
{
    public sealed record Colours(Drawing.Color Back, Drawing.Color Fore, Drawing.Color Hover, Drawing.Color Border);

    public static Colours From(ResourceDictionary palette) =>
        new(Get(palette, "Raised"), Get(palette, "Text"), Get(palette, "Hover"), Get(palette, "Border"));

    private static Drawing.Color Get(ResourceDictionary palette, string key) =>
        palette[key] is System.Windows.Media.SolidColorBrush b ? Drawing.Color.FromArgb(b.Color.A, b.Color.R, b.Color.G, b.Color.B)
            : Drawing.SystemColors.Menu;

    public static void Apply(ContextMenuStrip menu, Colours c)
    {
        menu.ShowImageMargin = false; // no icons, and no light gradient strip down the side
        menu.Renderer = new ToolStripProfessionalRenderer(new Table(c)) { RoundedEdges = false };
        menu.BackColor = c.Back;
        menu.ForeColor = c.Fore;
        foreach (ToolStripItem item in menu.Items)
        {
            item.BackColor = c.Back;
            item.ForeColor = c.Fore;
        }
    }

    private sealed class Table(Colours c) : ProfessionalColorTable
    {
        public override Drawing.Color ToolStripDropDownBackground => c.Back;
        public override Drawing.Color MenuBorder => c.Border;
        public override Drawing.Color MenuItemBorder => c.Hover;
        public override Drawing.Color MenuItemSelected => c.Hover;
        public override Drawing.Color MenuItemSelectedGradientBegin => c.Hover;
        public override Drawing.Color MenuItemSelectedGradientEnd => c.Hover;
        public override Drawing.Color MenuItemPressedGradientBegin => c.Hover;
        public override Drawing.Color MenuItemPressedGradientEnd => c.Hover;
        public override Drawing.Color ImageMarginGradientBegin => c.Back;
        public override Drawing.Color ImageMarginGradientMiddle => c.Back;
        public override Drawing.Color ImageMarginGradientEnd => c.Back;
        public override Drawing.Color SeparatorDark => c.Border;
        public override Drawing.Color SeparatorLight => c.Back;
    }
}
