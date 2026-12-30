using System.IO;
using System.Text.Json;

namespace Zypora;

public sealed class AppSettings
{
    public bool DarkMode { get; set; }

    // 主题代码:"light" / "dark" / "eye";为空时回退到旧的 DarkMode 字段
    public string? Theme { get; set; }

    // 用户选择"以后再说"的版本号:该版本不再提示
    public string? SkippedVersion { get; set; }

    // 后台预下载完成后,退出时自动安装更新(默认开启)
    public bool AutoUpdate { get; set; } = true;

    // 正文字号(默认 16,范围 12~30)
    public double FontSize { get; set; } = 16;

    // 舒适居中排版(宽屏下限制正文最大宽度)
    public bool CenteredLayout { get; set; } = true;

    // 图片优先保存到文档同级 assets/ 目录并使用相对路径(便于携带与分享)
    public bool SaveImagesRelativeToDoc { get; set; } = true;

    // 是否显示左侧大纲侧栏
    public bool ShowOutline { get; set; }

    // 最近打开的文件列表(最多保留 10 条)
    public List<string>? RecentFiles { get; set; }

    public AppTheme ResolveTheme() =>
        string.IsNullOrWhiteSpace(Theme)
            ? (DarkMode ? AppTheme.Dark : AppTheme.Light)
            : AppThemeCodes.Parse(Theme);

    public double ResolveFontSize() => Math.Clamp(FontSize <= 0 ? 16 : FontSize, 12, 30);

    public void AddRecentFile(string path, int maxCount = 10)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        RecentFiles ??= new List<string>();
        RecentFiles.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        RecentFiles.Insert(0, path);
        if (RecentFiles.Count > maxCount)
        {
            RecentFiles.RemoveRange(maxCount, RecentFiles.Count - maxCount);
        }
    }
}

public static class SettingsStore
{
    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    public static string DefaultDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Zypora");

    private static string FilePath(string dir) => Path.Combine(dir, "settings.json");

    public static AppSettings Load(string dir)
    {
        try
        {
            var path = FilePath(dir);
            if (!File.Exists(path)) return new AppSettings();
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
        }
        catch
        {
            return new AppSettings();
        }
    }

    public static void Save(string dir, AppSettings settings)
    {
        Directory.CreateDirectory(dir);
        File.WriteAllText(FilePath(dir), JsonSerializer.Serialize(settings, WriteOptions));
    }
}
