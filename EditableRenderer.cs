using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Zypora;

public sealed record TaskCheckboxInfo(int LineIndex, bool IsChecked);
public sealed record LinkSpanInfo(string Url);

public static class EditableRenderer
{
    private static readonly string Mono = "Consolas";
    private static readonly string Body = "Microsoft YaHei UI";

    private static readonly Regex BoldRegex = new(@"(\*\*|__)(.+?)(\1)", RegexOptions.Compiled);
    private static readonly Regex ItalicRegex = new(@"(?<![*_])(\*|_)(?![*_])(.+?)(?<![*_])(\1)(?![*_])", RegexOptions.Compiled);
    private static readonly Regex CodeRegex = new(@"(`[^`]+`)", RegexOptions.Compiled);
    private static readonly Regex StrikeRegex = new(@"~~(.+?)~~", RegexOptions.Compiled);
    private static readonly Regex LinkRegex = new(@"(?<!!)\[([^\[\]]+)\]\(([^\s()]+)\)", RegexOptions.Compiled);
    private static readonly Regex TaskListRegex = new(@"^[-*+] +\[([ xX])\] +", RegexOptions.Compiled);

    private static readonly object ImageCacheLock = new();
    private static readonly Dictionary<string, (DateTime WriteTimeUtc, BitmapImage Image)> ImageCache = new(StringComparer.OrdinalIgnoreCase);

    public static string ReadSource(FlowDocument doc)
    {
        var text = new TextRange(doc.ContentStart, doc.ContentEnd).Text;
        if (text.EndsWith("\r\n"))
        {
            text = text.Substring(0, text.Length - 2);
        }
        return text;
    }

    public static FlowDocument Build(string markdown) => Build(markdown, preview: false, docDir: null, appDir: null, RenderTheme.Light, 16);

    public static FlowDocument BuildPreview(string markdown, string? docDir = null, string? appDir = null, RenderTheme? theme = null, double baseFontSize = 16)
        => Build(markdown, preview: true, docDir, appDir, theme ?? RenderTheme.Light, baseFontSize);

    /// <summary>
    /// 局部段落增量重渲染:仅重建当前单个普通段落,避免大文档每次按键全量重建 FlowDocument。
    /// 若该段落涉及围栏代码块、表格或图片边界,返回 false 交由调用方回退全量重渲染。
    /// </summary>
    public static bool TryUpdateParagraphInPlace(
        FlowDocument doc,
        Paragraph target,
        string lineText,
        int lineIndex,
        string? docDir,
        string? appDir,
        RenderTheme theme,
        double baseFontSize,
        bool isInsideSpecialBlock)
    {
        if (doc == null || target == null || isInsideSpecialBlock) return false;
        if (!doc.Blocks.Contains(target)) return false;

        // 涉及围栏/表格/图片行时回退全量重渲染,确保块级结构完全正确
        var trimmed = lineText.TrimStart();
        if (trimmed.StartsWith("```") || trimmed.StartsWith("~~~") ||
            trimmed.StartsWith("|") || TableParser.IsSeparatorLine(lineText) ||
            ImageSupport.TryParseImageLine(trimmed, out _, out _))
        {
            return false;
        }

        // 若原段落内含图片/表格容器,回退全量
        foreach (var inline in target.Inlines)
        {
            if (inline is InlineUIContainer uic && uic.Child is not System.Windows.Shapes.Ellipse &&
                uic.Child is not Border { Tag: TaskCheckboxInfo })
            {
                return false;
            }
        }

        Paragraph replacement;
        if (lineText.Length == 0)
        {
            replacement = EmptyParagraph(baseFontSize);
        }
        else if (BuildLine(lineText, trimmed, lineIndex, preview: true, docDir, appDir, theme, baseFontSize) is Paragraph built)
        {
            replacement = built;
        }
        else
        {
            return false;
        }

        // 把新段落的本地格式属性迁移到原 Paragraph(未显式设置的清回继承,避免覆盖 FlowDocument 默认字体/字号)
        CopyOrClear(target, replacement, TextElement.FontSizeProperty);
        CopyOrClear(target, replacement, TextElement.FontWeightProperty);
        CopyOrClear(target, replacement, TextElement.FontFamilyProperty);
        CopyOrClear(target, replacement, TextElement.ForegroundProperty);
        CopyOrClear(target, replacement, TextElement.BackgroundProperty);
        CopyOrClear(target, replacement, Block.BorderBrushProperty);
        CopyOrClear(target, replacement, Block.BorderThicknessProperty);
        CopyOrClear(target, replacement, Block.PaddingProperty);
        CopyOrClear(target, replacement, Block.MarginProperty);
        CopyOrClear(target, replacement, Block.LineHeightProperty);

        target.Inlines.Clear();
        var toMove = new List<Inline>(replacement.Inlines.Count);
        foreach (var inline in replacement.Inlines) toMove.Add(inline);
        replacement.Inlines.Clear();
        foreach (var inline in toMove) target.Inlines.Add(inline);

        return true;
    }

    private static void CopyOrClear(DependencyObject target, DependencyObject source, DependencyProperty prop)
    {
        var local = source.ReadLocalValue(prop);
        if (local == DependencyProperty.UnsetValue) target.ClearValue(prop);
        else target.SetValue(prop, local);
    }

    public static FlowDocument BuildRaw(string markdown, RenderTheme? theme = null, double baseFontSize = 16)
    {
        var t = theme ?? RenderTheme.Light;
        double rawSize = Math.Max(11, baseFontSize - 2);
        var doc = new FlowDocument
        {
            FontFamily = new FontFamily(Mono),
            FontSize = rawSize,
            LineHeight = Math.Round(rawSize * 1.55),
            PagePadding = new Thickness(40, 28, 40, 40),
            Foreground = t.Text,
        };

        if (string.IsNullOrEmpty(markdown))
        {
            doc.Blocks.Add(new Paragraph { Margin = new Thickness(0) });
            return doc;
        }

        var lines = markdown.Replace("\r\n", "\n").Split('\n');
        foreach (var line in lines)
        {
            var p = new Paragraph { Margin = new Thickness(0, 0, 0, 0) };
            if (line.Length > 0) p.Inlines.Add(new Run(line));
            doc.Blocks.Add(p);
        }

        return doc;
    }

    // ---- 宽度自适应:超宽表格按可用宽度缩放,单元格内自动换行 ----

    /// <summary>内容过宽时按可用宽度等比缩放各列(不低于 40px);放得下则保持自然宽度。</summary>
    public static double[] FitWidths(double[] natural, double available)
    {
        double total = 0;
        foreach (var w in natural) total += w;
        if (available <= 0 || total <= available) return natural;

        double scale = available / total;
        var fitted = new double[natural.Length];
        for (int i = 0; i < natural.Length; i++) fitted[i] = Math.Max(40, natural[i] * scale);
        return fitted;
    }

    /// <summary>把文档中的表格行与图片按可用宽度重新适配(重渲染或窗口缩放时调用)。</summary>
    public static void FitContent(FlowDocument doc, double available)
    {
        if (available <= 0) return;
        foreach (var block in doc.Blocks) FitBlock(block, available);
    }

    private static void FitBlock(Block block, double available)
    {
        if (block is Paragraph p)
        {
            foreach (var inline in p.Inlines) FitInline(inline, available);
        }
        else if (block is Section s)
        {
            foreach (var b in s.Blocks) FitBlock(b, available);
        }
        else if (block is List list)
        {
            foreach (var item in list.ListItems)
            {
                foreach (var b in item.Blocks) FitBlock(b, available);
            }
        }
    }

    private static void FitInline(Inline inline, double available)
    {
        if (inline is InlineUIContainer uic)
        {
            if (uic.Child is Border border && border.Tag is double[] natural && border.Child is Grid grid)
            {
                var fitted = FitWidths(natural, available);
                for (int i = 0; i < fitted.Length && i < grid.ColumnDefinitions.Count; i++)
                {
                    grid.ColumnDefinitions[i].Width = new GridLength(fitted[i]);
                }
            }
            else if (uic.Child is Image img)
            {
                img.MaxWidth = Math.Max(80, Math.Min(640, available));
            }
            else if (uic.Child is Border ph && ph.Child is TextBlock tb)
            {
                tb.MaxWidth = Math.Max(80, Math.Min(600, available - 24));
            }
        }
        else if (inline is Span span)
        {
            foreach (var child in span.Inlines) FitInline(child, available);
        }
    }

    private static Run Marker(string text, bool preview, RenderTheme t) =>
        preview
            ? new Run(text) { Foreground = Brushes.Transparent, FontSize = 0.1 }
            : new Run(text) { Foreground = t.Faint };

    private static double ComputeListIndentPixels(string line, int leadLen)
    {
        if (leadLen <= 0) return 0;
        int cols = 0;
        for (int i = 0; i < leadLen && i < line.Length; i++)
        {
            cols += line[i] == '\t' ? 2 : 1;
        }
        return Math.Min(cols, 16) * 10.0;
    }

    private static InlineUIContainer CreateBullet(RenderTheme t)
    {
        var dot = new System.Windows.Shapes.Ellipse
        {
            Width = 5.5,
            Height = 5.5,
            Fill = t.Bullet,
            Margin = new Thickness(4, 0, 8, 0),
        };
        return new InlineUIContainer(dot) { BaselineAlignment = BaselineAlignment.Center };
    }

    private static InlineUIContainer CreateTaskCheckbox(int lineIndex, bool isChecked, RenderTheme t)
    {
        var box = new Border
        {
            Width = 15,
            Height = 15,
            CornerRadius = new CornerRadius(3),
            BorderThickness = new Thickness(1.5),
            BorderBrush = isChecked ? t.QuoteLine : t.GridLineStrong,
            Background = isChecked ? t.QuoteLine : Brushes.Transparent,
            Margin = new Thickness(0, 0, 7, 0),
            Cursor = System.Windows.Input.Cursors.Hand,
            Tag = new TaskCheckboxInfo(lineIndex, isChecked),
            ToolTip = isChecked ? "点击取消完成" : "点击标记完成",
        };
        if (isChecked)
        {
            box.Child = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 2.5,6.5 L 5.5,9.5 L 10.5,3.5"),
                Stroke = Brushes.White,
                StrokeThickness = 1.8,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
        }
        return new InlineUIContainer(box) { BaselineAlignment = BaselineAlignment.Center };
    }

    private static FlowDocument Build(string markdown, bool preview, string? docDir, string? appDir, RenderTheme theme, double baseFontSize)
    {
        baseFontSize = Math.Clamp(baseFontSize, 12, 30);
        var doc = new FlowDocument
        {
            FontFamily = new FontFamily(Body),
            FontSize = baseFontSize,
            LineHeight = Math.Round(baseFontSize * 1.62),
            PagePadding = new Thickness(40, 28, 40, 44),
            Foreground = theme.Text,
        };

        if (string.IsNullOrEmpty(markdown))
        {
            doc.Blocks.Add(EmptyParagraph(baseFontSize));
            return doc;
        }

        var lines = markdown.Replace("\r\n", "\n").Split('\n');
        bool inFence = false;
        string fenceOpen = "";
        var codeLines = new List<string>();
        double codeSize = Math.Max(11, baseFontSize - 2);

        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var trimmed = line.TrimStart();

            if (inFence)
            {
                if (trimmed.StartsWith("```") || trimmed.StartsWith("~~~"))
                {
                    FlushCode(doc, fenceOpen, codeLines, line, preview, theme, codeSize);
                    inFence = false;
                }
                else
                {
                    codeLines.Add(line);
                }
                continue;
            }

            if (trimmed.StartsWith("```") || trimmed.StartsWith("~~~"))
            {
                inFence = true;
                fenceOpen = line;
                codeLines.Clear();
                continue;
            }

            if (preview && TableParser.TryParse(lines, i, out var table, out var tableEnd))
            {
                AppendTable(doc, lines, i, tableEnd, table, preview, docDir, appDir, theme, baseFontSize);
                i = tableEnd - 1;
                continue;
            }

            if (line.Length == 0)
            {
                doc.Blocks.Add(EmptyParagraph(baseFontSize));
                continue;
            }

            doc.Blocks.Add(BuildLine(line, trimmed, i, preview, docDir, appDir, theme, baseFontSize));
        }

        if (inFence)
        {
            FlushCode(doc, fenceOpen, codeLines, null, preview, theme, codeSize);
        }

        return doc;
    }

    private static Paragraph EmptyParagraph(double baseFontSize) => new()
    {
        Margin = new Thickness(0),
        LineHeight = Math.Round(baseFontSize * 1.15),
    };

    private static void FlushCode(FlowDocument doc, string openLine, List<string> codeLines, string? closeLine, bool preview, RenderTheme t, double codeSize)
    {
        double fenceSize = preview ? 1 : codeSize;
        double fenceLineHeight = preview ? 6 : Math.Round(codeSize * 1.48);
        double codeLineHeight = Math.Round(codeSize * 1.48);
        var language = preview ? CodeHighlighter.NormalizeLanguage(openLine) : "";

        doc.Blocks.Add(CodeParagraph(openLine, new Inline[] { Marker(openLine, preview, t) }, new Thickness(16, preview ? 4 : 8, 16, 0), new Thickness(0, 6, 0, 0), fenceSize, fenceLineHeight, t));

        for (int i = 0; i < codeLines.Count; i++)
        {
            bool last = i == codeLines.Count - 1 && closeLine == null;
            var inlines = BuildHighlightedCodeInlines(codeLines[i], language, preview, t);
            doc.Blocks.Add(CodeParagraph(
                codeLines[i],
                inlines,
                new Thickness(16, 0, 16, last ? (preview ? 6 : 8) : 0),
                new Thickness(0, 0, 0, last && !preview ? 6 : 0),
                codeSize,
                codeLineHeight,
                t));
        }

        if (closeLine != null)
        {
            doc.Blocks.Add(CodeParagraph(closeLine, new Inline[] { Marker(closeLine, preview, t) }, new Thickness(16, 0, 16, preview ? 4 : 8), new Thickness(0, 0, 0, 6), fenceSize, fenceLineHeight, t));
        }
    }

    private static IReadOnlyList<Inline> BuildHighlightedCodeInlines(string line, string language, bool preview, RenderTheme t)
    {
        if (!preview || string.IsNullOrEmpty(line))
        {
            return new Inline[] { new Run(line) { Foreground = t.CodeFg } };
        }

        var tokens = CodeHighlighter.TokenizeLine(line, language);
        if (tokens.Count == 0)
        {
            return new Inline[] { new Run(line) { Foreground = t.CodeFg } };
        }

        var list = new List<Inline>(tokens.Count);
        foreach (var tok in tokens)
        {
            var seg = line.Substring(tok.Start, tok.Length);
            var brush = tok.Kind switch
            {
                CodeTokenKind.Keyword => t.CodeKeywordFg,
                CodeTokenKind.String => t.CodeStringFg,
                CodeTokenKind.Comment => t.CodeCommentFg,
                CodeTokenKind.Number => t.CodeNumberFg,
                _ => t.Text,
            };
            var run = new Run(seg) { Foreground = brush };
            if (tok.Kind == CodeTokenKind.Comment) run.FontStyle = FontStyles.Italic;
            list.Add(run);
        }
        return list;
    }

    private static Paragraph CodeParagraph(string _, IReadOnlyList<Inline> contents, Thickness padding, Thickness margin, double fontSize, double lineHeight, RenderTheme t)
    {
        var p = new Paragraph
        {
            FontFamily = new FontFamily(Mono),
            FontSize = fontSize,
            LineHeight = lineHeight,
            Background = t.CodeBg,
            Padding = padding,
            Margin = margin,
        };
        foreach (var c in contents) p.Inlines.Add(c);
        return p;
    }

    private static Block BuildLine(string line, string trimmed, int lineIndex, bool preview, string? docDir, string? appDir, RenderTheme t, double baseFontSize)
    {
        // 图片行(整行是 ![alt](src) 且含空格):隐藏文本 + 容器保持逐字恒等
        if (preview && line.Contains(' ') && ImageSupport.TryParseImageLine(trimmed, out _, out var imgSrc))
        {
            int lastSpace = line.LastIndexOf(' ');
            var ip = new Paragraph { Margin = new Thickness(0, 6, 0, 6), LineHeight = double.NaN };
            ip.Inlines.Add(new Run(line.Substring(0, lastSpace)) { Foreground = Brushes.Transparent, FontSize = 0.1 });
            ip.Inlines.Add(new InlineUIContainer(BuildImageVisual(imgSrc, docDir, appDir, t)) { BaselineAlignment = BaselineAlignment.Center });
            ip.Inlines.Add(new Run(line.Substring(lastSpace + 1)) { Foreground = Brushes.Transparent, FontSize = 0.1 });
            return ip;
        }

        var p = new Paragraph { Margin = new Thickness(0, 2, 0, 4) };

        int leadLen = line.Length - trimmed.Length;
        if (leadLen > 0)
        {
            p.Inlines.Add(new Run(line.Substring(0, leadLen)));
        }

        // Heading
        int hash = 0;
        while (hash < trimmed.Length && trimmed[hash] == '#') hash++;
        if (hash > 0 && hash <= 6 && (hash >= trimmed.Length || trimmed[hash] == ' '))
        {
            double size = hash switch
            {
                1 => baseFontSize * 1.875,
                2 => baseFontSize * 1.45,
                3 => baseFontSize * 1.22,
                4 => baseFontSize * 1.1,
                _ => baseFontSize,
            };
            int markerLen = hash < trimmed.Length ? hash + 1 : hash;
            var marker = trimmed.Substring(0, markerLen);
            var content = trimmed.Substring(markerLen);
            p.FontSize = size;
            p.LineHeight = Math.Round(size * 1.32);
            p.FontWeight = FontWeights.SemiBold;
            p.Foreground = t.HeadingFg;
            p.Margin = hash switch
            {
                1 => new Thickness(0, 14, 0, 8),
                2 => new Thickness(0, 12, 0, 6),
                3 => new Thickness(0, 10, 0, 4),
                _ => new Thickness(0, 6, 0, 3),
            };
            if (preview && hash == 1)
            {
                p.Padding = new Thickness(0, 0, 0, 6);
                p.BorderBrush = t.RuleLine;
                p.BorderThickness = new Thickness(0, 0, 0, 1);
            }
            p.Inlines.Add(Marker(marker, preview, t));
            AppendInlineMarkdown(p, content, preview, t);
            return p;
        }

        // Quote
        if (trimmed.StartsWith(">"))
        {
            p.Background = preview ? t.QuoteBg : Brushes.Transparent;
            p.BorderBrush = t.QuoteLine;
            p.BorderThickness = new Thickness(3, 0, 0, 0);
            p.Padding = new Thickness(14, 6, 12, 6);
            p.Margin = new Thickness(0, 4, 0, 4);
            p.Foreground = t.QuoteFg;
            p.Inlines.Add(Marker(">", preview, t));
            AppendInlineMarkdown(p, trimmed.Substring(1), preview, t);
            return p;
        }

        // Task list: - [ ] / - [x] (用复选框容器替换末尾空格,保持与源码逐字恒等)
        var task = TaskListRegex.Match(trimmed);
        if (task.Success)
        {
            double indentPx = preview ? ComputeListIndentPixels(line, leadLen) : 0;
            p.Margin = new Thickness(indentPx, 1.5, 0, 1.5);
            var marker = trimmed.Substring(0, task.Length);
            bool isChecked = task.Groups[1].Value is "x" or "X";
            if (preview)
            {
                p.Inlines.Add(new Run(marker.Substring(0, marker.Length - 1)) { Foreground = Brushes.Transparent, FontSize = 0.1 });
                p.Inlines.Add(CreateTaskCheckbox(lineIndex, isChecked, t));
            }
            else
            {
                p.Inlines.Add(Marker(marker, false, t));
            }
            AppendInlineMarkdown(p, trimmed.Substring(marker.Length), preview, t, defaultStrike: preview && isChecked);
            return p;
        }

        // Unordered list:实心圆点(仅当标记末尾是普通空格时用容器替换该空格,保证与源码逐字恒等)
        var ul = Regex.Match(trimmed, @"^[-*+] +");
        if (ul.Success)
        {
            double indentPx = preview ? ComputeListIndentPixels(line, leadLen) : 0;
            p.Margin = new Thickness(indentPx, 1.5, 0, 1.5);
            var marker = trimmed.Substring(0, ul.Groups[0].Value.Length);
            if (preview)
            {
                p.Inlines.Add(new Run(marker.Substring(0, marker.Length - 1)) { Foreground = Brushes.Transparent, FontSize = 0.1 });
                p.Inlines.Add(CreateBullet(t));
            }
            else
            {
                p.Inlines.Add(Marker(marker, false, t));
            }
            AppendInlineMarkdown(p, trimmed.Substring(marker.Length), preview, t);
            return p;
        }

        // Ordered list
        var ol = Regex.Match(trimmed, @"^\d+[.)]\s+");
        if (ol.Success)
        {
            double indentPx = preview ? ComputeListIndentPixels(line, leadLen) : 0;
            p.Margin = new Thickness(indentPx, 1.5, 0, 1.5);
            var marker = trimmed.Substring(0, ol.Groups[0].Value.Length);
            p.Inlines.Add(preview ? new Run(marker) { Foreground = t.QuoteLine } : Marker(marker, false, t));
            AppendInlineMarkdown(p, trimmed.Substring(marker.Length), preview, t);
            return p;
        }

        // Horizontal rule
        if (Regex.IsMatch(trimmed, @"^(-{3,}|\*{3,}|_{3,})$"))
        {
            p.Margin = new Thickness(0, 10, 0, 10);
            p.Inlines.Add(Marker(trimmed, preview, t));
            if (preview)
            {
                p.BorderBrush = t.RuleLine;
                p.BorderThickness = new Thickness(0, 0, 0, 1);
            }
            return p;
        }

        // Normal paragraph
        AppendInlineMarkdown(p, trimmed, preview, t);
        return p;
    }

    private static void AppendInlineMarkdown(Paragraph p, string text, bool preview, RenderTheme t, bool defaultStrike = false)
    {
        foreach (var inline in ParseInlines(text, preview, t, strike: defaultStrike))
        {
            p.Inlines.Add(inline);
        }
    }

    private static Run StyledRun(string text, RenderTheme t, bool bold, bool italic, bool strike, string? linkUrl)
    {
        var run = new Run(text);
        if (bold) run.FontWeight = FontWeights.Bold;
        if (italic) run.FontStyle = FontStyles.Italic;

        if (linkUrl != null)
        {
            run.Foreground = t.LinkFg;
            run.Tag = new LinkSpanInfo(linkUrl);
            run.ToolTip = linkUrl + " (Ctrl+点击打开)";
            if (strike)
            {
                var decs = new TextDecorationCollection();
                foreach (var d in TextDecorations.Underline) decs.Add(d);
                foreach (var d in TextDecorations.Strikethrough) decs.Add(d);
                run.TextDecorations = decs;
            }
            else
            {
                run.TextDecorations = TextDecorations.Underline;
            }
        }
        else if (strike)
        {
            run.TextDecorations = TextDecorations.Strikethrough;
            run.Foreground = t.StrikeFg;
        }

        return run;
    }

    private static List<Inline> ParseInlines(string text, bool preview, RenderTheme t,
        bool bold = false, bool italic = false, bool strike = false, string? linkUrl = null)
    {
        var result = new List<Inline>();
        int pos = 0;
        while (pos < text.Length)
        {
            var boldM = BoldRegex.Match(text, pos);
            var codeM = CodeRegex.Match(text, pos);
            var italicM = ItalicRegex.Match(text, pos);
            var strikeM = StrikeRegex.Match(text, pos);
            var linkM = linkUrl == null ? LinkRegex.Match(text, pos) : Match.Empty;

            Match? next = null;
            if (boldM.Success && (next == null || boldM.Index < next.Index)) next = boldM;
            if (codeM.Success && (next == null || codeM.Index < next.Index)) next = codeM;
            if (italicM.Success && (next == null || italicM.Index < next.Index)) next = italicM;
            if (strikeM.Success && (next == null || strikeM.Index < next.Index)) next = strikeM;
            if (linkM.Success && (next == null || linkM.Index < next.Index)) next = linkM;

            if (next == null || next.Index < 0)
            {
                result.Add(StyledRun(text.Substring(pos), t, bold, italic, strike, linkUrl));
                break;
            }

            if (next.Index > pos)
            {
                result.Add(StyledRun(text.Substring(pos, next.Index - pos), t, bold, italic, strike, linkUrl));
            }

            if (next == boldM)
            {
                result.Add(Marker(boldM.Groups[1].Value, preview, t));
                result.AddRange(ParseInlines(boldM.Groups[2].Value, preview, t, bold: true, italic, strike, linkUrl));
                result.Add(Marker(boldM.Groups[3].Value, preview, t));
            }
            else if (next == codeM)
            {
                var content = codeM.Groups[1].Value.Trim('`');
                result.Add(Marker("`", preview, t));
                var codeRun = new Run(content) { FontFamily = new FontFamily(Mono), Background = t.CodeBg, Foreground = t.CodeFg };
                if (bold) codeRun.FontWeight = FontWeights.Bold;
                if (strike) codeRun.TextDecorations = TextDecorations.Strikethrough;
                if (linkUrl != null) codeRun.Tag = new LinkSpanInfo(linkUrl);
                result.Add(codeRun);
                result.Add(Marker("`", preview, t));
            }
            else if (next == strikeM)
            {
                result.Add(Marker("~~", preview, t));
                result.AddRange(ParseInlines(strikeM.Groups[1].Value, preview, t, bold, italic, strike: true, linkUrl));
                result.Add(Marker("~~", preview, t));
            }
            else if (next == linkM)
            {
                var label = linkM.Groups[1].Value;
                var url = linkM.Groups[2].Value;
                result.Add(Marker("[", preview, t));
                result.AddRange(ParseInlines(label, preview, t, bold, italic, strike, linkUrl: url));
                result.Add(Marker($")({url})".Length > 0 ? $"]({url})" : "", preview, t));
            }
            else // italic
            {
                result.Add(Marker(italicM.Groups[1].Value, preview, t));
                result.AddRange(ParseInlines(italicM.Groups[2].Value, preview, t, bold, italic: true, strike, linkUrl));
                result.Add(Marker(italicM.Groups[3].Value, preview, t));
            }

            pos = next.Index + next.Length;
        }
        return result;
    }

    // ---- 表格 ----

    private static void AppendTable(FlowDocument doc, string[] lines, int start, int end, TableModel model, bool preview, string? docDir, string? appDir, RenderTheme t, double baseFontSize)
    {
        int cols = model.ColumnCount;
        var widths = new double[cols];
        for (int c = 0; c < cols; c++)
        {
            int max = 0;
            foreach (var row in model.Rows)
            {
                if (c < row.Cells.Count) max = Math.Max(max, DisplayWidth(row.Cells[c].Text));
            }
            widths[c] = Math.Max(48, max * 9 + 18);
        }

        var tableCells = new List<TableCellInfo>();
        int rowIndex = 0;

        for (int k = start; k < end; k++)
        {
            var line = lines[k];

            if (TableParser.IsSeparatorLine(line))
            {
                var sep = new Paragraph { Margin = new Thickness(0), LineHeight = 0.5, FontSize = 0.1 };
                sep.Inlines.Add(new Run(line) { Foreground = Brushes.Transparent, FontSize = 0.1 });
                doc.Blocks.Add(sep);
                continue;
            }

            int lastSpace = line.LastIndexOf(' ');
            if (lastSpace < 0)
            {
                doc.Blocks.Add(BuildLine(line, line.TrimStart(), k, preview, docDir, appDir, t, baseFontSize));
                rowIndex++;
                continue;
            }

            bool header = k == start;
            var cells = TableParser.SplitCells(line);
            var visual = BuildRowVisual(model, rowIndex++, cells, widths, header, t, tableCells, baseFontSize);

            var p = new Paragraph { Margin = new Thickness(0), LineHeight = double.NaN };
            p.Inlines.Add(new Run(line.Substring(0, lastSpace)) { Foreground = Brushes.Transparent, FontSize = 0.1 });
            p.Inlines.Add(new InlineUIContainer(visual) { BaselineAlignment = BaselineAlignment.Top });
            p.Inlines.Add(new Run(line.Substring(lastSpace + 1)) { Foreground = Brushes.Transparent, FontSize = 0.1 });
            doc.Blocks.Add(p);
        }
    }

    private static FrameworkElement BuildRowVisual(TableModel model, int rowIndex, IReadOnlyList<string> cells,
        double[] widths, bool header, RenderTheme t, List<TableCellInfo> tableCells, double baseFontSize)
    {
        var grid = new Grid();
        for (int c = 0; c < widths.Length; c++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(widths[c]) });
        }

        for (int c = 0; c < widths.Length; c++)
        {
            var text = c < cells.Count ? cells[c] : "";
            var cellText = BuildCellText(text, header, model.Align[c], t, baseFontSize);

            var border = new Border
            {
                // 透明背景让单元格留白区域也能命中鼠标(表头使用柔和底色增强层次)
                Background = header ? t.TableHeaderBg : Brushes.Transparent,
                BorderBrush = header ? t.GridLineStrong : t.GridLine,
                BorderThickness = header ? new Thickness(0, 0, 1, 1.5) : new Thickness(0, 0, 1, 1),
                Padding = new Thickness(10, 6, 10, 6),
                Child = cellText,
            };
            var cellInfo = new TableCellInfo(model, rowIndex, c, text, border, tableCells);
            border.Tag = cellInfo;
            tableCells.Add(cellInfo);
            border.ContextMenu = BuildCellMenu(model, rowIndex, text, null);
            cellText.ContextMenu = BuildCellMenu(model, rowIndex, text, cellText);
            ContextMenuService.SetShowOnDisabled(border, true);
            Grid.SetColumn(border, c);
            grid.Children.Add(border);
        }

        var rowBorder = new Border
        {
            Background = Brushes.Transparent,
            BorderBrush = t.GridLine,
            BorderThickness = new Thickness(1, 1, 0, 0),
            Child = grid,
            Tag = widths,
            ContextMenu = BuildTableMenu(model, rowIndex),
        };
        ContextMenuService.SetShowOnDisabled(rowBorder, true);
        return rowBorder;
    }

    private static RichTextBox BuildCellText(string text, bool header, ColumnAlign align, RenderTheme t, double baseFontSize)
    {
        var doc = new FlowDocument
        {
            PagePadding = new Thickness(0),
            FontFamily = new FontFamily(Body),
            FontSize = Math.Max(11, baseFontSize - 1),
            Foreground = t.Text,
        };
        var paragraph = new Paragraph { Margin = new Thickness(0), TextAlignment = AlignToTextAlignment(align) };
        if (header) paragraph.FontWeight = FontWeights.Bold;
        foreach (var inline in ParseInlines(text, preview: true, t))
        {
            paragraph.Inlines.Add(inline);
        }
        doc.Blocks.Add(paragraph);

        return new RichTextBox
        {
            Document = doc,
            IsReadOnly = true,
            IsReadOnlyCaretVisible = false,
            IsInactiveSelectionHighlightEnabled = true,
            IsTabStop = false,
            Focusable = true,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Padding = new Thickness(0),
            Margin = new Thickness(0),
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Cursor = System.Windows.Input.Cursors.IBeam,
        };
    }

    public static TableCellInfo? HitTestTableCell(Visual root, Point point)
    {
        var hit = VisualTreeHelper.HitTest(root, point)?.VisualHit;
        DependencyObject? cur = hit;
        while (cur != null && cur != root)
        {
            if (cur is Border { Tag: TableCellInfo info }) return info;
            cur = VisualTreeHelper.GetParent(cur) ?? LogicalTreeHelper.GetParent(cur);
        }
        return null;
    }

    public static TaskCheckboxInfo? HitTestTaskCheckbox(Visual root, Point point)
    {
        var hit = VisualTreeHelper.HitTest(root, point)?.VisualHit;
        DependencyObject? cur = hit;
        while (cur != null && cur != root)
        {
            if (cur is Border { Tag: TaskCheckboxInfo info }) return info;
            cur = VisualTreeHelper.GetParent(cur) ?? LogicalTreeHelper.GetParent(cur);
        }
        return null;
    }

    public static string? HitTestLinkUrl(RichTextBox editor, Point point)
    {
        var ptr = editor.GetPositionFromPoint(point, snapToText: false);
        if (ptr == null) return null;
        DependencyObject? cur = ptr.Parent;
        while (cur != null)
        {
            if (cur is FrameworkContentElement { Tag: LinkSpanInfo info }) return info.Url;
            cur = LogicalTreeHelper.GetParent(cur);
        }
        return null;
    }

    /// <summary>命中单元格内的可选择文本控件(用于让文字选择优先于整格拖选)。</summary>
    public static System.Windows.Controls.Primitives.TextBoxBase? HitTestCellText(Visual root, Point point)
    {
        var hit = VisualTreeHelper.HitTest(root, point)?.VisualHit;
        DependencyObject? cur = hit;
        while (cur != null && cur != root)
        {
            if (cur is System.Windows.Controls.Primitives.TextBoxBase tb) return tb;
            cur = VisualTreeHelper.GetParent(cur) ?? LogicalTreeHelper.GetParent(cur);
        }
        return null;
    }

    public static FrameworkElement? HitTestTableMenuTarget(Visual root, Point point)
    {
        var hit = VisualTreeHelper.HitTest(root, point)?.VisualHit;
        DependencyObject? cur = hit;
        while (cur != null && cur != root)
        {
            if (cur is FrameworkElement { ContextMenu: not null } fe) return fe;
            cur = VisualTreeHelper.GetParent(cur) ?? LogicalTreeHelper.GetParent(cur);
        }
        return null;
    }

    private static ContextMenu BuildCellMenu(TableModel model, int rowIndex, string cellText, RichTextBox? cellControl)
    {
        var menu = new ContextMenu();

        if (cellControl != null)
        {
            var copySelection = new MenuItem { Header = "复制选中文字" };
            copySelection.Click += (_, _) =>
                TableClipboard.CopyWithNotice(cellControl.Selection.Text.TrimEnd('\r', '\n'), "已复制选中文字");
            menu.Items.Add(copySelection);
            menu.Opened += (_, _) =>
            {
                bool hasSelection = !cellControl.Selection.IsEmpty;
                copySelection.IsEnabled = hasSelection;
                copySelection.Visibility = hasSelection ? Visibility.Visible : Visibility.Collapsed;
            };
        }

        var copyCell = new MenuItem { Header = "复制单元格" };
        copyCell.Click += (_, _) => TableClipboard.CopyWithNotice(TableClipboard.CellText(cellText), "已复制单元格");
        menu.Items.Add(copyCell);

        var copyRow = new MenuItem { Header = "复制整行" };
        copyRow.Click += (_, _) => TableClipboard.CopyWithNotice(TableClipboard.RowText(model, rowIndex), "已复制整行");
        menu.Items.Add(copyRow);

        var copyTable = new MenuItem { Header = "复制整个表格" };
        copyTable.Click += (_, _) => TableClipboard.CopyWithNotice(TableClipboard.TableText(model), "已复制整个表格");
        menu.Items.Add(copyTable);

        return menu;
    }

    private static ContextMenu BuildTableMenu(TableModel model, int rowIndex)
    {
        var menu = new ContextMenu();

        var copyRow = new MenuItem { Header = "复制整行" };
        copyRow.Click += (_, _) => TableClipboard.CopyWithNotice(TableClipboard.RowText(model, rowIndex), "已复制整行");
        menu.Items.Add(copyRow);

        var copyTable = new MenuItem { Header = "复制整个表格" };
        copyTable.Click += (_, _) => TableClipboard.CopyWithNotice(TableClipboard.TableText(model), "已复制整个表格");
        menu.Items.Add(copyTable);

        return menu;
    }

    private static BitmapImage? LoadCachedBitmap(string resolvedPath)
    {
        var writeTime = File.GetLastWriteTimeUtc(resolvedPath);
        lock (ImageCacheLock)
        {
            if (ImageCache.TryGetValue(resolvedPath, out var cached) && cached.WriteTimeUtc == writeTime)
            {
                return cached.Image;
            }
        }

        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.UriSource = new Uri(resolvedPath);
        bmp.EndInit();
        bmp.Freeze();

        lock (ImageCacheLock)
        {
            if (ImageCache.Count >= 64) ImageCache.Clear();
            ImageCache[resolvedPath] = (writeTime, bmp);
        }
        return bmp;
    }

    private static FrameworkElement BuildImageVisual(string src, string? docDir, string? appDir, RenderTheme t)
    {
        var resolved = ImageSupport.ResolveImagePath(src, docDir, appDir);
        if (!ImageSupport.IsRemote(resolved) && File.Exists(resolved))
        {
            try
            {
                var bmp = LoadCachedBitmap(resolved);
                return new Image
                {
                    Source = bmp,
                    MaxWidth = 640,
                    Stretch = Stretch.Uniform,
                    StretchDirection = StretchDirection.DownOnly,
                };
            }
            catch
            {
                // 加载失败 → 占位
            }
        }

        return new Border
        {
            Background = t.PlaceholderBg,
            BorderBrush = t.GridLine,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 6, 10, 6),
            Child = new TextBlock
            {
                Text = src,
                Foreground = t.QuoteFg,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 600,
            },
        };
    }

    private static TextAlignment AlignToTextAlignment(ColumnAlign align) => align switch
    {
        ColumnAlign.Center => TextAlignment.Center,
        ColumnAlign.Right => TextAlignment.Right,
        _ => TextAlignment.Left,
    };

    private static int DisplayWidth(string s)
    {
        int w = 0;
        foreach (var ch in s) w += ch > 0x2E7F ? 2 : 1;
        return w;
    }
}
