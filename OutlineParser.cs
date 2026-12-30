using System.Text.RegularExpressions;

namespace Zypora;

public sealed record OutlineItem(int Level, string Title, int LineIndex, int CharOffset);

/// <summary>纯逻辑大纲提取器:跳过围栏代码块,提取 H1~H6 标题与字符偏移。</summary>
public static class OutlineParser
{
    private static readonly Regex HeadingRegex = new(@"^(#{1,6})\s+(.+?)\s*#*$", RegexOptions.Compiled);
    private static readonly Regex InlineStripRegex = new(@"[`*_~]+", RegexOptions.Compiled);

    public static IReadOnlyList<OutlineItem> Parse(string markdown, int maxLevel = 3)
    {
        var items = new List<OutlineItem>();
        if (string.IsNullOrEmpty(markdown)) return items;

        bool inFence = false;
        int offset = 0;
        var rawLines = markdown.Split('\n');

        for (int i = 0; i < rawLines.Length; i++)
        {
            var raw = rawLines[i];
            var line = raw.EndsWith('\r') ? raw.Substring(0, raw.Length - 1) : raw;
            var trimmed = line.TrimStart();

            if (trimmed.StartsWith("```") || trimmed.StartsWith("~~~"))
            {
                inFence = !inFence;
                offset += raw.Length + 1;
                continue;
            }

            if (!inFence && trimmed.StartsWith('#'))
            {
                var m = HeadingRegex.Match(trimmed);
                if (m.Success)
                {
                    int level = m.Groups[1].Value.Length;
                    if (level <= maxLevel)
                    {
                        var title = InlineStripRegex.Replace(m.Groups[2].Value, "").Trim();
                        if (title.Length > 0)
                        {
                            items.Add(new OutlineItem(level, title, i, offset));
                        }
                    }
                }
            }

            offset += raw.Length + 1;
        }

        return items;
    }
}
