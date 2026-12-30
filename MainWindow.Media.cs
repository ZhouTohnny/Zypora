using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media.Imaging;

namespace Zypora;

public partial class MainWindow
{
    // ---- 图片:粘贴 / 拖拽 / 插入 ----

    private void OnPasting(object sender, DataObjectPastingEventArgs e)
    {
        if (_reading)
        {
            e.CancelCommand();
            return;
        }

        try
        {
            if (e.SourceDataObject.GetDataPresent(DataFormats.Bitmap) &&
                e.SourceDataObject.GetData(DataFormats.Bitmap) is BitmapSource)
            {
                e.CancelCommand();
                var img = Clipboard.GetImage();
                if (img != null) InsertClipboardImage(img);
                return;
            }

            if (e.SourceDataObject.GetDataPresent(DataFormats.FileDrop))
            {
                var files = e.SourceDataObject.GetData(DataFormats.FileDrop) as string[];
                var images = files?.Where(ImageSupport.IsImageExtension).ToArray();
                if (images is { Length: > 0 })
                {
                    e.CancelCommand();
                    InsertImageFiles(images);
                    return;
                }
            }

            // 选中文字时粘贴网址:自动包裹为 [选中文字](url)
            if (!Editor.Selection.IsEmpty && e.SourceDataObject.GetDataPresent(DataFormats.UnicodeText))
            {
                var pasted = (e.SourceDataObject.GetData(DataFormats.UnicodeText) as string)?.Trim();
                if (!string.IsNullOrEmpty(pasted) &&
                    !pasted.Contains('\n') &&
                    !pasted.Contains(' ') &&
                    Uri.TryCreate(pasted, UriKind.Absolute, out var uri) &&
                    uri.Scheme is "http" or "https")
                {
                    e.CancelCommand();
                    var source = GetSourceText();
                    int start = DocumentCaret.GetCaretOffset(Editor.Document, Editor.Selection.Start);
                    int end = DocumentCaret.GetCaretOffset(Editor.Document, Editor.Selection.End);
                    var (nextText, selStart, selEnd) = InlineEditor.InsertLink(source, start, end, uri.AbsoluteUri);
                    SetDocument(BuildForMode(nextText));
                    var p1 = DocumentCaret.GetPointerAtCharOffset(Editor.Document, Math.Clamp(selStart, 0, nextText.Length));
                    var p2 = DocumentCaret.GetPointerAtCharOffset(Editor.Document, Math.Clamp(selEnd, 0, nextText.Length));
                    Editor.Selection.Select(p1, p2);
                    _undo.Command(GetSourceText(), selEnd);
                    Editor.Focus();
                    return;
                }
            }
        }
        catch (Exception ex)
        {
            ShowError("粘贴图片失败", ex);
        }
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        var files = e.Data.GetData(DataFormats.FileDrop) as string[];
        bool hasMd = files?.Any(ImageSupport.IsMarkdownExtension) == true;
        bool hasImg = !_reading && files?.Any(ImageSupport.IsImageExtension) == true;

        e.Effects = (hasMd || hasImg) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        var files = e.Data.GetData(DataFormats.FileDrop) as string[];
        if (files == null || files.Length == 0) return;

        var mdFile = files.FirstOrDefault(ImageSupport.IsMarkdownExtension);
        if (mdFile != null)
        {
            e.Handled = true;
            if (_reading) ExitReadingMode();
            if (!ConfirmDiscard()) return;
            LoadFile(mdFile);
            return;
        }

        if (_reading)
        {
            e.Handled = true;
            return;
        }

        var images = files.Where(ImageSupport.IsImageExtension).ToArray();
        if (images.Length == 0) return;

        e.Handled = true;
        InsertImageFiles(images);
    }

    // 未保存文档先提示保存(用户取消则中止)
    private bool EnsureSavedForImage() => _currentFile != null || Save();

    private (string TargetDir, bool UseRelative) ResolveImageTarget()
    {
        if (_saveImagesRelativeToDoc && !string.IsNullOrEmpty(DocDir))
        {
            return (Path.Combine(DocDir, "assets"), true);
        }
        return (AssetsDir, false);
    }

    private void InsertClipboardImage(BitmapSource img)
    {
        if (!EnsureSavedForImage()) return;
        try
        {
            var (dir, relative) = ResolveImageTarget();
            var path = ImageSupport.SaveBitmapToAssets(img, dir, NewToken());
            var mdPath = relative ? "assets/" + Path.GetFileName(path) : path;
            InsertImageMarkdown(new[] { mdPath });
        }
        catch (Exception ex)
        {
            ShowError("保存图片副本失败", ex);
        }
    }

    private void InsertImageFiles(IReadOnlyList<string> files)
    {
        if (!EnsureSavedForImage()) return;
        var (dir, relative) = ResolveImageTarget();
        var copied = new List<string>();
        try
        {
            foreach (var f in files)
            {
                var path = ImageSupport.CopyFileToAssets(f, dir, NewToken());
                copied.Add(relative ? "assets/" + Path.GetFileName(path) : path);
            }
        }
        catch (Exception ex)
        {
            ShowError("复制图片失败", ex);
        }

        if (copied.Count > 0) InsertImageMarkdown(copied);
    }

    private void InsertImageMarkdown(IReadOnlyList<string> paths)
    {
        var source = GetSourceText();
        int caret = DocumentCaret.GetCaretOffset(Editor.Document, Editor.CaretPosition);
        var (text, newCaret) = ImageSupport.InsertImageLines(source, caret, paths);
        ApplyCommandText(text, newCaret);
    }

    private static string NewToken() => Guid.NewGuid().ToString("N").Substring(0, 8);

    private void ShowError(string title, Exception ex)
        => ConfirmWindow.Alert(this, _theme, title, ex.Message);

}
