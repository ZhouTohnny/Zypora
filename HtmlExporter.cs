using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Syntax;

namespace Zypora;

/// <summary>将 Markdown 导出为单文件自包含 HTML（内置美观样式，自动内嵌本地图片）。</summary>
public static class HtmlExporter
{
    private static readonly MarkdownPipeline Pipeline =
        new MarkdownPipelineBuilder()
            .UsePipeTables()
            .UseEmphasisExtras()
            .UseTaskLists()
            .UseAutoLinks()
            .Build();

    private static readonly Regex ImgSrcRegex = new(
        @"(<img\b[^>]*?\bsrc\s*=\s*"")([^""]+)("")",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static string Export(
        string markdown,
        string? title = null,
        string? docDir = null,
        string? appDir = null,
        AppTheme theme = AppTheme.Light)
    {
        markdown ??= "";
        var doc = Markdig.Markdown.Parse(markdown, Pipeline);
        var pageTitle = ResolveTitle(doc, title);
        var bodyHtml = Markdig.Markdown.ToHtml(doc, Pipeline);

        // 把本地图片转为 Base64 data URI，使导出的单个 HTML 文件在任意电脑打开都不丢图
        bodyHtml = EmbedLocalImages(bodyHtml, docDir, appDir);

        var css = BuildCss(theme);
        var sb = new StringBuilder(bodyHtml.Length + css.Length + 512);
        sb.AppendLine("<!DOCTYPE html>");
        sb.AppendLine("<html lang=\"zh-CN\">");
        sb.AppendLine("<head>");
        sb.AppendLine("  <meta charset=\"UTF-8\">");
        sb.AppendLine("  <meta name=\"viewport\" content=\"width=device-width, initial-scale=1.0\">");
        sb.Append("  <title>").Append(WebUtility.HtmlEncode(pageTitle)).AppendLine("</title>");
        sb.AppendLine("  <style>");
        sb.AppendLine(css);
        sb.AppendLine("  </style>");
        sb.AppendLine("</head>");
        sb.AppendLine("<body>");
        sb.AppendLine("  <article class=\"markdown-body\">");
        sb.AppendLine(bodyHtml);
        sb.AppendLine("  </article>");
        sb.AppendLine("</body>");
        sb.AppendLine("</html>");
        return sb.ToString();
    }

    private static string ResolveTitle(MarkdownDocument doc, string? explicitTitle)
    {
        if (!string.IsNullOrWhiteSpace(explicitTitle)) return explicitTitle.Trim();

        foreach (var block in doc)
        {
            if (block is HeadingBlock { Level: 1 } h && h.Inline != null)
            {
                var sb = new StringBuilder();
                foreach (var inline in h.Inline.Descendants<Markdig.Syntax.Inlines.LiteralInline>())
                {
                    sb.Append(inline.Content.ToString());
                }
                var text = sb.ToString().Trim();
                if (text.Length > 0) return text;
            }
        }
        return "Zypora 文档";
    }

    private static string EmbedLocalImages(string html, string? docDir, string? appDir)
    {
        return ImgSrcRegex.Replace(html, m =>
        {
            var rawSrc = WebUtility.HtmlDecode(m.Groups[2].Value);
            if (string.IsNullOrWhiteSpace(rawSrc) ||
                rawSrc.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ||
                ImageSupport.IsRemote(rawSrc))
            {
                return m.Value;
            }

            var resolved = ImageSupport.ResolveImagePath(rawSrc, docDir, appDir);
            if (ImageSupport.IsRemote(resolved) || !File.Exists(resolved)) return m.Value;

            try
            {
                var bytes = File.ReadAllBytes(resolved);
                var mime = MimeFromExtension(Path.GetExtension(resolved));
                var b64 = Convert.ToBase64String(bytes);
                return $"{m.Groups[1].Value}data:{mime};base64,{b64}{m.Groups[3].Value}";
            }
            catch
            {
                return m.Value;
            }
        });
    }

    private static string MimeFromExtension(string ext) => ext.ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".bmp" => "image/bmp",
        ".webp" => "image/webp",
        ".svg" => "image/svg+xml",
        _ => "image/png",
    };

    private static string BuildCss(AppTheme theme)
    {
        var (bg, fg, heading, muted, border, quoteBg, quoteLine, codeBg, codeFg, link, thBg) = theme switch
        {
            AppTheme.Dark => (
                "#16181d", "#e6edf3", "#f8fafc", "#8b949e", "#2a2f3a",
                "#1d212a", "#60a5fa", "#222630", "#f47286", "#60a5fa", "#1f242e"),
            AppTheme.Eye => (
                "#c7edcc", "#243326", "#1a281c", "#445947", "#a6caac",
                "#bde5c3", "#2e7d4f", "#b8e0be", "#9e2e2e", "#1d633a", "#bce4c2"),
            _ => (
                "#ffffff", "#24292f", "#111827", "#57606a", "#e5e7eb",
                "#f6f8fa", "#2563eb", "#f3f4f6", "#c23030", "#2563eb", "#f6f8fa"),
        };

        return $$"""
    * { box-sizing: border-box; }
    body {
      margin: 0;
      padding: 40px 24px 64px;
      background: {{bg}};
      color: {{fg}};
      font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", "Microsoft YaHei UI", "PingFang SC", sans-serif;
      font-size: 16px;
      line-height: 1.7;
      -webkit-font-smoothing: antialiased;
    }
    .markdown-body {
      max-width: 860px;
      margin: 0 auto;
      word-wrap: break-word;
    }
    h1, h2, h3, h4, h5, h6 {
      color: {{heading}};
      font-weight: 600;
      line-height: 1.32;
      margin: 1.3em 0 0.6em;
    }
    h1 { font-size: 1.9em; padding-bottom: 0.3em; border-bottom: 1px solid {{border}}; }
    h2 { font-size: 1.45em; }
    h3 { font-size: 1.22em; }
    p { margin: 0.6em 0; }
    a { color: {{link}}; text-decoration: none; }
    a:hover { text-decoration: underline; }
    del { color: {{muted}}; }
    code {
      font-family: Consolas, "Cascadia Code", "Courier New", monospace;
      background: {{codeBg}};
      color: {{codeFg}};
      padding: 0.15em 0.4em;
      border-radius: 4px;
      font-size: 0.9em;
    }
    pre {
      background: {{codeBg}};
      padding: 14px 16px;
      border-radius: 8px;
      overflow-x: auto;
      line-height: 1.5;
    }
    pre code {
      background: transparent;
      padding: 0;
      font-size: 0.88em;
    }
    blockquote {
      margin: 0.8em 0;
      padding: 8px 14px;
      border-left: 3.5px solid {{quoteLine}};
      background: {{quoteBg}};
      color: {{muted}};
      border-radius: 0 6px 6px 0;
    }
    blockquote > :first-child { margin-top: 0; }
    blockquote > :last-child { margin-bottom: 0; }
    ul, ol { padding-left: 1.6em; margin: 0.5em 0; }
    li { margin: 0.25em 0; }
    li.task-list-item { list-style: none; margin-left: -1.3em; }
    li.task-list-item input[type="checkbox"] { margin-right: 0.45em; accent-color: {{link}}; }
    hr { border: 0; border-top: 1px solid {{border}}; margin: 1.4em 0; }
    table {
      width: 100%;
      border-collapse: collapse;
      margin: 1em 0;
      font-size: 0.94em;
    }
    th, td {
      border: 1px solid {{border}};
      padding: 8px 12px;
      text-align: left;
    }
    th {
      background: {{thBg}};
      font-weight: 600;
    }
    img {
      max-width: 100%;
      height: auto;
      border-radius: 6px;
      display: block;
      margin: 0.8em 0;
    }
    @media print {
      body { padding: 0; background: #fff; color: #000; }
    }
""";
    }
}
