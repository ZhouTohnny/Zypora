using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Zypora;

public enum ViewMode { Preview, Raw }

public partial class MainWindow : Window
{
    private static readonly System.Text.RegularExpressions.Regex TaskListRegex =
        new(@"^\s*[-*+]\s+\[[ xX]\]\s+");
    private static readonly System.Text.RegularExpressions.Regex UnorderedRegex =
        new(@"^\s*[-*+]\s+");
    private static readonly System.Text.RegularExpressions.Regex OrderedRegex =
        new(@"^\s*\d+[.)]\s+");
    private static readonly System.Text.RegularExpressions.Regex QuoteRegex =
        new(@"^\s*>\s?");

    private string? _currentFile;
    private string _savedText = "";
    private string _welcomeText = "";
    private bool _dirty;
    private bool _skipClosingPrompt;
    private FileChangeMonitor? _fileMonitor;
    private bool _fileConflict;
    private bool _fileDeleted;
    private readonly DispatcherTimer _renderTimer = new();
    private readonly DispatcherTimer _groupTimer = new();
    private readonly UndoCoordinator _undo = new();
    private bool _suppressChanged;
    private bool _composing;
    private ViewMode _mode = ViewMode.Preview;
    private bool _renderQueued;
    private bool _rendering;
    private double _fitWidth;
    private int _lastLineCount = -1;

    private AppSettings _settings = new();
    private AppTheme _theme = AppTheme.Light;
    private double _fontSize = 16;
    private bool _centeredLayout = true;
    private bool _saveImagesRelativeToDoc = true;
    private bool _showOutline;
    private readonly string _recoverySessionId = Guid.NewGuid().ToString("N").Substring(0, 12);
    private readonly DispatcherTimer _recoveryTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private string? _lastOutlineSignature;

    // ---- 手动检查更新 ----
    private bool _checkingUpdate;
    private readonly DispatcherTimer _statusTimer = new();

    // ---- 阅读模式状态 ----
    private bool _reading;
    private WindowStyle _styleBeforeReading;
    private ResizeMode _resizeBeforeReading;
    private Visibility _findBarBeforeReading = Visibility.Collapsed;
    private readonly DispatcherTimer _scrollBarTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private System.Windows.Controls.Primitives.ScrollBar? _readingScrollBar;

    private readonly List<(int Start, int Length)> _matches = new();
    private int _matchIndex = -1;

    // ---- 预览表格鼠标选中与复制 ----
    private TableCellInfo? _tableDragAnchor;
    private System.Windows.Controls.RichTextBox? _activeCellTextBox;
    private string? _selectedTableText;
    private bool _selectedTableSingleCell;
    private readonly List<System.Windows.Controls.Border> _highlightedCells = new();
    private readonly Action<string> _onTableCopied;

    public MainWindow()
    {
        InitializeComponent();

        _renderTimer.Interval = TimeSpan.FromMilliseconds(350);
        _renderTimer.Tick += (_, _) =>
        {
            _renderTimer.Stop();
            ReRender();
        };

        _groupTimer.Interval = TimeSpan.FromMilliseconds(800);
        _groupTimer.Tick += (_, _) =>
        {
            _groupTimer.Stop();
            _undo.Commit();
        };

        _recoveryTimer.Tick += (_, _) => SaveRecoveryDraftIfDirty();
        _recoveryTimer.Start();

        TextCompositionManager.AddPreviewTextInputStartHandler(Editor, (_, _) => _composing = true);
        TextCompositionManager.AddPreviewTextInputUpdateHandler(Editor, (_, _) => _composing = true);
        TextCompositionManager.AddPreviewTextInputHandler(Editor, (_, _) =>
        {
            _composing = false;
            ScheduleRender();
        });

        DataObject.AddPastingHandler(Editor, OnPasting);
        DataObject.AddCopyingHandler(Editor, OnEditorCopying);
        Editor.PreviewMouseLeftButtonDown += OnEditorPreviewMouseLeftButtonDown;
        Editor.PreviewMouseMove += OnEditorPreviewMouseMove;
        Editor.PreviewMouseLeftButtonUp += OnEditorPreviewMouseLeftButtonUp;
        Editor.PreviewMouseRightButtonDown += OnEditorPreviewMouseRightButtonDown;
        Editor.PreviewMouseRightButtonUp += OnEditorPreviewMouseRightButtonUp;
        Editor.ContextMenuOpening += OnEditorContextMenuOpening;
        _onTableCopied = notice =>
        {
            if (Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(new Action(() => ShowUpdateStatus(notice, 2500)));
        };
        TableClipboard.Copied += _onTableCopied;

        Editor.AllowDrop = true;
        Editor.PreviewDragOver += OnDragOver;
        Editor.PreviewDrop += OnDrop;
        Editor.PreviewMouseWheel += OnEditorPreviewMouseWheel;
        Editor.SizeChanged += (_, _) =>
        {
            if (Math.Abs(Editor.ActualWidth - _fitWidth) < 8) return;
            _fitWidth = Editor.ActualWidth;
            FitContentToWidth();
        };
        Editor.AddHandler(System.Windows.Controls.ScrollViewer.ScrollChangedEvent,
            new System.Windows.Controls.ScrollChangedEventHandler((_, e) =>
            {
                if (Math.Abs(e.ViewportWidthChange) > 4) FitContentToWidth();
                if (_reading && Math.Abs(e.VerticalChange) > 0.01) ShowReadingScrollBarTemporarily();
            }));
        _scrollBarTimer.Tick += (_, _) => HideReadingScrollBar();

        _settings = SettingsStore.Load(SettingsStore.DefaultDir);
        _theme = _settings.ResolveTheme();
        _fontSize = _settings.ResolveFontSize();
        _centeredLayout = _settings.CenteredLayout;
        _saveImagesRelativeToDoc = _settings.SaveImagesRelativeToDoc;
        _showOutline = _settings.ShowOutline;
        if (_showOutline) OutlineBorder.Visibility = Visibility.Visible;

        _mode = ViewMode.Preview;
        SetDocument(BuildForMode(LoadWelcomeText()));
        _savedText = GetSourceText();
        _welcomeText = _savedText;
        RefreshDirty();
        _undo.Reset(_savedText, 0);
        UpdateChrome();

        Activated += (_, _) => _fileMonitor?.Refresh();
        SourceInitialized += (_, _) => ThemeNative.ApplyTitleBarTheme(this, _theme);

        _statusTimer.Tick += (_, _) => HideUpdateStatus();
        VersionInfoItem.Header = "版本 v" + UpdateService.CurrentVersion();

        ApplyTheme();
        UpdateThemeMenu();
        RefreshRecentFilesMenu();
    }

    private string GetSourceText() => EditableRenderer.ReadSource(Editor.Document);

    private static string LoadWelcomeText()
    {
        return "# 欢迎使用 Zypora\n\n这是一个 **Markdown** 所见即所得编辑器。\n\n## 支持的语法\n\n- **加粗** / *斜体* / `行内代码`\n- 标题(1~6 级)\n- 无序 / 有序列表\n- 代码块 / 引用 / 表格\n\n| 功能 | 快捷键 |\n|:--|:--|\n| 查找 | Ctrl+F |\n| 替换 | Ctrl+H |\n| 加粗 | Ctrl+B |\n\n> 直接在这里原地编辑,快捷键同 Typora。\n\n```csharp\nConsole.WriteLine(\"Hello, Markdown!\");\n```\n\n1. 试试 Ctrl+B 加粗\n2. 试试 Ctrl+1 转标题\n3. 点击 **导出 PDF**\n";
    }

    private void SetDocument(FlowDocument doc)
    {
        _renderTimer.Stop();
        _renderQueued = false;
        SetActiveCellTextBox(null);
        ClearTableSelection();
        EndTableDrag();
        _suppressChanged = true;
        Editor.Document = doc;
        _suppressChanged = false;
        _lastLineCount = CountLines(EditableRenderer.ReadSource(doc));
        FitContentToWidth();
        RefreshDirty();
        UpdateStatusBar();
        if (_showOutline) RefreshOutline();
    }

    private static int CountLines(string text)
    {
        if (string.IsNullOrEmpty(text)) return 1;
        int n = 1;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n') n++;
        }
        return n;
    }

    private const double MaxComfortableWidth = 860;

    /// <summary>把正文排版与表格/图片按编辑区宽度适配,兼顾宽屏居中阅读与窄屏自适应。</summary>
    private void FitContentToWidth()
    {
        var doc = Editor.Document;
        if (doc == null) return;

        double viewport = GetViewportWidth();
        if (viewport <= 50) return; // 布局尚未完成,等 SizeChanged 再处理

        double horizontalPad = 40;
        if (_centeredLayout && _mode == ViewMode.Preview && viewport > MaxComfortableWidth + 80)
        {
            horizontalPad = Math.Floor((viewport - MaxComfortableWidth) / 2.0);
        }
        doc.PagePadding = new Thickness(horizontalPad, 28, horizontalPad, 40);

        double available = viewport - horizontalPad * 2;
        if (available < 120) available = 120;
        EditableRenderer.FitContent(doc, available);
    }

    private double GetViewportWidth()
    {
        Editor.ApplyTemplate();
        if (Editor.Template?.FindName("PART_ContentHost", Editor) is System.Windows.Controls.ScrollViewer sv && sv.ViewportWidth > 1)
        {
            return sv.ViewportWidth;
        }
        double width = Editor.ActualWidth - Editor.BorderThickness.Left - Editor.BorderThickness.Right;
        return width > 1 ? width : Math.Max(1, Editor.ActualWidth);
    }

    private bool HasUnsavedChanges()
    {
        var current = GetSourceText();
        if (current == _savedText) return false;
        if (_currentFile == null && current == _welcomeText) return false;
        return true;
    }

    private void RefreshDirty()
    {
        bool dirty = HasUnsavedChanges();
        if (dirty != _dirty)
        {
            _dirty = dirty;
            UpdateChrome();
        }
    }

    private void ScheduleRender(int delayMs = 350)
    {
        _renderTimer.Stop();
        _renderTimer.Interval = TimeSpan.FromMilliseconds(delayMs);
        _renderTimer.Start();
    }

    private void OnTextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (_suppressChanged || _composing) return;
        if (!ReferenceEquals(e.OriginalSource, Editor)) return;
        var source = GetSourceText();
        int caret = DocumentCaret.GetCaretOffset(Editor.Document, Editor.CaretPosition);
        _undo.Change(source, caret);
        _groupTimer.Stop();
        _groupTimer.Start();
        RefreshDirty();
        UpdateStatusBar(source);

        if (_mode == ViewMode.Preview)
        {
            if (TryIncrementalReRender(source, caret))
            {
                _renderTimer.Stop();
                if (_showOutline) RefreshOutline();
                return;
            }

            // 大文档输入且涉及块级结构变化时做轻微防抖,避免每敲一字都全量重建
            if (source.Length >= 3000) ScheduleRender(120);
            else QueueRender();
        }
        else
        {
            ScheduleRender(350);
        }
    }

    /// <summary>尝试仅重渲染当前单个普通段落;返回 true 表示已完成增量更新。</summary>
    private bool TryIncrementalReRender(string source, int caret)
    {
        if (_rendering || FindBar.Visibility == Visibility.Visible) return false;
        if (!Editor.Selection.IsEmpty) return false;

        int lineCount = CountLines(source);
        if (_lastLineCount <= 0 || lineCount != _lastLineCount)
        {
            _lastLineCount = lineCount;
            return false;
        }

        var paragraph = Editor.CaretPosition?.Paragraph;
        if (paragraph == null || !Editor.Document.Blocks.Contains(paragraph)) return false;

        var rawLines = source.Split('\n');
        int lineIndex = LineEditor.FindLine(rawLines, Math.Clamp(caret, 0, source.Length), out _);
        if (lineIndex < 0 || lineIndex >= rawLines.Length) return false;

        // 判断该行是否在围栏代码块内
        var raw = rawLines[lineIndex];
        var lineText = raw.EndsWith('\r') ? raw.Substring(0, raw.Length - 1) : raw;
        bool inFence = LineEditor.IsInsideFence(source, Math.Clamp(caret, 0, source.Length));

        // 只有在顶级 Blocks 数量与行数一致时,才能安全地 1:1 映射当前段落
        if (Editor.Document.Blocks.Count != rawLines.Length) return false;

        _rendering = true;
        _suppressChanged = true;
        try
        {
            bool updated = EditableRenderer.TryUpdateParagraphInPlace(
                Editor.Document,
                paragraph,
                lineText,
                lineIndex,
                DocDir,
                AppContext.BaseDirectory,
                RenderTheme.Of(_theme),
                _fontSize,
                isInsideSpecialBlock: inFence);
            if (!updated) return false;

            Editor.CaretPosition = DocumentCaret.GetPointerAtCharOffset(
                Editor.Document, Math.Clamp(caret, 0, source.Length));
            return true;
        }
        finally
        {
            _suppressChanged = false;
            _rendering = false;
        }
    }

    private void QueueRender()
    {
        if (_renderQueued || _rendering) return;
        _renderQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            if (!_renderQueued) return;
            _renderQueued = false;
            ReRender();
        }));
    }

    private FlowDocument BuildForMode(string source)
    {
        var theme = RenderTheme.Of(_theme);
        return _mode switch
        {
            ViewMode.Raw => EditableRenderer.BuildRaw(source, theme, _fontSize),
            _ => EditableRenderer.BuildPreview(source, DocDir, AppContext.BaseDirectory, theme, _fontSize),
        };
    }

    private string? DocDir => _currentFile == null ? null : Path.GetDirectoryName(_currentFile);

    private static string AssetsDir => Path.Combine(AppContext.BaseDirectory, "assets");

    private void ReRender()
    {
        if (_rendering) return;
        _rendering = true;
        try
        {
            _renderTimer.Stop();
            var source = GetSourceText();
            int selStart = DocumentCaret.GetCaretOffset(Editor.Document, Editor.Selection.Start);
            int selEnd = DocumentCaret.GetCaretOffset(Editor.Document, Editor.Selection.End);
            int caret = DocumentCaret.GetCaretOffset(Editor.Document, Editor.CaretPosition);
            SetDocument(BuildForMode(source));
            if (selStart != selEnd)
            {
                var p1 = DocumentCaret.GetPointerAtCharOffset(Editor.Document, Math.Clamp(selStart, 0, source.Length));
                var p2 = DocumentCaret.GetPointerAtCharOffset(Editor.Document, Math.Clamp(selEnd, 0, source.Length));
                Editor.Selection.Select(p1, p2);
            }
            else
            {
                Editor.CaretPosition = DocumentCaret.GetPointerAtCharOffset(Editor.Document, Math.Clamp(caret, 0, source.Length));
            }
            _undo.Change(GetSourceText(), caret);
            _groupTimer.Stop();
            _groupTimer.Start();
            if (FindBar.Visibility == Visibility.Visible)
            {
                RecomputeMatches();
                PaintHighlights();
                UpdateMatchLabel();
            }
        }
        finally
        {
            _rendering = false;
        }
    }

    private void ApplyLineEdit(string newText, int newCaret)
    {
        SetDocument(BuildForMode(newText));
        Editor.CaretPosition = DocumentCaret.GetPointerAtCharOffset(Editor.Document, newCaret);
        _undo.Command(GetSourceText(), newCaret);
        Editor.Focus();
    }

    private void Restore((string Text, int Caret) state)
    {
        _renderTimer.Stop();
        _groupTimer.Stop();
        SetDocument(BuildForMode(state.Text));
        int caret = Math.Clamp(state.Caret, 0, state.Text.Length);
        Editor.CaretPosition = DocumentCaret.GetPointerAtCharOffset(Editor.Document, caret);
        Editor.Focus();
    }

    private void OnUndo(object sender, RoutedEventArgs e)
    {
        _groupTimer.Stop();
        var caret = DocumentCaret.GetCaretOffset(Editor.Document, Editor.CaretPosition);
        var state = _undo.Undo(GetSourceText(), caret);
        if (state != null) Restore(state.Value);
    }

    private void OnRedo(object sender, RoutedEventArgs e)
    {
        _groupTimer.Stop();
        var state = _undo.Redo();
        if (state != null) Restore(state.Value);
    }

    private void OnTogglePreview(object sender, RoutedEventArgs e) => CycleMode();

    private void CycleMode() => SetMode(_mode == ViewMode.Preview ? ViewMode.Raw : ViewMode.Preview);

    private void SetMode(ViewMode mode)
    {
        if (_mode == mode) return;

        _renderTimer.Stop();
        var source = GetSourceText();
        int caret = DocumentCaret.GetCaretOffset(Editor.Document, Editor.CaretPosition);
        _mode = mode;
        SetDocument(BuildForMode(source));
        Editor.CaretPosition = DocumentCaret.GetPointerAtCharOffset(Editor.Document, caret);
        UpdateChrome();
        Editor.Focus();
    }

    private void UpdateChrome()
    {
        UpdateModeMenu();
        ThemeLabelText.Text = AppThemeCodes.Label(_theme) + " ▾";

        if (_currentFile == null)
        {
            Title = _dirty ? "● 未命名 - Zypora" : "Zypora";
        }
        else
        {
            var name = Path.GetFileName(_currentFile);
            Title = _dirty ? $"● {name} - Zypora" : $"{name} - Zypora";
        }

        ReloadFileItem.IsEnabled = _currentFile != null;
        UpdateStatusBar();
    }

    private void UpdateStatusBar(string? source = null)
    {
        if (StatusFileText == null) return;
        var text = source ?? GetSourceText();
        var fileName = _currentFile == null ? "未命名" : Path.GetFileName(_currentFile);
        StatusFileText.Text = _dirty ? "● " + fileName : fileName;

        int chars = 0;
        int words = 0;
        int lines = 1;
        bool inWord = false;
        foreach (var ch in text)
        {
            if (ch == '\n') { lines++; inWord = false; continue; }
            if (ch == '\r') continue;
            if (!char.IsWhiteSpace(ch)) chars++;

            if (ch >= 0x4E00 && ch <= 0x9FFF)
            {
                words++;
                inWord = false;
            }
            else if (char.IsLetterOrDigit(ch))
            {
                if (!inWord) { words++; inWord = true; }
            }
            else
            {
                inWord = false;
            }
        }
        StatusStatsText.Text = $"{words} 词 · {chars} 字 · {lines} 行";
        StatusLayoutButton.Content = _centeredLayout ? "居中" : "满宽";
        StatusZoomButton.Content = $"{(int)Math.Round(_fontSize / 16.0 * 100)}%";
    }

    // ---- 分段视图切换(预览 / 原生 / 阅读) ----

    private void OnModePreviewTab(object sender, RoutedEventArgs e) => SetMode(ViewMode.Preview);

    private void OnModeRawTab(object sender, RoutedEventArgs e) => SetMode(ViewMode.Raw);

    private void OnModeReadTab(object sender, RoutedEventArgs e) => EnterReadingMode();

    private void UpdateModeMenu()
    {
        if (ModePreviewTab == null) return;
        ModePreviewTab.IsChecked = !_reading && _mode == ViewMode.Preview;
        ModeRawTab.IsChecked = !_reading && _mode == ViewMode.Raw;
        ModeReadTab.IsChecked = _reading;
    }

    private static void MarkMenuItem(System.Windows.Controls.MenuItem item, bool current, string label)
    {
        item.Header = (current ? "✓ " : "    ") + label;
        item.FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal;
    }

    private void ToggleInline(string marker, bool requireSelection = false)
    {
        var source = GetSourceText();
        int start = DocumentCaret.GetCaretOffset(Editor.Document, Editor.Selection.Start);
        int end = DocumentCaret.GetCaretOffset(Editor.Document, Editor.Selection.End);
        if (start > end) (start, end) = (end, start);

        if (start == end)
        {
            if (requireSelection) return; // 加粗/斜体:未选中内容时不生效

            var (itext, icaret) = InlineEditor.ToggleAtCaret(source, start, marker);
            SetDocument(BuildForMode(itext));
            Editor.CaretPosition = DocumentCaret.GetPointerAtCharOffset(Editor.Document, Math.Clamp(icaret, 0, itext.Length));
            _undo.Command(GetSourceText(), icaret);
            Editor.Focus();
            return;
        }

        if (marker == "`" && source.Substring(start, end - start).Contains('\n'))
        {
            var (ftext, fs, fe) = InlineEditor.WrapFence(source, start, end);
            SetDocument(BuildForMode(ftext));
            var fp1 = DocumentCaret.GetPointerAtCharOffset(Editor.Document, Math.Clamp(fs, 0, ftext.Length));
            var fp2 = DocumentCaret.GetPointerAtCharOffset(Editor.Document, Math.Clamp(fe, 0, ftext.Length));
            Editor.Selection.Select(fp1, fp2);
            _undo.Command(GetSourceText(), fe);
            Editor.Focus();
            return;
        }

        var (text, selStart, selEnd) = InlineEditor.Toggle(source, start, end, marker);

        SetDocument(BuildForMode(text));
        var sPtr = DocumentCaret.GetPointerAtCharOffset(Editor.Document, Math.Clamp(selStart, 0, text.Length));
        var ePtr = DocumentCaret.GetPointerAtCharOffset(Editor.Document, Math.Clamp(selEnd, 0, text.Length));
        Editor.Selection.Select(sPtr, ePtr);
        _undo.Command(GetSourceText(), selEnd);
        Editor.Focus();
    }

    private (string Source, int Caret) CurrentState()
    {
        return (GetSourceText(), DocumentCaret.GetCaretOffset(Editor.Document, Editor.CaretPosition));
    }

    private void ToggleLinePrefix(string mark, System.Text.RegularExpressions.Regex regex)
    {
        var source = GetSourceText();
        int start = DocumentCaret.GetCaretOffset(Editor.Document, Editor.Selection.Start);
        int end = DocumentCaret.GetCaretOffset(Editor.Document, Editor.Selection.End);
        if (start > end) (start, end) = (end, start);

        var (text, selStart, selEnd) = LineEditor.TogglePrefixRange(source, start, end, mark, regex, regex);

        SetDocument(BuildForMode(text));
        var sPtr = DocumentCaret.GetPointerAtCharOffset(Editor.Document, Math.Clamp(selStart, 0, text.Length));
        var ePtr = DocumentCaret.GetPointerAtCharOffset(Editor.Document, Math.Clamp(selEnd, 0, text.Length));
        Editor.Selection.Select(sPtr, ePtr);
        _undo.Command(GetSourceText(), selEnd);
        Editor.Focus();
    }

    private void ToggleHeading(int level)
    {
        var (source, caret) = CurrentState();
        var (text, newCaret) = LineEditor.ToggleHeading(source, caret, level);
        ApplyLineEdit(text, newCaret);
    }

    private bool TryContinueList()
    {
        var source = GetSourceText();
        int caret = DocumentCaret.GetCaretOffset(Editor.Document, Editor.CaretPosition);
        var (handled, text, newCaret) = LineEditor.HandleListEnter(source, caret);
        if (!handled) return false;

        SetDocument(BuildForMode(text));
        Editor.CaretPosition = DocumentCaret.GetPointerAtCharOffset(Editor.Document, Math.Clamp(newCaret, 0, text.Length));
        _undo.Command(GetSourceText(), newCaret);
        Editor.Focus();
        return true;
    }

    // ---- Toolbar / shortcut handlers ----

    private void OnBold(object sender, RoutedEventArgs e) => ToggleInline("**", requireSelection: true);

    private void OnItalic(object sender, RoutedEventArgs e) => ToggleInline("*", requireSelection: true);

    private void OnStrikethrough(object sender, RoutedEventArgs e) => ToggleInline("~~", requireSelection: true);

    private void OnCode(object sender, RoutedEventArgs e) => ToggleInline("`");

    private void OnInsertLink(object sender, RoutedEventArgs e)
    {
        var source = GetSourceText();
        int start = DocumentCaret.GetCaretOffset(Editor.Document, Editor.Selection.Start);
        int end = DocumentCaret.GetCaretOffset(Editor.Document, Editor.Selection.End);
        var (text, selStart, selEnd) = InlineEditor.InsertLink(source, start, end);

        SetDocument(BuildForMode(text));
        var p1 = DocumentCaret.GetPointerAtCharOffset(Editor.Document, Math.Clamp(selStart, 0, text.Length));
        var p2 = DocumentCaret.GetPointerAtCharOffset(Editor.Document, Math.Clamp(selEnd, 0, text.Length));
        Editor.Selection.Select(p1, p2);
        _undo.Command(GetSourceText(), selEnd);
        Editor.Focus();
    }

    private void OnToggleOutline(object sender, RoutedEventArgs e)
    {
        _showOutline = !_showOutline;
        OutlineBorder.Visibility = _showOutline && !_reading ? Visibility.Visible : Visibility.Collapsed;
        if (_showOutline) RefreshOutline(force: true);
        FitContentToWidth();

        var s = SettingsStore.Load(SettingsStore.DefaultDir);
        s.ShowOutline = _showOutline;
        SettingsStore.Save(SettingsStore.DefaultDir, s);
        _settings = s;
    }

    private void RefreshOutline(bool force = false)
    {
        if (OutlinePanel == null) return;
        var source = GetSourceText();
        var items = OutlineParser.Parse(source, maxLevel: 3);

        var sig = string.Join("|", items.Select(i => $"{i.Level}:{i.LineIndex}:{i.Title}"));
        if (!force && sig == _lastOutlineSignature) return;
        _lastOutlineSignature = sig;

        OutlinePanel.Children.Clear();
        if (items.Count == 0)
        {
            OutlinePanel.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = "暂无标题",
                FontSize = 12,
                Foreground = Resources["Br.Muted"] as Brush ?? Brushes.Gray,
                Margin = new Thickness(10, 8, 10, 8),
            });
            return;
        }

        foreach (var item in items)
        {
            int targetOffset = item.CharOffset;
            var btn = new System.Windows.Controls.Button
            {
                Content = item.Title,
                ToolTip = item.Title,
                Style = (Style)FindResource("ToolbarButton"),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(8 + (item.Level - 1) * 14, 5, 8, 5),
                FontSize = item.Level == 1 ? 13 : (item.Level == 2 ? 12.5 : 12),
                FontWeight = item.Level == 1 ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = Resources[item.Level == 1 ? "Br.Fg" : "Br.Muted"] as Brush ?? Brushes.Gray,
                Margin = new Thickness(0, 1, 0, 1),
            };
            btn.Click += (_, _) =>
            {
                var doc = Editor.Document;
                var len = GetSourceText().Length;
                var ptr = DocumentCaret.GetPointerAtCharOffset(doc, Math.Clamp(targetOffset, 0, len));
                Editor.CaretPosition = ptr;
                if (ptr.Parent is FrameworkContentElement fce) fce.BringIntoView();
                Editor.Focus();
            };
            OutlinePanel.Children.Add(btn);
        }
    }

    private void SaveRecoveryDraftIfDirty()
    {
        if (!HasUnsavedChanges())
        {
            RecoveryStore.DeleteDraft(RecoveryStore.DefaultDir, _recoverySessionId);
            return;
        }
        RecoveryStore.SaveDraft(RecoveryStore.DefaultDir, _recoverySessionId, _currentFile, GetSourceText());
    }

    internal void OfferRecoveryIfAvailable()
    {
        var drafts = RecoveryStore.ListDrafts(RecoveryStore.DefaultDir);
        if (drafts.Count == 0) return;

        var latest = drafts[0];
        var label = string.IsNullOrWhiteSpace(latest.FilePath) ? "未命名草稿" : Path.GetFileName(latest.FilePath);
        var time = latest.SavedAtUtc.ToLocalTime().ToString("MM-dd HH:mm");
        var answer = ConfirmWindow.Ask(this, _theme, "发现未保存的草稿",
            $"检测到上次意外退出前保存的「{label}」（{time}），是否恢复？", "恢复", "丢弃", "取消");

        if (answer == ConfirmResult.Primary)
        {
            _currentFile = latest.FilePath;
            SetDocument(BuildForMode(latest.Content));
            _undo.Reset(latest.Content, 0);
            RefreshDirty();
            UpdateChrome();
            ShowUpdateStatus("已恢复未保存草稿", 3000);
        }
        else if (answer == ConfirmResult.Secondary)
        {
            RecoveryStore.DeleteDraft(RecoveryStore.DefaultDir, latest.SessionId);
        }
    }

    private void OnCodeBlock(object sender, RoutedEventArgs e)
    {
        var source = GetSourceText();
        int start = DocumentCaret.GetCaretOffset(Editor.Document, Editor.Selection.Start);
        int end = DocumentCaret.GetCaretOffset(Editor.Document, Editor.Selection.End);

        var (text, selStart, selEnd) = InlineEditor.ToggleCodeBlock(source, start, end);

        SetDocument(BuildForMode(text));
        var sPtr = DocumentCaret.GetPointerAtCharOffset(Editor.Document, Math.Clamp(selStart, 0, text.Length));
        var ePtr = DocumentCaret.GetPointerAtCharOffset(Editor.Document, Math.Clamp(selEnd, 0, text.Length));
        Editor.Selection.Select(sPtr, ePtr);
        _undo.Command(GetSourceText(), selEnd);
        Editor.Focus();
    }

    private void OnList(object sender, RoutedEventArgs e) => ToggleLinePrefix("- ", UnorderedRegex);

    private void OnOrderedList(object sender, RoutedEventArgs e) => ToggleLinePrefix("1. ", OrderedRegex);

    private void OnTaskList(object sender, RoutedEventArgs e) => ToggleLinePrefix("- [ ] ", TaskListRegex);

    private void OnInsertTable(object sender, RoutedEventArgs e) => InsertTable();

    private void InsertTable()
    {
        var source = GetSourceText();
        int caret = DocumentCaret.GetCaretOffset(Editor.Document, Editor.CaretPosition);
        var (text, selStart, selEnd) = TableParser.InsertTemplate(source, caret);

        SetDocument(BuildForMode(text));
        var p1 = DocumentCaret.GetPointerAtCharOffset(Editor.Document, Math.Clamp(selStart, 0, text.Length));
        var p2 = DocumentCaret.GetPointerAtCharOffset(Editor.Document, Math.Clamp(selEnd, 0, text.Length));
        Editor.Selection.Select(p1, p2);
        _undo.Command(GetSourceText(), selEnd);
        Editor.Focus();
    }

    private void OnQuote(object sender, RoutedEventArgs e) => ToggleLinePrefix("> ", QuoteRegex);

    private void OnHeading1(object sender, RoutedEventArgs e) => ToggleHeading(1);

    private void OnHeading2(object sender, RoutedEventArgs e) => ToggleHeading(2);

    private void OnHeading3(object sender, RoutedEventArgs e) => ToggleHeading(3);

    private void ChangeFontSize(double nextSize)
    {
        double clamped = Math.Clamp(Math.Round(nextSize), 12, 30);
        if (Math.Abs(clamped - _fontSize) < 0.01) return;

        _fontSize = clamped;
        double scroll = GetVerticalScrollOffset();
        var source = GetSourceText();
        int caret = DocumentCaret.GetCaretOffset(Editor.Document, Editor.CaretPosition);
        SetDocument(BuildForMode(source));
        Editor.CaretPosition = DocumentCaret.GetPointerAtCharOffset(Editor.Document, Math.Clamp(caret, 0, source.Length));
        SetVerticalScrollOffset(scroll);
        UpdateStatusBar(source);

        var s = SettingsStore.Load(SettingsStore.DefaultDir);
        s.FontSize = _fontSize;
        SettingsStore.Save(SettingsStore.DefaultDir, s);
        _settings = s;
    }

    private void OnResetZoom(object sender, RoutedEventArgs e) => ChangeFontSize(16);

    private void OnEditorPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return;
        ChangeFontSize(_fontSize + (e.Delta > 0 ? 1 : -1));
        e.Handled = true;
    }

    private void OnToggleCenteredLayout(object sender, RoutedEventArgs e)
    {
        _centeredLayout = !_centeredLayout;
        FitContentToWidth();
        UpdateStatusBar();

        var s = SettingsStore.Load(SettingsStore.DefaultDir);
        s.CenteredLayout = _centeredLayout;
        SettingsStore.Save(SettingsStore.DefaultDir, s);
        _settings = s;
    }

    private void OnToggleRelativeImage(object sender, RoutedEventArgs e)
    {
        _saveImagesRelativeToDoc = RelativeImageItem.IsChecked;
        var s = SettingsStore.Load(SettingsStore.DefaultDir);
        s.SaveImagesRelativeToDoc = _saveImagesRelativeToDoc;
        SettingsStore.Save(SettingsStore.DefaultDir, s);
        _settings = s;
        ShowUpdateStatus(_saveImagesRelativeToDoc ? "图片将优先存至文档目录 assets/" : "图片将存至程序安装目录 assets/", 3000);
    }

    private void OnToggleTopmost(object sender, RoutedEventArgs e)
        => Topmost = TopmostButton.IsChecked == true;

    private void OnFileMenu(object sender, RoutedEventArgs e)
    {
        var cm = FileMenuButton.ContextMenu;
        if (cm == null) return;
        cm.PlacementTarget = FileMenuButton;
        cm.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        cm.IsOpen = true;
    }

    private void OnFormatMenu(object sender, RoutedEventArgs e)
    {
        var cm = FormatMenuButton.ContextMenu;
        if (cm == null) return;
        cm.PlacementTarget = FormatMenuButton;
        cm.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        cm.IsOpen = true;
    }

    private void OnThemeMenu(object sender, RoutedEventArgs e)
    {
        var cm = ThemeMenuButton.ContextMenu;
        if (cm == null) return;
        cm.PlacementTarget = ThemeMenuButton;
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

    private void OnSelectTheme(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.MenuItem item || item.Tag is not string code) return;

        var theme = AppThemeCodes.Parse(code);
        if (theme == _theme)
        {
            UpdateThemeMenu();
            return;
        }

        _theme = theme;
        ApplyTheme();
        UpdateThemeMenu();

        var s = SettingsStore.Load(SettingsStore.DefaultDir);
        s.Theme = AppThemeCodes.ToCode(_theme);
        s.DarkMode = _theme == AppTheme.Dark;
        SettingsStore.Save(SettingsStore.DefaultDir, s);
        _settings = s;
    }

    private void UpdateThemeMenu()
    {
        MarkMenuItem(ThemeLightItem, _theme == AppTheme.Light, AppThemeCodes.Label(AppTheme.Light));
        MarkMenuItem(ThemeDarkItem, _theme == AppTheme.Dark, AppThemeCodes.Label(AppTheme.Dark));
        MarkMenuItem(ThemeEyeItem, _theme == AppTheme.Eye, AppThemeCodes.Label(AppTheme.Eye));
        ThemeLabelText.Text = AppThemeCodes.Label(_theme) + " ▾";
    }

    private void ApplyTheme()
    {
        var c = ChromeTheme.Of(_theme);
        var res = Resources;
        res["Br.WindowBg"] = new SolidColorBrush(c.WindowBg);
        res["Br.PanelBg"] = new SolidColorBrush(c.PanelBg);
        res["Br.FindBg"] = new SolidColorBrush(c.FindBg);
        res["Br.PanelBorder"] = new SolidColorBrush(c.PanelBorder);
        res["Br.Fg"] = new SolidColorBrush(c.Fg);
        res["Br.Muted"] = new SolidColorBrush(c.Muted);
        res["Br.Hover"] = new SolidColorBrush(c.Hover);
        res["Br.Checked"] = new SolidColorBrush(c.Checked);
        res["Br.CheckedFg"] = new SolidColorBrush(c.CheckedFg);
        res["Br.MenuBg"] = new SolidColorBrush(c.MenuBg);
        res["Br.MenuFg"] = new SolidColorBrush(c.MenuFg);
        res["Br.MenuHover"] = new SolidColorBrush(c.MenuHover);
        res["Br.MenuBorder"] = new SolidColorBrush(c.MenuBorder);

        Editor.Background = new SolidColorBrush(c.EditorBg);
        Editor.CaretBrush = new SolidColorBrush(c.Caret);
        ThemeNative.ApplyTitleBarTheme(this, _theme);
        if (_reading)
        {
            ThemeNative.ApplyReadingRoundedCorners(this, _theme);
        }

        // 用新主题重建文档
        var source = GetSourceText();
        int caret = DocumentCaret.GetCaretOffset(Editor.Document, Editor.CaretPosition);
        SetDocument(BuildForMode(source));
        Editor.CaretPosition = DocumentCaret.GetPointerAtCharOffset(Editor.Document, Math.Clamp(caret, 0, source.Length));
        if (FindBar.Visibility == Visibility.Visible)
        {
            PaintHighlights();
        }
    }

    // ---- keyboard shortcuts (Typora style) ----

    /// <summary>焦点在表格单元格文字里时需要屏蔽的“改正文”快捷键。</summary>
    internal static bool IsEditingShortcut(Key key, bool ctrl, bool shift)
    {
        if (!ctrl) return false;
        if (shift && key is Key.K or Key.T or Key.D7 or Key.O or Key.Z or Key.X or Key.L) return true;
        return key is Key.B or Key.I or Key.K or Key.L or Key.Z or Key.Y or Key.D1 or Key.D2 or Key.D3 or Key.D4 or Key.D5 or Key.D6;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        bool shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);

        // 字号缩放(阅读/预览/原生均可用)
        if (ctrl && e.Key is Key.OemPlus or Key.Add) { ChangeFontSize(_fontSize + 1); e.Handled = true; return; }
        if (ctrl && e.Key is Key.OemMinus or Key.Subtract) { ChangeFontSize(_fontSize - 1); e.Handled = true; return; }
        if (ctrl && e.Key is Key.D0 or Key.NumPad0) { ChangeFontSize(16); e.Handled = true; return; }

        // 预览/阅读模式下已点击选中表格单元格时,Ctrl+C 直接复制单元格/选中区域
        if (ctrl && !shift && (e.Key == Key.C || e.Key == Key.Insert) && TryCopySelectedTableCells())
        {
            e.Handled = true;
            return;
        }

        // 阅读模式:仅允许退出与复制/全选,屏蔽编辑类快捷键
        if (_reading)
        {
            if (e.Key == Key.Escape)
            {
                ExitReadingMode();
                e.Handled = true;
                return;
            }
            if (ctrl && e.Key is not (Key.C or Key.A or Key.Insert))
            {
                e.Handled = true;
                return;
            }
            base.OnPreviewKeyDown(e);
            return;
        }

        // 焦点在表格单元格文字里:屏蔽格式/编辑快捷键(避免改到正文),文件与查找快捷键照常生效
        bool inCellText = Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase focusedCell
            && IsTableCellText(focusedCell);
        bool blockEditingShortcut = inCellText && IsEditingShortcut(e.Key, ctrl, shift);

        if (inCellText && e.Key == Key.Escape)
        {
            Editor.Focus();
            e.Handled = true;
            return;
        }

        // 空格/回车作为输入组边界:先收尾当前输入组
        if (!ctrl && !shift && (e.Key == Key.Space || e.Key == Key.Enter || e.Key == Key.Return))
        {
            _undo.Commit();
        }

        if (e.Key == Key.Escape && FindBar.Visibility == Visibility.Visible)
        {
            CloseFind();
            e.Handled = true;
            return;
        }

        if (ctrl && e.Key == Key.F) { ShowFind(false); e.Handled = true; return; }
        if (ctrl && e.Key == Key.H) { ShowFind(true); e.Handled = true; return; }
        if (ctrl && shift && e.Key == Key.M) { OnToggleOutline(this, new RoutedEventArgs()); e.Handled = true; return; }

        if (e.Key == Key.Tab && !ctrl && !inCellText && _mode != ViewMode.Raw)
        {
            var source = GetSourceText();
            int start = DocumentCaret.GetCaretOffset(Editor.Document, Editor.Selection.Start);
            int end = DocumentCaret.GetCaretOffset(Editor.Document, Editor.Selection.End);
            var (handled, text, selStart, selEnd) = LineEditor.IndentListRange(source, start, end, outdent: shift);
            if (handled)
            {
                SetDocument(BuildForMode(text));
                var p1 = DocumentCaret.GetPointerAtCharOffset(Editor.Document, Math.Clamp(selStart, 0, text.Length));
                var p2 = DocumentCaret.GetPointerAtCharOffset(Editor.Document, Math.Clamp(selEnd, 0, text.Length));
                Editor.Selection.Select(p1, p2);
                _undo.Command(GetSourceText(), selEnd);
                Editor.Focus();
                e.Handled = true;
                return;
            }
        }

        if ((e.Key == Key.Enter || e.Key == Key.Return) && !ctrl && !shift && !_composing && !inCellText && _mode != ViewMode.Raw && Editor.Selection.IsEmpty)
        {
            if (TryContinueList()) { e.Handled = true; return; }
        }

        if (ctrl && e.Key == Key.B && !blockEditingShortcut) { OnBold(this, new RoutedEventArgs()); e.Handled = true; }
        else if (ctrl && e.Key == Key.I && !blockEditingShortcut) { OnItalic(this, new RoutedEventArgs()); e.Handled = true; }
        else if (ctrl && shift && e.Key == Key.X && !blockEditingShortcut) { OnStrikethrough(this, new RoutedEventArgs()); e.Handled = true; }
        else if (ctrl && shift && e.Key == Key.L && !blockEditingShortcut) { OnTaskList(this, new RoutedEventArgs()); e.Handled = true; }
        else if (ctrl && e.Key == Key.L && !blockEditingShortcut) { OnInsertLink(this, new RoutedEventArgs()); e.Handled = true; }
        else if (ctrl && shift && e.Key == Key.K && !blockEditingShortcut) { OnCodeBlock(this, new RoutedEventArgs()); e.Handled = true; }
        else if (ctrl && shift && e.Key == Key.T && !blockEditingShortcut) { OnInsertTable(this, new RoutedEventArgs()); e.Handled = true; }
        else if (ctrl && e.Key == Key.K && !blockEditingShortcut) { OnCode(this, new RoutedEventArgs()); e.Handled = true; }
        else if (ctrl && (e.Key == Key.OemQuestion || e.Key == Key.Oem2)) { OnTogglePreview(this, new RoutedEventArgs()); e.Handled = true; }
        else if (ctrl && e.Key == Key.Z && !shift && !blockEditingShortcut) { OnUndo(this, new RoutedEventArgs()); e.Handled = true; }
        else if (ctrl && e.Key == Key.Y && !blockEditingShortcut) { OnRedo(this, new RoutedEventArgs()); e.Handled = true; }
        else if (ctrl && shift && e.Key == Key.Z && !blockEditingShortcut) { OnRedo(this, new RoutedEventArgs()); e.Handled = true; }
        else if (ctrl && shift && e.Key == Key.D7 && !blockEditingShortcut) { OnList(this, new RoutedEventArgs()); e.Handled = true; }
        else if (ctrl && shift && e.Key == Key.O && !blockEditingShortcut) { OnQuote(this, new RoutedEventArgs()); e.Handled = true; }
        else if (ctrl && e.Key == Key.D1 && !blockEditingShortcut) { OnHeading1(this, new RoutedEventArgs()); e.Handled = true; }
        else if (ctrl && e.Key == Key.D2 && !blockEditingShortcut) { OnHeading2(this, new RoutedEventArgs()); e.Handled = true; }
        else if (ctrl && e.Key == Key.D3 && !blockEditingShortcut) { ToggleHeading(3); e.Handled = true; }
        else if (ctrl && e.Key == Key.D4 && !blockEditingShortcut) { ToggleHeading(4); e.Handled = true; }
        else if (ctrl && e.Key == Key.D5 && !blockEditingShortcut) { ToggleHeading(5); e.Handled = true; }
        else if (ctrl && e.Key == Key.D6 && !blockEditingShortcut) { ToggleHeading(6); e.Handled = true; }
        else if (ctrl && shift && e.Key == Key.S) { OnSaveAs(this, new RoutedEventArgs()); e.Handled = true; }
        else if (ctrl && e.Key == Key.S) { OnSave(this, new RoutedEventArgs()); e.Handled = true; }
        else if (ctrl && shift && e.Key == Key.N) { OnClear(this, new RoutedEventArgs()); e.Handled = true; }
        else if (ctrl && e.Key == Key.N) { OnNewWindow(this, new RoutedEventArgs()); e.Handled = true; }
        else if (ctrl && e.Key == Key.O) { OnOpen(this, new RoutedEventArgs()); e.Handled = true; }

        base.OnPreviewKeyDown(e);
    }
}
