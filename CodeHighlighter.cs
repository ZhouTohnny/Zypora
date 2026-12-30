using System.Text.RegularExpressions;

namespace Zypora;

public enum CodeTokenKind
{
    Plain,
    Keyword,
    String,
    Comment,
    Number,
}

public readonly record struct CodeToken(int Start, int Length, CodeTokenKind Kind);

/// <summary>轻量代码块词法高亮器(零依赖,保证分段拼接与原文逐字恒等)。</summary>
public static class CodeHighlighter
{
    private static readonly Regex CSharpKeywords = new(
        @"\b(?:abstract|as|async|await|base|bool|break|byte|case|catch|char|checked|class|const|continue|decimal|default|delegate|do|double|else|enum|event|explicit|extern|false|finally|fixed|float|for|foreach|goto|if|implicit|in|int|interface|internal|is|lock|long|namespace|new|null|object|operator|out|override|params|private|protected|public|readonly|record|ref|return|sbyte|sealed|short|sizeof|stackalloc|static|string|struct|switch|this|throw|true|try|typeof|uint|ulong|unchecked|unsafe|ushort|using|var|virtual|void|volatile|while|get|set|init)\b",
        RegexOptions.Compiled);

    private static readonly Regex JsKeywords = new(
        @"\b(?:async|await|break|case|catch|class|const|continue|debugger|default|delete|do|else|export|extends|false|finally|for|from|function|if|import|in|instanceof|let|new|null|of|return|static|super|switch|this|throw|true|try|typeof|undefined|var|void|while|yield|interface|type)\b",
        RegexOptions.Compiled);

    private static readonly Regex PyKeywords = new(
        @"\b(?:and|as|assert|async|await|break|class|continue|def|del|elif|else|except|False|finally|for|from|global|if|import|in|is|lambda|None|nonlocal|not|or|pass|raise|return|True|try|while|with|yield)\b",
        RegexOptions.Compiled);

    private static readonly Regex SqlKeywords = new(
        @"\b(?:SELECT|FROM|WHERE|INSERT|INTO|VALUES|UPDATE|SET|DELETE|CREATE|TABLE|DROP|ALTER|JOIN|LEFT|RIGHT|INNER|OUTER|ON|GROUP|BY|ORDER|ASC|DESC|LIMIT|OFFSET|AS|AND|OR|NOT|NULL|IS|IN|EXISTS|DISTINCT|HAVING|UNION|ALL|INDEX|PRIMARY|KEY|DEFAULT|BEGIN|COMMIT|ROLLBACK)\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex ShellKeywords = new(
        @"\b(?:if|then|else|elif|fi|for|foreach|in|do|done|while|case|esac|function|return|exit|echo|export|local|param|try|catch|finally|throw|Write-Host|Write-Output|Get-Item|Set-Item)\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex NumberRegex = new(@"\b\d+(?:\.\d+)?\b", RegexOptions.Compiled);
    private static readonly Regex DoubleQuoteStr = new(@"""(?:\\.|[^""\\])*""", RegexOptions.Compiled);
    private static readonly Regex SingleQuoteStr = new(@"'(?:\\.|[^'\\])*'", RegexOptions.Compiled);

    public static string NormalizeLanguage(string? fenceOpenLine)
    {
        if (string.IsNullOrWhiteSpace(fenceOpenLine)) return "";
        var t = fenceOpenLine.TrimStart();
        if (t.StartsWith("```")) t = t.Substring(3);
        else if (t.StartsWith("~~~")) t = t.Substring(3);
        var parts = t.Trim().Split(new[] { ' ', '\t', '{', ',' }, StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 0 ? parts[0].ToLowerInvariant() : "";
    }

    public static IReadOnlyList<CodeToken> TokenizeLine(string line, string language)
    {
        if (string.IsNullOrEmpty(line)) return Array.Empty<CodeToken>();

        var lang = (language ?? "").ToLowerInvariant();
        if (lang.Length == 0 || lang is "text" or "txt" or "plain")
        {
            return new[] { new CodeToken(0, line.Length, CodeTokenKind.Plain) };
        }

        Regex? kwRegex = lang switch
        {
            "csharp" or "cs" or "c#" or "java" or "c" or "cpp" or "go" or "rust" => CSharpKeywords,
            "js" or "javascript" or "ts" or "typescript" or "jsx" or "tsx" => JsKeywords,
            "py" or "python" => PyKeywords,
            "sql" => SqlKeywords,
            "bash" or "sh" or "shell" or "powershell" or "ps1" or "pwsh" => ShellKeywords,
            _ => null,
        };

        string? commentPrefix = lang switch
        {
            "py" or "python" or "bash" or "sh" or "shell" or "powershell" or "ps1" or "pwsh" or "yaml" or "yml" => "#",
            "sql" => "--",
            "csharp" or "cs" or "c#" or "js" or "javascript" or "ts" or "typescript" or "jsx" or "tsx" or "java" or "c" or "cpp" or "go" or "rust" or "json" or "css" => "//",
            _ => null,
        };

        var tokens = new List<CodeToken>();
        int pos = 0;

        while (pos < line.Length)
        {
            int bestIdx = int.MaxValue;
            int bestLen = 0;
            CodeTokenKind bestKind = CodeTokenKind.Plain;

            void Consider(int idx, int len, CodeTokenKind kind)
            {
                if (idx >= 0 && len > 0 && idx < bestIdx)
                {
                    bestIdx = idx;
                    bestLen = len;
                    bestKind = kind;
                }
            }

            if (commentPrefix != null)
            {
                int cIdx = line.IndexOf(commentPrefix, pos, StringComparison.Ordinal);
                if (cIdx >= 0) Consider(cIdx, line.Length - cIdx, CodeTokenKind.Comment);
            }

            var dq = DoubleQuoteStr.Match(line, pos);
            if (dq.Success) Consider(dq.Index, dq.Length, CodeTokenKind.String);

            var sq = SingleQuoteStr.Match(line, pos);
            if (sq.Success && lang != "json") Consider(sq.Index, sq.Length, CodeTokenKind.String);

            if (kwRegex != null)
            {
                var kw = kwRegex.Match(line, pos);
                if (kw.Success) Consider(kw.Index, kw.Length, CodeTokenKind.Keyword);
            }

            var num = NumberRegex.Match(line, pos);
            if (num.Success) Consider(num.Index, num.Length, CodeTokenKind.Number);

            if (bestIdx == int.MaxValue)
            {
                tokens.Add(new CodeToken(pos, line.Length - pos, CodeTokenKind.Plain));
                break;
            }

            if (bestIdx > pos)
            {
                tokens.Add(new CodeToken(pos, bestIdx - pos, CodeTokenKind.Plain));
            }

            tokens.Add(new CodeToken(bestIdx, bestLen, bestKind));
            pos = bestIdx + bestLen;
        }

        return tokens;
    }
}
