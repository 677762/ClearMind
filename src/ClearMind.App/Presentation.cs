using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ClearMind;

internal static class Ui
{
    internal const string Ink = "#132F42", Muted = "#526D7D", Teal = "#007A70", Blue = "#226C9D", Purple = "#7953AE";
    internal static SolidColorBrush Paint(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }

    internal static TextBlock Text(string value, double size = 14, string color = Ink, bool bold = false, int top = 0) =>
        new()
        {
            Text = value,
            FontSize = size,
            Foreground = Paint(color),
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, top, 0, 0),
            TextWrapping = TextWrapping.Wrap
        };

    internal static StackPanel Stack(params UIElement[] children)
    {
        var panel = new StackPanel();
        foreach (var child in children) panel.Children.Add(child);
        return panel;
    }

    internal static StackPanel Row(params UIElement[] children)
    {
        var panel = Stack(children);
        panel.Orientation = Orientation.Horizontal;
        panel.VerticalAlignment = VerticalAlignment.Center;
        return panel;
    }

    internal static DockPanel Split(UIElement left, UIElement right)
    {
        var panel = new DockPanel();
        DockPanel.SetDock(right, Dock.Right);
        panel.Children.Add(right);
        panel.Children.Add(left);
        return panel;
    }

    internal static T Gap<T>(T element, double top = 0, double left = 0, double right = 0, double bottom = 0) where T : FrameworkElement
    {
        element.Margin = new Thickness(left, top, right, bottom);
        return element;
    }

    internal static Border Card(UIElement content, int top = 0, int padding = 22) =>
        new()
        {
            Child = content,
            Padding = new Thickness(padding),
            Margin = new Thickness(0, top, 0, 0),
            Style = (Style)Application.Current.FindResource("Card")
        };

    internal static Button ActionButton(string title, Action action, string style = "", int left = 0)
    {
        var button = new Button { Content = title, Margin = new Thickness(left, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        if (style.Length > 0) button.Style = (Style)Application.Current.FindResource(style);
        button.Click += (_, _) => action();
        return button;
    }

    internal static Border Badge(string glyph, string color = Teal, string fill = "#E1F6F0", int size = 44)
    {
        var icon = Text(glyph, size * .52, color);
        icon.FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        return new Border
        {
            CornerRadius = new CornerRadius(12),
            Width = size,
            Height = size,
            HorizontalAlignment = HorizontalAlignment.Left,
            Background = Paint(fill),
            Child = icon
        };
    }

    internal static FrameworkElement Bar(double fraction, string color = Teal, int height = 10)
    {
        fraction = Math.Clamp(fraction, 0, 1);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new() { Width = new GridLength(fraction, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new() { Width = new GridLength(1 - fraction, GridUnitType.Star) });
        grid.Children.Add(new Border { Background = Paint(color), CornerRadius = new CornerRadius(height / 2.0) });
        return new Border { Height = height, Background = Paint("#E2EBEF"), Child = grid, CornerRadius = new CornerRadius(height / 2.0) };
    }

    internal static string Size(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB", "PB", "EB"];
        double amount = bytes;
        int index = 0;
        while (Math.Abs(amount) >= 1024 && index < units.Length - 1) { amount /= 1024; index++; }
        return $"{amount:0.##} {units[index]}";
    }
}
