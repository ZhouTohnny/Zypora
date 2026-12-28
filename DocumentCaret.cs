using System.Windows.Documents;

namespace Zypora;

public static class DocumentCaret
{
    public static int GetCaretOffset(FlowDocument doc, TextPointer caret)
    {
        return new TextRange(doc.ContentStart, caret).Text.Length;
    }

    public static TextPointer GetPointerAtCharOffset(FlowDocument doc, int offset)
    {
        if (offset <= 0) return doc.ContentStart;

        var nav = doc.ContentStart;
        int consumed = 0;

        while (nav.CompareTo(doc.ContentEnd) < 0)
        {
            if (offset == consumed)
            {
                return nav;
            }

            // 快速跳过连续纯文本 Run,避免逐字符创建 TextRange
            if (nav.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.Text)
            {
                int runLen = nav.GetTextRunLength(LogicalDirection.Forward);
                if (runLen > 0)
                {
                    if (consumed + runLen >= offset)
                    {
                        return nav.GetPositionAtOffset(offset - consumed, LogicalDirection.Forward) ?? nav;
                    }
                    consumed += runLen;
                    nav = nav.GetPositionAtOffset(runLen, LogicalDirection.Forward) ?? doc.ContentEnd;
                    continue;
                }
            }

            var next = nav.GetNextInsertionPosition(LogicalDirection.Forward);
            if (next == null) break;

            int len = new TextRange(nav, next).Text.Length;
            if (len == 0)
            {
                nav = next;
                continue;
            }

            if (consumed + len > offset)
            {
                return nav;
            }

            consumed += len;
            nav = next;
        }

        return nav;
    }
}
