using System.Windows;
using System.Windows.Controls;
using Yacr.Core.Chat;

namespace Yacr.App.Dialogs;

/// <summary>Add or remove the chat connections shown on the Chat tab.</summary>
public sealed class ConnectionsDialog : DialogBase
{
    private readonly HashSet<string> _added;
    private readonly Func<string, bool> _isConnected;
    private readonly Dictionary<string, (Button Button, TextBlock State)> _rows = new();
    private const double TextWidth = 300;

    private static readonly Dictionary<string, string> Descriptions = new()
    {
        [ChatConnections.Twitch] = "Read a Twitch channel's chat. No login needed.",
        [ChatConnections.YouTube] = "Read a YouTube live stream's chat. No login or API key needed.",
    };

    public ConnectionsDialog(IEnumerable<string> added, Func<string, bool> isConnected) : base("Connections")
    {
        _added = new HashSet<string>(added);
        _isConnected = isConnected;

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        int row = 0;
        foreach (var id in ChatConnections.All)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var text = new StackPanel { Margin = new Thickness(0, 0, 16, 12) };
            text.Children.Add(new TextBlock { Text = ChatConnections.DisplayName(id), FontWeight = FontWeights.SemiBold });
            text.Children.Add(new TextBlock
            {
                Text = Descriptions[id], Opacity = 0.65, TextWrapping = TextWrapping.Wrap,
                Width = TextWidth, HorizontalAlignment = HorizontalAlignment.Left,
            });
            var state = new TextBlock { Opacity = 0.65, FontStyle = FontStyles.Italic, Margin = new Thickness(0, 2, 0, 0) };
            text.Children.Add(state);
            Grid.SetRow(text, row);
            grid.Children.Add(text);

            string captured = id;
            var button = new Button { MinWidth = 90, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 12) };
            button.Click += (_, _) => Toggle(captured);
            Grid.SetRow(button, row);
            Grid.SetColumn(button, 1);
            grid.Children.Add(button);

            _rows[id] = (button, state);
            row++;
        }

        var hint = Ui.Hint("Choose which chats appear on the Chat tab. Removing one hides it; " +
            "its channel is remembered if you add it back.");
        hint.Width = TextWidth + 110;
        hint.HorizontalAlignment = HorizontalAlignment.Left;
        hint.Margin = new Thickness(0, 0, 0, 14);
        SetBody(hint, grid, Buttons());
        Refresh();
    }

    /// <summary>The connections to show, in display order.</summary>
    public IReadOnlyList<string> Added => ChatConnections.All.Where(_added.Contains).ToList();

    private void Toggle(string id)
    {
        if (!_added.Remove(id)) _added.Add(id);
        Refresh();
    }

    private void Refresh()
    {
        foreach (var (id, (button, state)) in _rows)
        {
            bool added = _added.Contains(id);
            button.Content = added ? "Remove" : "Add";
            state.Text = !added ? "Not added" : _isConnected(id) ? "Added, connected" : "Added";
        }
    }

    protected override bool Validate()
    {
        var dropping = ChatConnections.All.Where(id => !_added.Contains(id) && _isConnected(id)).ToList();
        if (dropping.Count == 0) return true;
        string names = string.Join(" and ", dropping.Select(ChatConnections.DisplayName));
        return MessageBox.Show(this, $"{names} is connected. Removing it disconnects it. Continue?",
            "Remove connection", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK;
    }
}
