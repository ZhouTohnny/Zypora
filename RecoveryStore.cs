using System.IO;
using System.Text.Json;

namespace Zypora;

public sealed class RecoveryDraft
{
    public string SessionId { get; set; } = "";
    public string? FilePath { get; set; }
    public string Content { get; set; } = "";
    public DateTime SavedAtUtc { get; set; }
}

/// <summary>崩溃恢复草稿存储:将未保存改动定期写入 %APPDATA%\Zypora\recovery\。</summary>
public static class RecoveryStore
{
    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = false };

    public static string DefaultDir => Path.Combine(SettingsStore.DefaultDir, "recovery");

    private static string DraftPath(string dir, string sessionId)
    {
        var safe = new string((sessionId ?? "").Where(char.IsLetterOrDigit).ToArray());
        if (safe.Length == 0) safe = "default";
        return Path.Combine(dir, $"draft-{safe}.json");
    }

    public static void SaveDraft(string dir, string sessionId, string? filePath, string content)
    {
        try
        {
            Directory.CreateDirectory(dir);
            var draft = new RecoveryDraft
            {
                SessionId = sessionId,
                FilePath = filePath,
                Content = content,
                SavedAtUtc = DateTime.UtcNow,
            };
            var target = DraftPath(dir, sessionId);
            var temp = target + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(draft, WriteOptions));
            File.Move(temp, target, overwrite: true);
        }
        catch
        {
            // 自动保存草稿失败不应打断用户写作
        }
    }

    public static void DeleteDraft(string dir, string sessionId)
    {
        try
        {
            var path = DraftPath(dir, sessionId);
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // 静默
        }
    }

    public static IReadOnlyList<RecoveryDraft> ListDrafts(string dir)
    {
        var result = new List<RecoveryDraft>();
        try
        {
            if (!Directory.Exists(dir)) return result;
            foreach (var file in Directory.GetFiles(dir, "draft-*.json"))
            {
                try
                {
                    var json = File.ReadAllText(file);
                    var draft = JsonSerializer.Deserialize<RecoveryDraft>(json);
                    if (draft != null && !string.IsNullOrEmpty(draft.Content))
                    {
                        result.Add(draft);
                    }
                }
                catch
                {
                    // 忽略损坏草稿
                }
            }
        }
        catch
        {
            // 静默
        }
        return result.OrderByDescending(d => d.SavedAtUtc).ToList();
    }
}
