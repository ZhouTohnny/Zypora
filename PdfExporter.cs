using System.IO;
using Markdig;
using Markdig.Extensions.TaskLists;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Zypora;

public static class PdfExporter
{
    public static byte[] Export(string markdown, string? docDir = null, string? appDir = null)
    {
        QuestPDF.Settings.License = LicenseType.Community;

        if (string.IsNullOrWhiteSpace(markdown))
        {
            markdown = "";
        }

        var doc = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(36);
                page.DefaultTextStyle(x => x.FontSize(11).FontFamily("Microsoft YaHei"));

                page.Content().Column(col =>
                {
                    col.Item().Element(block =>
                    {
                        RenderMarkdownToPdf(block, markdown, docDir, appDir);
                    });
                });
            });
        });

        return doc.GeneratePdf();
    }

    private static readonly MarkdownPipeline Pipeline =
        new MarkdownPipelineBuilder()
            .UsePipeTables()
            .UseEmphasisExtras()
            .UseTaskLists()
            .Build();

    private readonly record struct InlineStyle(
        float FontSize = 11f,
        bool Bold = false,
        bool Italic = false,
        bool Strike = false,
        Color? FontColor = null,
        string? LinkUrl = null);

    private static void RenderMarkdownToPdf(IContainer container, string markdown, string? docDir, string? appDir)
    {
        var parsed = Markdig.Markdown.Parse(markdown, Pipeline);

        container.Column(col =>
        {
            foreach (var block in parsed)
            {
                RenderPdfBlock(col.Item(), block, docDir, appDir);
            }
        });
    }

    private static void RenderPdfBlock(IContainer item, Block block, string? docDir, string? appDir)
    {
        switch (block)
        {
            case HeadingBlock heading:
                var size = heading.Level switch
                {
                    1 => 24f,
                    2 => 20f,
                    3 => 17f,
                    4 => 15f,
                    _ => 13f,
                };
                item.PaddingTop(10).PaddingBottom(4)
                    .Text(t => RenderInlines(t, heading.Inline, new InlineStyle(FontSize: size, Bold: true, FontColor: Colors.Black)));
                break;

            case ParagraphBlock paragraph:
                RenderParagraphToPdf(item, paragraph, new InlineStyle(FontSize: 11f), docDir, appDir);
                break;

            case ListBlock list:
                RenderListToPdf(item, list, docDir, appDir);
                break;

            case CodeBlock code:
                var ctext = code.Lines.ToString().TrimEnd('\n');
                item.PaddingVertical(4).Background(Colors.Grey.Lighten3)
                    .Padding(8)
                    .Text(ctext).FontFamily("Consolas").FontSize(9);
                break;

            case QuoteBlock quote:
                item.PaddingVertical(3)
                    .BorderLeft(3).BorderColor(Colors.Blue.Medium)
                    .PaddingLeft(8)
                    .Column(col =>
                    {
                        foreach (var child in quote)
                        {
                            if (child is ParagraphBlock qp)
                                RenderParagraphToPdf(col.Item(), qp, new InlineStyle(FontSize: 11f, Italic: true, FontColor: Colors.Grey.Darken2), docDir, appDir);
                            else
                                RenderPdfBlock(col.Item(), child, docDir, appDir);
                        }
                    });
                break;

            case ThematicBreakBlock:
                item.PaddingVertical(6).LineHorizontal(1);
                break;

            case Markdig.Extensions.Tables.Table mdTable:
                RenderTableToPdf(item, mdTable);
                break;
        }
    }

    private static void RenderParagraphToPdf(IContainer item, ParagraphBlock paragraph, InlineStyle style, string? docDir, string? appDir)
    {
        // 如果整段仅包含单张图片,直接渲染为图片块
        if (TryGetSingleImage(paragraph.Inline, out var imgUrl, out var altText))
        {
            var resolved = ImageSupport.ResolveImagePath(imgUrl, docDir, appDir);
            if (!ImageSupport.IsRemote(resolved) && File.Exists(resolved))
            {
                try
                {
                    var imgBytes = File.ReadAllBytes(resolved);
                    item.PaddingVertical(6).MaxWidth(480).Image(imgBytes).FitWidth();
                    return;
                }
                catch
                {
                    // 图片读取或解码失败则回退到文字占位
                }
            }

            item.PaddingVertical(4).Background(Colors.Grey.Lighten4).Padding(6)
                .Text(string.IsNullOrWhiteSpace(altText) ? $"[图片: {imgUrl}]" : $"[图片: {altText}]")
                .FontSize(10).FontColor(Colors.Grey.Darken1);
            return;
        }

        item.PaddingVertical(2)
            .Text(t => RenderInlines(t, paragraph.Inline, style));
    }

    private static bool TryGetSingleImage(ContainerInline? container, out string url, out string alt)
    {
        url = "";
        alt = "";
        if (container == null) return false;

        LinkInline? found = null;
        foreach (var inline in container)
        {
            if (inline is LinkInline { IsImage: true } img)
            {
                if (found != null) return false;
                found = img;
            }
            else if (inline is LiteralInline lit && string.IsNullOrWhiteSpace(lit.Content.ToString()))
            {
                continue;
            }
            else
            {
                return false;
            }
        }

        if (found == null || string.IsNullOrWhiteSpace(found.Url)) return false;
        url = found.Url;
        alt = ExtractPlainText(found);
        return true;
    }

    private static void RenderTableToPdf(IContainer container, Markdig.Extensions.Tables.Table mdTable)
    {
        var rows = mdTable.OfType<Markdig.Extensions.Tables.TableRow>().ToList();
        if (rows.Count == 0) return;
        int colCount = Math.Max(1, rows.Max(r => r.Count));

        container.PaddingVertical(4).Table(table =>
        {
            table.ColumnsDefinition(cols =>
            {
                for (int i = 0; i < colCount; i++) cols.RelativeColumn();
            });

            foreach (var row in rows)
            {
                bool isHeader = row.IsHeader;
                for (int c = 0; c < colCount; c++)
                {
                    var cellBox = table.Cell()
                        .Border(0.5f)
                        .BorderColor(Colors.Grey.Lighten1)
                        .Background(isHeader ? Colors.Grey.Lighten4 : Colors.White)
                        .PaddingHorizontal(6)
                        .PaddingVertical(4);

                    var style = new InlineStyle(FontSize: 10f, Bold: isHeader);

                    if (c < row.Count && row[c] is Markdig.Extensions.Tables.TableCell cell)
                    {
                        var paragraphs = cell.OfType<ParagraphBlock>().ToList();
                        if (paragraphs.Count == 0)
                        {
                            cellBox.Text("").FontSize(10);
                        }
                        else
                        {
                            cellBox.Column(col =>
                            {
                                foreach (var pb in paragraphs)
                                {
                                    col.Item().Text(t => RenderInlines(t, pb.Inline, style));
                                }
                            });
                        }
                    }
                    else
                    {
                        cellBox.Text("").FontSize(10);
                    }
                }
            }
        });
    }

    private static void RenderListToPdf(IContainer container, ListBlock list, string? docDir, string? appDir)
    {
        container.Column(col =>
        {
            int index = 1;
            foreach (var item in list)
            {
                if (item is not ListItemBlock listItem) continue;
                int number = index;

                // 检查是否为任务列表项
                TaskList? taskMarker = null;
                if (listItem.FirstOrDefault() is ParagraphBlock firstPara &&
                    firstPara.Inline?.FirstChild is TaskList tl)
                {
                    taskMarker = tl;
                }

                string bullet = taskMarker != null
                    ? (taskMarker.Checked ? "☑" : "☐")
                    : (list.IsOrdered ? $"{number}." : "•");

                col.Item().Row(row =>
                {
                    row.AutoItem().PaddingRight(6)
                        .Text(bullet).FontSize(11);
                    row.RelativeItem().Column(inner =>
                    {
                        foreach (var child in listItem)
                        {
                            if (child is ParagraphBlock p)
                            {
                                var style = new InlineStyle(
                                    FontSize: 11f,
                                    Strike: taskMarker?.Checked == true,
                                    FontColor: taskMarker?.Checked == true ? (Color?)Colors.Grey.Darken1 : null);
                                inner.Item().Text(t => RenderInlines(t, p.Inline, style));
                            }
                            else if (child is ListBlock nested)
                                inner.Item().PaddingLeft(14).Element(e => RenderListToPdf(e, nested, docDir, appDir));
                            else
                                RenderPdfBlock(inner.Item(), child, docDir, appDir);
                        }
                    });
                });
                index++;
            }
        });
    }

    private static void RenderInlines(TextDescriptor text, ContainerInline? container, InlineStyle style)
    {
        if (container == null) return;
        foreach (var inline in container)
        {
            RenderInline(text, inline, style);
        }
    }

    private static void RenderInline(TextDescriptor text, Inline inline, InlineStyle style)
    {
        switch (inline)
        {
            case TaskList:
                // 已由列表前缀渲染为 ☐ / ☑
                break;

            case LiteralInline literal:
                ApplySpan(text, literal.Content.ToString(), style);
                break;

            case CodeInline code:
                var codeSpan = text.Span(code.Content)
                    .FontFamily("Consolas")
                    .FontSize(Math.Max(8.5f, style.FontSize - 1f))
                    .BackgroundColor(Colors.Grey.Lighten3)
                    .FontColor(Colors.Red.Darken2);
                if (style.Bold) codeSpan.Bold();
                if (style.Strike) codeSpan.Strikethrough();
                break;

            case LineBreakInline:
                text.Span("\n").FontSize(style.FontSize);
                break;

            case EmphasisInline emp:
                var nextStyle = style;
                if (emp.DelimiterChar == '~' && emp.DelimiterCount == 2)
                {
                    nextStyle = style with { Strike = true };
                }
                else if (emp.DelimiterCount >= 2)
                {
                    nextStyle = style with { Bold = true };
                }
                else
                {
                    nextStyle = style with { Italic = true };
                }
                RenderInlines(text, emp, nextStyle);
                break;

            case LinkInline link:
                if (link.IsImage)
                {
                    var label = ExtractPlainText(link);
                    ApplySpan(text, string.IsNullOrWhiteSpace(label) ? $"[图片: {link.Url}]" : $"[图片: {label}]",
                        style with { FontColor = Colors.Grey.Darken1 });
                }
                else
                {
                    var linkStyle = style with { FontColor = Colors.Blue.Darken2, LinkUrl = link.Url };
                    if (link.FirstChild != null)
                        RenderInlines(text, link, linkStyle);
                    else if (!string.IsNullOrEmpty(link.Url))
                        ApplySpan(text, link.Url, linkStyle);
                }
                break;

            default:
                if (inline is ContainerInline ci)
                {
                    RenderInlines(text, ci, style);
                }
                break;
        }
    }

    private static void ApplySpan(TextDescriptor text, string content, InlineStyle style)
    {
        if (string.IsNullOrEmpty(content)) return;

        TextSpanDescriptor span = !string.IsNullOrEmpty(style.LinkUrl)
            ? text.Hyperlink(content, style.LinkUrl).Underline()
            : text.Span(content);

        span.FontSize(style.FontSize);
        if (style.Bold) span.Bold();
        if (style.Italic) span.Italic();
        if (style.Strike) span.Strikethrough();
        if (style.FontColor.HasValue) span.FontColor(style.FontColor.Value);
    }

    private static string ExtractPlainText(ContainerInline container)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var child in container)
        {
            if (child is LiteralInline lit) sb.Append(lit.Content.ToString());
            else if (child is CodeInline code) sb.Append(code.Content);
            else if (child is ContainerInline ci) sb.Append(ExtractPlainText(ci));
        }
        return sb.ToString();
    }
}
