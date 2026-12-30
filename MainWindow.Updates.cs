using System.ComponentModel;
using System.Windows;

namespace Zypora;

public partial class MainWindow
{
    // ---- 设置(齿轮)/ 手动检查更新 ----

    private void OnSettingsMenu(object sender, RoutedEventArgs e)
    {
        var s = SettingsStore.Load(SettingsStore.DefaultDir);
        AutoUpdateItem.IsChecked = s.AutoUpdate;
        CenteredLayoutItem.IsChecked = _centeredLayout;
        RelativeImageItem.IsChecked = _saveImagesRelativeToDoc;
        var cm = SettingsMenuButton.ContextMenu;
        if (cm == null) return;
        cm.PlacementTarget = SettingsMenuButton;
        cm.Placement = System.Windows.Controls.Primitives.PlacementMode.Custom;
        cm.CustomPopupPlacementCallback = (popupSize, targetSize, _) =>
            new[]
            {
                new System.Windows.Controls.Primitives.CustomPopupPlacement(
                    new Point(targetSize.Width - popupSize.Width + 8, targetSize.Height + 2),
                    System.Windows.Controls.Primitives.PopupPrimaryAxis.Horizontal),
            };
        cm.IsOpen = true;
    }

    private async void OnCheckUpdate(object sender, RoutedEventArgs e) => await CheckForUpdatesManuallyAsync();

    private void OnToggleAutoUpdate(object sender, RoutedEventArgs e)
    {
        var settings = SettingsStore.Load(SettingsStore.DefaultDir);
        settings.AutoUpdate = AutoUpdateItem.IsChecked;
        SettingsStore.Save(SettingsStore.DefaultDir, settings);
        _settings = settings;

        if (settings.AutoUpdate)
        {
            ShowUpdateStatus("已开启自动更新 · 退出时静默安装", 3000);
        }
        else if (UpdateCenter.Shared.IsReady && UpdateCenter.Shared.ReadyInfo is { } ready)
        {
            ShowUpdateStatus($"已关闭自动更新 · v{ready.Version} 已就绪", 3000);
        }
        else
        {
            ShowUpdateStatus("已关闭自动更新", 3000);
        }
    }

    /// <summary>自动更新关闭时,提示新版本已下载就绪。</summary>
    internal void ShowUpdateReadyHint(UpdateInfo info)
    {
        ShowUpdateStatus($"新版本 v{info.Version} 已就绪 · 可在设置中安装", 3000);
    }

    private async Task CheckForUpdatesManuallyAsync()
    {
        if (_checkingUpdate) return;
        _checkingUpdate = true;
        ShowUpdateStatus("正在检查更新…", 0);

        try
        {
            var result = await UpdateService.CheckManualAsync();
            var current = UpdateService.CurrentVersion();

            if (result.IsFailure || result.Info == null)
            {
                ShowUpdateStatus("检查更新失败:" + (result.Error ?? "未知错误"), 3000);
                return;
            }

            var info = result.Info;
            if (!UpdateService.IsNewer(info.Version, current))
            {
                ShowUpdateStatus($"已是最新版本 v{current}", 3000);
                return;
            }

            // 手动检查不受「跳过此版本」限制,用户主动要看就给结果
            ShowUpdateStatus($"发现新版本 v{info.Version}", 3000);
            var win = new UpdateWindow(info, AppContext.BaseDirectory, current, _theme, UpdateCenter.Shared) { Owner = this };
            win.ShowDialog();

            if (win.SkipRequested)
            {
                var s = SettingsStore.Load(SettingsStore.DefaultDir);
                s.SkippedVersion = info.Version;
                SettingsStore.Save(SettingsStore.DefaultDir, s);
                _settings = s;
            }
        }
        catch (Exception ex)
        {
            ShowUpdateStatus("检查更新失败:" + ex.Message, 3000);
        }
        finally
        {
            _checkingUpdate = false;
            if (UpdateStatusText.Text.StartsWith("正在检查更新", StringComparison.Ordinal))
            {
                HideUpdateStatus();
            }
        }
    }

    private void ShowUpdateStatus(string text, int autoHideMs)
    {
        UpdateStatusText.Text = text;
        UpdateStatusText.Visibility = Visibility.Visible;
        UpdateStatusBadge.Visibility = Visibility.Visible;
        _statusTimer.Stop();
        if (autoHideMs > 0)
        {
            _statusTimer.Interval = TimeSpan.FromMilliseconds(autoHideMs);
            _statusTimer.Start();
        }
    }

    private void HideUpdateStatus()
    {
        _statusTimer.Stop();
        UpdateStatusText.Visibility = Visibility.Collapsed;
        UpdateStatusBadge.Visibility = Visibility.Collapsed;
    }

    // 有未保存改动时询问;返回 false 表示用户取消(应中止当前操作)
    private bool ConfirmDiscard()
    {
        if (!HasUnsavedChanges()) return true;

        var result = ConfirmWindow.Ask(this, _theme, "未保存的更改",
            "当前文档有未保存的更改,是否保存?", "保存", "不保存", "取消");

        return result switch
        {
            ConfirmResult.Cancel => false,
            ConfirmResult.Primary => Save(),
            _ => true,
        };
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_skipClosingPrompt && !ConfirmDiscard())
        {
            e.Cancel = true;
            return;
        }
        _recoveryTimer.Stop();
        RecoveryStore.DeleteDraft(RecoveryStore.DefaultDir, _recoverySessionId);
        TableClipboard.Copied -= _onTableCopied;
        DetachFileMonitor();
        base.OnClosing(e);
    }

}
