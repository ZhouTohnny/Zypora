using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;

namespace Zypora;

public partial class MainWindow
{
    // ---- 查找 / 替换 ----

    private SearchOptions CurrentSearchOptions()
        => new(CaseBox.IsChecked == true, WholeWordBox.IsChecked == true, RegexBox.IsChecked == true);

    private void ShowFind(bool replace)
    {
        FindBar.Visibility = Visibility.Visible;
        ReplaceRow.Visibility = replace ? Visibility.Visible : Visibility.Collapsed;
        ReplaceBox.Visibility = replace ? Visibility.Visible : Visibility.Collapsed;
        ReplaceButton.Visibility = replace ? Visibility.Visible : Visibility.Collapsed;
        ReplaceAllButton.Visibility = replace ? Visibility.Visible : Visibility.Collapsed;
        FindBox.Focus();
        FindBox.SelectAll();
        RebuildForSearch(selectCurrent: true);
    }

    private void OnFindTextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (FindBar.Visibility != Visibility.Visible) return;
        RebuildForSearch(selectCurrent: false);
    }

    private void OnFindOptionChanged(object sender, RoutedEventArgs e)
    {
        if (FindBar.Visibility != Visibility.Visible) return;
        RebuildForSearch(selectCurrent: true);
    }

    private void OnFindKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter || e.Key == Key.Return) { MoveMatch(1); e.Handled = true; }
        else if (e.Key == Key.Escape) { CloseFind(); e.Handled = true; }
    }

    private void OnReplaceKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter || e.Key == Key.Return) { ReplaceCurrent(); e.Handled = true; }
        else if (e.Key == Key.Escape) { CloseFind(); e.Handled = true; }
    }

    private void OnFindNext(object sender, RoutedEventArgs e) => MoveMatch(1);

    private void OnFindPrev(object sender, RoutedEventArgs e) => MoveMatch(-1);

    private void OnFindClose(object sender, RoutedEventArgs e) => CloseFind();

    // 重建文档以清除旧高亮,再重新计算并上色
    private void RebuildForSearch(bool selectCurrent)
    {
        var source = GetSourceText();
        int caret = DocumentCaret.GetCaretOffset(Editor.Document, Editor.CaretPosition);
        SetDocument(BuildForMode(source));
        Editor.CaretPosition = DocumentCaret.GetPointerAtCharOffset(Editor.Document, caret);

        RecomputeMatches();
        PaintHighlights();
        UpdateMatchLabel();
        if (selectCurrent && _matchIndex >= 0) SelectMatch(_matchIndex);
    }

    private void RecomputeMatches()
    {
        _matches.Clear();
        _matches.AddRange(SearchService.Find(GetSourceText(), FindBox.Text, CurrentSearchOptions()));
        _matchIndex = _matches.Count == 0 ? -1 : Math.Clamp(_matchIndex, 0, _matches.Count - 1);
        if (_matches.Count > 0 && _matchIndex < 0) _matchIndex = 0;
    }

    private void MoveMatch(int delta)
    {
        if (_matches.Count == 0) { UpdateMatchLabel(); return; }
        _matchIndex = (_matchIndex + delta + _matches.Count) % _matches.Count;
        PaintHighlights();
        UpdateMatchLabel();
        SelectMatch(_matchIndex);
    }

    private void PaintHighlights()
    {
        var theme = RenderTheme.Of(_theme);
        _suppressChanged = true;
        try
        {
            for (int i = 0; i < _matches.Count; i++)
            {
                var (start, len) = _matches[i];
                var p1 = DocumentCaret.GetPointerAtCharOffset(Editor.Document, start);
                var p2 = DocumentCaret.GetPointerAtCharOffset(Editor.Document, start + len);
                var range = new TextRange(p1, p2);
                range.ApplyPropertyValue(TextElement.BackgroundProperty, i == _matchIndex ? theme.CurrentMatchBg : theme.MatchBg);
            }
        }
        finally
        {
            _suppressChanged = false;
        }
    }

    private void SelectMatch(int index)
    {
        var (start, len) = _matches[index];
        var p1 = DocumentCaret.GetPointerAtCharOffset(Editor.Document, start);
        var p2 = DocumentCaret.GetPointerAtCharOffset(Editor.Document, start + len);
        Editor.Selection.Select(p1, p2);
        if (p1.Parent is FrameworkContentElement fce)
        {
            fce.BringIntoView();
        }
    }

    private void UpdateMatchLabel()
    {
        if (string.IsNullOrEmpty(FindBox.Text)) MatchLabel.Text = "";
        else if (_matches.Count == 0) MatchLabel.Text = "无匹配";
        else MatchLabel.Text = $"{_matchIndex + 1}/{_matches.Count}";
    }

    private void OnReplace(object sender, RoutedEventArgs e) => ReplaceCurrent();

    private void ReplaceCurrent()
    {
        if (_matchIndex < 0 || _matchIndex >= _matches.Count) return;

        var opts = CurrentSearchOptions();
        var (text, caret) = SearchService.ReplaceOne(
            GetSourceText(), _matches[_matchIndex], ReplaceBox.Text, FindBox.Text, opts);
        ApplyCommandText(text, caret);

        var nextMatches = SearchService.Find(GetSourceText(), FindBox.Text, opts);
        int nextIdx = -1;
        for (int i = 0; i < nextMatches.Count; i++)
        {
            if (nextMatches[i].Start >= caret)
            {
                nextIdx = i;
                break;
            }
        }
        _matchIndex = nextIdx >= 0 ? nextIdx : (nextMatches.Count > 0 ? 0 : -1);
        RebuildForSearch(selectCurrent: true);
    }

    private void OnReplaceAll(object sender, RoutedEventArgs e)
    {
        var (text, count) = SearchService.ReplaceAll(GetSourceText(), FindBox.Text, ReplaceBox.Text, CurrentSearchOptions());
        if (count > 0) ApplyCommandText(text, 0);
        RebuildForSearch(selectCurrent: false);
        MatchLabel.Text = count > 0 ? $"替换 {count} 处" : "无匹配";
    }

    private void ApplyCommandText(string newText, int newCaret)
    {
        _renderTimer.Stop();
        _groupTimer.Stop();
        SetDocument(BuildForMode(newText));
        Editor.CaretPosition = DocumentCaret.GetPointerAtCharOffset(Editor.Document, Math.Clamp(newCaret, 0, newText.Length));
        _undo.Command(GetSourceText(), newCaret);
    }

    private void CloseFind()
    {
        FindBar.Visibility = Visibility.Collapsed;
        _matches.Clear();
        _matchIndex = -1;
        MatchLabel.Text = "";

        var source = GetSourceText();
        int caret = DocumentCaret.GetCaretOffset(Editor.Document, Editor.CaretPosition);
        SetDocument(BuildForMode(source));
        Editor.CaretPosition = DocumentCaret.GetPointerAtCharOffset(Editor.Document, caret);
        Editor.Focus();
    }

}
