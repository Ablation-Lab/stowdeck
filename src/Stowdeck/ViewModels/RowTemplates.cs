using System.Windows;
using System.Windows.Controls;

namespace Stowdeck.ViewModels;

/// <summary>Picks a template for each entry of the Current list: a group's heading, or the one all rows share.</summary>
public sealed class RowTemplates : DataTemplateSelector
{
    public DataTemplate? Session { get; set; }
    public DataTemplate? Heading { get; set; }

    public override DataTemplate? SelectTemplate(object item, DependencyObject container) => item is GroupHeadingRow ? Heading : Session;
}
