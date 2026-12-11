using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Yacr.Core.Text;
using FlowBlock = System.Windows.Documents.Block;
using FlowInline = System.Windows.Documents.Inline;
using FlowList = System.Windows.Documents.List;
using FlowTable = System.Windows.Documents.Table;
using FlowTableCell = System.Windows.Documents.TableCell;
using FlowTableRow = System.Windows.Documents.TableRow;
using MdBlock = Markdig.Syntax.Block;
using MdInline = Markdig.Syntax.Inlines.Inline;
using MdTable = Markdig.Extensions.Tables.Table;
using MdTableCell = Markdig.Extensions.Tables.TableCell;
using MdTableRow = Markdig.Extensions.Tables.TableRow;

namespace Yacr.App.Help;

/// <summary>A Markdown document as a FlowDocument, plus where its
/// headings are and which links it contains.</summary>
public sealed class RenderedMarkdown
{
    public FlowDocument Document { get; } = new();

    /// <summary>Heading anchor (GitHub slug) -> the heading's block.</summary>
    public Dictionary<string, FlowBlock> Anchors { get; } = new(StringComparer.Ordinal);

    /// <summary>Every link target, in document order.</summary>
    public List<string> Links { get; } = new();
}

/// <summary>Markdown -> FlowDocument for the Help viewer: headings,
/// paragraphs, emphasis, code, lists, quotes, rules, tables and links.</summary>
public sealed class MarkdownRenderer
{
    private static readonly MarkdownPipeline Pipeline =
        new MarkdownPipelineBuilder().UsePipeTables().UseAutoLinks().Build();

    private static readonly FontFamily Mono = new("Consolas");
    private static readonly Brush CodeBackground = Frozen(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));
    private static readonly Brush RuleBrush = Frozen(Color.FromArgb(0x48, 0xFF, 0xFF, 0xFF));
    private static readonly Brush LinkBrush = Frozen(Color.FromRgb(0x60, 0xCD, 0xFF));
    private static readonly double[] HeadingSizes = { 26, 21, 17, 15, 14, 14 };

    private readonly RenderedMarkdown _result = new();
    private readonly HashSet<string> _usedSlugs = new(StringComparer.Ordinal);
    private readonly Action<string> _onLink;
    private int _tight;                  // > 0 inside list items and table cells
    private int _linkDepth;              // > 0 inside a link's text

    private MarkdownRenderer(Action<string> onLink) => _onLink = onLink;

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    /// <summary>Render <paramref name="markdown"/>; <paramref name="onLink"/>
    /// is called with the link target when a link is clicked.</summary>
    public static RenderedMarkdown Render(string markdown, Action<string> onLink)
    {
        var renderer = new MarkdownRenderer(onLink);
        renderer.AddBlocks(Markdown.Parse(markdown, Pipeline), renderer._result.Document.Blocks);
        return renderer._result;
    }

    // ---- Blocks ----------------------------------------------------------

    private void AddBlocks(IEnumerable<MdBlock> source, BlockCollection target)
    {
        foreach (var block in source)
        {
            if (Convert(block) is { } rendered) target.Add(rendered);
        }
    }

    private FlowBlock? Convert(MdBlock block) => block switch
    {
        HeadingBlock heading => Heading(heading),
        ParagraphBlock paragraph => Text(paragraph),
        ListBlock list => ListOf(list),
        CodeBlock code => Code(code),
        QuoteBlock quote => Quote(quote),
        ThematicBreakBlock => new BlockUIContainer(new Border
        {
            Height = 1,
            Background = RuleBrush,
            Margin = new Thickness(0, 8, 0, 8),
        }),
        MdTable table => TableOf(table),
        HtmlBlock { Type: HtmlBlockType.Comment } => null,
        // Raw HTML is not rendered: show it as typed, like inline HTML, so
        // the text of e.g. a <details> block does not silently vanish.
        HtmlBlock html => Typed(html),
        _ => null,
    };

    private Paragraph Typed(HtmlBlock block)
    {
        var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, _tight > 0 ? 3 : 10) };
        for (int i = 0; i < block.Lines.Count; i++)
        {
            if (i > 0) paragraph.Inlines.Add(new LineBreak());
            paragraph.Inlines.Add(new Run(block.Lines.Lines[i].Slice.ToString()));
        }
        return paragraph;
    }

    private Paragraph Heading(HeadingBlock heading)
    {
        int level = Math.Clamp(heading.Level, 1, 6);
        var paragraph = new Paragraph
        {
            FontSize = HeadingSizes[level - 1],
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, level <= 2 ? 20 : 14, 0, 8),
        };
        if (level <= 2)
        {
            paragraph.BorderBrush = RuleBrush;
            paragraph.BorderThickness = new Thickness(0, 0, 0, 1);
            paragraph.Padding = new Thickness(0, 0, 0, 4);
        }
        AddInlines(heading.Inline, paragraph.Inlines);
        string slug = HeadingSlug.Unique(HeadingSlug.Make(PlainText(heading.Inline)), _usedSlugs);
        _result.Anchors[slug] = paragraph;
        return paragraph;
    }

    private Paragraph Text(ParagraphBlock block)
    {
        var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, _tight > 0 ? 3 : 10) };
        AddInlines(block.Inline, paragraph.Inlines);
        return paragraph;
    }

    private FlowList ListOf(ListBlock block)
    {
        var list = new FlowList
        {
            MarkerStyle = block.IsOrdered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
            Margin = new Thickness(0, 0, 0, _tight > 0 ? 2 : 10),
            Padding = new Thickness(26, 0, 0, 0),
        };
        // WPF rejects a start below 1; Markdown allows "0." lists.
        if (block.IsOrdered && int.TryParse(block.OrderedStart, out int start) && start >= 1) list.StartIndex = start;
        _tight++;
        foreach (var item in block.OfType<ListItemBlock>())
        {
            var listItem = new ListItem();
            AddBlocks(item, listItem.Blocks);
            list.ListItems.Add(listItem);
        }
        _tight--;
        return list;
    }

    private static Paragraph Code(CodeBlock block) => new(new Run(block.Lines.ToString()))
    {
        FontFamily = Mono,
        FontSize = 13,
        Background = CodeBackground,
        Padding = new Thickness(10, 8, 10, 8),
        Margin = new Thickness(0, 0, 0, 10),
        TextAlignment = TextAlignment.Left,
    };

    private Section Quote(QuoteBlock block)
    {
        var section = new Section
        {
            BorderBrush = RuleBrush,
            BorderThickness = new Thickness(3, 0, 0, 0),
            Padding = new Thickness(12, 4, 0, 0),
            Margin = new Thickness(0, 0, 0, 10),
        };
        AddBlocks(block, section.Blocks);
        return section;
    }

    private FlowTable TableOf(MdTable table)
    {
        var rows = table.OfType<MdTableRow>().ToList();
        int columns = rows.Count == 0 ? 0 : rows.Max(r => r.Count);
        var widths = new double[columns];
        var group = new TableRowGroup();

        _tight++;
        foreach (var row in rows)
        {
            var flowRow = new FlowTableRow();
            if (row.IsHeader) flowRow.FontWeight = FontWeights.SemiBold;
            int column = 0;
            foreach (var cell in row.OfType<MdTableCell>())
            {
                var flowCell = new FlowTableCell
                {
                    BorderBrush = RuleBrush,
                    BorderThickness = new Thickness(0, 0, 1, 1),
                    Padding = new Thickness(8, 4, 8, 2),
                };
                AddBlocks(cell, flowCell.Blocks);
                flowRow.Cells.Add(flowCell);
                widths[column] = Math.Max(widths[column],
                    cell.OfType<ParagraphBlock>().Sum(p => PlainText(p.Inline).Length));
                column++;
            }
            group.Rows.Add(flowRow);
        }
        _tight--;

        var flowTable = new FlowTable
        {
            CellSpacing = 0,
            BorderBrush = RuleBrush,
            BorderThickness = new Thickness(1, 1, 0, 0),
            Margin = new Thickness(0, 0, 0, 12),
        };
        // Columns share the width in proportion to their longest cell.
        foreach (double width in widths)
            flowTable.Columns.Add(new TableColumn { Width = new GridLength(Math.Clamp(width, 6, 60), GridUnitType.Star) });
        flowTable.RowGroups.Add(group);
        return flowTable;
    }

    // ---- Inlines ---------------------------------------------------------

    private void AddInlines(ContainerInline? container, InlineCollection target)
    {
        if (container is null) return;
        foreach (var inline in container)
        {
            if (Convert(inline) is { } rendered) target.Add(rendered);
        }
    }

    private FlowInline? Convert(MdInline inline)
    {
        switch (inline)
        {
            case LiteralInline literal:
                return new Run(literal.Content.ToString());
            case CodeInline code:
                return new Run(code.Content.ToString()) { FontFamily = Mono, Background = CodeBackground };
            case LineBreakInline lineBreak:
                return lineBreak.IsHard ? new LineBreak() : new Run(" ");
            case HtmlEntityInline entity:
                return new Run(entity.Transcoded.ToString());
            case AutolinkInline auto when _linkDepth > 0:
                // WPF throws on a Hyperlink inside a Hyperlink (and the
                // whole document would fail to open): the outer link wins.
                return new Run(auto.Url);
            case AutolinkInline auto:
                // <name@example.com> carries no scheme: without one the
                // click would be taken for a relative file link.
                return Link(auto.IsEmail ? "mailto:" + auto.Url : auto.Url, new Run(auto.Url));
            case HtmlInline { Tag: var tag } when !tag.StartsWith("<!--", StringComparison.Ordinal):
                // Raw HTML is not rendered; show it as typed so text such
                // as "options for <nick>" does not silently lose a word.
                return new Run(tag);
            case LinkInline { IsImage: true } image:
                return new Run(PlainText(image));
            case LinkInline link when _linkDepth > 0:
            {
                var plain = new Span();
                AddInlines(link, plain.Inlines);
                return plain;
            }
            case LinkInline link:
            {
                var hyperlink = Link(link.Url ?? "", null);
                _linkDepth++;
                AddInlines(link, hyperlink.Inlines);
                _linkDepth--;
                return hyperlink;
            }
            case EmphasisInline emphasis:
            {
                Span span = emphasis.DelimiterCount >= 2 ? new Bold() : new Italic();
                AddInlines(emphasis, span.Inlines);
                return span;
            }
            case ContainerInline other:
            {
                var span = new Span();
                AddInlines(other, span.Inlines);
                return span;
            }
            default:
                return null;
        }
    }

    private Hyperlink Link(string url, FlowInline? content)
    {
        var hyperlink = content is null ? new Hyperlink() : new Hyperlink(content);
        hyperlink.Foreground = LinkBrush;
        hyperlink.Cursor = Cursors.Hand;
        hyperlink.ToolTip = url;
        hyperlink.Click += (_, _) => _onLink(url);
        _result.Links.Add(url);
        return hyperlink;
    }

    /// <summary>The text of an inline tree with the markup removed.</summary>
    private static string PlainText(ContainerInline? container)
    {
        if (container is null) return "";
        var sb = new System.Text.StringBuilder();
        foreach (var inline in container)
        {
            switch (inline)
            {
                case LiteralInline literal: sb.Append(literal.Content.ToString()); break;
                case CodeInline code: sb.Append(code.Content.ToString()); break;
                case HtmlEntityInline entity: sb.Append(entity.Transcoded.ToString()); break;
                case LineBreakInline: sb.Append(' '); break;
                case ContainerInline nested: sb.Append(PlainText(nested)); break;
            }
        }
        return sb.ToString();
    }
}
