using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using Yacr.App;
using Yacr.App.Dialogs;
using Yacr.App.Help;
using Yacr.Core;

namespace Yacr.Tests;

/// <summary>Ninth sweep: the app shell (Yacr.App).</summary>
public class NinthSweepAppTests
{
    /// <summary>Run <paramref name="action"/> on a fresh STA thread (WPF
    /// objects need one) and rethrow what it throws.</summary>
    private static void OnSta(Action action)
    {
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        error?.Throw();
    }

    private static List<Hyperlink> Hyperlinks(TextElement element)
    {
        var found = new List<Hyperlink>();
        void Walk(TextElement e)
        {
            if (e is Hyperlink h) found.Add(h);
            IEnumerable<TextElement> children = e switch
            {
                Paragraph p => p.Inlines,
                Span s => s.Inlines,
                Section s => s.Blocks,
                List l => l.ListItems,
                ListItem li => li.Blocks,
                _ => Array.Empty<TextElement>(),
            };
            foreach (var child in children) Walk(child);
        }
        Walk(element);
        return found;
    }

    // An autolink in a link's text made WPF throw ("Hyperlink cannot be
    // placed within the scope of a Hyperlink"), so the whole Help document
    // failed to open.
    [Theory]
    [InlineData("[see <https://a.example> here](https://b.example)", "see https://a.example here")]
    [InlineData("[*see <mail@a.example>*](https://b.example)", "see mail@a.example")]
    public void LinkTextWithAnAutolinkRendersAsOneLink(string markdown, string text)
    {
        OnSta(() =>
        {
            var rendered = MarkdownRenderer.Render(markdown, _ => { });
            var paragraph = Assert.IsType<Paragraph>(Assert.Single(rendered.Document.Blocks));
            var link = Assert.Single(Hyperlinks(paragraph));
            Assert.Equal("https://b.example", link.ToolTip);
            Assert.Equal(text, new TextRange(link.ContentStart, link.ContentEnd).Text);
            Assert.Equal(new[] { "https://b.example" }, rendered.Links);
        });
    }

    [Fact]
    public void AutolinksOutsideLinksStayClickable()
    {
        OnSta(() =>
        {
            string clicked = "";
            var rendered = MarkdownRenderer.Render(
                "[outer <https://a.example>](https://b.example) then <https://c.example>", url => clicked = url);
            var links = Hyperlinks(rendered.Document.Blocks.FirstBlock);
            Assert.Equal(2, links.Count);
            Assert.Equal(new[] { "https://b.example", "https://c.example" }, rendered.Links);
            links[1].RaiseEvent(new System.Windows.RoutedEventArgs(Hyperlink.ClickEvent));
            Assert.Equal("https://c.example", clicked);
        });
    }

    // Raw HTML blocks were dropped with their text, while inline HTML is
    // shown as typed; comments stay hidden either way.
    [Fact]
    public void HtmlBlocksAreShownAsTyped()
    {
        OnSta(() =>
        {
            var rendered = MarkdownRenderer.Render(
                "<details>\n<summary>More options</summary>\n</details>\n\n<!-- hidden -->\n\nAfter", _ => { });
            var blocks = rendered.Document.Blocks.ToList();
            Assert.Equal(2, blocks.Count);
            var html = Assert.IsType<Paragraph>(blocks[0]);
            string text = new TextRange(html.ContentStart, html.ContentEnd).Text;
            Assert.Equal(
                string.Join(Environment.NewLine, "<details>", "<summary>More options</summary>", "</details>"),
                text);
            var after = Assert.IsType<Paragraph>(blocks[1]);
            Assert.Equal("After", new TextRange(after.ContentStart, after.ContentEnd).Text);
        });
    }

    // Imported or hand-edited settings could register a bare letter as the
    // global hotkey, taking it from every program; the capture box refuses
    // those, and TryParse now applies the same rule.
    [Theory]
    [InlineData("A", false)]
    [InlineData("Shift+A", false)]
    [InlineData("Space", false)]
    [InlineData("Escape", false)]
    [InlineData("Home", false)]
    [InlineData("F8", true)]
    [InlineData("Shift+F8", true)]
    [InlineData("Pause", true)]
    [InlineData("MediaPlayPause", true)]
    [InlineData("Ctrl+A", true)]
    [InlineData("Alt+Shift+A", true)]
    [InlineData("Win+A", true)]
    [InlineData("Ctrl+Shift+F8", true)]
    public void HotkeyTextAcceptsOnlyWhatTheCaptureBoxAllows(string text, bool expected)
    {
        bool parsed = HotkeyText.TryParse(text, out var modifiers, out var key);
        Assert.Equal(expected, parsed);
        if (parsed)
        {
            Assert.True(HotkeyText.IsAllowedCombination(modifiers, key));
            Assert.Equal(text, HotkeyText.Format(modifiers, key));
        }
    }

    [Fact]
    public void HotkeyRuleMatchesTheCaptureBoxRule()
    {
        // The capture box's rule, as it was written there.
        static bool BoxAllows(ModifierKeys m, Key k) =>
            !((m & ~ModifierKeys.Shift) == ModifierKeys.None && !HotkeyText.IsStandaloneKey(k));
        var modifierSets = new[]
        {
            ModifierKeys.None, ModifierKeys.Shift, ModifierKeys.Control, ModifierKeys.Alt,
            ModifierKeys.Windows, ModifierKeys.Control | ModifierKeys.Shift,
        };
        foreach (Key key in Enum.GetValues<Key>())
        {
            if (key == Key.None || HotkeyText.IsModifierKey(key)) continue;
            foreach (var m in modifierSets)
            {
                Assert.Equal(BoxAllows(m, key), HotkeyText.IsAllowedCombination(m, key));
                bool parsed = HotkeyText.TryParse(HotkeyText.Format(m, key), out var pm, out var pk);
                if (parsed) Assert.True(BoxAllows(pm, pk));
            }
        }
    }

    // Subscribe and snapshot are one step: every message is either in the
    // snapshot or passed to the handler, exactly once, even while another
    // thread keeps adding.
    [Fact]
    public void StatusHistorySubscribeSeesEachMessageExactlyOnce()
    {
        for (int round = 0; round < 50; round++)
        {
            var history = new StatusHistory();
            var seen = new List<string>();
            using var started = new ManualResetEventSlim();
            var writer = new Thread(() =>
            {
                started.Set();
                for (int i = 0; i < 200; i++) history.Add($"m{i}");
            });
            writer.Start();
            started.Wait();
            var snapshot = history.Subscribe((_, msg) => { lock (seen) seen.Add(msg); });
            writer.Join();
            var all = snapshot.Select(i => i.Message).Concat(seen).ToList();
            Assert.Equal(Enumerable.Range(0, 200).Select(i => $"m{i}"), all);
        }
    }

    [Fact]
    public void StatusLogKeepsTheHistoryLimitWhileOpen()
    {
        OnSta(() =>
        {
            var history = new StatusHistory();
            for (int i = 0; i < StatusHistory.MaxHistory; i++) history.Add($"m{i}");
            var dialog = new StatusLogDialog(history);
            try
            {
                for (int i = StatusHistory.MaxHistory; i < StatusHistory.MaxHistory + 25; i++) history.Add($"m{i}");
                string[] lines = dialog.LogView.Text.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
                Assert.Equal(StatusHistory.MaxHistory, lines.Length);
                Assert.EndsWith("m25", lines[0]);
                Assert.EndsWith($"m{StatusHistory.MaxHistory + 24}", lines[^1]);
                Assert.Equal(
                    history.Items.Select(i => $"[{i.Timestamp}]  {i.Message}"),
                    lines);
            }
            finally
            {
                dialog.Close();
            }
        });
    }

    [Fact]
    public void ReopeningAMinimizedStatusLogRestoresIt()
    {
        OnSta(() =>
        {
            var dialog = new StatusLogDialog(new StatusHistory())
            {
                ShowActivated = false,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -10000,
                Top = -10000,
            };
            try
            {
                dialog.Show();
                dialog.WindowState = WindowState.Maximized;
                dialog.WindowState = WindowState.Minimized;
                dialog.BringToFront();
                Assert.Equal(WindowState.Maximized, dialog.WindowState);
                dialog.WindowState = WindowState.Normal;
                dialog.WindowState = WindowState.Minimized;
                dialog.BringToFront();
                Assert.Equal(WindowState.Normal, dialog.WindowState);
            }
            finally
            {
                dialog.Close();
            }
        });
    }
}
