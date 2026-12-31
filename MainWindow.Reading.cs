using System.Windows;
using System.Windows.Threading;

namespace Zypora;

public partial class MainWindow
{
    // ---- 阅读模式(沉浸式) ----

    private void OnEnterReading(object sender, RoutedEventArgs e) => EnterReadingMode();

    private void OnExitReading(object sender, RoutedEventArgs e) => ExitReadingMode();

    private void EnterReadingMode()
    {
        if (_reading) return;
        _reading = true;

        _styleBeforeReading = WindowStyle;
        _resizeBeforeReading = ResizeMode;
        _findBarBeforeReading = FindBar.Visibility;

        double vScroll = GetVerticalScrollOffset();
        int caret = DocumentCaret.GetCaretOffset(Editor.Document, Editor.CaretPosition);

        // 强制切到预览并重建文档(同时清除可能残留的查找高亮)
        if (_mode != ViewMode.Preview || _findBarBeforeReading == Visibility.Visible)
        {
            _mode = ViewMode.Preview;
            UpdateModeMenu();
            var source = GetSourceText();
            SetDocument(BuildForMode(source));
            Editor.CaretPosition = DocumentCaret.GetPointerAtCharOffset(Editor.Document, Math.Clamp(caret, 0, source.Length));
        }

        Editor.IsReadOnly = true;
        FindBar.Visibility = Visibility.Collapsed;
        ToolbarBorder.Visibility = Visibility.Collapsed;
        StatusBarBorder.Visibility = Visibility.Collapsed;
        OutlineBorder.Visibility = Visibility.Collapsed;
        ExitReadingButton.Visibility = Visibility.Visible;
        InitReadingScrollBar();

        // 无边框 + 顶部按住可拖动 + 边缘可拖动调整大小 + 圆角(Windows 11 优先 DWM 原生抗锯齿圆角与柔和阴影)
        ResizeMode = ResizeMode.CanResize;
        bool nativeRounded = ThemeNative.ApplyReadingRoundedCorners(this, _theme);
        System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome
        {
            CaptionHeight = 36,
            ResizeBorderThickness = new Thickness(6),
            GlassFrameThickness = nativeRounded ? new Thickness(1) : new Thickness(0),
            CornerRadius = nativeRounded ? new CornerRadius(0) : new CornerRadius(12),
            UseAeroCaptionButtons = false,
        });
        WindowStyle = WindowStyle.None;
        if (nativeRounded)
        {
            // 修改 WindowStyle 会触发 Windows 重新评估窗口框架属性,此处补一次圆角设置
            ThemeNative.ApplyReadingRoundedCorners(this, _theme);
        }
        SetVerticalScrollOffset(vScroll);
        Editor.Focus();
    }

    private void ExitReadingMode()
    {
        if (!_reading) return;
        _reading = false;

        double vScroll = GetVerticalScrollOffset();
        int caret = DocumentCaret.GetCaretOffset(Editor.Document, Editor.CaretPosition);

        ExitReadingButton.Visibility = Visibility.Collapsed;
        ResetReadingScrollBar();
        ToolbarBorder.Visibility = Visibility.Visible;
        StatusBarBorder.Visibility = Visibility.Visible;
        OutlineBorder.Visibility = _showOutline ? Visibility.Visible : Visibility.Collapsed;
        FindBar.Visibility = _findBarBeforeReading;

        // 顺序很关键:必须先恢复 WindowStyle/ResizeMode,再清除 WindowChrome。
        // 反过来的话,WPF 会在窗口还是 None 样式时清理圆角区域,之后恢复样式又把
        // DWM 外框状态搞脏 —— 表现为退出阅读模式后标题栏退化成"经典"灰蓝外框。
        WindowStyle = _styleBeforeReading;
        ResizeMode = _resizeBeforeReading;
        System.Windows.Shell.WindowChrome.SetWindowChrome(this, null);
        ThemeNative.ResetWindowFrame(this, _theme);

        Editor.IsReadOnly = false;
        _mode = ViewMode.Preview;
        UpdateModeMenu();
        var source = GetSourceText();
        SetDocument(BuildForMode(source));
        Editor.CaretPosition = DocumentCaret.GetPointerAtCharOffset(Editor.Document, Math.Clamp(caret, 0, source.Length));
        if (FindBar.Visibility == Visibility.Visible)
        {
            RecomputeMatches();
            PaintHighlights();
            UpdateMatchLabel();
        }
        SetVerticalScrollOffset(vScroll);
        Editor.Focus();
    }

    private double GetVerticalScrollOffset()
    {
        Editor.ApplyTemplate();
        return Editor.Template?.FindName("PART_ContentHost", Editor) is System.Windows.Controls.ScrollViewer sv
            ? sv.VerticalOffset
            : 0;
    }

    private void SetVerticalScrollOffset(double offset)
    {
        if (offset <= 0) return;
        Editor.ApplyTemplate();
        if (Editor.Template?.FindName("PART_ContentHost", Editor) is System.Windows.Controls.ScrollViewer sv)
        {
            sv.ScrollToVerticalOffset(offset);
        }
    }

    // 阅读模式:右侧滚动条平时隐藏,滚动时出现,5 秒无操作后淡出
    private void InitReadingScrollBar()
    {
        Editor.ApplyTemplate();
        if (Editor.Template?.FindName("PART_ContentHost", Editor) is not System.Windows.Controls.ScrollViewer host) return;
        host.ApplyTemplate();
        if (host.Template?.FindName("PART_VerticalScrollBar", host) is not System.Windows.Controls.Primitives.ScrollBar bar) return;

        _readingScrollBar = bar;
        bar.BeginAnimation(OpacityProperty, null);
        bar.Opacity = 0;
        bar.IsHitTestVisible = false;
        _scrollBarTimer.Stop();
    }

    private void ShowReadingScrollBarTemporarily()
    {
        if (!_reading) return;
        if (_readingScrollBar == null) InitReadingScrollBar();
        if (_readingScrollBar == null) return;

        _readingScrollBar.BeginAnimation(OpacityProperty, null);
        _readingScrollBar.Opacity = 1;
        _readingScrollBar.IsHitTestVisible = true;
        _scrollBarTimer.Stop();
        _scrollBarTimer.Start();
    }

    private void HideReadingScrollBar()
    {
        var bar = _readingScrollBar;
        if (bar == null) return;

        // 鼠标在滚动条上或正在拖动滑块时保持可见
        if (bar.IsMouseOver || IsScrollThumbDragging(bar))
        {
            _scrollBarTimer.Start();
            return;
        }

        var fade = new System.Windows.Media.Animation.DoubleAnimation(0, TimeSpan.FromMilliseconds(300));
        fade.Completed += (_, _) =>
        {
            if (!bar.IsMouseOver && !IsScrollThumbDragging(bar)) bar.IsHitTestVisible = false;
        };
        bar.BeginAnimation(OpacityProperty, fade);
    }

    private static bool IsScrollThumbDragging(System.Windows.Controls.Primitives.ScrollBar bar)
    {
        bar.ApplyTemplate();
        if (bar.Template?.FindName("PART_Track", bar) is System.Windows.Controls.Primitives.Track track && track.Thumb != null)
        {
            return track.Thumb.IsDragging;
        }
        return false;
    }

    private void ResetReadingScrollBar()
    {
        _scrollBarTimer.Stop();
        var bar = _readingScrollBar;
        if (bar == null) return;
        bar.BeginAnimation(OpacityProperty, null);
        bar.Opacity = 1;
        bar.IsHitTestVisible = true;
    }

}
