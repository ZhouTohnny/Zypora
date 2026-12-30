using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Zypora;

public partial class MainWindow
{
    // ---- 预览表格:点击/拖选单元格 + Ctrl+C 复制 + 右键菜单 ----

    private void OnEditorPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var pt = e.GetPosition(Editor);

        // 点击任务列表复选框:直接切换勾选状态
        if (!_reading && EditableRenderer.HitTestTaskCheckbox(Editor, pt) is { } taskBox)
        {
            var source = GetSourceText();
            var (changed, nextText) = LineEditor.ToggleTaskAtLine(source, taskBox.LineIndex);
            if (changed)
            {
                double scroll = GetVerticalScrollOffset();
                int caret = DocumentCaret.GetCaretOffset(Editor.Document, Editor.CaretPosition);
                ApplyCommandText(nextText, Math.Clamp(caret, 0, nextText.Length));
                SetVerticalScrollOffset(scroll);
            }
            e.Handled = true;
            return;
        }

        // Ctrl+点击链接(或阅读模式下直接点击):用系统默认浏览器打开安全协议链接
        if ((_reading || Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) &&
            EditableRenderer.HitTestLinkUrl(Editor, pt) is { } linkUrl)
        {
            if (TryOpenExternalUrl(linkUrl))
            {
                e.Handled = true;
                return;
            }
        }

        // 点在单元格文字上:交给单元格内的只读文本控件做字符级选择
        if (EditableRenderer.HitTestCellText(Editor, pt) is System.Windows.Controls.RichTextBox cellRtb)
        {
            SetActiveCellTextBox(cellRtb);
            ClearTableSelection();
            EndTableDrag();
            return;
        }

        SetActiveCellTextBox(null);
        var cell = EditableRenderer.HitTestTableCell(Editor, pt);
        if (cell == null)
        {
            ClearTableSelection();
            EndTableDrag();
            return;
        }

        BeginTableDrag(cell);
        Editor.Focus();
        e.Handled = true;
    }

    private bool TryOpenExternalUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme is not ("http" or "https" or "mailto")) return false;
        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex)
        {
            ShowError("无法打开链接", ex);
            return true;
        }
    }

    internal void SetActiveCellTextBox(System.Windows.Controls.RichTextBox? cellRtb)
    {
        if (_activeCellTextBox != null && !ReferenceEquals(_activeCellTextBox, cellRtb))
        {
            try
            {
                _activeCellTextBox.Selection.Select(
                    _activeCellTextBox.Document.ContentStart,
                    _activeCellTextBox.Document.ContentStart);
            }
            catch
            {
            }
        }
        _activeCellTextBox = cellRtb;
    }

    private void OnEditorPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_tableDragAnchor == null || e.LeftButton != MouseButtonState.Pressed) return;
        var cell = EditableRenderer.HitTestTableCell(Editor, e.GetPosition(Editor));
        if (cell != null && ReferenceEquals(cell.Model, _tableDragAnchor.Model))
        {
            ExtendTableDrag(cell);
        }
    }

    private void OnEditorPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        EndTableDrag();
    }

    internal static bool IsTableCellText(DependencyObject? node)
    {
        while (node != null)
        {
            if (node is System.Windows.Controls.Border { Tag: TableCellInfo }) return true;
            node = LogicalTreeHelper.GetParent(node);
        }
        return false;
    }

    /// <summary>开始表格拖选(锚点保持,直到鼠标抬起)。</summary>
    internal void BeginTableDrag(TableCellInfo cell)
    {
        _tableDragAnchor = cell;
        SelectTableCellRange(cell, cell);
    }

    /// <summary>把拖选范围从锚点扩展到当前单元格。</summary>
    internal void ExtendTableDrag(TableCellInfo cell)
    {
        if (_tableDragAnchor == null) return;
        if (!ReferenceEquals(cell.Model, _tableDragAnchor.Model)) return;
        SelectTableCellRange(_tableDragAnchor, cell);
    }

    private void EndTableDrag() => _tableDragAnchor = null;

    private void OnEditorPreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        var pt = e.GetPosition(Editor);
        if (EditableRenderer.HitTestCellText(Editor, pt) is System.Windows.Controls.RichTextBox cellRtb)
        {
            // 单元格文字上右键:拦截默认右键落点移动光标(防止刚划选的几个字在菜单弹出前被取消选中)
            SetActiveCellTextBox(cellRtb);
            ClearTableSelection();
            EndTableDrag();
            cellRtb.Focus();
            e.Handled = true;
            return;
        }

        SetActiveCellTextBox(null);
        var cell = EditableRenderer.HitTestTableCell(Editor, pt);
        if (cell != null)
        {
            if (!_highlightedCells.Contains(cell.CellBorder))
            {
                SelectTableCellRange(cell, cell);
            }
            Editor.Focus();
            e.Handled = true;
            return;
        }

        if (EditableRenderer.HitTestTableMenuTarget(Editor, pt) != null)
        {
            Editor.Focus();
            e.Handled = true;
        }
    }

    private void OnEditorPreviewMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        var pt = e.GetPosition(Editor);
        var target = EditableRenderer.HitTestTableMenuTarget(Editor, pt);
        if (target?.ContextMenu is { } menu)
        {
            OpenTableContextMenu(menu);
            e.Handled = true;
        }
    }

    private void OnEditorContextMenuOpening(object sender, System.Windows.Controls.ContextMenuEventArgs e)
    {
        var pt = Mouse.GetPosition(Editor);
        if (EditableRenderer.HitTestCellText(Editor, pt) is { ContextMenu: { } textMenu })
        {
            StyleContextMenu(textMenu);
            return;
        }

        var target = EditableRenderer.HitTestTableMenuTarget(Editor, pt);
        if (target?.ContextMenu is { } menu)
        {
            OpenTableContextMenu(menu);
            e.Handled = true;
        }
    }

    private void StyleContextMenu(System.Windows.Controls.ContextMenu menu)
    {
        foreach (var key in Resources.Keys)
        {
            menu.Resources[key] = Resources[key];
        }
        if (TryFindResource(typeof(System.Windows.Controls.ContextMenu)) is Style cmStyle)
        {
            menu.Style = cmStyle;
        }
        if (TryFindResource(typeof(System.Windows.Controls.MenuItem)) is Style miStyle)
        {
            foreach (var item in menu.Items.OfType<System.Windows.Controls.MenuItem>())
            {
                item.Style = miStyle;
            }
        }
    }

    private void OpenTableContextMenu(System.Windows.Controls.ContextMenu menu)
    {
        StyleContextMenu(menu);
        menu.PlacementTarget = Editor;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        menu.IsOpen = true;
    }

    internal void SelectTableCellRange(TableCellInfo from, TableCellInfo to)
    {
        ClearTableSelection();

        int minR = Math.Min(from.RowIndex, to.RowIndex);
        int maxR = Math.Max(from.RowIndex, to.RowIndex);
        int minC = Math.Min(from.ColumnIndex, to.ColumnIndex);
        int maxC = Math.Max(from.ColumnIndex, to.ColumnIndex);

        var highlightBrush = Resources["Br.Checked"] as Brush
            ?? new SolidColorBrush(Color.FromArgb(90, 0xCF, 0xE3, 0xFF));

        foreach (var info in from.TableCells)
        {
            if (info.RowIndex >= minR && info.RowIndex <= maxR &&
                info.ColumnIndex >= minC && info.ColumnIndex <= maxC)
            {
                info.CellBorder.Background = highlightBrush;
                _highlightedCells.Add(info.CellBorder);
            }
        }

        _selectedTableText = TableClipboard.RangeText(from.Model, minR, maxR, minC, maxC);
        _selectedTableSingleCell = minR == maxR && minC == maxC;
    }

    internal string? SelectedTableText => _selectedTableText;

    private void ClearTableSelection()
    {
        var headerBg = RenderTheme.Of(_theme).TableHeaderBg;
        foreach (var border in _highlightedCells)
        {
            border.Background = border.Tag is TableCellInfo { RowIndex: 0 } ? headerBg : Brushes.Transparent;
        }
        _highlightedCells.Clear();
        _selectedTableText = null;
        _selectedTableSingleCell = false;
    }

    private bool TryCopySelectedTableCells()
    {
        var activeCell = _activeCellTextBox
            ?? (Keyboard.FocusedElement as System.Windows.Controls.RichTextBox);
        if (activeCell != null && IsTableCellText(activeCell) && !activeCell.Selection.IsEmpty)
        {
            var cellSel = activeCell.Selection.Text.TrimEnd('\r', '\n');
            if (!string.IsNullOrEmpty(cellSel))
            {
                return TableClipboard.CopyWithNotice(cellSel, "已复制选中文字");
            }
        }

        if (string.IsNullOrEmpty(_selectedTableText) || !Editor.Selection.IsEmpty) return false;
        return TableClipboard.CopyWithNotice(_selectedTableText,
            _selectedTableSingleCell ? "已复制单元格" : "已复制选中表格内容");
    }

    private void OnEditorCopying(object sender, DataObjectCopyingEventArgs e)
    {
        if (TryCopySelectedTableCells())
        {
            e.CancelCommand();
            e.Handled = true;
            return;
        }

        var selected = Editor.Selection.Text;
        if (string.IsNullOrEmpty(selected) || !selected.Contains('|')) return;

        var converted = TableClipboard.ConvertSelectionText(selected);
        if (converted != selected)
        {
            TableClipboard.CopyWithNotice(converted, "已复制表格内容");
            e.CancelCommand();
            e.Handled = true;
        }
    }

}
