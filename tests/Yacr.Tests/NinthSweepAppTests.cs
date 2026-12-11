using System.Runtime.ExceptionServices;
using System.Windows.Documents;
using Yacr.App.Help;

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
}
