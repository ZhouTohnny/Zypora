using System.Windows.Media;

namespace Zypora;

// 界面(窗口/面板/编辑区/菜单)配色:三套主题的纯数据
public sealed record ChromeTheme(
    Color WindowBg, Color PanelBg, Color FindBg, Color PanelBorder,
    Color Fg, Color Muted, Color Hover, Color Checked, Color CheckedFg,
    Color EditorBg, Color Caret,
    Color MenuBg, Color MenuFg, Color MenuHover, Color MenuBorder)
{
    public static ChromeTheme Of(AppTheme theme) => theme switch
    {
        AppTheme.Dark => Dark,
        AppTheme.Eye => Eye,
        _ => Light,
    };

    // 常规:干净柔和的浅灰-纯白层次 + 现代靛蓝强调色
    public static readonly ChromeTheme Light = new(
        WindowBg: Hex("#F5F6F8"), PanelBg: Hex("#F8F9FB"), FindBg: Hex("#FFFFFF"), PanelBorder: Hex("#E6E8EE"),
        Fg: Hex("#1F2328"), Muted: Hex("#656D76"), Hover: Hex("#EAECEF"), Checked: Hex("#E8F0FE"), CheckedFg: Hex("#2563EB"),
        EditorBg: Hex("#FFFFFF"), Caret: Hex("#1F2328"),
        MenuBg: Hex("#FFFFFF"), MenuFg: Hex("#1F2328"), MenuHover: Hex("#F1F3F6"), MenuBorder: Hex("#E2E5EC"));

    // 夜间:深邃炭灰层次(低眩光) + 柔和天蓝强调色
    public static readonly ChromeTheme Dark = new(
        WindowBg: Hex("#16181D"), PanelBg: Hex("#1B1E24"), FindBg: Hex("#20242C"), PanelBorder: Hex("#2A2F3A"),
        Fg: Hex("#E6EDF3"), Muted: Hex("#8B949E"), Hover: Hex("#282D37"), Checked: Hex("#1E3250"), CheckedFg: Hex("#60A5FA"),
        EditorBg: Hex("#16181D"), Caret: Hex("#E6EDF3"),
        MenuBg: Hex("#20242C"), MenuFg: Hex("#E6EDF3"), MenuHover: Hex("#2A303B"), MenuBorder: Hex("#303643"));

    // 护眼(豆沙绿)
    public static readonly ChromeTheme Eye = new(
        WindowBg: Hex("#C7EDCC"), PanelBg: Hex("#D6F0D9"), FindBg: Hex("#E0F4E3"), PanelBorder: Hex("#AED0B4"),
        Fg: Hex("#243326"), Muted: Hex("#526856"), Hover: Hex("#BCE3C2"), Checked: Hex("#A9D9B2"), CheckedFg: Hex("#1D633A"),
        EditorBg: Hex("#C7EDCC"), Caret: Hex("#243326"),
        MenuBg: Hex("#DCF2DF"), MenuFg: Hex("#243326"), MenuHover: Hex("#C2E5C7"), MenuBorder: Hex("#AED0B4"));

    private static Color Hex(string hex) => (Color)ColorConverter.ConvertFromString(hex);
}
