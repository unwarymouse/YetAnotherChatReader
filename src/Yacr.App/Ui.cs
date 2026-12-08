using System.Windows;
using System.Windows.Controls;

namespace Yacr.App;

/// <summary>Small builders for the code-built settings pages and dialogs.</summary>
internal static class Ui
{
    public static CheckBox Check(string text, bool isChecked, Action<bool> onChanged, string? tip = null)
    {
        var box = new CheckBox
        {
            Content = text,
            IsChecked = isChecked,
            ToolTip = tip,
            Margin = new Thickness(0, 0, 0, 6),
        };
        box.Checked += (_, _) => onChanged(true);
        box.Unchecked += (_, _) => onChanged(false);
        return box;
    }

    public static TextBlock Lbl(string text, string? tip = null) => new()
    {
        Text = text,
        ToolTip = tip,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(0, 0, 8, 0),
    };

    public static TextBlock Hint(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        Opacity = 0.65,
        Margin = new Thickness(0, 0, 0, 8),
    };

    public static Button Btn(string text, Action onClick, string? tip = null)
    {
        var button = new Button
        {
            Content = text,
            ToolTip = tip,
            MinWidth = 80,
            Margin = new Thickness(0, 0, 6, 0),
        };
        button.Click += (_, _) => onClick();
        return button;
    }

    /// <summary>Children left to right on one line.</summary>
    public static StackPanel Row(params UIElement[] children)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        foreach (var child in children) panel.Children.Add(child);
        return panel;
    }

    /// <summary>Two-column form: labels left, fields right.</summary>
    public static Grid Form(params (string Label, FrameworkElement Field)[] rows)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int i = 0; i < rows.Length; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = Lbl(rows[i].Label);
            label.Margin = new Thickness(0, 0, 10, 8);
            Grid.SetRow(label, i);
            Grid.SetColumn(label, 0);
            grid.Children.Add(label);

            var field = rows[i].Field;
            field.Margin = new Thickness(0, 0, 0, 8);
            Grid.SetRow(field, i);
            Grid.SetColumn(field, 1);
            grid.Children.Add(field);
        }
        return grid;
    }
}
