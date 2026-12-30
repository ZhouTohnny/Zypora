using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Zypora;

public partial class MainWindow
{
    // ---- File / export ----

    // 新建:开一个新窗口,便于同时编辑多个文件
    private static int _cascadeIndex;

    private MainWindow CreateNewWindow()
    {
        var w = new MainWindow();
        w.ClearDocument(undoable: false);

        // 相对当前窗口做阶梯偏移,避免与当前窗口完全重合
        if (double.IsNaN(Left) || double.IsNaN(Top) || WindowState != WindowState.Normal)
        {
            w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            return w;
        }

        _cascadeIndex = (_cascadeIndex + 1) % 8;
        double delta = 26 * (_cascadeIndex + 1);
        var wa = SystemParameters.WorkArea;

        double left = Math.Max(wa.Left, Math.Min(Left + delta, wa.Right - w.Width));
        double top = Math.Max(wa.Top, Math.Min(Top + delta, wa.Bottom - w.Height));

        w.WindowStartupLocation = WindowStartupLocation.Manual;
        w.Left = left;
        w.Top = top;
        return w;
    }

    private void OnNewWindow(object sender, RoutedEventArgs e)
    {
        CreateNewWindow().Show();
    }

    // 清空:空白或新建时的默认内容直接清空,其余先确认;清空可 Ctrl+Z 撤销
    private void OnClear(object sender, RoutedEventArgs e)
    {
        if (ClearPolicy.NeedsConfirm(GetSourceText(), _welcomeText))
        {
            var result = ConfirmWindow.Ask(this, _theme, "清空文档",
                "确定要清空当前文档吗?清空后可以按 Ctrl+Z 撤销。", "清空", null, "取消");
            if (result != ConfirmResult.Primary) return;
        }
        ClearDocument();
    }

    private void ClearDocument(bool undoable = true)
    {
        _renderTimer.Stop();
        _groupTimer.Stop();

        var before = GetSourceText();
        if (undoable)
        {
            if (before.Length > 0)
            {
                // 清空前的原文入栈,使清空可以 Ctrl+Z 撤回
                int caret = DocumentCaret.GetCaretOffset(Editor.Document, Editor.CaretPosition);
                _undo.Command(before, caret);
            }
        }
        else
        {
            _undo.Reset("", 0);
        }

        SetDocument(BuildForMode(""));
        _savedText = GetSourceText();
        RefreshDirty();

        if (undoable)
        {
            // 记录清空后的空状态,这样清空后再输入时 Ctrl+Z 会先回到空、再回到清空前
            _undo.Change(_savedText, 0);
            _undo.Commit();
        }

        _currentFile = null;
        RecoveryStore.DeleteDraft(RecoveryStore.DefaultDir, _recoverySessionId);
        DetachFileMonitor();
        ClearFileFlags();
        UpdateChrome();
        Editor.Focus();
    }

    private void OnOpen(object sender, RoutedEventArgs e)
    {
        if (!ConfirmDiscard()) return;

        var dlg = new OpenFileDialog
        {
            Filter = "Markdown 文件 (*.md)|*.md|所有文件 (*.*)|*.*",
        };
        if (dlg.ShowDialog() != true) return;
        LoadFile(dlg.FileName);
    }

    // 从路径加载(供"打开"对话框、右键"打开方式"、命令行共用)
    public void OpenFile(string path) => LoadFile(path);

    private void LoadFile(string path)
    {
        try
        {
            var text = File.ReadAllText(path);
            _currentFile = path;
            _renderTimer.Stop();
            _groupTimer.Stop();
            SetDocument(BuildForMode(text));
            _savedText = GetSourceText();
            RefreshDirty();
            _undo.Reset(_savedText, 0);
            AttachFileMonitor(path, _savedText);
            ClearFileFlags();
            RecordRecentFile(path);
            UpdateChrome();
            Editor.Focus();
        }
        catch (Exception ex)
        {
            ShowError("打开失败", ex);
        }
    }

    private void RecordRecentFile(string path)
    {
        try
        {
            var s = SettingsStore.Load(SettingsStore.DefaultDir);
            s.AddRecentFile(path);
            SettingsStore.Save(SettingsStore.DefaultDir, s);
            _settings = s;
            RefreshRecentFilesMenu();
        }
        catch
        {
            // 记录最近文件失败不影响主流程
        }
    }

    private void RefreshRecentFilesMenu()
    {
        if (RecentFilesMenuItem == null) return;
        RecentFilesMenuItem.Items.Clear();

        var list = SettingsStore.Load(SettingsStore.DefaultDir).RecentFiles;
        if (list == null || list.Count == 0)
        {
            RecentFilesMenuItem.Items.Add(new System.Windows.Controls.MenuItem
            {
                Header = "（无记录）",
                IsEnabled = false,
            });
            return;
        }

        foreach (var file in list)
        {
            var path = file;
            var item = new System.Windows.Controls.MenuItem
            {
                Header = Path.GetFileName(path),
                ToolTip = path,
            };
            item.Click += (_, _) =>
            {
                if (!File.Exists(path))
                {
                    ConfirmWindow.Alert(this, _theme, "文件不存在", $"找不到文件：\n{path}");
                    return;
                }
                if (!ConfirmDiscard()) return;
                LoadFile(path);
            };
            RecentFilesMenuItem.Items.Add(item);
        }

        RecentFilesMenuItem.Items.Add(new System.Windows.Controls.Separator
        {
            Style = (Style)FindResource("MenuSeparator"),
        });
        var clear = new System.Windows.Controls.MenuItem { Header = "清空记录" };
        clear.Click += (_, _) =>
        {
            var s = SettingsStore.Load(SettingsStore.DefaultDir);
            s.RecentFiles = new List<string>();
            SettingsStore.Save(SettingsStore.DefaultDir, s);
            _settings = s;
            RefreshRecentFilesMenu();
        };
        RecentFilesMenuItem.Items.Add(clear);
    }

    private void OnSave(object sender, RoutedEventArgs e) => Save();

    private void OnSaveAs(object sender, RoutedEventArgs e) => SaveAs();

    /// <summary>新建文档首次保存时弹出,明确提示输入文件名。</summary>
    internal static SaveFileDialog CreateSaveDialog() => new()
    {
        Title = "保存文档 — 请输入文件名",
        Filter = "Markdown 文件 (*.md)|*.md|所有文件 (*.*)|*.*",
        FileName = "未命名.md",
        DefaultExt = ".md",
        AddExtension = true,
        OverwritePrompt = true,
        ValidateNames = true,
    };

    private bool SaveAs()
    {
        var dlg = CreateSaveDialog();
        if (_currentFile != null)
        {
            dlg.Title = "另存为";
            dlg.FileName = Path.GetFileName(_currentFile);
            var dir = Path.GetDirectoryName(_currentFile);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) dlg.InitialDirectory = dir;
        }
        if (dlg.ShowDialog(this) != true) return false;

        try
        {
            var text = GetSourceText();
            File.WriteAllText(dlg.FileName, text);
            _currentFile = dlg.FileName;
            _savedText = text;
            RecoveryStore.DeleteDraft(RecoveryStore.DefaultDir, _recoverySessionId);
            AttachFileMonitor(_currentFile, text);
            ClearFileFlags();
            RecordRecentFile(_currentFile);
            RefreshDirty();
            UpdateChrome();
            ShowUpdateStatus("已保存", 2000);
            return true;
        }
        catch (Exception ex)
        {
            ShowError("保存失败", ex);
            return false;
        }
    }

    private bool Save()
    {
        if (_currentFile == null)
        {
            var dlg = CreateSaveDialog();
            if (dlg.ShowDialog(this) != true) return false;
            _currentFile = dlg.FileName;
        }

        try
        {
            var text = GetSourceText();
            if (_fileConflict && !ConfirmOverwriteExternal()) return false;

            File.WriteAllText(_currentFile, text);
            _savedText = text;
            RecoveryStore.DeleteDraft(RecoveryStore.DefaultDir, _recoverySessionId);
            AttachFileMonitor(_currentFile, text);
            ClearFileFlags();
            RecordRecentFile(_currentFile);
            RefreshDirty();
            UpdateChrome();
            ShowUpdateStatus("已保存", 2000);
            return true;
        }
        catch (Exception ex)
        {
            ShowError("保存失败", ex);
            return false;
        }
    }

    // 供更新流程调用:返回 false 表示用户取消(中止更新)
    internal bool ConfirmForUpdate() => ConfirmDiscard();

    internal void SuppressClosingPrompt() => _skipClosingPrompt = true;

    // ---- 外部文件修改 ----

    internal void ApplyExternalChange(string text)
    {
        if (_currentFile == null) return;

        var decision = ExternalFileChange.Decide(text, GetSourceText(), HasUnsavedChanges());
        if (decision == ExternalFileDecision.Ignore)
        {
            ClearFileFlags();
            return;
        }
        if (decision == ExternalFileDecision.Reload)
        {
            ReloadExternal(text);
            return;
        }

        _fileConflict = true;
        _fileDeleted = false;
        UpdateFileStatus();
    }

    internal void ApplyExternalDeleted()
    {
        if (_currentFile == null) return;
        _fileDeleted = true;
        _fileConflict = false;
        UpdateFileStatus();
    }

    private void ReloadExternal(string text)
    {
        double scroll = GetVerticalScrollOffset();
        int caret = DocumentCaret.GetCaretOffset(Editor.Document, Editor.CaretPosition);
        int selStart = DocumentCaret.GetCaretOffset(Editor.Document, Editor.Selection.Start);
        int selEnd = DocumentCaret.GetCaretOffset(Editor.Document, Editor.Selection.End);

        _renderTimer.Stop();
        _renderQueued = false;
        _groupTimer.Stop();
        SetDocument(BuildForMode(text));
        _savedText = GetSourceText();
        int len = _savedText.Length;
        _undo.Reset(_savedText, Math.Clamp(caret, 0, len));

        if (selStart != selEnd)
        {
            var p1 = DocumentCaret.GetPointerAtCharOffset(Editor.Document, Math.Clamp(Math.Min(selStart, selEnd), 0, len));
            var p2 = DocumentCaret.GetPointerAtCharOffset(Editor.Document, Math.Clamp(Math.Max(selStart, selEnd), 0, len));
            Editor.Selection.Select(p1, p2);
        }
        else
        {
            Editor.CaretPosition = DocumentCaret.GetPointerAtCharOffset(Editor.Document, Math.Clamp(caret, 0, len));
        }

        _fileMonitor?.UpdateDiskText(text);
        ClearFileFlags();
        RefreshDirty();
        if (FindBar.Visibility == Visibility.Visible)
        {
            RecomputeMatches();
            PaintHighlights();
            UpdateMatchLabel();
        }
        SetVerticalScrollOffset(scroll);
    }

    private void ReloadFromDisk()
    {
        if (_currentFile == null) return;
        if (!ConfirmDiscard()) return;
        LoadFile(_currentFile);
    }

    private void OnReloadFile(object sender, RoutedEventArgs e) => ReloadFromDisk();

    private bool ConfirmOverwriteExternal()
    {
        var result = ConfirmWindow.Ask(this, _theme, "文件已被外部修改",
            "磁盘上的内容已被其他程序修改,继续保存会覆盖这些修改。", "覆盖", null, "取消");
        return result == ConfirmResult.Primary;
    }

    private void AttachFileMonitor(string path, string text)
    {
        DetachFileMonitor();
        try
        {
            _fileMonitor = new FileChangeMonitor(path, () => TryReadAllText(path), (kind, newText) =>
            {
                if (Dispatcher.HasShutdownStarted) return;
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                {
                    if (kind == FileChangeKind.Deleted) ApplyExternalDeleted();
                    else if (newText != null) ApplyExternalChange(newText);
                }));
            });
            _fileMonitor.UpdateDiskText(text);
        }
        catch (Exception)
        {
            _fileMonitor = null;
        }
    }

    private void DetachFileMonitor()
    {
        _fileMonitor?.Dispose();
        _fileMonitor = null;
    }

    private static string? TryReadAllText(string path)
        => File.Exists(path) ? File.ReadAllText(path) : null;

    private void ClearFileFlags()
    {
        _fileConflict = false;
        _fileDeleted = false;
        UpdateFileStatus();
    }

    private void UpdateFileStatus()
    {
        if (_fileDeleted) ShowFileStatus("文件已被删除,保存将重新创建");
        else if (_fileConflict) ShowFileStatus("文件已在外部修改,保存将覆盖");
        else ShowFileStatus(null);
    }

    private void ShowFileStatus(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            FileStatusText.Text = "";
            FileStatusText.Visibility = Visibility.Collapsed;
            FileStatusBadge.Visibility = Visibility.Collapsed;
            return;
        }
        FileStatusText.Text = text;
        FileStatusText.Visibility = Visibility.Visible;
        FileStatusBadge.Visibility = Visibility.Visible;
    }

    internal string? CurrentFilePath => _currentFile;


    private async void OnExportPdf(object sender, RoutedEventArgs e)
    {
        var save = new SaveFileDialog
        {
            Filter = "PDF 文件 (*.pdf)|*.pdf",
            FileName = _currentFile == null ? "文档.pdf" : Path.GetFileNameWithoutExtension(_currentFile) + ".pdf",
        };
        if (save.ShowDialog() != true) return;

        var source = GetSourceText();
        var docDir = DocDir;
        var appDir = AppContext.BaseDirectory;
        ShowUpdateStatus("正在导出 PDF…", 0);

        try
        {
            var bytes = await Task.Run(() => PdfExporter.Export(source, docDir, appDir));
            await File.WriteAllBytesAsync(save.FileName, bytes);
            ShowUpdateStatus("PDF 已导出", 2500);
        }
        catch (Exception ex)
        {
            HideUpdateStatus();
            ShowError("导出失败", ex);
        }
    }

    private async void OnExportWord(object sender, RoutedEventArgs e)
    {
        var save = new SaveFileDialog
        {
            Filter = "Word 文档 (*.docx)|*.docx",
            DefaultExt = ".docx",
            AddExtension = true,
            FileName = _currentFile == null ? "文档.docx" : Path.GetFileNameWithoutExtension(_currentFile) + ".docx",
        };
        if (save.ShowDialog() != true) return;

        var source = GetSourceText();
        var docDir = DocDir;
        var appDir = AppContext.BaseDirectory;
        ShowUpdateStatus("正在导出 Word…", 0);

        try
        {
            var bytes = await Task.Run(() => WordExporter.Export(source, docDir, appDir));
            await File.WriteAllBytesAsync(save.FileName, bytes);
            ShowUpdateStatus("Word 已导出", 2500);
        }
        catch (Exception ex)
        {
            HideUpdateStatus();
            ShowError("导出 Word 失败", ex);
        }
    }

    private async void OnExportHtml(object sender, RoutedEventArgs e)
    {
        var save = new SaveFileDialog
        {
            Filter = "HTML 网页 (*.html;*.htm)|*.html;*.htm",
            DefaultExt = ".html",
            AddExtension = true,
            FileName = _currentFile == null ? "文档.html" : Path.GetFileNameWithoutExtension(_currentFile) + ".html",
        };
        if (save.ShowDialog() != true) return;

        var source = GetSourceText();
        var docDir = DocDir;
        var appDir = AppContext.BaseDirectory;
        var title = _currentFile == null ? null : Path.GetFileNameWithoutExtension(_currentFile);
        var theme = _theme;
        ShowUpdateStatus("正在导出 HTML…", 0);

        try
        {
            var html = await Task.Run(() => HtmlExporter.Export(source, title, docDir, appDir, theme));
            await File.WriteAllTextAsync(save.FileName, html, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            ShowUpdateStatus("HTML 已导出", 2500);
        }
        catch (Exception ex)
        {
            HideUpdateStatus();
            ShowError("导出 HTML 失败", ex);
        }
    }

}
