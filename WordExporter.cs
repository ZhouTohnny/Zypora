using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using Markdig;
using Markdig.Extensions.TaskLists;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Zypora;

/// <summary>
/// 零第三方依赖的原生 OpenXML (.docx) 导出器。
/// 兼容 Microsoft Word、WPS Office 与 LibreOffice，支持标题、行内样式、超链接、
/// 无序/有序/任务列表、引用、代码块、表格、分割线与本地图片嵌入。
/// </summary>
public static class WordExporter
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace Pic = "http://schemas.openxmlformats.org/drawingml/2006/picture";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace CtNs = "http://schemas.openxmlformats.org/package/2006/content-types";
    private static readonly XNamespace XmlNs = XNamespace.Xml;

    private static readonly MarkdownPipeline Pipeline =
        new MarkdownPipelineBuilder()
            .UsePipeTables()
            .UseEmphasisExtras()
            .UseTaskLists()
            .UseAutoLinks()
            .Build();

    public static byte[] Export(string markdown, string? docDir = null, string? appDir = null)
    {
        markdown ??= "";
        var parsed = Markdig.Markdown.Parse(markdown, Pipeline);
        var ctx = new BuildContext(docDir, appDir);

        var body = new XElement(W + "body");
        foreach (var block in parsed)
        {
            AppendBlock(body, block, ctx);
        }

        // 确保文档至少包含一个段落，符合 OOXML 规范
        if (!body.Elements().Any())
        {
            body.Add(new XElement(W + "p"));
        }

        // A4 页面设置（宽 11906 twips, 高 16838 twips, 页边距 1440 twips ≈ 2.54cm）
        body.Add(new XElement(W + "sectPr",
            new XElement(W + "pgSz", new XAttribute(W + "w", 11906), new XAttribute(W + "h", 16838)),
            new XElement(W + "pgMar",
                new XAttribute(W + "top", 1440),
                new XAttribute(W + "right", 1440),
                new XAttribute(W + "bottom", 1440),
                new XAttribute(W + "left", 1440),
                new XAttribute(W + "header", 720),
                new XAttribute(W + "footer", 720),
                new XAttribute(W + "gutter", 0))));

        var documentXml = new XDocument(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(W + "document",
                new XAttribute(XNamespace.Xmlns + "w", W),
                new XAttribute(XNamespace.Xmlns + "r", R),
                new XAttribute(XNamespace.Xmlns + "wp", Wp),
                new XAttribute(XNamespace.Xmlns + "a", A),
                new XAttribute(XNamespace.Xmlns + "pic", Pic),
                body));

        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteXml(zip, "[Content_Types].xml", BuildContentTypes(ctx));
            WriteXml(zip, "_rels/.rels", BuildPackageRels());
            WriteXml(zip, "word/_rels/document.xml.rels", BuildDocumentRels(ctx));
            WriteXml(zip, "word/styles.xml", BuildStyles());
            WriteXml(zip, "word/document.xml", documentXml);

            foreach (var img in ctx.Images)
            {
                var entry = zip.CreateEntry("word/" + img.Target, CompressionLevel.Optimal);
                using var s = entry.Open();
                s.Write(img.Bytes, 0, img.Bytes.Length);
            }
        }
        return ms.ToArray();
    }

    private sealed class BuildContext
    {
        public string? DocDir { get; }
        public string? AppDir { get; }
        public List<(string Id, string Url)> Hyperlinks { get; } = new();
        public List<(string Id, string Target, string Ext, byte[] Bytes)> Images { get; } = new();
        public HashSet<string> ImageExtensions { get; } = new(StringComparer.OrdinalIgnoreCase);
        private int _nextRelId = 2; // rId1 保留给 styles.xml
        private int _nextDocPrId = 1;

        public BuildContext(string? docDir, string? appDir)
        {
            DocDir = docDir;
            AppDir = appDir;
        }

        public string AddHyperlink(string url)
        {
            var id = $"rId{_nextRelId++}";
            Hyperlinks.Add((id, url));
            return id;
        }

        public (string RelId, int DocPrId) AddImage(byte[] bytes, string ext)
        {
            ext = ext.TrimStart('.').ToLowerInvariant();
            if (string.IsNullOrEmpty(ext)) ext = "png";
            var id = $"rId{_nextRelId++}";
            var docPrId = _nextDocPrId++;
            var target = $"media/image{docPrId}.{ext}";
            Images.Add((id, target, ext, bytes));
            ImageExtensions.Add(ext);
            return (id, docPrId);
        }
    }

    private readonly record struct RunStyle(
        bool Bold = false,
        bool Italic = false,
        bool Strike = false,
        bool Code = false,
        string? ColorHex = null,
        int? HalfPtSize = null,
        string? LinkUrl = null);

    private static void AppendBlock(XElement parent, Block block, BuildContext ctx)
    {
        switch (block)
        {
            case HeadingBlock heading:
                AppendHeading(parent, heading, ctx);
                break;

            case ParagraphBlock paragraph:
                AppendParagraph(parent, paragraph, new RunStyle(), ctx);
                break;

            case ListBlock list:
                AppendList(parent, list, 0, ctx);
                break;

            case CodeBlock code:
                AppendCodeBlock(parent, code);
                break;

            case QuoteBlock quote:
                AppendQuote(parent, quote, ctx);
                break;

            case ThematicBreakBlock:
                parent.Add(new XElement(W + "p",
                    new XElement(W + "pPr",
                        new XElement(W + "spacing", new XAttribute(W + "before", 120), new XAttribute(W + "after", 120)),
                        new XElement(W + "pBdr",
                            new XElement(W + "bottom",
                                new XAttribute(W + "val", "single"),
                                new XAttribute(W + "sz", 6),
                                new XAttribute(W + "space", 1),
                                new XAttribute(W + "color", "D1D5DB"))))));
                break;

            case Markdig.Extensions.Tables.Table mdTable:
                AppendTable(parent, mdTable, ctx);
                break;
        }
    }

    private static void AppendHeading(XElement parent, HeadingBlock heading, BuildContext ctx)
    {
        int level = Math.Clamp(heading.Level, 1, 6);
        int halfPt = level switch { 1 => 44, 2 => 34, 3 => 28, 4 => 24, _ => 22 };
        int before = level switch { 1 => 260, 2 => 220, _ => 160 };

        var pPr = new XElement(W + "pPr",
            new XElement(W + "pStyle", new XAttribute(W + "val", $"Heading{level}")),
            new XElement(W + "spacing", new XAttribute(W + "before", before), new XAttribute(W + "after", 100)));

        if (level == 1)
        {
            pPr.Add(new XElement(W + "pBdr",
                new XElement(W + "bottom",
                    new XAttribute(W + "val", "single"),
                    new XAttribute(W + "sz", 6),
                    new XAttribute(W + "space", 4),
                    new XAttribute(W + "color", "E5E7EB"))));
        }

        var p = new XElement(W + "p", pPr);
        AppendInlines(p, heading.Inline, new RunStyle(Bold: true, ColorHex: "111827", HalfPtSize: halfPt), ctx);
        parent.Add(p);
    }

    private static void AppendParagraph(XElement parent, ParagraphBlock paragraph, RunStyle style, BuildContext ctx, XElement? extraPPr = null)
    {
        if (TryGetSingleImage(paragraph.Inline, out var imgUrl, out var alt))
        {
            if (TryCreateImageParagraph(imgUrl, ctx, out var imgPara))
            {
                parent.Add(imgPara);
                return;
            }
            var ph = new XElement(W + "p",
                new XElement(W + "pPr",
                    new XElement(W + "spacing", new XAttribute(W + "before", 60), new XAttribute(W + "after", 60))),
                CreateRun(string.IsNullOrWhiteSpace(alt) ? $"[图片: {imgUrl}]" : $"[图片: {alt}]",
                    new RunStyle(Italic: true, ColorHex: "6B7280")));
            parent.Add(ph);
            return;
        }

        var pPr = extraPPr != null
            ? new XElement(extraPPr)
            : new XElement(W + "pPr",
                new XElement(W + "spacing", new XAttribute(W + "before", 40), new XAttribute(W + "after", 100),
                    new XAttribute(W + "line", 340), new XAttribute(W + "lineRule", "auto")));

        var p = new XElement(W + "p", pPr);
        AppendInlines(p, paragraph.Inline, style, ctx);
        parent.Add(p);
    }

    private static void AppendCodeBlock(XElement parent, CodeBlock code)
    {
        var raw = code.Lines.ToString().TrimEnd('\r', '\n');
        var lines = raw.Replace("\r\n", "\n").Split('\n');

        for (int i = 0; i < lines.Length; i++)
        {
            int before = i == 0 ? 100 : 0;
            int after = i == lines.Length - 1 ? 120 : 0;
            var p = new XElement(W + "p",
                new XElement(W + "pPr",
                    new XElement(W + "spacing", new XAttribute(W + "before", before), new XAttribute(W + "after", after),
                        new XAttribute(W + "line", 260), new XAttribute(W + "lineRule", "auto")),
                    new XElement(W + "ind", new XAttribute(W + "left", 160), new XAttribute(W + "right", 160)),
                    new XElement(W + "shd", new XAttribute(W + "val", "clear"), new XAttribute(W + "color", "auto"), new XAttribute(W + "fill", "F3F4F6"))),
                new XElement(W + "r",
                    new XElement(W + "rPr",
                        new XElement(W + "rFonts", new XAttribute(W + "ascii", "Consolas"), new XAttribute(W + "hAnsi", "Consolas"), new XAttribute(W + "cs", "Consolas")),
                        new XElement(W + "color", new XAttribute(W + "val", "C23030")),
                        new XElement(W + "sz", new XAttribute(W + "val", 19)),
                        new XElement(W + "szCs", new XAttribute(W + "val", 19))),
                    new XElement(W + "t", new XAttribute(XmlNs + "space", "preserve"), lines[i])));
            parent.Add(p);
        }
    }

    private static void AppendQuote(XElement parent, QuoteBlock quote, BuildContext ctx)
    {
        var quotePPr = new XElement(W + "pPr",
            new XElement(W + "spacing", new XAttribute(W + "before", 60), new XAttribute(W + "after", 80),
                new XAttribute(W + "line", 320), new XAttribute(W + "lineRule", "auto")),
            new XElement(W + "ind", new XAttribute(W + "left", 240)),
            new XElement(W + "shd", new XAttribute(W + "val", "clear"), new XAttribute(W + "color", "auto"), new XAttribute(W + "fill", "F6F8FA")),
            new XElement(W + "pBdr",
                new XElement(W + "left",
                    new XAttribute(W + "val", "single"),
                    new XAttribute(W + "sz", 18),
                    new XAttribute(W + "space", 10),
                    new XAttribute(W + "color", "2563EB"))));

        foreach (var child in quote)
        {
            if (child is ParagraphBlock qp)
                AppendParagraph(parent, qp, new RunStyle(Italic: true, ColorHex: "57606A"), ctx, quotePPr);
            else
                AppendBlock(parent, child, ctx);
        }
    }

    private static void AppendList(XElement parent, ListBlock list, int depth, BuildContext ctx)
    {
        int index = 1;
        int indent = 360 + depth * 360;

        foreach (var item in list)
        {
            if (item is not ListItemBlock listItem) continue;

            TaskList? taskMarker = null;
            if (listItem.FirstOrDefault() is ParagraphBlock fp && fp.Inline?.FirstChild is TaskList tl)
            {
                taskMarker = tl;
            }

            string prefix = taskMarker != null
                ? (taskMarker.Checked ? "☑ " : "☐ ")
                : (list.IsOrdered ? $"{index}. " : "• ");

            bool firstPara = true;
            foreach (var child in listItem)
            {
                if (child is ParagraphBlock p)
                {
                    var pPr = new XElement(W + "pPr",
                        new XElement(W + "spacing", new XAttribute(W + "before", 20), new XAttribute(W + "after", 50),
                            new XAttribute(W + "line", 320), new XAttribute(W + "lineRule", "auto")),
                        new XElement(W + "ind", new XAttribute(W + "left", indent), new XAttribute(W + "hanging", 220)));

                    var xp = new XElement(W + "p", pPr);
                    if (firstPara)
                    {
                        xp.Add(CreateRun(prefix, new RunStyle(ColorHex: taskMarker != null ? "2563EB" : "4B5563")));
                        firstPara = false;
                    }
                    var style = taskMarker?.Checked == true
                        ? new RunStyle(Strike: true, ColorHex: "6B7280")
                        : new RunStyle();
                    AppendInlines(xp, p.Inline, style, ctx);
                    parent.Add(xp);
                }
                else if (child is ListBlock nested)
                {
                    AppendList(parent, nested, depth + 1, ctx);
                }
                else
                {
                    AppendBlock(parent, child, ctx);
                }
            }
            index++;
        }
    }

    private static void AppendTable(XElement parent, Markdig.Extensions.Tables.Table mdTable, BuildContext ctx)
    {
        var rows = mdTable.OfType<Markdig.Extensions.Tables.TableRow>().ToList();
        if (rows.Count == 0) return;
        int colCount = Math.Max(1, rows.Max(r => r.Count));
        int colWidth = 9026 / colCount; // A4 可打印宽度约 9026 twips

        var tbl = new XElement(W + "tbl",
            new XElement(W + "tblPr",
                new XElement(W + "tblW", new XAttribute(W + "w", 9026), new XAttribute(W + "type", "dxa")),
                new XElement(W + "tblBorders",
                    BorderEl("top", "D1D5DB"),
                    BorderEl("left", "D1D5DB"),
                    BorderEl("bottom", "D1D5DB"),
                    BorderEl("right", "D1D5DB"),
                    BorderEl("insideH", "E5E7EB"),
                    BorderEl("insideV", "E5E7EB")),
                new XElement(W + "tblCellMar",
                    new XElement(W + "top", new XAttribute(W + "w", 80), new XAttribute(W + "type", "dxa")),
                    new XElement(W + "left", new XAttribute(W + "w", 120), new XAttribute(W + "type", "dxa")),
                    new XElement(W + "bottom", new XAttribute(W + "w", 80), new XAttribute(W + "type", "dxa")),
                    new XElement(W + "right", new XAttribute(W + "w", 120), new XAttribute(W + "type", "dxa")))));

        var grid = new XElement(W + "tblGrid");
        for (int c = 0; c < colCount; c++) grid.Add(new XElement(W + "gridCol", new XAttribute(W + "w", colWidth)));
        tbl.Add(grid);

        foreach (var row in rows)
        {
            var tr = new XElement(W + "tr");
            bool isHeader = row.IsHeader;
            if (isHeader) tr.Add(new XElement(W + "trPr", new XElement(W + "tblHeader")));

            for (int c = 0; c < colCount; c++)
            {
                var tcPr = new XElement(W + "tcPr",
                    new XElement(W + "tcW", new XAttribute(W + "w", colWidth), new XAttribute(W + "type", "dxa")));
                if (isHeader)
                {
                    tcPr.Add(new XElement(W + "shd",
                        new XAttribute(W + "val", "clear"),
                        new XAttribute(W + "color", "auto"),
                        new XAttribute(W + "fill", "F6F8FA")));
                }

                var tc = new XElement(W + "tc", tcPr);
                var cellStyle = new RunStyle(Bold: isHeader, HalfPtSize: 20);

                if (c < row.Count && row[c] is Markdig.Extensions.Tables.TableCell cell)
                {
                    var paras = cell.OfType<ParagraphBlock>().ToList();
                    if (paras.Count == 0)
                    {
                        tc.Add(new XElement(W + "p"));
                    }
                    else
                    {
                        foreach (var pb in paras)
                        {
                            var cp = new XElement(W + "p",
                                new XElement(W + "pPr", new XElement(W + "spacing", new XAttribute(W + "before", 0), new XAttribute(W + "after", 0))));
                            AppendInlines(cp, pb.Inline, cellStyle, ctx);
                            tc.Add(cp);
                        }
                    }
                }
                else
                {
                    tc.Add(new XElement(W + "p"));
                }
                tr.Add(tc);
            }
            tbl.Add(tr);
        }

        parent.Add(tbl);
        parent.Add(new XElement(W + "p", new XElement(W + "pPr", new XElement(W + "spacing", new XAttribute(W + "before", 0), new XAttribute(W + "after", 80)))));
    }

    private static XElement BorderEl(string name, string color) =>
        new(W + name,
            new XAttribute(W + "val", "single"),
            new XAttribute(W + "sz", 4),
            new XAttribute(W + "space", 0),
            new XAttribute(W + "color", color));

    private static void AppendInlines(XElement p, ContainerInline? container, RunStyle style, BuildContext ctx)
    {
        if (container == null) return;
        foreach (var inline in container)
        {
            AppendInline(p, inline, style, ctx);
        }
    }

    private static void AppendInline(XElement p, Inline inline, RunStyle style, BuildContext ctx)
    {
        switch (inline)
        {
            case TaskList:
                break;

            case LiteralInline lit:
                var txt = lit.Content.ToString();
                if (!string.IsNullOrEmpty(txt)) p.Add(CreateRun(txt, style));
                break;

            case CodeInline code:
                p.Add(CreateRun(code.Content, style with { Code = true, ColorHex = "C23030" }));
                break;

            case LineBreakInline:
                p.Add(new XElement(W + "r", new XElement(W + "br")));
                break;

            case EmphasisInline emp:
                var next = emp.DelimiterChar == '~' && emp.DelimiterCount == 2
                    ? style with { Strike = true }
                    : (emp.DelimiterCount >= 2 ? style with { Bold = true } : style with { Italic = true });
                AppendInlines(p, emp, next, ctx);
                break;

            case LinkInline link:
                if (link.IsImage)
                {
                    var alt = ExtractPlainText(link);
                    p.Add(CreateRun(string.IsNullOrWhiteSpace(alt) ? $"[图片: {link.Url}]" : $"[图片: {alt}]",
                        style with { Italic = true, ColorHex = "6B7280" }));
                }
                else if (!string.IsNullOrWhiteSpace(link.Url) && Uri.TryCreate(link.Url, UriKind.Absolute, out _))
                {
                    var relId = ctx.AddHyperlink(link.Url);
                    var hl = new XElement(W + "hyperlink", new XAttribute(R + "id", relId));
                    var linkStyle = style with { ColorHex = "2563EB", LinkUrl = link.Url };
                    if (link.FirstChild != null)
                        AppendInlines(hl, link, linkStyle, ctx);
                    else
                        hl.Add(CreateRun(link.Url, linkStyle));
                    p.Add(hl);
                }
                else
                {
                    AppendInlines(p, link, style, ctx);
                }
                break;

            default:
                if (inline is ContainerInline ci) AppendInlines(p, ci, style, ctx);
                break;
        }
    }

    private static XElement CreateRun(string text, RunStyle style)
    {
        var rPr = new XElement(W + "rPr");
        if (style.Code)
        {
            rPr.Add(new XElement(W + "rFonts",
                new XAttribute(W + "ascii", "Consolas"),
                new XAttribute(W + "hAnsi", "Consolas"),
                new XAttribute(W + "cs", "Consolas")));
            rPr.Add(new XElement(W + "shd",
                new XAttribute(W + "val", "clear"),
                new XAttribute(W + "color", "auto"),
                new XAttribute(W + "fill", "F3F4F6")));
        }
        if (style.Bold) rPr.Add(new XElement(W + "b"));
        if (style.Italic) rPr.Add(new XElement(W + "i"));
        if (style.Strike) rPr.Add(new XElement(W + "strike"));
        if (style.LinkUrl != null) rPr.Add(new XElement(W + "u", new XAttribute(W + "val", "single")));
        if (!string.IsNullOrEmpty(style.ColorHex)) rPr.Add(new XElement(W + "color", new XAttribute(W + "val", style.ColorHex)));
        if (style.HalfPtSize.HasValue)
        {
            rPr.Add(new XElement(W + "sz", new XAttribute(W + "val", style.HalfPtSize.Value)));
            rPr.Add(new XElement(W + "szCs", new XAttribute(W + "val", style.HalfPtSize.Value)));
        }

        var r = new XElement(W + "r");
        if (rPr.HasElements) r.Add(rPr);
        r.Add(new XElement(W + "t", new XAttribute(XmlNs + "space", "preserve"), text));
        return r;
    }

    private static bool TryCreateImageParagraph(string url, BuildContext ctx, out XElement paragraph)
    {
        paragraph = new XElement(W + "p");
        var resolved = ImageSupport.ResolveImagePath(url, ctx.DocDir, ctx.AppDir);
        if (ImageSupport.IsRemote(resolved) || !File.Exists(resolved)) return false;

        try
        {
            var bytes = File.ReadAllBytes(resolved);
            var ext = Path.GetExtension(resolved);

            // 读取图片像素尺寸并按 A4 内容区最大宽度（约 15cm = 5,400,000 EMU）等比缩放
            long cx = 4_500_000;
            long cy = 3_000_000;
            try
            {
                using var imgStream = new MemoryStream(bytes);
                var decoder = BitmapDecoder.Create(imgStream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                var frame = decoder.Frames[0];
                double pxW = frame.PixelWidth;
                double pxH = frame.PixelHeight;
                if (pxW > 0 && pxH > 0)
                {
                    const long emuPerPx = 9525; // 96 DPI
                    const long maxWidthEmu = 5_400_000;
                    long wEmu = (long)(pxW * emuPerPx);
                    long hEmu = (long)(pxH * emuPerPx);
                    if (wEmu > maxWidthEmu)
                    {
                        double scale = (double)maxWidthEmu / wEmu;
                        wEmu = maxWidthEmu;
                        hEmu = Math.Max(1, (long)(hEmu * scale));
                    }
                    cx = wEmu;
                    cy = hEmu;
                }
            }
            catch
            {
                // 尺寸解析失败时使用默认安全比例
            }

            var (relId, docPrId) = ctx.AddImage(bytes, ext);

            var drawing = new XElement(W + "drawing",
                new XElement(Wp + "inline",
                    new XAttribute("distT", 0), new XAttribute("distB", 0),
                    new XAttribute("distL", 0), new XAttribute("distR", 0),
                    new XElement(Wp + "extent", new XAttribute("cx", cx), new XAttribute("cy", cy)),
                    new XElement(Wp + "docPr", new XAttribute("id", docPrId), new XAttribute("name", $"Picture {docPrId}")),
                    new XElement(A + "graphic",
                        new XElement(A + "graphicData",
                            new XAttribute("uri", "http://schemas.openxmlformats.org/drawingml/2006/picture"),
                            new XElement(Pic + "pic",
                                new XElement(Pic + "nvPicPr",
                                    new XElement(Pic + "cNvPr", new XAttribute("id", docPrId), new XAttribute("name", Path.GetFileName(resolved))),
                                    new XElement(Pic + "cNvPicPr")),
                                new XElement(Pic + "blipFill",
                                    new XElement(A + "blip", new XAttribute(R + "embed", relId)),
                                    new XElement(A + "stretch", new XElement(A + "fillRect"))),
                                new XElement(Pic + "spPr",
                                    new XElement(A + "xfrm",
                                        new XElement(A + "off", new XAttribute("x", 0), new XAttribute("y", 0)),
                                        new XElement(A + "ext", new XAttribute("cx", cx), new XAttribute("cy", cy))),
                                    new XElement(A + "prstGeom",
                                        new XAttribute("prst", "rect"),
                                        new XElement(A + "avLst"))))))));

            paragraph = new XElement(W + "p",
                new XElement(W + "pPr",
                    new XElement(W + "spacing", new XAttribute(W + "before", 80), new XAttribute(W + "after", 80))),
                new XElement(W + "r", drawing));
            return true;
        }
        catch
        {
            return false;
        }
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

    private static string ExtractPlainText(ContainerInline container)
    {
        var sb = new StringBuilder();
        foreach (var child in container)
        {
            if (child is LiteralInline lit) sb.Append(lit.Content.ToString());
            else if (child is CodeInline code) sb.Append(code.Content);
            else if (child is ContainerInline ci) sb.Append(ExtractPlainText(ci));
        }
        return sb.ToString();
    }

    private static XDocument BuildContentTypes(BuildContext ctx)
    {
        var types = new XElement(CtNs + "Types",
            new XElement(CtNs + "Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
            new XElement(CtNs + "Default", new XAttribute("Extension", "xml"), new XAttribute("ContentType", "application/xml")),
            new XElement(CtNs + "Override", new XAttribute("PartName", "/word/document.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml")),
            new XElement(CtNs + "Override", new XAttribute("PartName", "/word/styles.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml")));

        foreach (var ext in ctx.ImageExtensions)
        {
            var mime = ext.ToLowerInvariant() switch
            {
                "jpg" or "jpeg" => "image/jpeg",
                "gif" => "image/gif",
                "bmp" => "image/bmp",
                "webp" => "image/webp",
                _ => "image/png",
            };
            types.Add(new XElement(CtNs + "Default", new XAttribute("Extension", ext), new XAttribute("ContentType", mime)));
        }

        return new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), types);
    }

    private static XDocument BuildPackageRels() => new(
        new XDeclaration("1.0", "UTF-8", "yes"),
        new XElement(RelNs + "Relationships",
            new XElement(RelNs + "Relationship",
                new XAttribute("Id", "rId1"),
                new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument"),
                new XAttribute("Target", "word/document.xml"))));

    private static XDocument BuildDocumentRels(BuildContext ctx)
    {
        var rels = new XElement(RelNs + "Relationships",
            new XElement(RelNs + "Relationship",
                new XAttribute("Id", "rId1"),
                new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles"),
                new XAttribute("Target", "styles.xml")));

        foreach (var (id, url) in ctx.Hyperlinks)
        {
            rels.Add(new XElement(RelNs + "Relationship",
                new XAttribute("Id", id),
                new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink"),
                new XAttribute("Target", url),
                new XAttribute("TargetMode", "External")));
        }

        foreach (var (id, target, _, _) in ctx.Images)
        {
            rels.Add(new XElement(RelNs + "Relationship",
                new XAttribute("Id", id),
                new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image"),
                new XAttribute("Target", target)));
        }

        return new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), rels);
    }

    private static XDocument BuildStyles()
    {
        var styles = new XElement(W + "styles",
            new XAttribute(XNamespace.Xmlns + "w", W),
            new XElement(W + "docDefaults",
                new XElement(W + "rPrDefault",
                    new XElement(W + "rPr",
                        new XElement(W + "rFonts",
                            new XAttribute(W + "ascii", "Microsoft YaHei"),
                            new XAttribute(W + "eastAsia", "Microsoft YaHei"),
                            new XAttribute(W + "hAnsi", "Microsoft YaHei"),
                            new XAttribute(W + "cs", "Microsoft YaHei")),
                        new XElement(W + "color", new XAttribute(W + "val", "24292F")),
                        new XElement(W + "sz", new XAttribute(W + "val", 22)),
                        new XElement(W + "szCs", new XAttribute(W + "val", 22))))),
            new XElement(W + "style",
                new XAttribute(W + "type", "paragraph"),
                new XAttribute(W + "default", "1"),
                new XAttribute(W + "styleId", "Normal"),
                new XElement(W + "name", new XAttribute(W + "val", "Normal"))));

        for (int i = 1; i <= 6; i++)
        {
            styles.Add(new XElement(W + "style",
                new XAttribute(W + "type", "paragraph"),
                new XAttribute(W + "styleId", $"Heading{i}"),
                new XElement(W + "name", new XAttribute(W + "val", $"heading {i}")),
                new XElement(W + "basedOn", new XAttribute(W + "val", "Normal")),
                new XElement(W + "pPr", new XElement(W + "keepNext"), new XElement(W + "outlineLvl", new XAttribute(W + "val", i - 1)))));
        }

        return new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), styles);
    }

    private static void WriteXml(ZipArchive zip, string entryPath, XDocument doc)
    {
        var entry = zip.CreateEntry(entryPath, CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        doc.Save(writer, SaveOptions.DisableFormatting);
    }
}
