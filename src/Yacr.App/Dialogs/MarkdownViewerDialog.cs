using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using Yacr.App.Help;

namespace Yacr.App.Dialogs;

/// <summary>Shows one of the Help documents. Links to headings scroll,
/// links to the other documents load them here, web links open in the
/// browser.</summary>
public sealed class MarkdownViewerDialog : Window
{
    private readonly FlowDocumentScrollViewer _viewer = new()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        Background = Brushes.Transparent,
    };
    private string _path = "";
    private RenderedMarkdown _rendered = new();

    public MarkdownViewerDialog(string path, string? anchor = null)
    {
        Width = 820;
        Height = 720;
        MinWidth = 480;
        MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var openExternally = Ui.Btn("Open in default app", OpenExternally,
            "Open this markdown file in whatever program is registered for .md on your system " +
            "(your editor, GitHub Desktop, etc).");
        var close = new Button { Content = "Close", MinWidth = 80, IsCancel = true, IsDefault = true };
        close.Click += (_, _) => Close();
        var buttons = new DockPanel { LastChildFill = false };
        DockPanel.SetDock(openExternally, Dock.Left);
        DockPanel.SetDock(close, Dock.Right);
        buttons.Children.Add(openExternally);
        buttons.Children.Add(close);
        var bar = new Border
        {
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(12, 8, 12, 8),
            Child = buttons,
        };

        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Bottom);
        root.Children.Add(bar);
        root.Children.Add(_viewer);
        Content = root;

        Load(path, anchor);
    }

    /// <summary>The document being shown.</summary>
    public string DocumentPath => _path;

    private void Load(string path, string? anchor)
    {
        _path = Path.GetFullPath(path);
        Title = HelpDocs.TitleFor(_path);
        string text;
        try
        {
            text = File.ReadAllText(_path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            text = $"# Could not load `{Path.GetFileName(_path)}`\n\n" +
                   $"Error: `{ex.GetType().Name}: {ex.Message}`\n\nExpected at: `{_path}`\n";
        }

        _rendered = MarkdownRenderer.Render(text, OnLink);
        var document = _rendered.Document;
        document.FontFamily = new FontFamily("Segoe UI");
        document.FontSize = 14;
        document.PagePadding = new Thickness(26, 14, 26, 20);
        document.TextAlignment = TextAlignment.Left;
        document.Background = Brushes.Transparent;
        document.SetResourceReference(FlowDocument.ForegroundProperty, "TextFillColorPrimaryBrush");
        _viewer.Document = document;
        if (!string.IsNullOrEmpty(anchor)) ScrollTo(anchor);
    }

    /// <summary>Put the heading with this anchor at the top of the view.</summary>
    private void ScrollTo(string anchor)
    {
        if (!_rendered.Anchors.TryGetValue(anchor, out var block)) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            // Going to the end first makes BringIntoView stop with the
            // heading at the top instead of the bottom edge.
            _viewer.ApplyTemplate();
            (_viewer.Template?.FindName("PART_ContentHost", _viewer) as ScrollViewer)?.ScrollToEnd();
            Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () => block.BringIntoView());
        });
    }

    private void OnLink(string url)
    {
        if (url.StartsWith('#'))
        {
            ScrollTo(url[1..]);
            return;
        }
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            if (uri.Scheme is "http" or "https" or "mailto") Launch(uri.AbsoluteUri);
            return;
        }

        // Another document in the same folder, e.g. InlineTags.md#faq.
        var (file, anchor) = HelpDocs.SplitLink(url);
        string folder = Path.GetDirectoryName(_path)!;
        string target = Path.GetFullPath(Path.Combine(folder, file));
        if (file.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
            && string.Equals(Path.GetDirectoryName(target), folder, StringComparison.OrdinalIgnoreCase)
            && File.Exists(target))
        {
            Load(target, anchor);
            return;
        }
        // Say so rather than ignore the click (e.g. a document that was
        // not installed next to this one).
        MessageBox.Show(this, $"This link can't be opened here:\n\n{url}\n\nOnly Help documents in\n{folder}\nare shown.",
            Title, MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void OpenExternally() => Launch(_path);

    private void Launch(string target)
    {
        try
        {
            // Only the launch matters: release the process handle at once.
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            MessageBox.Show(this, $"Couldn't open {target}:\n\n{ex.Message}", Title, MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }
}
