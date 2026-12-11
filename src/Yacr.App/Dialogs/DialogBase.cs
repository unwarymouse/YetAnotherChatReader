using System.Windows;
using System.Windows.Controls;

namespace Yacr.App.Dialogs;

/// <summary>Common shell for the small modal entry dialogs.</summary>
public abstract class DialogBase : Window
{
    protected DialogBase(string title)
    {
        Title = title;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        MinWidth = 360;
    }

    protected Button OkButton { get; } = new() { Content = "OK", IsDefault = true, MinWidth = 80 };

    /// <summary>Right-aligned OK / Cancel row; <paramref name="extra"/>
    /// buttons sit on the left.</summary>
    protected FrameworkElement Buttons(params Button[] extra)
    {
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80, Margin = new Thickness(6, 0, 0, 0) };
        OkButton.Click += (_, _) =>
        {
            if (Validate()) DialogResult = true;
        };

        var panel = new DockPanel { Margin = new Thickness(0, 8, 0, 0), LastChildFill = false };
        DockPanel.SetDock(cancel, Dock.Right);
        DockPanel.SetDock(OkButton, Dock.Right);
        panel.Children.Add(cancel);
        panel.Children.Add(OkButton);
        foreach (var button in extra)
        {
            DockPanel.SetDock(button, Dock.Left);
            panel.Children.Add(button);
        }
        return panel;
    }

    /// <summary>Checked when OK is pressed; return false (after telling
    /// the user why) to keep the dialog open.</summary>
    protected virtual bool Validate() => true;

    /// <summary>For <see cref="Validate"/>: false, after saying so, when
    /// the required <paramref name="box"/> is blank (the caller would
    /// otherwise drop the entry without a word).</summary>
    protected bool Require(TextBox box, string field)
    {
        if (box.Text.Trim().Length > 0) return true;
        MessageBox.Show(this, $"{field} can't be empty.", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        box.Focus();
        return false;
    }

    /// <summary>Put <paramref name="children"/> in a padded vertical stack.</summary>
    protected void SetBody(params UIElement[] children)
    {
        var stack = new StackPanel { Margin = new Thickness(14) };
        foreach (var child in children) stack.Children.Add(child);
        Content = stack;
    }
}
