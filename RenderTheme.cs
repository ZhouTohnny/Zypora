using System.Windows.Media;

namespace Zypora;

public enum AppTheme
{
    Light,
    Dark,
    Eye,
}

// 主题代码与显示名(设置持久化 / 菜单项 Tag 共用)
public static class AppThemeCodes
{
    public const string LightCode = "light";
    public const string DarkCode = "dark";
    public const string EyeCode = "eye";

    public static AppTheme Parse(string? code) => (code ?? "").Trim().ToLowerInvariant() switch
    {
        DarkCode => AppTheme.Dark,
        EyeCode => AppTheme.Eye,
        _ => AppTheme.Light,
    };

    public static string ToCode(AppTheme theme) => theme switch
    {
        AppTheme.Dark => DarkCode,
        AppTheme.Eye => EyeCode,
        _ => LightCode,
    };

    public static string Label(AppTheme theme) => theme switch
    {
        AppTheme.Dark => "夜间",
        AppTheme.Eye => "护眼",
        _ => "常规",
    };
}

// 渲染主题:常规 / 夜间 / 护眼 三套调色板
public sealed class RenderTheme
{
    public Brush Text { get; init; } = Brushes.Black;
    public Brush HeadingFg { get; init; } = Brushes.Black;
    public Brush QuoteFg { get; init; } = Brushes.Gray;
    public Brush QuoteBg { get; init; } = Brushes.Transparent;
    public Brush QuoteLine { get; init; } = Brushes.SteelBlue;
    public Brush RuleLine { get; init; } = Brushes.LightGray;
    public Brush CodeBg { get; init; } = Brushes.WhiteSmoke;
    public Brush CodeFg { get; init; } = Brushes.Firebrick;
    public Brush CodeKeywordFg { get; init; } = Brushes.RoyalBlue;
    public Brush CodeStringFg { get; init; } = Brushes.SeaGreen;
    public Brush CodeCommentFg { get; init; } = Brushes.SlateGray;
    public Brush CodeNumberFg { get; init; } = Brushes.DarkOrange;
    public Brush Faint { get; init; } = Brushes.LightGray;
    public Brush GridLine { get; init; } = Brushes.LightGray;
    public Brush GridLineStrong { get; init; } = Brushes.Gray;
    public Brush TableHeaderBg { get; init; } = Brushes.WhiteSmoke;
    public Brush PlaceholderBg { get; init; } = Brushes.WhiteSmoke;
    public Brush Bullet { get; init; } = Brushes.Black;
    public Brush LinkFg { get; init; } = Brushes.RoyalBlue;
    public Brush StrikeFg { get; init; } = Brushes.Gray;
    public Brush MatchBg { get; init; } = new SolidColorBrush(Color.FromRgb(0xFF, 0xF3, 0xA0));
    public Brush CurrentMatchBg { get; init; } = new SolidColorBrush(Color.FromRgb(0xFF, 0xB3, 0x47));

    public static readonly RenderTheme Light = new()
    {
        Text = new SolidColorBrush(Color.FromRgb(0x24, 0x29, 0x2F)),
        HeadingFg = new SolidColorBrush(Color.FromRgb(0x11, 0x18, 0x27)),
        QuoteFg = new SolidColorBrush(Color.FromRgb(0x57, 0x60, 0x6A)),
        QuoteBg = new SolidColorBrush(Color.FromRgb(0xF6, 0xF8, 0xFA)),
        QuoteLine = new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB)),
        RuleLine = new SolidColorBrush(Color.FromRgb(0xE5, 0xE7, 0xEB)),
        CodeBg = new SolidColorBrush(Color.FromRgb(0xF3, 0xF4, 0xF6)),
        CodeFg = new SolidColorBrush(Color.FromRgb(0xC2, 0x30, 0x30)),
        CodeKeywordFg = new SolidColorBrush(Color.FromRgb(0xCF, 0x22, 0x2E)),
        CodeStringFg = new SolidColorBrush(Color.FromRgb(0x0A, 0x66, 0x39)),
        CodeCommentFg = new SolidColorBrush(Color.FromRgb(0x6E, 0x77, 0x81)),
        CodeNumberFg = new SolidColorBrush(Color.FromRgb(0x05, 0x50, 0xAE)),
        Faint = new SolidColorBrush(Color.FromRgb(0xB8, 0xC0, 0xCC)),
        GridLine = new SolidColorBrush(Color.FromRgb(0xE2, 0xE6, 0xEC)),
        GridLineStrong = new SolidColorBrush(Color.FromRgb(0xC8, 0xCF, 0xD8)),
        TableHeaderBg = new SolidColorBrush(Color.FromRgb(0xF6, 0xF8, 0xFA)),
        PlaceholderBg = new SolidColorBrush(Color.FromRgb(0xF6, 0xF8, 0xFA)),
        Bullet = new SolidColorBrush(Color.FromRgb(0x4B, 0x55, 0x63)),
        LinkFg = new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB)),
        StrikeFg = new SolidColorBrush(Color.FromRgb(0x8C, 0x95, 0x9F)),
        MatchBg = new SolidColorBrush(Color.FromRgb(0xFE, 0xF0, 0x8A)),
        CurrentMatchBg = new SolidColorBrush(Color.FromRgb(0xFB, 0x92, 0x3C)),
    };

    public static readonly RenderTheme Dark = new()
    {
        Text = new SolidColorBrush(Color.FromRgb(0xE6, 0xED, 0xF3)),
        HeadingFg = new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC)),
        QuoteFg = new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF)),
        QuoteBg = new SolidColorBrush(Color.FromRgb(0x1D, 0x21, 0x2A)),
        QuoteLine = new SolidColorBrush(Color.FromRgb(0x60, 0xA5, 0xFA)),
        RuleLine = new SolidColorBrush(Color.FromRgb(0x2A, 0x2F, 0x3A)),
        CodeBg = new SolidColorBrush(Color.FromRgb(0x22, 0x26, 0x30)),
        CodeFg = new SolidColorBrush(Color.FromRgb(0xF4, 0x72, 0x86)),
        CodeKeywordFg = new SolidColorBrush(Color.FromRgb(0xC6, 0x78, 0xDD)),
        CodeStringFg = new SolidColorBrush(Color.FromRgb(0x98, 0xC3, 0x79)),
        CodeCommentFg = new SolidColorBrush(Color.FromRgb(0x7F, 0x84, 0x8E)),
        CodeNumberFg = new SolidColorBrush(Color.FromRgb(0xD1, 0x9A, 0x66)),
        Faint = new SolidColorBrush(Color.FromRgb(0x6E, 0x76, 0x81)),
        GridLine = new SolidColorBrush(Color.FromRgb(0x2D, 0x33, 0x40)),
        GridLineStrong = new SolidColorBrush(Color.FromRgb(0x47, 0x51, 0x64)),
        TableHeaderBg = new SolidColorBrush(Color.FromRgb(0x1F, 0x24, 0x2E)),
        PlaceholderBg = new SolidColorBrush(Color.FromRgb(0x22, 0x26, 0x30)),
        Bullet = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8)),
        LinkFg = new SolidColorBrush(Color.FromRgb(0x60, 0xA5, 0xFA)),
        StrikeFg = new SolidColorBrush(Color.FromRgb(0x7D, 0x85, 0x90)),
        MatchBg = new SolidColorBrush(Color.FromRgb(0x5C, 0x4D, 0x1F)),
        CurrentMatchBg = new SolidColorBrush(Color.FromRgb(0x9A, 0x5B, 0x13)),
    };

    // 护眼:豆沙绿底、深墨绿字
    public static readonly RenderTheme Eye = new()
    {
        Text = new SolidColorBrush(Color.FromRgb(0x24, 0x33, 0x26)),
        HeadingFg = new SolidColorBrush(Color.FromRgb(0x1A, 0x28, 0x1C)),
        QuoteFg = new SolidColorBrush(Color.FromRgb(0x44, 0x59, 0x47)),
        QuoteBg = new SolidColorBrush(Color.FromRgb(0xBD, 0xE5, 0xC3)),
        QuoteLine = new SolidColorBrush(Color.FromRgb(0x2E, 0x7D, 0x4F)),
        RuleLine = new SolidColorBrush(Color.FromRgb(0xA6, 0xCA, 0xAC)),
        CodeBg = new SolidColorBrush(Color.FromRgb(0xB8, 0xE0, 0xBE)),
        CodeFg = new SolidColorBrush(Color.FromRgb(0x9E, 0x2E, 0x2E)),
        CodeKeywordFg = new SolidColorBrush(Color.FromRgb(0x7C, 0x2D, 0x6E)),
        CodeStringFg = new SolidColorBrush(Color.FromRgb(0x1B, 0x5E, 0x20)),
        CodeCommentFg = new SolidColorBrush(Color.FromRgb(0x55, 0x6E, 0x59)),
        CodeNumberFg = new SolidColorBrush(Color.FromRgb(0x9A, 0x4E, 0x09)),
        Faint = new SolidColorBrush(Color.FromRgb(0x88, 0xA8, 0x8E)),
        GridLine = new SolidColorBrush(Color.FromRgb(0xA6, 0xCA, 0xAC)),
        GridLineStrong = new SolidColorBrush(Color.FromRgb(0x7D, 0xA7, 0x85)),
        TableHeaderBg = new SolidColorBrush(Color.FromRgb(0xBC, 0xE4, 0xC2)),
        PlaceholderBg = new SolidColorBrush(Color.FromRgb(0xBC, 0xE4, 0xC2)),
        Bullet = new SolidColorBrush(Color.FromRgb(0x3B, 0x56, 0x3F)),
        LinkFg = new SolidColorBrush(Color.FromRgb(0x1D, 0x63, 0x3A)),
        StrikeFg = new SolidColorBrush(Color.FromRgb(0x5C, 0x72, 0x5F)),
        MatchBg = new SolidColorBrush(Color.FromRgb(0xE8, 0xE2, 0x96)),
        CurrentMatchBg = new SolidColorBrush(Color.FromRgb(0xE5, 0xA6, 0x4E)),
    };

    public static RenderTheme Of(AppTheme theme) => theme switch
    {
        AppTheme.Dark => Dark,
        AppTheme.Eye => Eye,
        _ => Light,
    };
}
