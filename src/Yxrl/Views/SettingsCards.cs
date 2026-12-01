using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Yxrl.Views;

internal static class SettingsCards
{
    internal static Border Card(UIElement child, double topMargin = 10)
    {
        var border = new Border
        {
            Child = child,
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(15, 13, 15, 13),
            Margin = new Thickness(0, topMargin, 0, 0)
        };
        border.SetResourceReference(Border.BackgroundProperty, "Paper");
        border.SetResourceReference(Border.BorderBrushProperty, "Line");
        return border;
    }

    internal static TextBlock SectionTitle(string title, Thickness? margin = null) => new()
    {
        Text = title,
        FontWeight = FontWeights.SemiBold,
        FontSize = 14.5,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = margin ?? new Thickness(0, 0, 0, 6)
    };

    internal static TextBlock Muted(string text)
    {
        var block = new TextBlock
        {
            Text = text,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 4)
        };
        block.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return block;
    }

    internal static Border Badge(string text, bool accent)
    {
        var label = new TextBlock { Text = text, FontSize = 10.5, FontWeight = FontWeights.Medium };
        label.SetResourceReference(TextBlock.ForegroundProperty, accent ? "Accent" : "Muted");
        var badge = new Border
        {
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(6, 1.5, 6, 1.5),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = label
        };
        badge.SetResourceReference(Border.BackgroundProperty, accent ? "Hot" : "Card");
        return badge;
    }

    internal static void Field(StackPanel parent, string label, Control control, double topMargin = 8)
    {
        var title = new TextBlock { Text = label, FontSize = 12, Margin = new Thickness(0, topMargin, 0, 4) };
        title.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        parent.Children.Add(title);
        AutomationProperties.SetName(control, label);
        parent.Children.Add(control);
    }

    internal static void SetStatusPill(Border pill, TextBlock label, string text, string backgroundKey, string foregroundKey)
    {
        label.Text = text;
        label.SetResourceReference(TextBlock.ForegroundProperty, foregroundKey);
        pill.SetResourceReference(Border.BackgroundProperty, backgroundKey);
        pill.Visibility = Visibility.Visible;
    }
}
