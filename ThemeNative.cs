using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Zypora;

/// <summary>同步 Windows 10/11 原生标题栏深色模式与阅读模式圆角边框（DWM 属性）。</summary>
internal static class ThemeNative
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaUseImmersiveDarkModeBefore20H1 = 19;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaBorderColor = 34;

    private const int DwmwcpDefault = 0;
    private const int DwmwcpRound = 2;
    private const int DwmwaColorDefault = unchecked((int)0xFFFFFFFF);

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    internal static int ToColorRef(Color c) => c.R | (c.G << 8) | (c.B << 16);

    public static void ApplyTitleBarTheme(Window window, AppTheme theme)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            int useDark = theme == AppTheme.Dark ? 1 : 0;
            if (DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref useDark, sizeof(int)) != 0)
            {
                DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkModeBefore20H1, ref useDark, sizeof(int));
            }
        }
        catch
        {
            // 不支持的系统版本静默忽略
        }
    }

    /// <summary>
    /// 在 Windows 11+ 上启用 DWM 硬件抗锯齿圆角与主题边框色（搭配原生柔和阴影）。
    /// 返回 true 表示已成功启用原生圆角；false 表示需回退到 WPF CornerRadius。
    /// </summary>
    internal static bool ApplyReadingRoundedCorners(Window window, AppTheme theme)
    {
        if (Environment.OSVersion.Version.Build < 22000) return false;
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return false;

            int corner = DwmwcpRound;
            if (DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref corner, sizeof(int)) != 0)
            {
                return false;
            }

            int border = ToColorRef(ChromeTheme.Of(theme).PanelBorder);
            DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref border, sizeof(int));
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>退出阅读模式后恢复系统默认窗口圆角、边框色与标题栏深浅色。</summary>
    internal static void ResetWindowFrame(Window window, AppTheme theme)
    {
        try
        {
            if (Environment.OSVersion.Version.Build >= 22000)
            {
                var hwnd = new WindowInteropHelper(window).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    int corner = DwmwcpDefault;
                    DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref corner, sizeof(int));

                    int border = DwmwaColorDefault;
                    DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref border, sizeof(int));
                }
            }
        }
        catch
        {
            // 静默忽略
        }

        ApplyTitleBarTheme(window, theme);
    }
}
