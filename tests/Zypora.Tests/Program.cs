using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Zypora;
using WpfDoc = System.Windows.Documents.FlowDocument;
using WpfParagraph = System.Windows.Documents.Paragraph;
using WpfRange = System.Windows.Documents.TextRange;
using WpfUIC = System.Windows.Documents.InlineUIContainer;

internal static class T
{
    public static int Passed;
    public static int Failed;
    private static readonly List<string> Failures = new();

    public static void Ok(string name, bool cond, string? detail = null)
    {
        if (cond) { Passed++; return; }
        Failed++;
        Failures.Add(name + (detail == null ? "" : " :: " + detail));
        Console.WriteLine("FAIL " + name + (detail == null ? "" : " :: " + detail));
    }

    public static void Eq<T>(string name, T expected, T actual)
        => Ok(name, EqualityComparer<T>.Default.Equals(expected, actual), $"expected <{expected}> got <{actual}>");

    public static void Section(string title) => Console.WriteLine("\n== " + title + " ==");

    public static int Report()
    {
        Console.WriteLine($"\n{Passed} passed, {Failed} failed");
        if (Failed > 0)
        {
            Console.WriteLine("--- failures ---");
            foreach (var f in Failures) Console.WriteLine("  " + f);
        }
        return Failed == 0 ? 0 : 1;
    }
}

internal static class SearchTests
{
    private static readonly SearchOptions Plain = new(false, false, false);
    private static readonly SearchOptions Case = new(true, false, false);
    private static readonly SearchOptions Word = new(false, true, false);
    private static readonly SearchOptions Regex = new(false, false, true);

    private static string Show(IEnumerable<(int Start, int Length)> ms)
        => string.Join(",", ms.Select(m => $"{m.Start}:{m.Length}"));

    public static void Run()
    {
        T.Section("SearchService");

        var m1 = SearchService.Find("abc abc ABC", "abc", Plain);
        T.Eq("Find simple count", 3, m1.Count);
        T.Eq("Find simple offsets", "0:3,4:3,8:3", Show(m1));

        var m2 = SearchService.Find("abc abc ABC", "abc", Case);
        T.Eq("Find case-sensitive count", 2, m2.Count);

        var m3 = SearchService.Find("cat category cat.", "cat", Word);
        T.Eq("Find whole-word offsets", "0:3,13:3", Show(m3));

        var m4 = SearchService.Find("a1 b22 c333", @"\d+", Regex);
        T.Eq("Find regex offsets", "1:1,4:2,8:3", Show(m4));

        var m5 = SearchService.Find("abc", "[", Regex);
        T.Eq("Find invalid regex is empty", 0, m5.Count);

        T.Eq("Find empty query", 0, SearchService.Find("abc", "", Plain).Count);
        T.Eq("Find null-ish query", 0, SearchService.Find("abc", "   ", Plain).Count);

        var m6 = SearchService.Find("aaaa", "aa", Plain);
        T.Eq("Find non-overlapping", "0:2,2:2", Show(m6));

        var m7 = SearchService.Find("abc", "x*", Regex);
        T.Eq("Find zero-length skipped", 0, m7.Count);

        var m8 = SearchService.Find("cat category", "cat", new SearchOptions(false, true, true));
        T.Eq("Find regex+whole-word", "0:3", Show(m8));

        var (r1, c1) = SearchService.ReplaceOne("hello world", (6, 5), "there");
        T.Eq("ReplaceOne text", "hello there", r1);
        T.Eq("ReplaceOne caret", 11, c1);

        var (r1Regex, c1Regex) = SearchService.ReplaceOne("a1 b2", (0, 2), "$2$1", @"(\w)(\d)", Regex);
        T.Eq("ReplaceOne regex groups", "1a b2", r1Regex);
        T.Eq("ReplaceOne regex caret", 2, c1Regex);

        var (r2, n2) = SearchService.ReplaceAll("a a a", "a", "b", Plain);
        T.Eq("ReplaceAll text", "b b b", r2);
        T.Eq("ReplaceAll count", 3, n2);

        var (r3, n3) = SearchService.ReplaceAll("a A a", "a", "b", Case);
        T.Eq("ReplaceAll case text", "b A b", r3);
        T.Eq("ReplaceAll case count", 2, n3);

        var (r4, n4) = SearchService.ReplaceAll("a1 b2", @"(\w)(\d)", "$2$1", Regex);
        T.Eq("ReplaceAll regex groups", "1a 2b", r4);
        T.Eq("ReplaceAll regex count", 2, n4);

        var (r5, n5) = SearchService.ReplaceAll("abc", "", "x", Plain);
        T.Eq("ReplaceAll empty query text", "abc", r5);
        T.Eq("ReplaceAll empty query count", 0, n5);

        var (r6, n6) = SearchService.ReplaceAll("abc", "[", "x", Regex);
        T.Eq("ReplaceAll invalid regex text", "abc", r6);
        T.Eq("ReplaceAll invalid regex count", 0, n6);

        var m9 = SearchService.Find("a.b axb", ".", Plain);
        T.Eq("Find literal dot", "1:1", Show(m9));

        var m10 = SearchService.Find("cat_cat cat", "cat", Word);
        T.Eq("Find whole-word underscore", "8:3", Show(m10));
    }
}

internal static class TableTests
{
    private static string Cells(IEnumerable<TableCell> cs) => string.Join("|", cs.Select(c => c.Text));
    private static string Aligns(IEnumerable<ColumnAlign> a) => string.Join(",", a);

    public static void Run()
    {
        T.Section("TableParser");

        T.Ok("sep basic", TableParser.IsSeparatorLine("|---|---|"));
        T.Ok("sep with colons", TableParser.IsSeparatorLine("|:--|:-:|--:|"));
        T.Ok("sep no pipes", TableParser.IsSeparatorLine("--- | ---"));
        T.Ok("sep single dash", TableParser.IsSeparatorLine("| - | - |"));
        T.Ok("sep rejects header", !TableParser.IsSeparatorLine("| a | b |"));
        T.Ok("sep rejects empty", !TableParser.IsSeparatorLine(""));
        T.Ok("sep rejects text", !TableParser.IsSeparatorLine("---"));

        T.Eq("split leading/trailing", "a|b", string.Join("|", TableParser.SplitCells("| a | b |")));
        T.Eq("split no edges", "a|b", string.Join("|", TableParser.SplitCells("a | b")));
        T.Eq("split empty middle", "a||c", string.Join("|", TableParser.SplitCells("| a || c |")));
        T.Eq("split escaped pipe", "a | b|c", string.Join("|", TableParser.SplitCells(@"| a \| b | c |")));

        var lines1 = new[] { "| a | b |", "|---|---|", "| 1 | 2 |" };
        T.Ok("parse basic ok", TableParser.TryParse(lines1, 0, out var m1, out var e1));
        T.Eq("parse basic end", 3, e1);
        T.Eq("parse basic cols", 2, m1.ColumnCount);
        T.Eq("parse basic rows", 2, m1.Rows.Count);
        T.Eq("parse header cells", "a|b", Cells(m1.Rows[0].Cells));
        T.Eq("parse data cells", "1|2", Cells(m1.Rows[1].Cells));
        T.Eq("parse basic align", "None,None", Aligns(m1.Align));
        T.Eq("parse raw line kept", "| 1 | 2 |", m1.Rows[1].RawLine);

        var lines2 = new[] { "| L | C | R |", "|:--|:-:|--:|", "| 1 | 2 | 3 |" };
        T.Ok("parse align ok", TableParser.TryParse(lines2, 0, out var m2, out _));
        T.Eq("parse align", "Left,Center,Right", Aligns(m2.Align));

        var lines3 = new[] { "a | b", "--- | ---", "1 | 2" };
        T.Ok("parse no-edge ok", TableParser.TryParse(lines3, 0, out var m3, out _));
        T.Eq("parse no-edge header", "a|b", Cells(m3.Rows[0].Cells));

        var lines4 = new[] { "| a | b | c |", "| - | - | - |", "| 1 | 2 |" };
        T.Ok("parse ragged ok", TableParser.TryParse(lines4, 0, out var m4, out _));
        T.Eq("parse ragged cols", 3, m4.ColumnCount);
        T.Eq("parse ragged padded", "1|2|", Cells(m4.Rows[1].Cells));

        var lines5 = new[] { "| a | b |", "| - | - |", "| 1 | 2 |", "after" };
        T.Ok("parse stop ok", TableParser.TryParse(lines5, 0, out var m5, out var e5));
        T.Eq("parse stop end", 3, e5);
        T.Eq("parse stop rows", 2, m5.Rows.Count);

        var lines6 = new[] { "intro", "| a | b |", "| - | - |" };
        T.Ok("parse offset ok", TableParser.TryParse(lines6, 1, out _, out var e6));
        T.Eq("parse offset end", 3, e6);

        T.Ok("parse no sep false", !TableParser.TryParse(new[] { "| a | b |", "plain" }, 0, out _, out _));
        T.Ok("parse no pipe false", !TableParser.TryParse(new[] { "hello", "world" }, 0, out _, out _));
        T.Ok("parse empty false", !TableParser.TryParse(new[] { "", "" }, 0, out _, out _));
        T.Ok("parse out-of-range false", !TableParser.TryParse(new[] { "| a | b |" }, 0, out _, out _));

        var (tt, ts, te) = TableParser.InsertTemplate("", 0, 3, 2);
        T.Eq("tmpl text", "| 列 1 | 列 2 | 列 3 |\r\n|---|---|---|\r\n|  |  |  |\r\n|  |  |  |\r\n", tt);
        T.Eq("tmpl selection", "2,5", $"{ts},{te}");

        var (tt2, _, _) = TableParser.InsertTemplate("hello", 0, 2, 1);
        T.Ok("tmpl inserts at line start", tt2.StartsWith("| 列 1 | 列 2 |\r\n|---|---|\r\n|  |  |\r\nhello"));

        var tlines = tt.Split('\n');
        T.Ok("tmpl parses", TableParser.TryParse(tlines, 0, out var tm, out _));
        T.Eq("tmpl cols", 3, tm.ColumnCount);
        T.Eq("tmpl rows", 3, tm.Rows.Count);

        T.Eq("tmpl identity", tt, EditableRenderer.ReadSource(EditableRenderer.BuildPreview(tt)));
    }
}

internal static class RendererTests
{
    internal static List<WpfUIC> Containers(WpfDoc doc)
    {
        var list = new List<WpfUIC>();
        foreach (var b in doc.Blocks)
            if (b is WpfParagraph p)
                foreach (var inl in p.Inlines)
                    if (inl is WpfUIC c) list.Add(c);
        return list;
    }

    private static void Walk(object o, List<TextBlock> acc)
    {
        if (o is TextBlock tb) { acc.Add(tb); return; }
        if (o is DependencyObject d)
            foreach (var child in LogicalTreeHelper.GetChildren(d))
                Walk(child, acc);
    }

    private static List<string> GridTexts(WpfUIC c)
    {
        var result = new List<string>();
        void WalkText(object o)
        {
            if (o is RichTextBox rtb)
            {
                result.Add(new WpfRange(rtb.Document.ContentStart, rtb.Document.ContentEnd).Text.TrimEnd('\r', '\n'));
                return;
            }
            if (o is TextBlock tb)
            {
                result.Add(new WpfRange(tb.ContentStart, tb.ContentEnd).Text);
                return;
            }
            if (o is DependencyObject d)
                foreach (var child in LogicalTreeHelper.GetChildren(d))
                    WalkText(child);
        }
        WalkText(c.Child);
        return result;
    }

    private static string Identity(string src)
    {
        var preview = EditableRenderer.ReadSource(EditableRenderer.BuildPreview(src));
        var raw = EditableRenderer.ReadSource(EditableRenderer.BuildRaw(src));
        if (preview != src) return "preview mismatch";
        if (raw != src) return "raw mismatch";
        return "";
    }

    internal static List<T> Collect<T>(object o) where T : class
    {
        var list = new List<T>();
        void W(object x)
        {
            if (x is T t) { list.Add(t); return; }
            if (x is DependencyObject d)
                foreach (var c in LogicalTreeHelper.GetChildren(d)) W(c);
        }
        W(o);
        return list;
    }

    public static void Run()
    {
        T.Section("Table rendering");

        var src1 = "| a | b |\r\n|---|---|\r\n| 1 | 2 |";
        var doc1 = EditableRenderer.BuildPreview(src1);
        var cs1 = Containers(doc1);
        T.Eq("table row containers", 2, cs1.Count);
        T.Eq("table header cells", "a,b", string.Join(",", GridTexts(cs1[0])));
        T.Eq("table data cells", "1,2", string.Join(",", GridTexts(cs1[1])));

        var src2 = "| L | C | R |\r\n|:--|:-:|--:|\r\n| 1 | 2 | 3 |";
        var cs2 = Containers(EditableRenderer.BuildPreview(src2));
        var header = Collect<RichTextBox>(cs2[0].Child);
        WpfParagraph HeaderPara(RichTextBox r) => (WpfParagraph)r.Document.Blocks.FirstBlock!;
        T.Eq("align left", TextAlignment.Left, HeaderPara(header[0]).TextAlignment);
        T.Eq("align center", TextAlignment.Center, HeaderPara(header[1]).TextAlignment);
        T.Eq("align right", TextAlignment.Right, HeaderPara(header[2]).TextAlignment);
        T.Ok("header bold", header.All(r => HeaderPara(r).FontWeight == FontWeights.Bold));

        var src3 = "|a|b|\r\n|-|-|\r\n|1|2|";
        T.Eq("compact table no containers", 0, Containers(EditableRenderer.BuildPreview(src3)).Count);
        T.Eq("compact table identity", "", Identity(src3));

        T.Eq("identity basic", "", Identity(src1));
        T.Eq("identity align", "", Identity(src2));
        T.Eq("identity ragged", "", Identity("| a | b | c |\r\n| - | - | - |\r\n| 1 | 2 |"));
        T.Eq("identity no-edge", "", Identity("a | b\r\n--- | ---\r\n1 | 2"));
        T.Eq("identity table then text", "", Identity("| a | b |\r\n| - | - |\r\n| 1 | 2 |\r\ntail"));

        var srcC = "| a | b |\r\n|---|---|\r\n| 1 | 2 |";
        var docC = EditableRenderer.BuildPreview(srcC);
        int bad = 0;
        var badOffsets = new List<string>();
        for (int off = 0; off <= srcC.Length; off++)
        {
            if (off > 0 && srcC[off - 1] == '\r' && off < srcC.Length && srcC[off] == '\n') continue;
            var ptr = DocumentCaret.GetPointerAtCharOffset(docC, off);
            int got = DocumentCaret.GetCaretOffset(docC, ptr);
            if (got != off) { bad++; badOffsets.Add($"{off}->{got}"); }
        }
        T.Eq("table caret mapping", 0, bad);
        if (bad > 0) Console.WriteLine("  bad offsets: " + string.Join(", ", badOffsets));

        T.Section("Image rendering");

        var srcImg = "![image 1](C:/nope/x.png)";
        var cImg = Containers(EditableRenderer.BuildPreview(srcImg));
        T.Eq("image container", 1, cImg.Count);
        T.Ok("image placeholder shows src", GridTexts(cImg[0]).Any(t => t.Contains("x.png")));
        T.Eq("image identity", "", Identity(srcImg));

        var srcNoSpace = "![a](x.png)";
        T.Eq("image no-space no container", 0, Containers(EditableRenderer.BuildPreview(srcNoSpace)).Count);
        T.Eq("image no-space identity", "", Identity(srcNoSpace));

        var docI = EditableRenderer.BuildPreview(srcImg);
        int badI = 0;
        for (int off = 0; off <= srcImg.Length; off++)
        {
            var ptr = DocumentCaret.GetPointerAtCharOffset(docI, off);
            if (DocumentCaret.GetCaretOffset(docI, ptr) != off) badI++;
        }
        T.Eq("image caret mapping", 0, badI);

        var imgRoot = Path.Combine(Path.GetTempPath(), "zypora-imgrender-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(imgRoot, "assets"));
        var pngPath = Path.Combine(imgRoot, "assets", "ok.png");
        File.WriteAllBytes(pngPath, Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII="));
        var cOk = Containers(EditableRenderer.BuildPreview("![image 1](assets/ok.png)", null, imgRoot));
        T.Eq("image loaded container", 1, cOk.Count);
        var loaded = Collect<Image>(cOk[0].Child);
        T.Ok("image element loaded", loaded.Count == 1 && loaded[0].Source != null);
        T.Eq("image loaded identity", "", Identity("![image 1](assets/ok.png)"));
        try { Directory.Delete(imgRoot, true); } catch { }

        T.Section("Identity fuzz");

        var pool = new[]
        {
            "| a | b |", "|---|---|", "| 1 | 2 |", "| x | y | z |", "|:--|:-:|--:|",
            "| --- | --- |", "|a|b|", "| p | q |", "# Heading", "## Sub", "plain text",
            "**bold** and *italic*", "`code`", "- item", "1. one", "> quote", "---", "",
            "```", "code line", "```", "text | with pipe", "  indented",
            "![image 1](a.png)", "![a](b.png)", "![image 2](C:/x/y.png)"
        };

        var rng = new Random(12345);
        int fuzzFail = 0;
        string? firstFail = null;
        for (int t = 0; t < 500; t++)
        {
            int n = 1 + rng.Next(8);
            var lines = new string[n];
            for (int i = 0; i < n; i++) lines[i] = pool[rng.Next(pool.Length)];
            var src = string.Join("\r\n", lines);
            var err = Identity(src);
            if (err != "")
            {
                fuzzFail++;
                firstFail ??= err + " :: " + src.Replace("\r", "\\r").Replace("\n", "\\n");
            }
        }
        T.Eq("fuzz identity failures", 0, fuzzFail);
        if (firstFail != null) Console.WriteLine("  first fuzz failure: " + firstFail);
    }
}

internal static class UndoTests
{
    private static string Show((string Text, int Caret)? s) => s == null ? "<null>" : $"{s.Value.Text}@{s.Value.Caret}";

    public static void Run()
    {
        T.Section("UndoHistory");
        var h = new UndoHistory();
        h.Reset("a", 1);
        T.Ok("history no undo at reset", !h.CanUndo);
        T.Ok("history no redo at reset", !h.CanRedo);
        h.Push("ab", 2);
        h.Push("ab", 2);
        h.Push("abc", 3);
        T.Eq("history undo1", "ab@2", Show(h.Undo()));
        T.Eq("history undo2", "a@1", Show(h.Undo()));
        T.Ok("history no more undo", !h.CanUndo);
        T.Eq("history redo1", "ab@2", Show(h.Redo()));
        T.Eq("history redo2", "abc@3", Show(h.Redo()));
        T.Ok("history no more redo", !h.CanRedo);

        var h2 = new UndoHistory();
        h2.Reset("a", 0);
        h2.Push("ab", 1);
        h2.Push("ab", 2);
        h2.Undo();
        T.Eq("history dedup caret", "ab@2", Show(h2.Redo()));

        T.Section("UndoCoordinator");

        var c1 = new UndoCoordinator();
        c1.Reset("a", 1);
        c1.Change("ab", 2);
        c1.Change("abc", 3);
        T.Eq("group undo once", "a@1", Show(c1.Undo("abc", 3)));
        T.Eq("group redo", "abc@3", Show(c1.Redo()));
        T.Ok("group canundo", c1.CanUndo);

        var c2 = new UndoCoordinator();
        c2.Reset("a", 1);
        c2.Change("ab", 2);
        c2.Command("ab!", 3);
        T.Eq("command undo1", "ab@2", Show(c2.Undo("ab!", 3)));
        T.Eq("command undo2", "a@1", Show(c2.Undo("ab", 2)));

        var c3 = new UndoCoordinator();
        c3.Reset("", 0);
        c3.Change("x", 1);
        c3.Commit();
        c3.Change("xy", 2);
        c3.Commit();
        T.Eq("commit undo1", "x@1", Show(c3.Undo("xy", 2)));
        T.Eq("commit undo2", "@0", Show(c3.Undo("x", 1)));

        var c4 = new UndoCoordinator();
        c4.Reset("base", 4);
        c4.Change("base+", 5);
        c4.Change("base++", 6);
        T.Eq("pending undo", "base@4", Show(c4.Undo("base++", 6)));
        T.Eq("pending redo", "base++@6", Show(c4.Redo()));

        var c5 = new UndoCoordinator();
        c5.Reset("solo", 4);
        T.Eq("empty undo null", "<null>", Show(c5.Undo("solo", 4)));
        T.Eq("empty redo null", "<null>", Show(c5.Redo()));

        var c6 = new UndoCoordinator();
        c6.Reset("a", 1);
        c6.Change("ab", 2);
        c6.Commit();
        c6.Undo("ab", 2);
        c6.Change("aZ", 2);
        c6.Commit();
        T.Eq("redo cleared", "<null>", Show(c6.Redo()));
    }
}

internal static class ClearTests
{
    private static string Show((string Text, int Caret)? s) => s == null ? "<null>" : $"{s.Value.Text}@{s.Value.Caret}";

    public static void Run()
    {
        T.Section("ClearPolicy");
        T.Ok("clear: empty no confirm", !ClearPolicy.NeedsConfirm("", "# 欢迎使用"));
        T.Ok("clear: whitespace no confirm", !ClearPolicy.NeedsConfirm("  \r\n\t", "# 欢迎使用"));
        T.Ok("clear: default content no confirm", !ClearPolicy.NeedsConfirm("# 欢迎使用", "# 欢迎使用"));
        T.Ok("clear: edited content confirms", ClearPolicy.NeedsConfirm("# 欢迎使用!", "# 欢迎使用"));
        T.Ok("clear: arbitrary content confirms", ClearPolicy.NeedsConfirm("hello", "# 欢迎使用"));

        T.Section("Clear undo");

        // 与 MainWindow.ClearDocument 一致:先记录清空前原文,再记录清空后的空状态
        var c = new UndoCoordinator();
        c.Reset("old", 3);
        c.Command("old", 3);
        c.Change("", 0);
        c.Commit();
        T.Eq("clear undo restores source", "old@3", Show(c.Undo("", 0)));
        T.Eq("clear redo empties", "@0", Show(c.Redo()));

        // 清空后继续输入:第一次撤销回到空,第二次回到清空前
        var d = new UndoCoordinator();
        d.Reset("old", 3);
        d.Command("old", 3);
        d.Change("", 0);
        d.Commit();
        d.Change("x", 1);
        d.Commit();
        T.Eq("type after clear undo1", "@0", Show(d.Undo("x", 1)));
        T.Eq("type after clear undo2", "old@3", Show(d.Undo("", 0)));

        // 清空已经是空的文档不产生撤销步骤
        var e = new UndoCoordinator();
        e.Reset("", 0);
        e.Change("", 0);
        e.Commit();
        T.Ok("clear empty adds no step", !e.CanUndo);
    }
}

internal static class InlineTests
{
    public static void Run()
    {
        T.Section("InlineEditor");

        T.Eq("bold wrap", "**hello**", InlineEditor.Toggle("hello", 0, 5, "**").Text);
        var bw = InlineEditor.Toggle("hello", 0, 5, "**");
        T.Eq("bold wrap sel", "2,7", $"{bw.Start},{bw.End}");
        var ub = InlineEditor.Toggle("**hello**", 2, 7, "**");
        T.Eq("bold unwrap", "hello", ub.Text);
        T.Eq("bold unwrap sel", "0,5", $"{ub.Start},{ub.End}");

        T.Eq("italic wrap", "*hi*", InlineEditor.Toggle("hi", 0, 2, "*").Text);
        var ui = InlineEditor.Toggle("*hi*", 1, 3, "*");
        T.Eq("italic unwrap", "hi", ui.Text);

        var es = InlineEditor.Toggle("abc", 1, 1, "**");
        T.Eq("toggle empty selection", "abc", es.Text);

        var (t1, c1) = InlineEditor.ToggleAtCaret("ab", 1, "**");
        T.Eq("atcaret insert", "a****b", t1);
        T.Eq("atcaret insert caret", 3, c1);
        var (t2, c2) = InlineEditor.ToggleAtCaret("a****b", 3, "**");
        T.Eq("atcaret remove", "ab", t2);
        T.Eq("atcaret remove caret", 1, c2);

        var (f1, _, _) = InlineEditor.WrapFence("a\r\nb", 0, 3);
        T.Eq("wrapfence text", "```\r\na\r\nb\r\n```", f1);

        var (cb, _, _) = InlineEditor.ToggleCodeBlock("hello", 0, 5);
        T.Eq("codeblock wrap", "```\r\nhello\r\n```", cb);
        var (cu, _, _) = InlineEditor.ToggleCodeBlock("```\r\nhello\r\n```", 7, 12);
        T.Eq("codeblock unwrap", "hello", cu);
    }
}

internal static class LineTests
{
    private static readonly System.Text.RegularExpressions.Regex Ul = new(@"^\s*[-*+]\s+");
    private static readonly System.Text.RegularExpressions.Regex Ol = new(@"^\s*\d+[.)]\s+");

    public static void Run()
    {
        T.Section("LineEditor");

        T.Eq("ul add", "- hello", LineEditor.TogglePrefix("hello", 0, "- ", Ul, Ul).Text);
        T.Eq("ul add caret", 2, LineEditor.TogglePrefix("hello", 0, "- ", Ul, Ul).Caret);
        T.Eq("ul remove", "hello", LineEditor.TogglePrefix("- hello", 0, "- ", Ul, Ul).Text);

        var mr = LineEditor.TogglePrefixRange("a\r\nb", 0, 4, "- ", Ul, Ul);
        T.Eq("ul multi", "- a\r\n- b", mr.Text);
        T.Eq("ul mixed", "- a\r\n- b", LineEditor.TogglePrefixRange("- a\r\nb", 0, 6, "- ", Ul, Ul).Text);

        T.Eq("h1 add", "# hello", LineEditor.ToggleHeading("hello", 0, 1).Text);
        T.Eq("h1 remove", "hello", LineEditor.ToggleHeading("# hello", 2, 1).Text);
        T.Eq("h2 from h1", "## hi", LineEditor.ToggleHeading("# hi", 2, 2).Text);
        T.Eq("h1 on empty crlf line", "# \r\nnext", LineEditor.ToggleHeading("\r\nnext", 0, 1).Text);
        T.Eq("h1 remove empty crlf line", "\r\nnext", LineEditor.ToggleHeading("# \r\nnext", 2, 1).Text);
        T.Eq("h1 remove bare hash", "", LineEditor.ToggleHeading("#", 1, 1).Text);
        T.Eq("ul remove empty crlf line", "\r\nb", LineEditor.TogglePrefixRange("- \r\nb", 0, 2, "- ", Ul, Ul).Text);

        var le1 = LineEditor.HandleListEnter("- item", 6);
        T.Ok("list enter handled", le1.Handled);
        T.Eq("list enter text", "- item\r\n- ", le1.Text);
        var le2 = LineEditor.HandleListEnter("- ", 2);
        T.Ok("list empty handled", le2.Handled);
        T.Eq("list empty text", "", le2.Text);
        var le3 = LineEditor.HandleListEnter("3. x", 4);
        T.Eq("ordered increment", "3. x\r\n4. ", le3.Text);
        T.Ok("list enter plain false", !LineEditor.HandleListEnter("plain", 5).Handled);
        T.Ok("list enter in fence false", !LineEditor.HandleListEnter("```\r\n- x", 8).Handled);

        T.Ok("fence inside", LineEditor.IsInsideFence("```\r\ncode", 7));
        T.Ok("fence outside", !LineEditor.IsInsideFence("code", 2));
        T.Ok("fence after close", !LineEditor.IsInsideFence("```\r\ncode\r\n```\r\nx", 16));
    }
}

internal static class CaretTests
{
    private static int RoundTripBad(string src)
    {
        var doc = EditableRenderer.BuildPreview(src);
        int bad = 0;
        for (int off = 0; off <= src.Length; off++)
        {
            if (off > 0 && src[off - 1] == '\r' && off < src.Length && src[off] == '\n') continue;
            var ptr = DocumentCaret.GetPointerAtCharOffset(doc, off);
            if (DocumentCaret.GetCaretOffset(doc, ptr) != off) bad++;
        }
        return bad;
    }

    public static void Run()
    {
        T.Section("DocumentCaret");
        T.Eq("caret plain", 0, RoundTripBad("hello world"));
        T.Eq("caret multiline", 0, RoundTripBad("a\r\nb\r\nc"));
        T.Eq("caret inline marks", 0, RoundTripBad("**bold** and *it* and `code`"));
        T.Eq("caret headings lists", 0, RoundTripBad("# H\r\n- a\r\n1. b\r\n> q"));
        T.Eq("caret code fence", 0, RoundTripBad("```\r\ncode\r\n```"));
    }
}

internal static class FeatureTests
{
    public static void Run()
    {
        T.Section("Renderer features");

        var h = (WpfParagraph)EditableRenderer.BuildPreview("# Title").Blocks.FirstBlock!;
        T.Eq("heading font size", 30.0, h.FontSize);
        T.Ok("heading marker hidden", h.Inlines.OfType<System.Windows.Documents.Run>().Any(r => r.FontSize > 0 && r.FontSize <= 0.5));

        var b = (WpfParagraph)EditableRenderer.BuildPreview("a **bold** b").Blocks.FirstBlock!;
        T.Ok("bold run exists", b.Inlines.OfType<System.Windows.Documents.Run>().Any(r => r.FontWeight == FontWeights.Bold));

        var q = (WpfParagraph)EditableRenderer.BuildPreview("> quote").Blocks.FirstBlock!;
        T.Eq("quote border", 3.0, q.BorderThickness.Left);

        var hr = (WpfParagraph)EditableRenderer.BuildPreview("---").Blocks.FirstBlock!;
        T.Eq("hr border", 1.0, hr.BorderThickness.Bottom);

        T.Ok("bullet container", RendererTests.Containers(EditableRenderer.BuildPreview("- item")).Count >= 1);

        var code = EditableRenderer.BuildPreview("```\r\nx\r\n```");
        T.Ok("code monospace", code.Blocks.OfType<WpfParagraph>().Any(p => p.FontFamily.Source == "Consolas"));

        T.Eq("identity empty fence", "", IdentityOnly("```\r\n```"));
        T.Eq("identity unclosed fence", "", IdentityOnly("```\r\ncode"));
        T.Eq("identity spaces line", "", IdentityOnly("a\r\n   \r\nb"));
        T.Eq("identity ul tab", "", IdentityOnly("-\titem"));

        var mismatchBold = (WpfParagraph)EditableRenderer.BuildPreview("**not bold__").Blocks.FirstBlock!;
        T.Ok("mismatched bold ignored", !mismatchBold.Inlines.OfType<System.Windows.Documents.Run>().Any(r => r.FontWeight == System.Windows.FontWeights.Bold));
        var mismatchItalic = (WpfParagraph)EditableRenderer.BuildPreview("*not italic_").Blocks.FirstBlock!;
        T.Ok("mismatched italic ignored", !mismatchItalic.Inlines.OfType<System.Windows.Documents.Run>().Any(r => r.FontStyle == System.Windows.FontStyles.Italic));
    }

    private static string IdentityOnly(string src)
    {
        var preview = EditableRenderer.ReadSource(EditableRenderer.BuildPreview(src));
        var raw = EditableRenderer.ReadSource(EditableRenderer.BuildRaw(src));
        return preview == src && raw == src ? "" : "mismatch";
    }
}

internal static class PdfTests
{
    public static void Run()
    {
        T.Section("PdfExporter");
        try
        {
            var bytes = PdfExporter.Export("# 标题\r\n\r\n正文 **粗** *斜* `码`\r\n\r\n- a\r\n- b\r\n\r\n1. x\r\n\r\n> q\r\n\r\n```\r\ncode\r\n```\r\n\r\n---");
            T.Ok("pdf non-empty", bytes.Length > 500);
            T.Eq("pdf header", "%PDF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
        }
        catch (Exception ex)
        {
            T.Ok("pdf export", false, ex.GetType().Name + ": " + ex.Message);
        }

        try
        {
            var empty = PdfExporter.Export("");
            T.Ok("pdf empty doc", empty.Length > 100);
        }
        catch (Exception ex)
        {
            T.Ok("pdf empty doc", false, ex.GetType().Name + ": " + ex.Message);
        }

        try
        {
            var withTable = PdfExporter.Export("| 功能 | 快捷键 |\r\n|:--|:--|\r\n| 查找 | Ctrl+F |\r\n| 加粗 | Ctrl+B |");
            T.Ok("pdf table doc", withTable.Length > 500);
        }
        catch (Exception ex)
        {
            T.Ok("pdf table doc", false, ex.GetType().Name + ": " + ex.Message);
        }
    }
}

internal static class ImageTests
{
    public static void Run()
    {
        T.Section("ImageSupport");

        T.Ok("img ext png", ImageSupport.IsImageExtension("a.png"));
        T.Ok("img ext upper", ImageSupport.IsImageExtension("a.PNG"));
        T.Ok("img ext jpeg", ImageSupport.IsImageExtension("a.jpeg"));
        T.Ok("img ext gif", ImageSupport.IsImageExtension("a.gif"));
        T.Ok("img ext bmp", ImageSupport.IsImageExtension("a.bmp"));
        T.Ok("img ext txt false", !ImageSupport.IsImageExtension("a.txt"));
        T.Ok("img ext none false", !ImageSupport.IsImageExtension("a"));
        T.Ok("img ext double false", !ImageSupport.IsImageExtension("a.png.txt"));

        T.Ok("parse image", ImageSupport.TryParseImageLine("![alt](a.png)", out var a1, out var s1));
        T.Eq("parse alt", "alt", a1);
        T.Eq("parse src", "a.png", s1);
        T.Ok("parse empty alt", ImageSupport.TryParseImageLine("  ![](x.png)  ", out var a2, out var s2));
        T.Eq("parse empty alt val", "", a2);
        T.Eq("parse src trimmed", "x.png", s2);
        T.Ok("parse alt with space", ImageSupport.TryParseImageLine("![image 1](C:/a/b.png)", out var a3, out var s3));
        T.Eq("parse alt space val", "image 1", a3);
        T.Eq("parse src path", "C:/a/b.png", s3);
        T.Ok("parse rejects inline", !ImageSupport.TryParseImageLine("text ![a](b.png)", out _, out _));
        T.Ok("parse rejects trailing", !ImageSupport.TryParseImageLine("![a](b.png) extra", out _, out _));
        T.Ok("parse rejects plain", !ImageSupport.TryParseImageLine("not image", out _, out _));
        T.Ok("parse rejects empty", !ImageSupport.TryParseImageLine("", out _, out _));

        T.Eq("name keep", "photo_3f9a2c1b.jpg", ImageSupport.MakeAssetFileName("photo.jpg", "3f9a2c1b"));
        T.Eq("name null", "clip_3f9a2c1b.png", ImageSupport.MakeAssetFileName(null, "3f9a2c1b"));
        T.Eq("name empty", "clip_3f9a2c1b.png", ImageSupport.MakeAssetFileName("", "3f9a2c1b"));
        T.Eq("name no ext", "noext_abcd1234.png", ImageSupport.MakeAssetFileName("noext", "abcd1234"));
        T.Eq("name sanitize", "abc_abcd1234.png", ImageSupport.MakeAssetFileName("a*b?c.png", "abcd1234"));
        T.Eq("name keep ext case", "Photo_t.JPG", ImageSupport.MakeAssetFileName("Photo.JPG", "t"));

        T.Ok("remote http", ImageSupport.IsRemote("http://a/b.png"));
        T.Ok("remote https", ImageSupport.IsRemote("https://a/b.png"));
        T.Ok("remote local false", !ImageSupport.IsRemote("a/b.png"));

        var (it1, ic1) = ImageSupport.InsertImageLines("hello", 0, new[] { "C:/a/x.png" });
        T.Eq("insert text", "![image 1](C:/a/x.png)\r\nhello", it1);
        T.Eq("insert caret", "![image 1](C:/a/x.png)".Length, ic1);
        var (it2, _) = ImageSupport.InsertImageLines("a\r\nb", 3, new[] { "C:/a/x.png" });
        T.Eq("insert at line start", "a\r\n![image 1](C:/a/x.png)\r\nb", it2);
        var (it3, _) = ImageSupport.InsertImageLines("![image 2](old.png)\r\nx", 0, new[] { "C:/a/x.png" });
        T.Ok("insert next index", it3.Contains("![image 3](C:/a/x.png)"));
        var (it4, _) = ImageSupport.InsertImageLines("", 0, new[] { "C:/a/x.png", "C:/a/y.png" });
        T.Eq("insert multiple", "![image 1](C:/a/x.png)\r\n![image 2](C:/a/y.png)\r\n", it4);
        var (it5, _) = ImageSupport.InsertImageLines("", 0, new[] { @"C:\a\x.png" });
        T.Ok("insert forward slashes", it5.Contains("C:/a/x.png"));
        T.Eq("next index none", 1, ImageSupport.NextImageIndex("no images"));
        T.Eq("next index max", 4, ImageSupport.NextImageIndex("![image 3](a) ![image 1](b)"));

        var root = Path.Combine(Path.GetTempPath(), "zypora-imgtest-" + Guid.NewGuid().ToString("N"));
        var appDir = Path.Combine(root, "app");
        var assets = Path.Combine(appDir, "assets");
        var docDir = Path.Combine(root, "docs");
        Directory.CreateDirectory(assets);
        Directory.CreateDirectory(docDir);
        var appImg = Path.Combine(assets, "x.png");
        var docImg = Path.Combine(docDir, "y.png");
        File.WriteAllText(appImg, "x");
        File.WriteAllText(docImg, "y");

        T.Eq("resolve absolute", docImg, ImageSupport.ResolveImagePath(docImg, null, appDir));
        T.Eq("resolve doc-relative", docImg, ImageSupport.ResolveImagePath("y.png", docDir, appDir));
        T.Eq("resolve fallback-by-name", appImg, ImageSupport.ResolveImagePath("C:/old/assets/x.png", null, appDir));
        T.Eq("resolve missing returns src", "nope.png", ImageSupport.ResolveImagePath("nope.png", docDir, appDir));
        var fwd = docImg.Replace('\\', '/');
        T.Eq("resolve forward slashes", docImg, ImageSupport.ResolveImagePath(fwd, null, appDir));

        try { Directory.Delete(root, true); } catch { }

        T.Section("Image assets");
        var aroot = Path.Combine(Path.GetTempPath(), "zypora-assets-" + Guid.NewGuid().ToString("N"));
        var assets2 = Path.Combine(aroot, "assets");
        Directory.CreateDirectory(aroot);

        var srcFile = Path.Combine(aroot, "src.png");
        File.WriteAllBytes(srcFile, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });
        var copied = ImageSupport.CopyFileToAssets(srcFile, assets2, "tok12345");
        T.Ok("copy file exists", File.Exists(copied));
        T.Eq("copy file name", "src_tok12345.png", Path.GetFileName(copied));

        var bmp = new WriteableBitmap(2, 2, 96, 96, PixelFormats.Bgra32, null);
        var savedBmp = ImageSupport.SaveBitmapToAssets(bmp, assets2, "clip1234");
        T.Ok("bitmap saved exists", File.Exists(savedBmp));
        T.Eq("bitmap name", "clip_clip1234.png", Path.GetFileName(savedBmp));
        T.Ok("bitmap non-empty", new FileInfo(savedBmp).Length > 50);

        var appRoot = Path.Combine(Path.GetTempPath(), "zypora-e2e-" + Guid.NewGuid().ToString("N"));
        var savedPath = ImageSupport.SaveBitmapToAssets(new WriteableBitmap(2, 2, 96, 96, PixelFormats.Bgra32, null),
            Path.Combine(appRoot, "assets"), "e2e00001");
        var (e2eText, _) = ImageSupport.InsertImageLines("", 0, new[] { savedPath });
        var e2eDoc = EditableRenderer.BuildPreview(e2eText, null, appRoot);
        var e2eContainers = RendererTests.Containers(e2eDoc);
        T.Eq("e2e container", 1, e2eContainers.Count);
        var e2eImgs = RendererTests.Collect<Image>(e2eContainers[0].Child);
        T.Ok("e2e image loaded", e2eImgs.Count == 1 && e2eImgs[0].Source != null);
        T.Eq("e2e identity", e2eText, EditableRenderer.ReadSource(e2eDoc));

        try { Directory.Delete(aroot, true); } catch { }
        try { Directory.Delete(appRoot, true); } catch { }
    }
}

internal static class AppInfoTests
{
    public static void Run()
    {
        T.Section("App info");
        var asm = typeof(Zypora.MainWindow).Assembly;
        var ver = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        T.Ok("app version is semver", ver != null && System.Text.RegularExpressions.Regex.IsMatch(ver, @"^\d+\.\d+\.\d+"), "ver=" + ver);

        T.Eq("version suffix strips hash", " v1.1.3", AppInfo.VersionSuffix("1.1.3+bcf662f"));
        T.Eq("version suffix plain", " v1.1.3", AppInfo.VersionSuffix("1.1.3"));
        T.Eq("version suffix empty", "", AppInfo.VersionSuffix(""));
        T.Eq("version suffix null", "", AppInfo.VersionSuffix(null));

        T.Section("StartupArgs");
        var tmp = Path.Combine(Path.GetTempPath(), "zypora-args-" + Guid.NewGuid().ToString("N") + ".md");
        File.WriteAllText(tmp, "# hi");
        var got = StartupArgs.OpenableFiles(new[] { "nope.md", tmp, "" });
        T.Eq("args filter count", 1, got.Count);
        T.Eq("args filter value", tmp, got[0]);
        T.Eq("args none", 0, StartupArgs.OpenableFiles(new[] { "", "nope.md" }).Count);
        File.Delete(tmp);
    }
}

internal static class SettingsTests
{
    public static void Run()
    {
        T.Section("SettingsStore");

        var dir = Path.Combine(Path.GetTempPath(), "zypora-settings-" + Guid.NewGuid().ToString("N"));

        var def = SettingsStore.Load(dir);
        T.Ok("settings default light", !def.DarkMode);
        T.Ok("auto update default on", def.AutoUpdate);

        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "settings.json"), "{\"Theme\":\"dark\"}");
        var oldJson = SettingsStore.Load(dir);
        T.Ok("auto update defaults on for old config", oldJson.AutoUpdate);
        T.Eq("theme survives old config", "dark", oldJson.Theme);

        SettingsStore.Save(dir, new AppSettings { AutoUpdate = false });
        T.Ok("auto update roundtrip off", !SettingsStore.Load(dir).AutoUpdate);

        SettingsStore.Save(dir, new AppSettings { DarkMode = true });
        var loaded = SettingsStore.Load(dir);
        T.Ok("settings reload dark", loaded.DarkMode);

        File.WriteAllText(Path.Combine(dir, "settings.json"), "{ not json");
        var bad = SettingsStore.Load(dir);
        T.Ok("settings invalid json defaults", !bad.DarkMode);

        try { Directory.Delete(dir, true); } catch { }
    }
}

internal static class ThemeTests
{
    public static void Run()
    {
        T.Section("Theme");

        var darkDoc = EditableRenderer.BuildPreview("# H\r\n\r\nplain", theme: RenderTheme.Dark);
        T.Ok("dark doc foreground", ReferenceEquals(darkDoc.Foreground, RenderTheme.Dark.Text));
        var dh = (WpfParagraph)darkDoc.Blocks.FirstBlock!;
        T.Ok("dark heading foreground", ReferenceEquals(dh.Foreground, RenderTheme.Dark.HeadingFg));
        T.Eq("dark heading size", 30.0, dh.FontSize);

        var lightDoc = EditableRenderer.BuildPreview("# H");
        T.Ok("light doc foreground", ReferenceEquals(lightDoc.Foreground, RenderTheme.Light.Text));
        var lh = (WpfParagraph)lightDoc.Blocks.FirstBlock!;
        T.Ok("light heading foreground", ReferenceEquals(lh.Foreground, RenderTheme.Light.HeadingFg));

        var rawDark = EditableRenderer.BuildRaw("x", RenderTheme.Dark);
        T.Ok("raw dark foreground", ReferenceEquals(rawDark.Foreground, RenderTheme.Dark.Text));

        // 深色下恒等依然成立
        var src = "# H\r\n\r\n- a\r\n\r\n```\r\ncode\r\n```";
        T.Eq("dark identity", src, EditableRenderer.ReadSource(EditableRenderer.BuildPreview(src, theme: RenderTheme.Dark)));

        // 三档主题:代码解析 / 标签
        T.Ok("apptheme parse eye", AppThemeCodes.Parse("eye") == AppTheme.Eye);
        T.Ok("apptheme parse dark", AppThemeCodes.Parse("dark") == AppTheme.Dark);
        T.Ok("apptheme parse unknown", AppThemeCodes.Parse("nope") == AppTheme.Light);
        T.Ok("apptheme parse null", AppThemeCodes.Parse(null) == AppTheme.Light);
        T.Ok("apptheme parse case", AppThemeCodes.Parse("EYE") == AppTheme.Eye);
        T.Eq("apptheme code roundtrip", "eye", AppThemeCodes.ToCode(AppTheme.Eye));
        T.Eq("apptheme label eye", "护眼", AppThemeCodes.Label(AppTheme.Eye));
        T.Eq("apptheme label light", "常规", AppThemeCodes.Label(AppTheme.Light));

        // 界面配色
        var light = ChromeTheme.Of(AppTheme.Light);
        var dark = ChromeTheme.Of(AppTheme.Dark);
        var eye = ChromeTheme.Of(AppTheme.Eye);
        T.Eq("chrome light window", (Color)ColorConverter.ConvertFromString("#F5F6F8"), light.WindowBg);
        T.Eq("chrome dark editor bg", (Color)ColorConverter.ConvertFromString("#16181D"), dark.EditorBg);
        T.Eq("chrome eye editor bg", (Color)ColorConverter.ConvertFromString("#C7EDCC"), eye.EditorBg);
        T.Eq("chrome eye panel", (Color)ColorConverter.ConvertFromString("#D6F0D9"), eye.PanelBg);
        T.Ok("chrome editors differ", light.EditorBg != dark.EditorBg && dark.EditorBg != eye.EditorBg && light.EditorBg != eye.EditorBg);
        T.Ok("chrome eye fg readable", eye.Fg != eye.EditorBg && eye.Fg != eye.PanelBg);
        T.Ok("chrome menu colors differ", light.MenuBg != dark.MenuBg && dark.MenuBg != eye.MenuBg && light.MenuBg != eye.MenuBg);
        T.Ok("chrome menu hover differs from bg", eye.MenuHover != eye.MenuBg && dark.MenuHover != dark.MenuBg);

        // 护眼渲染主题
        T.Ok("render theme of eye", ReferenceEquals(RenderTheme.Of(AppTheme.Eye), RenderTheme.Eye));
        var eyeSrc = "# H\r\n\r\n正文 **粗** `码`\r\n\r\n| a | b |\r\n|:--|:--|";
        var eyeDoc = EditableRenderer.BuildPreview(eyeSrc, theme: RenderTheme.Eye);
        T.Ok("eye doc foreground", ReferenceEquals(eyeDoc.Foreground, RenderTheme.Eye.Text));
        T.Eq("eye identity", eyeSrc, EditableRenderer.ReadSource(eyeDoc));
        T.Ok("eye palette differs", !ReferenceEquals(RenderTheme.Eye.Text, RenderTheme.Light.Text)
            && !ReferenceEquals(RenderTheme.Eye.CodeBg, RenderTheme.Light.CodeBg));

        // 设置:旧配置迁移 / 主题往返
        T.Ok("legacy darkmode true", new AppSettings { DarkMode = true }.ResolveTheme() == AppTheme.Dark);
        T.Ok("legacy darkmode false", new AppSettings { DarkMode = false }.ResolveTheme() == AppTheme.Light);
        T.Ok("theme field wins", new AppSettings { DarkMode = true, Theme = "eye" }.ResolveTheme() == AppTheme.Eye);
        T.Ok("invalid theme fallback", new AppSettings { Theme = "weird" }.ResolveTheme() == AppTheme.Light);

        var themeDir = Path.Combine(Path.GetTempPath(), "zypora-theme-" + Guid.NewGuid().ToString("N"));
        SettingsStore.Save(themeDir, new AppSettings { Theme = "eye", DarkMode = false, SkippedVersion = "9.9.9" });
        var themeLoaded = SettingsStore.Load(themeDir);
        T.Ok("theme roundtrip", themeLoaded.ResolveTheme() == AppTheme.Eye && themeLoaded.SkippedVersion == "9.9.9");
        try { Directory.Delete(themeDir, true); } catch { }
    }
}

internal static class TableFitTests
{
    public static void Run()
    {
        T.Section("TableFit");

        var fits = EditableRenderer.FitWidths(new[] { 100.0, 200.0 }, 400);
        T.Ok("fits keeps natural", fits[0] == 100 && fits[1] == 200, fits[0] + "/" + fits[1]);

        var scaled = EditableRenderer.FitWidths(new[] { 600.0, 400.0 }, 500);
        T.Ok("scaled to available", Math.Abs(scaled[0] + scaled[1] - 500) < 0.01, scaled[0] + "+" + scaled[1]);
        T.Ok("keeps ratio", Math.Abs(scaled[0] / scaled[1] - 1.5) < 0.001, scaled[0] + "/" + scaled[1]);

        var tiny = EditableRenderer.FitWidths(new[] { 10000.0, 10.0 }, 100);
        T.Ok("min column width", tiny[1] >= 40, "w=" + tiny[1]);

        var md = "| A | B | C | D | E | F |\r\n|:--|:--|:--|:--|:--|:--|\r\n| 很长的内容一 | 很长的内容二 | 很长的内容三 | 很长的内容四 | 很长的内容五 | 很长的内容六 |";
        var doc = EditableRenderer.BuildPreview(md);
        EditableRenderer.FitContent(doc, 400);

        var row = doc.Blocks.OfType<WpfParagraph>()
            .Select(p => (p.Inlines.OfType<WpfUIC>().FirstOrDefault()?.Child) as FrameworkElement)
            .FirstOrDefault(c => c != null)!;
        T.Ok("table row visual exists", row != null);
        row!.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        T.Ok("row fits available width", row.DesiredSize.Width <= 402, "w=" + row.DesiredSize.Width);

        T.Eq("fit keeps identity", md, EditableRenderer.ReadSource(doc));

        var hidden = doc.Blocks.OfType<WpfParagraph>()
            .SelectMany(p => p.Inlines.OfType<System.Windows.Documents.Run>())
            .Count(r => r.FontSize > 0 && r.FontSize < 0.5);
        T.Ok("hidden runs nearly zero width", hidden >= 2, "count=" + hidden);
    }
}

internal static class UpdateTests
{
    public static void Run()
    {
        T.Section("Update");

        // 版本比较
        T.Ok("newer patch", UpdateService.IsNewer("1.0.3", "1.0.2"));
        T.Ok("same version", !UpdateService.IsNewer("1.0.2", "1.0.2"));
        T.Ok("older version", !UpdateService.IsNewer("1.0.1", "1.0.2"));
        T.Ok("strips build hash", !UpdateService.IsNewer("1.0.2+abc123", "1.0.2"));
        T.Ok("double digit patch", UpdateService.IsNewer("1.0.10", "1.0.9"));
        T.Ok("major bump", UpdateService.IsNewer("2.0", "1.9.9"));
        T.Ok("v prefix", UpdateService.IsNewer("v1.1", "1.0.2"));
        T.Ok("garbage ignored", !UpdateService.IsNewer("abc", "1.0.2"));
        T.Ok("empty ignored", !UpdateService.IsNewer("", "1.0.2"));

        // update.json 解析
        var full = UpdateService.ParseInfo(
            "{\"version\":\"1.0.3\",\"url\":\"https://a/b.zip\",\"url2\":\"https://c/d.zip\",\"sha256\":\"AB\",\"notes\":\"hi\"}");
        T.Ok("parse valid", full != null && full.Version == "1.0.3" && full.Url == "https://a/b.zip"
            && full.Url2 == "https://c/d.zip" && full.Sha256 == "AB" && full.Notes == "hi");
        T.Ok("parse optional missing", UpdateService.ParseInfo("{\"version\":\"1.0.3\",\"url\":\"https://a/b.zip\"}")
            is { Url2: null, Sha256: null });
        T.Ok("parse extra fields", UpdateService.ParseInfo("{\"_comment\":\"x\",\"version\":\"1.0.3\",\"url\":\"https://a/b.zip\"}") != null);
        T.Ok("parse missing version", UpdateService.ParseInfo("{\"url\":\"https://a/b.zip\"}") == null);
        T.Ok("parse missing url", UpdateService.ParseInfo("{\"version\":\"1.0.3\"}") == null);
        T.Ok("parse broken json", UpdateService.ParseInfo("{ oops") == null);
        T.Ok("parse empty", UpdateService.ParseInfo("") == null);
        T.Ok("parse non-object", UpdateService.ParseInfo("[1,2]") == null);

        // 候选源顺序
        var urls = UpdateService.CandidateUrls("https://mine/update.json");
        T.Ok("primary source first", urls.Count >= 2 && urls[0] == "https://mine/update.json", string.Join("|", urls));
        T.Ok("fallbacks present", urls.Any(u => u.Contains("jsdelivr")) && urls.Any(u => u.Contains("raw.githubusercontent")));
        var noPrimary = UpdateService.CandidateUrls("");
        T.Ok("empty primary filtered", !noPrimary.Contains("https://mine/update.json") && noPrimary.All(u => !string.IsNullOrWhiteSpace(u)));

        // 多来源取版本最高者(防止 CDN 缓存旧版本挡住新版本)
        var best = UpdateService.PickBest(new UpdateInfo?[]
        {
            new UpdateInfo { Version = "1.2.0", Url = "https://new" },
            new UpdateInfo { Version = "1.1.3", Url = "https://old" },
            null,
        });
        T.Eq("pick best version", "1.2.0", best?.Version);
        T.Eq("pick best url", "https://new", best?.Url);
        T.Eq("pick best single", "1.0.1", UpdateService.PickBest(new UpdateInfo?[] { null, new UpdateInfo { Version = "1.0.1", Url = "https://a" } })?.Version);
        T.Ok("pick best none", UpdateService.PickBest(new UpdateInfo?[] { null }) == null);
        T.Eq("pick best keeps first on tie", "https://first", UpdateService.PickBest(new UpdateInfo?[]
        {
            new UpdateInfo { Version = "1.2.0", Url = "https://first" },
            new UpdateInfo { Version = "1.2.0", Url = "https://second" },
        })?.Url);

        // 临时目录名安全(不含路径分隔符)
        var seg = Path.GetFileName(UpdateService.TempDir("1.0.3/../../evil"));
        T.Ok("temp dir sanitized", seg.Length > 0 && !seg.Contains('/') && !seg.Contains('\\'), seg);

        // SHA-256 校验
        var shaDir = Path.Combine(Path.GetTempPath(), "zypora-sha-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(shaDir);
        var shaFile = Path.Combine(shaDir, "a.txt");
        File.WriteAllText(shaFile, "hello");
        var hash = UpdateService.Sha256OfFile(shaFile);
        T.Ok("sha256 length", hash.Length == 64, hash);
        T.Ok("sha256 matches upper", UpdateService.VerifySha256(shaFile, hash.ToUpperInvariant()));
        T.Ok("sha256 mismatch", !UpdateService.VerifySha256(shaFile, new string('0', 64)));
        T.Ok("sha256 missing file", !UpdateService.VerifySha256(Path.Combine(shaDir, "nope.txt"), hash));

        // 自我替换(全部在临时目录内)
        var root = Path.Combine(Path.GetTempPath(), "zypora-apply-" + Guid.NewGuid().ToString("N"));
        var app = Path.Combine(root, "app");
        var ext = Path.Combine(root, "extract");
        Directory.CreateDirectory(Path.Combine(app, "assets"));
        Directory.CreateDirectory(Path.Combine(ext, "LatoFont"));
        File.WriteAllText(Path.Combine(app, "Zypora.exe"), "old-exe");
        File.WriteAllText(Path.Combine(app, "assets", "keep.png"), "keep");
        File.WriteAllText(Path.Combine(app, "user.txt"), "mine");
        File.WriteAllText(Path.Combine(ext, "Zypora.exe"), "new-exe");
        File.WriteAllText(Path.Combine(ext, "LatoFont", "lato.txt"), "font");
        File.WriteAllText(Path.Combine(ext, "使用说明.md"), "doc");

        var applied = UpdateService.ApplyUpdate(app, ext);
        T.Ok("apply success", applied.Success, applied.Error);
        T.Eq("exe replaced", "new-exe", File.ReadAllText(Path.Combine(app, "Zypora.exe")));
        T.Eq("backup has old exe", "old-exe", File.ReadAllText(Path.Combine(app, "Zypora.exe.bak")));
        T.Eq("font updated", "font", File.ReadAllText(Path.Combine(app, "LatoFont", "lato.txt")));
        T.Eq("doc updated", "doc", File.ReadAllText(Path.Combine(app, "使用说明.md")));
        T.Eq("assets preserved", "keep", File.ReadAllText(Path.Combine(app, "assets", "keep.png")));
        T.Eq("user file preserved", "mine", File.ReadAllText(Path.Combine(app, "user.txt")));
        T.Ok("no staged file left", !File.Exists(Path.Combine(app, "Zypora.exe.new")));

        File.WriteAllText(Path.Combine(ext, "Zypora.exe"), "newer-exe");
        var applied2 = UpdateService.ApplyUpdate(app, ext);
        T.Ok("apply twice", applied2.Success, applied2.Error);
        T.Eq("second replace", "newer-exe", File.ReadAllText(Path.Combine(app, "Zypora.exe")));
        T.Eq("backup refreshed", "new-exe", File.ReadAllText(Path.Combine(app, "Zypora.exe.bak")));

        var emptyExtract = Path.Combine(root, "empty");
        Directory.CreateDirectory(emptyExtract);
        var bad = UpdateService.ApplyUpdate(app, emptyExtract);
        T.Ok("apply fails without exe", !bad.Success && bad.Error != null);

        UpdateService.CleanupBackup(app);
        T.Ok("backup cleaned", !File.Exists(Path.Combine(app, "Zypora.exe.bak")));

        // 命令行参数
        T.Ok("no-update-check flag", StartupArgs.HasNoUpdateCheck(new[] { "--no-update-check" }));
        T.Ok("flag case insensitive", StartupArgs.HasNoUpdateCheck(new[] { "--NO-UPDATE-CHECK" }));
        T.Ok("flag absent by default", !StartupArgs.HasNoUpdateCheck(new[] { "a.md" }));

        // 跳过版本持久化
        var setDir = Path.Combine(Path.GetTempPath(), "zypora-set-" + Guid.NewGuid().ToString("N"));
        SettingsStore.Save(setDir, new AppSettings { DarkMode = true, SkippedVersion = "1.0.3" });
        var loaded = SettingsStore.Load(setDir);
        T.Ok("settings roundtrip skip", loaded.DarkMode && loaded.SkippedVersion == "1.0.3");
        SettingsStore.Save(setDir, new AppSettings());
        T.Ok("settings skip defaults null", SettingsStore.Load(setDir).SkippedVersion == null);

        // 更新完成提示:changelog 解析与优先级
        var withChangelog = UpdateService.ParseInfo(
            "{\"version\":\"1.1.2\",\"url\":\"https://a/b.zip\",\"changelog\":\"新增 A\\n修复 B\",\"notes\":\"简述\"}");
        T.Ok("parse changelog", withChangelog?.Changelog == "新增 A\n修复 B", withChangelog?.Changelog);
        T.Ok("changelog preferred", withChangelog?.ChangelogOrNotes == "新增 A\n修复 B");
        var notesOnly = UpdateService.ParseInfo("{\"version\":\"1.1.2\",\"url\":\"https://a/b.zip\",\"notes\":\"简述\"}");
        T.Ok("changelog falls back to notes", notesOnly?.ChangelogOrNotes == "简述");
        var neither = UpdateService.ParseInfo("{\"version\":\"1.1.2\",\"url\":\"https://a/b.zip\"}");
        T.Ok("no notes/changelog yields null", neither != null && neither.ChangelogOrNotes == null);

        // 更新完成提示:待读文件往返
        var pendDir = Path.Combine(Path.GetTempPath(), "zypora-pend-" + Guid.NewGuid().ToString("N"));
        T.Ok("pending missing is null", UpdateService.ConsumePendingInfo(pendDir) == null);
        UpdateService.WritePendingInfo(pendDir, "1.1.2", "新增:主题\n修复:菜单");
        T.Ok("pending file written", File.Exists(UpdateService.PendingInfoPath(pendDir)));
        var pend = UpdateService.ConsumePendingInfo(pendDir);
        T.Ok("pending consumed", pend != null && pend.Version == "1.1.2" && pend.Text == "新增:主题\n修复:菜单", pend?.Text);
        T.Ok("pending file deleted after consume", !File.Exists(UpdateService.PendingInfoPath(pendDir)));
        T.Ok("pending consumed once", UpdateService.ConsumePendingInfo(pendDir) == null);

        File.WriteAllText(UpdateService.PendingInfoPath(pendDir), "{ broken");
        T.Ok("pending corrupt is null", UpdateService.ConsumePendingInfo(pendDir) == null);
        T.Ok("pending corrupt file removed", !File.Exists(UpdateService.PendingInfoPath(pendDir)));

        // GitHub Release 解析(自动跟随最新 Release)
        var rel = UpdateService.ParseRelease(
            "{\"tag_name\":\"v1.1.3\",\"draft\":false,\"prerelease\":false,\"body\":\"新增 A\\n修复 B\",\"assets\":[" +
            "{\"name\":\"Zypora-win-x64.zip\",\"browser_download_url\":\"https://github.com/x/y/releases/download/v1.1.3/Zypora-win-x64.zip\",\"digest\":\"sha256:abc123\"}]}");
        T.Ok("release parsed", rel != null && rel.Version == "1.1.3", rel?.Version);
        T.Ok("release url", rel?.Url.EndsWith("Zypora-win-x64.zip") == true, rel?.Url);
        T.Ok("release sha from digest", rel?.Sha256 == "abc123", rel?.Sha256);
        T.Ok("release body as changelog", rel?.Changelog == "新增 A\n修复 B", rel?.Changelog);

        var relNoAsset = UpdateService.ParseRelease("{\"tag_name\":\"v1.1.3\",\"assets\":[]}");
        T.Ok("release without asset ignored", relNoAsset == null);
        var relDraft = UpdateService.ParseRelease("{\"tag_name\":\"v1.1.4\",\"draft\":true,\"assets\":[{\"name\":\"Zypora-win-x64.zip\",\"browser_download_url\":\"https://a/b.zip\"}]}");
        T.Ok("draft ignored", relDraft == null);
        var relPre = UpdateService.ParseRelease("{\"tag_name\":\"v1.2.0\",\"prerelease\":true,\"assets\":[{\"name\":\"Zypora-win-x64.zip\",\"browser_download_url\":\"https://a/b.zip\"}]}");
        T.Ok("prerelease ignored", relPre == null);
        T.Ok("release broken json", UpdateService.ParseRelease("{ oops") == null);
        T.Ok("release no tag", UpdateService.ParseRelease("{\"assets\":[]}") == null);
        var relNoDigest = UpdateService.ParseRelease("{\"tag_name\":\"v2.0\",\"assets\":[{\"name\":\"Zypora-win-x64.zip\",\"browser_download_url\":\"https://a/b.zip\"}]}");
        T.Ok("release without digest ok", relNoDigest != null && relNoDigest.Sha256 == null && relNoDigest.Changelog == null, relNoDigest?.Sha256);
        T.Ok("release tag without v", UpdateService.ParseRelease("{\"tag_name\":\"1.1.3\",\"assets\":[{\"name\":\"Zypora-win-x64.zip\",\"browser_download_url\":\"https://a/b.zip\"}]}")?.Version == "1.1.3");

        try { Directory.Delete(pendDir, true); } catch { }

        try { Directory.Delete(root, true); } catch { }
        try { Directory.Delete(shaDir, true); } catch { }
        try { Directory.Delete(setDir, true); } catch { }
    }
}

internal static class WindowTests
{
    private static object? Call(object target, string name, params object?[] args)
        => target.GetType()
            .GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!
            .Invoke(target, args);

    private static T Get<T>(object target, string name)
        => (T)target.GetType()
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!
            .GetValue(target)!;

    private static void Set(object target, string name, object? value)
        => target.GetType()
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!
            .SetValue(target, value);

    private static string Source(object w) => (string)Call(w, "GetSourceText")!;

    private static bool ContainsNamedBorder(DependencyObject? node, string name)
    {
        if (node == null) return false;
        if (node is Border b && b.Name == name) return true;
        foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(node))
        {
            if (ContainsNamedBorder(child as DependencyObject, name)) return true;
        }
        return false;
    }

    private static bool PumpUntil(Func<bool> cond, int timeoutMs)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            if (cond()) return true;
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }
        return cond();
    }

    public static void Run()
    {
        T.Section("UpdateWindow");

        var info = new UpdateInfo { Version = "1.2.3", Url = "https://x/y.zip", Notes = "新增 A" };
        var uw = new UpdateWindow(info, AppContext.BaseDirectory, "1.2.2", AppTheme.Dark);
        T.Eq("update notes visible", Visibility.Visible, ((FrameworkElement)uw.FindName("NotesBox")).Visibility);
        T.Eq("update notes text", "新增 A", ((TextBlock)uw.FindName("NotesText")).Text);
        T.Eq("update headline", "发现新版本 v1.2.3(当前 v1.2.2)", ((TextBlock)uw.FindName("HeadlineText")).Text);
        T.Eq("update window dark themed", ChromeTheme.Of(AppTheme.Dark).Fg,
            ((SolidColorBrush)uw.Resources["Br.Fg"]).Color);
        uw.Close();

        var empty = new UpdateWindow(new UpdateInfo { Version = "1.2.3", Url = "https://x/y.zip" },
            AppContext.BaseDirectory, "1.2.2");
        T.Eq("update notes hidden when empty", Visibility.Collapsed,
            ((FrameworkElement)empty.FindName("NotesBox")).Visibility);
        empty.Close();

        var changelog = new UpdateWindow(new UpdateInfo { Version = "1.2.3", Url = "https://x/y.zip", Changelog = "修复 B" },
            AppContext.BaseDirectory, "1.2.2");
        T.Eq("update falls back to changelog", "修复 B", ((TextBlock)changelog.FindName("NotesText")).Text);
        changelog.Close();

        var temp = Path.Combine(Path.GetTempPath(), "zypora-uw-" + Guid.NewGuid().ToString("N"));
        var readyInfo = new UpdateInfo { Version = "9.9.9", Url = "https://x/y.zip" };
        var center = new UpdateCenter(
            check: _ => Task.FromResult<UpdateInfo?>(readyInfo),
            download: (i, dest, p, ct) =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.WriteAllText(dest, "zip");
                return Task.FromResult(true);
            },
            tempDir: v => Path.Combine(temp, v));
        T.Ok("update center primed", center.EnsureReadyAsync(readyInfo, null, CancellationToken.None).GetAwaiter().GetResult());
        var readyWin = new UpdateWindow(readyInfo, AppContext.BaseDirectory, "1.0.0", AppTheme.Dark, center);
        var readyProp = typeof(UpdateWindow).GetProperty("IsUpdateReady",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        T.Ok("update window sees ready package", readyProp?.GetValue(readyWin) as bool? == true);
        readyWin.Close();
        try { Directory.Delete(temp, true); } catch { }

        T.Section("MainWindow");

        var w = new MainWindow();
        var welcome = Source(w);
        T.Ok("welcome not dirty", !(bool)Call(w, "HasUnsavedChanges")!);
        T.Eq("window title", "Zypora", w.Title);
        T.Ok("new window is untitled",
            typeof(MainWindow).GetField("_currentFile", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(w) == null);

        var editingShortcut = typeof(MainWindow).GetMethod("IsEditingShortcut",
            BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
        T.Ok("cell text blocks bold shortcut", (bool)editingShortcut.Invoke(null, new object[] { Key.B, true, false })!);
        T.Ok("cell text allows save shortcut", !(bool)editingShortcut.Invoke(null, new object[] { Key.S, true, false })!);
        T.Ok("cell text allows open shortcut", !(bool)editingShortcut.Invoke(null, new object[] { Key.O, true, false })!);
        T.Ok("cell text blocks code shortcut", (bool)editingShortcut.Invoke(null, new object[] { Key.K, true, false })!);
        T.Ok("cell text blocks table shortcut", (bool)editingShortcut.Invoke(null, new object[] { Key.T, true, true })!);

        var saveDialog = (Microsoft.Win32.SaveFileDialog)typeof(MainWindow)
            .GetMethod("CreateSaveDialog", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!
            .Invoke(null, null)!;
        T.Eq("save dialog prompts naming", "保存文档 — 请输入文件名", saveDialog.Title);
        T.Eq("save dialog default ext", "md", saveDialog.DefaultExt);
        T.Ok("save dialog adds extension", saveDialog.AddExtension);
        T.Eq("save dialog default name", "未命名.md", saveDialog.FileName);
        T.Ok("save dialog markdown filter", saveDialog.Filter.Contains("*.md"));

        var settingsButton = (Button)w.FindName("SettingsMenuButton");
        T.Ok("toolbar button no focus dotted rect", settingsButton.FocusVisualStyle == null);
        var settingsMenu = settingsButton.ContextMenu;
        T.Ok("settings menu exists", settingsMenu != null);
        T.Ok("settings menu is flat (no nested submenu)",
            !settingsMenu!.Items.OfType<MenuItem>().Any(m => m.Name == "UpdateManageItem"));
        var autoItem = settingsMenu.Items.OfType<MenuItem>().FirstOrDefault(m => m.Name == "AutoUpdateItem");
        T.Ok("auto update top-level checkable", autoItem?.IsCheckable == true);
        T.Ok("check update top-level", settingsMenu.Items.OfType<MenuItem>().Any(m => m.Name == "CheckUpdateItem"));

        var menuStyle = w.FindResource(typeof(MenuItem)) as Style;
        var menuTemplate = menuStyle?.Setters.OfType<Setter>()
            .FirstOrDefault(s => s.Property == Control.TemplateProperty)?.Value as ControlTemplate;
        T.Ok("menu style template exists", menuTemplate != null);
        var templateRoot = menuTemplate?.LoadContent() as DependencyObject;
        T.Ok("menu template has toggle switch track", ContainsNamedBorder(templateRoot, "SwitchTrack"));

        var toolbarPanel = (Panel)settingsButton.Parent;
        var updateBadge = (FrameworkElement)w.FindName("UpdateStatusBadge");
        int gearIdx = toolbarPanel.Children.IndexOf(settingsButton);
        int badgeIdx = toolbarPanel.Children.IndexOf(updateBadge);
        T.Ok("status badge floats outside toolbar", gearIdx >= 0 && badgeIdx < 0);

        Call(w, "ClearDocument", true);
        T.Ok("cleared empty not dirty", !(bool)Call(w, "HasUnsavedChanges")!);

        var undo = Get<UndoCoordinator>(w, "_undo");
        var restored = undo.Undo("", 0);
        T.Ok("clear undo available", restored != null);
        Call(w, "ApplyCommandText", restored!.Value.Text, restored.Value.Caret);
        T.Eq("undo restores welcome text", welcome, Source(w));
        T.Ok("restored welcome not dirty", !(bool)Call(w, "HasUnsavedChanges")!);

        Call(w, "ApplyCommandText", welcome + "x", welcome.Length + 1);
        T.Ok("typed text is dirty", (bool)Call(w, "HasUnsavedChanges")!);

        var findBar = (FrameworkElement)w.FindName("FindBar");
        var editor = (RichTextBox)w.FindName("Editor");
        T.Ok("editor enables document UIElements", editor.IsDocumentEnabled);

        var welcomeTablePara = editor.Document.Blocks.OfType<WpfParagraph>()
            .First(p => p.Inlines.OfType<WpfUIC>().Any(i => i.Child is Border));
        var welcomeRow = (Border)welcomeTablePara.Inlines.OfType<WpfUIC>().First(i => i.Child is Border).Child!;
        var welcomeCell0 = (Border)((Grid)welcomeRow.Child).Children[0];
        var cellInfo0 = (TableCellInfo)welcomeCell0.Tag;
        var copyPopup = w.FindName("TableCellCopyPopup") as System.Windows.Controls.Primitives.Popup;
        T.Ok("table copy popup removed", copyPopup == null);
        var isCellText = typeof(MainWindow).GetMethod("IsTableCellText",
            BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
        T.Ok("cell text control detected", (bool)isCellText.Invoke(null, new object[] { welcomeCell0.Child })!);
        T.Ok("editor is not cell text", !(bool)isCellText.Invoke(null, new object[] { editor })!);

        var rtbCell0 = (RichTextBox)welcomeCell0.Child;
        var rtbCell1 = (RichTextBox)((Border)((Grid)welcomeRow.Child).Children[1]).Child;
        rtbCell0.Selection.Select(rtbCell0.Document.ContentStart, rtbCell0.Document.ContentEnd);
        T.Ok("cell0 selection non-empty", !rtbCell0.Selection.IsEmpty);
        Call(w, "SetActiveCellTextBox", rtbCell0);
        Call(w, "SetActiveCellTextBox", rtbCell1);
        T.Ok("switching active cell clears old cell selection", rtbCell0.Selection.IsEmpty);
        Call(w, "SelectTableCellRange", cellInfo0, cellInfo0);
        T.Eq("selected single table cell text", "功能",
            typeof(MainWindow).GetProperty("SelectedTableText", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(w) as string);
        var cellInfoLast = cellInfo0.TableCells[^1];
        Call(w, "SelectTableCellRange", cellInfo0, cellInfoLast);
        T.Eq("selected multi table cell text", "功能\t快捷键\r\n查找\tCtrl+F\r\n替换\tCtrl+H\r\n加粗\tCtrl+B",
            typeof(MainWindow).GetProperty("SelectedTableText", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(w) as string);

        // 左键按下后拖动:锚点必须保持,范围随扫过的单元格扩展
        Call(w, "ClearTableSelection");
        Call(w, "BeginTableDrag", cellInfo0);
        T.Eq("drag starts with anchor cell", "功能",
            typeof(MainWindow).GetProperty("SelectedTableText", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(w) as string);
        Call(w, "ExtendTableDrag", cellInfoLast);
        T.Eq("drag extends over swept cells", "功能\t快捷键\r\n查找\tCtrl+F\r\n替换\tCtrl+H\r\n加粗\tCtrl+B",
            typeof(MainWindow).GetProperty("SelectedTableText", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(w) as string);
        Call(w, "ExtendTableDrag", cellInfo0);
        T.Eq("drag can shrink back", "功能",
            typeof(MainWindow).GetProperty("SelectedTableText", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(w) as string);
        Call(w, "ClearTableSelection");
        Call(w, "EndTableDrag");
        Call(w, "ExtendTableDrag", cellInfoLast);
        T.Eq("drag needs anchor", "",
            typeof(MainWindow).GetProperty("SelectedTableText", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(w) as string ?? "");

        var toColorRef = typeof(MainWindow).Assembly.GetType("Zypora.ThemeNative")!
            .GetMethod("ToColorRef", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
        T.Eq("colorref byte order", 0x563412, (int)toColorRef.Invoke(null, new object[] { Color.FromRgb(0x12, 0x34, 0x56) })!);

        Call(w, "ShowFind", false);
        T.Eq("find bar shown", Visibility.Visible, findBar.Visibility);
        Call(w, "EnterReadingMode");
        T.Eq("reading hides find bar", Visibility.Collapsed, findBar.Visibility);
        var readingChrome = System.Windows.Shell.WindowChrome.GetWindowChrome(w);
        T.Ok("reading chrome rounded",
            readingChrome != null && (readingChrome.GlassFrameThickness.Left > 0 || readingChrome.CornerRadius.TopLeft > 0));
        Call(w, "ExitReadingMode");
        T.Eq("reading restores find bar", Visibility.Visible, findBar.Visibility);
        T.Eq("reading restores window style", WindowStyle.SingleBorderWindow, w.WindowStyle);
        T.Ok("reading chrome cleared", System.Windows.Shell.WindowChrome.GetWindowChrome(w) == null);

        Call(w, "ClearDocument", true);
        Call(w, "ApplyCommandText", "cat catalog cat", 0);

        var findBox = (TextBox)w.FindName("FindBox");
        var replaceBox = (TextBox)w.FindName("ReplaceBox");
        findBox.Text = "cat";
        replaceBox.Text = "catX";
        Call(w, "RecomputeMatches");
        Set(w, "_matchIndex", 0);
        Call(w, "SelectMatch", 0);
        T.Eq("select match keeps selection", "cat", editor.Selection.Text);

        Call(w, "ReplaceCurrent");
        T.Eq("replace uses query and advances", "catX catalog cat", Source(w));
        T.Eq("replace leaves next match selected", "cat", editor.Selection.Text);
        Call(w, "ReplaceCurrent");
        T.Eq("replace advances again", "catX catXalog cat", Source(w));
        Call(w, "ReplaceCurrent");
        T.Eq("replace never loops", "catX catXalog catX", Source(w));

        Call(w, "CloseFind");
        Call(w, "SuppressClosingPrompt");
        w.Close();

        var dir = Path.Combine(Path.GetTempPath(), "zypora-win-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "doc.md");
        File.WriteAllText(file, "alpha");

        var w2 = new MainWindow();
        Call(w2, "LoadFile", file);
        T.Eq("external: loaded", "alpha", Source(w2));

        Call(w2, "ApplyExternalChange", "beta");
        T.Eq("external: auto reload", "beta", Source(w2));
        T.Ok("external: reload not dirty", !(bool)Call(w2, "HasUnsavedChanges")!);

        Call(w2, "ApplyCommandText", "local edit", 3);
        T.Ok("external: local dirty", (bool)Call(w2, "HasUnsavedChanges")!);

        Call(w2, "ApplyExternalChange", "gamma");
        T.Eq("external: conflict keeps local", "local edit", Source(w2));
        T.Ok("external: conflict still dirty", (bool)Call(w2, "HasUnsavedChanges")!);
        var hint = (FrameworkElement)w2.FindName("FileStatusText");
        T.Eq("external: conflict hint", Visibility.Visible, hint.Visibility);
        T.Eq("external: conflict hint text", "文件已在外部修改,保存将覆盖", ((TextBlock)hint).Text);

        Call(w2, "ApplyExternalChange", "local edit");
        T.Eq("external: same content clears hint", Visibility.Collapsed, hint.Visibility);

        Call(w2, "ApplyExternalDeleted");
        T.Eq("external: deleted hint text", "文件已被删除,保存将重新创建", ((TextBlock)hint).Text);

        Call(w2, "SuppressClosingPrompt");
        w2.Close();

        var w3 = new MainWindow();
        Call(w3, "LoadFile", file);
        File.WriteAllText(file, "outside");
        T.Ok("external: watcher reloads ui", PumpUntil(() => Source(w3) == "outside", 4000), Source(w3));
        Call(w3, "SuppressClosingPrompt");
        w3.Close();

        try { Directory.Delete(dir, true); } catch { }
    }
}

internal static class TableClipboardTests
{
    public static void Run()
    {
        T.Section("TableClipboard");

        T.Eq("cell text trims", "加粗", TableClipboard.CellText("  加粗  "));
        T.Eq("cell text empty", "", TableClipboard.CellText("   "));
        T.Eq("cell text plain", "Ctrl+F", TableClipboard.CellText("Ctrl+F"));
        T.Eq("cell text strips inline code", "Hcg.Common/DVRMonitorHelper.cs",
            TableClipboard.CellText(" `Hcg.Common/DVRMonitorHelper.cs` "));
        T.Eq("cell text strips mixed inline markdown", "弹窗封装 ShowErrorNotifier 与 加粗",
            TableClipboard.CellText("弹窗封装 `ShowErrorNotifier` 与 **加粗**"));

        var lines = new[] { "| 功能 | 快捷键 |", "|:--|:--|", "| 查找 | `Ctrl+F` |", "| **加粗** |  |" };
        T.Ok("clipboard parse", TableParser.TryParse(lines, 0, out var model, out _));
        T.Eq("table text tsv", "功能\t快捷键\r\n查找\tCtrl+F\r\n加粗\t", TableClipboard.TableText(model));
        T.Eq("row text tsv", "查找\tCtrl+F", TableClipboard.RowText(model, 1));
        T.Eq("range text single cell", "Ctrl+F", TableClipboard.RangeText(model, 1, 1, 1, 1));
        T.Eq("range text subtable", "功能\t快捷键\r\n查找\tCtrl+F", TableClipboard.RangeText(model, 0, 1, 0, 1));
        T.Eq("convert selection table to tsv",
            "功能\t快捷键\r\n查找\tCtrl+F",
            TableClipboard.ConvertSelectionText("| 功能 | 快捷键 |\r\n|:--|:--|\r\n| 查找 | `Ctrl+F` |"));

        var doc = EditableRenderer.BuildPreview("| A | B |\r\n|:--|:--|\r\n| 1 | 2 |");
        var para = doc.Blocks.OfType<WpfParagraph>().First(p => p.Inlines.OfType<WpfUIC>().Any());
        var rowVisual = (System.Windows.Controls.Border)((WpfUIC)para.Inlines.OfType<WpfUIC>().First()).Child!;
        T.Ok("row tag preserves widths array", rowVisual.Tag is double[]);
        T.Ok("row menu exists", rowVisual.ContextMenu != null);
        T.Eq("row menu count", 2, rowVisual.ContextMenu!.Items.Count);
        T.Eq("row menu first", "复制整行", ((System.Windows.Controls.MenuItem)rowVisual.ContextMenu.Items[0]).Header);
        T.Eq("row menu second", "复制整个表格", ((System.Windows.Controls.MenuItem)rowVisual.ContextMenu.Items[1]).Header);

        T.Ok("row hit-test background", rowVisual.Background != null);
        var cellVisual = (System.Windows.Controls.Border)((System.Windows.Controls.Grid)rowVisual.Child).Children[0];
        T.Ok("cell hit-test background", cellVisual.Background != null);
        T.Ok("cell tag has TableCellInfo", cellVisual.Tag is TableCellInfo { RowIndex: 0, ColumnIndex: 0 });
        T.Ok("cell text is selectable control", cellVisual.Child is System.Windows.Controls.Primitives.TextBoxBase);
        var cellRtb = cellVisual.Child as RichTextBox;
        T.Ok("cell text is read-only", cellRtb?.IsReadOnly == true);
        T.Ok("cell text keeps highlight when menu opens", cellRtb?.IsInactiveSelectionHighlightEnabled == true);
        var cellRange = new WpfRange(cellRtb!.Document.ContentStart, cellRtb.Document.ContentEnd);
        T.Eq("cell text content", "A", cellRange.Text.Trim());
        cellRtb.Selection.Select(cellRtb.Document.ContentStart, cellRtb.Document.ContentEnd);
        T.Ok("cell copy available with text selection",
            System.Windows.Input.ApplicationCommands.Copy.CanExecute(null, cellRtb));
        cellRtb.Selection.Select(cellRtb.Document.ContentStart, cellRtb.Document.ContentStart);
        T.Ok("cell copy disabled without selection",
            !System.Windows.Input.ApplicationCommands.Copy.CanExecute(null, cellRtb));
        T.Ok("cell menu exists", cellVisual.ContextMenu != null);
        T.Eq("cell menu count", 3, cellVisual.ContextMenu!.Items.Count);
        T.Eq("cell menu first", "复制单元格", ((System.Windows.Controls.MenuItem)cellVisual.ContextMenu.Items[0]).Header);
        T.Eq("cell menu second", "复制整行", ((System.Windows.Controls.MenuItem)cellVisual.ContextMenu.Items[1]).Header);
        T.Eq("cell menu third", "复制整个表格", ((System.Windows.Controls.MenuItem)cellVisual.ContextMenu.Items[2]).Header);
        T.Ok("cell text menu exists", cellRtb.ContextMenu != null);
        T.Eq("cell text menu count", 4, cellRtb.ContextMenu!.Items.Count);
        T.Eq("cell text menu first", "复制选中文字", ((System.Windows.Controls.MenuItem)cellRtb.ContextMenu.Items[0]).Header);
    }
}

internal static class ExternalFileChangeTests
{
    private static bool WaitUntil(Func<bool> cond, int timeoutMs)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            if (cond()) return true;
            System.Threading.Thread.Sleep(50);
        }
        return cond();
    }

    public static void Run()
    {
        T.Section("ExternalFileChange");

        T.Eq("decide ignore equal", ExternalFileDecision.Ignore, ExternalFileChange.Decide("a", "a", true));
        T.Eq("decide ignore lf vs crlf", ExternalFileDecision.Ignore, ExternalFileChange.Decide("a\nb\n", "a\r\nb\r\n", true));
        T.Eq("decide reload clean", ExternalFileDecision.Reload, ExternalFileChange.Decide("b", "a", false));
        T.Eq("decide conflict dirty", ExternalFileDecision.Conflict, ExternalFileChange.Decide("b", "a", true));

        var dir = Path.Combine(Path.GetTempPath(), "zypora-ext-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "doc.md");
        File.WriteAllText(path, "one");

        var events = new List<(FileChangeKind Kind, string? Text)>();
        var gate = new object();
        int Count() { lock (gate) return events.Count; }
        (FileChangeKind Kind, string? Text) Last() { lock (gate) return events[^1]; }

        using var mon = new FileChangeMonitor(path,
            () => File.Exists(path) ? File.ReadAllText(path) : null,
            (kind, text) => { lock (gate) events.Add((kind, text)); });

        T.Eq("monitor baseline", "one", mon.DiskText);

        File.WriteAllText(path, "two");
        T.Ok("monitor external write", WaitUntil(() => Count() == 1, 3000), "count=" + Count());
        T.Eq("monitor external kind", FileChangeKind.Modified, Last().Kind);
        T.Eq("monitor external text", "two", Last().Text);

        mon.UpdateDiskText("two");
        File.WriteAllText(path, "two");
        T.Ok("monitor own write ignored", !WaitUntil(() => Count() > 1, 800), "count=" + Count());

        var swap = Path.Combine(dir, "swap.tmp");
        File.WriteAllText(swap, "three");
        File.Move(swap, path, true);
        T.Ok("monitor atomic replace", WaitUntil(() => Count() == 2, 3000), "count=" + Count());
        T.Eq("monitor replace text", "three", Last().Text);

        mon.UpdateDiskText("three");
        File.Delete(path);
        T.Ok("monitor delete", WaitUntil(() => Count() == 3, 3000), "count=" + Count());
        T.Eq("monitor delete kind", FileChangeKind.Deleted, Last().Kind);

        File.WriteAllText(path, "four");
        T.Ok("monitor recreate", WaitUntil(() => Count() == 4, 3000), "count=" + Count());
        T.Eq("monitor recreate text", "four", Last().Text);

        mon.Dispose();
        File.WriteAllText(path, "five");
        T.Ok("monitor dispose stops", !WaitUntil(() => Count() > 4, 800), "count=" + Count());

        try { Directory.Delete(dir, true); } catch { }
    }
}

internal static class UpdateCenterTests
{
    private static bool WaitUntil(Func<bool> cond, int timeoutMs)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            if (cond()) return true;
            System.Threading.Thread.Sleep(25);
        }
        return cond();
    }

    private static UpdateInfo Info(string version) => new() { Version = version, Url = "https://x/y.zip" };

    private static void CreateZip(string path, string entryName, string content)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        using var fs = File.Create(path);
        using var za = new System.IO.Compression.ZipArchive(fs, System.IO.Compression.ZipArchiveMode.Create);
        var entry = za.CreateEntry(entryName);
        using var w = new StreamWriter(entry.Open());
        w.Write(content);
    }

    public static void Run()
    {
        T.Section("UpdateCenter");
        var root = Path.Combine(Path.GetTempPath(), "zypora-center-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        // 新版本 → 后台下载一次 → 就绪
        int downloads = 0;
        var info = Info("9.0.1");
        var center = new UpdateCenter(
            check: _ => Task.FromResult<UpdateInfo?>(info),
            download: (i, dest, p, ct) =>
            {
                downloads++;
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.WriteAllText(dest, "zip");
                p?.Report(1);
                return Task.FromResult(true);
            },
            tempDir: v => Path.Combine(root, "u", v));

        center.StartBackground("9.0.0", new AppSettings()).GetAwaiter().GetResult();
        T.Ok("center ready after prefetch", WaitUntil(() => center.IsReady, 3000), "downloads=" + downloads);
        T.Eq("center downloads once", 1, downloads);
        T.Eq("center ready version", "9.0.1", center.ReadyInfo?.Version);
        T.Ok("center ready file", File.Exists(Path.Combine(root, "u", "9.0.1", UpdateService.ZipName)));
        T.Ok("ensure ready reuses package", center.EnsureReadyAsync(info, null, CancellationToken.None).GetAwaiter().GetResult());
        T.Eq("center still one download", 1, downloads);

        // 同版本 / 旧版本不下载
        downloads = 0;
        var same = new UpdateCenter(
            check: _ => Task.FromResult<UpdateInfo?>(Info("9.0.1")),
            download: (i, dest, p, ct) => { downloads++; return Task.FromResult(true); },
            tempDir: v => Path.Combine(root, "u2", v));
        same.StartBackground("9.0.1", new AppSettings()).GetAwaiter().GetResult();
        T.Ok("center ignores same version", !same.IsReady && downloads == 0);

        // 跳过此版本不预下载
        downloads = 0;
        var skipped = new UpdateCenter(
            check: _ => Task.FromResult<UpdateInfo?>(Info("9.0.2")),
            download: (i, dest, p, ct) => { downloads++; return Task.FromResult(true); },
            tempDir: v => Path.Combine(root, "u3", v));
        skipped.StartBackground("9.0.1", new AppSettings { SkippedVersion = "9.0.2" }).GetAwaiter().GetResult();
        T.Ok("center respects skipped version", !skipped.IsReady && downloads == 0);

        // 临时目录已有校验通过的同版本包 → 直接就绪
        downloads = 0;
        var cachedInfo = Info("9.0.3");
        var cachedZip = Path.Combine(root, "u4", "9.0.3", UpdateService.ZipName);
        Directory.CreateDirectory(Path.GetDirectoryName(cachedZip)!);
        File.WriteAllText(cachedZip, "cached");
        var cached = new UpdateCenter(
            check: _ => Task.FromResult<UpdateInfo?>(cachedInfo),
            download: (i, dest, p, ct) => { downloads++; return Task.FromResult(true); },
            tempDir: v => Path.Combine(root, "u4", v));
        cached.StartBackground("9.0.0", new AppSettings()).GetAwaiter().GetResult();
        T.Ok("center reuses cached package", cached.IsReady && downloads == 0);

        // 并发请求只下载一次,两个订阅都收到进度
        downloads = 0;
        var gate = new ManualResetEventSlim(false);
        var progress1 = new CollectProgress();
        var progress2 = new CollectProgress();
        var single = new UpdateCenter(
            check: _ => Task.FromResult<UpdateInfo?>(Info("9.0.4")),
            download: async (i, dest, p, ct) =>
            {
                downloads++;
                await Task.Run(() => gate.Wait(3000));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.WriteAllText(dest, "zip");
                p?.Report(1);
                return true;
            },
            tempDir: v => Path.Combine(root, "u5", v));
        var t1 = single.EnsureReadyAsync(Info("9.0.4"), progress1, CancellationToken.None);
        var t2 = single.EnsureReadyAsync(Info("9.0.4"), progress2, CancellationToken.None);
        gate.Set();
        T.Ok("center single flight 1", t1.GetAwaiter().GetResult());
        T.Ok("center single flight 2", t2.GetAwaiter().GetResult());
        T.Eq("center single download", 1, downloads);
        T.Ok("center progress to both", WaitUntil(() => progress1.Last >= 1 && progress2.Last >= 1, 1000));

        // 失败不就绪,下一次重试
        downloads = 0;
        bool fail = true;
        var retry = new UpdateCenter(
            check: _ => Task.FromResult<UpdateInfo?>(Info("9.0.5")),
            download: (i, dest, p, ct) =>
            {
                downloads++;
                if (fail) return Task.FromResult(false);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.WriteAllText(dest, "zip");
                return Task.FromResult(true);
            },
            tempDir: v => Path.Combine(root, "u6", v));
        T.Ok("center failure not ready", !retry.EnsureReadyAsync(Info("9.0.5"), null, CancellationToken.None).GetAwaiter().GetResult());
        fail = false;
        T.Ok("center retry succeeds", retry.EnsureReadyAsync(Info("9.0.5"), null, CancellationToken.None).GetAwaiter().GetResult());
        T.Eq("center retried download", 2, downloads);

        // 退出时安装:解压并替换 exe,写 pending 说明;重复调用不生效
        var appDir = Path.Combine(root, "app");
        Directory.CreateDirectory(appDir);
        File.WriteAllText(Path.Combine(appDir, UpdateService.ExeName), "old");
        var applyInfo = Info("9.0.6");
        var apply = new UpdateCenter(
            check: _ => Task.FromResult<UpdateInfo?>(applyInfo),
            download: (i, dest, p, ct) =>
            {
                CreateZip(dest, UpdateService.ExeName, "new-exe");
                return Task.FromResult(true);
            },
            tempDir: v => Path.Combine(root, "u7", v));
        T.Ok("apply center ready", apply.EnsureReadyAsync(applyInfo, null, CancellationToken.None).GetAwaiter().GetResult());
        T.Ok("apply at exit swaps exe", apply.ApplyReadyAtExit(appDir, root));
        T.Eq("apply at exit content", "new-exe", File.ReadAllText(Path.Combine(appDir, UpdateService.ExeName)));
        T.Ok("apply at exit writes pending", File.Exists(Path.Combine(root, UpdateService.PendingInfoFileName)));
        T.Ok("apply at exit only once", !apply.ApplyReadyAtExit(appDir, root));
        T.Ok("apply after mark installed skipped", !CenterReadyForApply(root, "u8").ApplyReadyAtExit(appDir, root));

        try { Directory.Delete(root, true); } catch { }
    }

    private static UpdateCenter CenterReadyForApply(string root, string dir)
    {
        var info = Info("9.0.7");
        var center = new UpdateCenter(
            check: _ => Task.FromResult<UpdateInfo?>(info),
            download: (i, dest, p, ct) => { CreateZip(dest, UpdateService.ExeName, "x"); return Task.FromResult(true); },
            tempDir: v => Path.Combine(root, dir, v));
        center.EnsureReadyAsync(info, null, CancellationToken.None).GetAwaiter().GetResult();
        center.MarkInstalled();
        return center;
    }

    private sealed class CollectProgress : IProgress<double>
    {
        public double Last;
        public void Report(double value) => Last = value;
    }
}

internal static class EnhancementTests
{
    public static void Run()
    {
        T.Section("Enhancements");

        // 1. 删除线 / 链接 / 任务列表 / 嵌套行内语法文本恒等
        var md = string.Join("\r\n",
            "# 标题",
            "",
            "普通 ~~删除线~~ 和 [Zypora](https://example.com) 链接",
            "嵌套 **粗体含 *斜体* 与 `code`** 以及 ~~**粗删**~~",
            "- [ ] 待办一",
            "- [x] 已完成 **重点**",
            "- [X] 大写已完成");
        var doc = EditableRenderer.BuildPreview(md);
        T.Eq("enhancements preview identity", md, EditableRenderer.ReadSource(doc));
        T.Ok("task checkboxes rendered", RendererTests.Containers(doc).Count >= 3);

        // 2. 任务列表勾选切换 & 回车延续
        var (changed1, toggled1) = LineEditor.ToggleTaskAtLine("- [ ] buy milk\r\n- [x] done", 0);
        T.Ok("toggle unchecked -> checked", changed1);
        T.Eq("toggle unchecked text", "- [x] buy milk\r\n- [x] done", toggled1);

        var (changed2, toggled2) = LineEditor.ToggleTaskAtLine(toggled1, 1);
        T.Ok("toggle checked -> unchecked", changed2);
        T.Eq("toggle checked text", "- [x] buy milk\r\n- [ ] done", toggled2);

        var (handledTaskEnter, afterTaskEnter, _) = LineEditor.HandleListEnter("- [x] item1", "- [x] item1".Length);
        T.Ok("task list enter handled", handledTaskEnter);
        T.Eq("task list enter continues unchecked", "- [x] item1\r\n- [ ] ", afterTaskEnter);

        // 3. 表格删除线清理
        T.Eq("table clipboard strips strike", "hello", TableClipboard.CellText("~~hello~~"));

        // 4. AppSettings 新字段 & 最近文件
        var settings = new AppSettings { FontSize = 40 };
        T.Eq("font size clamped max", 30.0, settings.ResolveFontSize());
        settings.FontSize = 6;
        T.Eq("font size clamped min", 12.0, settings.ResolveFontSize());
        settings.AddRecentFile(@"C:\a.md", maxCount: 2);
        settings.AddRecentFile(@"C:\b.md", maxCount: 2);
        settings.AddRecentFile(@"C:\c.md", maxCount: 2);
        T.Eq("recent files capped", 2, settings.RecentFiles!.Count);
        T.Eq("recent files newest first", @"C:\c.md", settings.RecentFiles[0]);

        // 5. Markdown 扩展名识别
        T.Ok("md extension recognized", ImageSupport.IsMarkdownExtension("note.md"));
        T.Ok("markdown extension recognized", ImageSupport.IsMarkdownExtension("doc.MARKDOWN"));
        T.Ok("png not markdown", !ImageSupport.IsMarkdownExtension("a.png"));

        // 6. PDF 导出包含行内样式 / 任务列表 / 链接 / 缺失图片占位
        var pdfBytes = PdfExporter.Export(md + "\r\n\r\n![image 1](missing.png)");
        T.Ok("enhanced pdf generated", pdfBytes.Length > 500 && pdfBytes[0] == '%' && pdfBytes[1] == 'P');

        // 7. HTML 导出（包含样式、表格、任务列表、主题、本地图片 Base64 内嵌）
        var tmpDir = Path.Combine(Path.GetTempPath(), "zypora-export-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try
        {
            var imgPath = Path.Combine(tmpDir, "tiny.png");
            var wb = new WriteableBitmap(2, 2, 96, 96, PixelFormats.Bgra32, null);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(wb));
            using (var fs = File.Create(imgPath)) enc.Save(fs);

            var richMd = md + "\r\n\r\n| 列A | 列B |\r\n|:--|:--|\r\n| **值1** | `值2` |\r\n\r\n> 引用\r\n\r\n```csharp\r\nvar x = 1;\r\n```\r\n\r\n---\r\n\r\n![image 1](tiny.png)";

            var html = HtmlExporter.Export(richMd, title: "测试文档", docDir: tmpDir, theme: AppTheme.Dark);
            T.Ok("html doctype", html.StartsWith("<!DOCTYPE html>"));
            T.Ok("html title", html.Contains("<title>测试文档</title>"));
            T.Ok("html dark bg", html.Contains("#16181d"));
            T.Ok("html has table", html.Contains("<table>") && html.Contains(">列A</th>"));
            T.Ok("html has link", html.Contains("href=\"https://example.com\""));
            T.Ok("html embeds local image base64", html.Contains("data:image/png;base64,"));

            // 8. Word (.docx) 导出（验证 OOXML ZIP 结构、XML 合法性、超链接、表格、内嵌图片）
            var docxBytes = WordExporter.Export(richMd, docDir: tmpDir);
            T.Ok("docx zip signature", docxBytes.Length > 500 && docxBytes[0] == 'P' && docxBytes[1] == 'K');
            using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(docxBytes), System.IO.Compression.ZipArchiveMode.Read);
            T.Ok("docx has content types", zip.GetEntry("[Content_Types].xml") != null);
            T.Ok("docx has styles", zip.GetEntry("word/styles.xml") != null);
            T.Ok("docx has document", zip.GetEntry("word/document.xml") != null);
            T.Ok("docx has rels", zip.GetEntry("word/_rels/document.xml.rels") != null);
            T.Ok("docx embeds image media", zip.Entries.Any(e => e.FullName.StartsWith("word/media/image")));

            using (var sr = new StreamReader(zip.GetEntry("word/document.xml")!.Open()))
            {
                var docXml = sr.ReadToEnd();
                var parsedXml = System.Xml.Linq.XDocument.Parse(docXml);
                T.Ok("docx document.xml valid xml", parsedXml.Root != null);
                T.Ok("docx has heading1", docXml.Contains("Heading1"));
                T.Ok("docx has table", docXml.Contains("<w:tbl>"));
                T.Ok("docx has hyperlink", docXml.Contains("<w:hyperlink"));
                T.Ok("docx has task markers", docXml.Contains("☐") && docXml.Contains("☑"));
                T.Ok("docx has drawing image", docXml.Contains("<w:drawing>"));
            }

            using (var sr = new StreamReader(zip.GetEntry("word/_rels/document.xml.rels")!.Open()))
            {
                var relsXml = sr.ReadToEnd();
                T.Ok("docx rels has external link", relsXml.Contains("https://example.com"));
            }

            // 空文档导出不崩溃
            var emptyDocx = WordExporter.Export("");
            T.Ok("empty docx valid", emptyDocx.Length > 200 && emptyDocx[0] == 'P' && emptyDocx[1] == 'K');

            // 9. 大纲提取器（跳过代码块）
            var outlineMd = "# 第一章\r\n```md\r\n# 假标题\r\n```\r\n## **第二节**\r\n### 子节\r\n#### 忽略";
            var outline = OutlineParser.Parse(outlineMd, maxLevel: 3);
            T.Eq("outline count", 3, outline.Count);
            T.Eq("outline h1", "第一章", outline[0].Title);
            T.Eq("outline h2 stripped", "第二节", outline[1].Title);
            T.Eq("outline h3 level", 3, outline[2].Level);

            // 10. 代码高亮词法分析（逐字恒等）
            var csLine = "public static int x = 42; var s = \"hi\"; // 注释";
            var tokens = CodeHighlighter.TokenizeLine(csLine, "csharp");
            var rebuilt = string.Concat(tokens.Select(t => csLine.Substring(t.Start, t.Length)));
            T.Eq("code highlight identity csharp", csLine, rebuilt);
            T.Ok("code highlight has keyword", tokens.Any(t => t.Kind == CodeTokenKind.Keyword));
            T.Ok("code highlight has comment", tokens.Any(t => t.Kind == CodeTokenKind.Comment));
            T.Ok("code highlight has string", tokens.Any(t => t.Kind == CodeTokenKind.String));
            T.Ok("code highlight has number", tokens.Any(t => t.Kind == CodeTokenKind.Number));

            // 11. 列表 Tab / Shift+Tab 缩进与反缩进
            var (indOk, indText, indS, indE) = LineEditor.IndentListRange("- a\r\n- b", 0, 8, outdent: false);
            T.Ok("list tab indent handled", indOk);
            T.Eq("list tab indent text", "  - a\r\n  - b", indText);
            var (outOk, outText, _, _) = LineEditor.IndentListRange(indText, indS, indE, outdent: true);
            T.Ok("list shift+tab outdent handled", outOk);
            T.Eq("list shift+tab outdent text", "- a\r\n- b", outText);

            // 12. 插入链接 / 粘贴网址包裹
            var (lk1, lks1, lke1) = InlineEditor.InsertLink("hello world", 6, 11);
            T.Eq("insert link wraps selection", "hello [world](https://)", lk1);
            T.Eq("insert link selects url", "https://", lk1.Substring(lks1, lke1 - lks1));
            var (lk2, _, _) = InlineEditor.InsertLink("visit site", 6, 10, "https://zypora.pages.dev");
            T.Eq("smart url paste wraps", "visit [site](https://zypora.pages.dev)", lk2);

            // 13. 崩溃恢复草稿读写与清理
            var recDir = Path.Combine(tmpDir, "recovery");
            RecoveryStore.SaveDraft(recDir, "sess1", @"C:\test.md", "未保存内容");
            var drafts = RecoveryStore.ListDrafts(recDir);
            T.Eq("recovery draft count", 1, drafts.Count);
            T.Eq("recovery draft content", "未保存内容", drafts[0].Content);
            RecoveryStore.DeleteDraft(recDir, "sess1");
            T.Eq("recovery draft deleted", 0, RecoveryStore.ListDrafts(recDir).Count);

            // 14. Cloudflare Pages 代理更新源解析
            var proxyJson = "{\"tag\":\"v1.3.5\",\"sha256\":\"abc\",\"zip\":{\"name\":\"Zypora-win-x64.zip\",\"url\":\"/download/zip\"}}";
            var proxyInfo = UpdateService.ParseProxyLatest(proxyJson);
            T.Ok("proxy latest parsed", proxyInfo != null);
            T.Eq("proxy version", "1.3.5", proxyInfo!.Version);
            T.Eq("proxy zip url", "https://zypora.pages.dev/download/zip", proxyInfo.Url);
            T.Ok("proxy fallback url set", !string.IsNullOrEmpty(proxyInfo.Url2));

            // 15. 局部段落增量重渲染（原地更新 + 逐字恒等 + 特殊块安全回退）
            var incDoc = EditableRenderer.BuildPreview("第一段\r\n第二段");
            var firstPara = (WpfParagraph)incDoc.Blocks.FirstBlock!;
            var secondPara = incDoc.Blocks.LastBlock!;
            var incOk = EditableRenderer.TryUpdateParagraphInPlace(
                incDoc, firstPara, "# 新标题 **粗体**", 0, null, null, RenderTheme.Light, 16, isInsideSpecialBlock: false);
            T.Ok("incremental update succeeds", incOk);
            T.Ok("incremental keeps other block instance", ReferenceEquals(secondPara, incDoc.Blocks.LastBlock));
            T.Eq("incremental text identity", "# 新标题 **粗体**\r\n第二段", EditableRenderer.ReadSource(incDoc));
            T.Ok("incremental falls back for fence",
                !EditableRenderer.TryUpdateParagraphInPlace(incDoc, firstPara, "```csharp", 0, null, null, RenderTheme.Light, 16, false));
            T.Ok("incremental falls back when inside fence",
                !EditableRenderer.TryUpdateParagraphInPlace(incDoc, firstPara, "var x = 1;", 0, null, null, RenderTheme.Light, 16, true));
        }
        finally
        {
            try { Directory.Delete(tmpDir, true); } catch { }
        }
    }
}

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        RunGroup("SearchService", SearchTests.Run);
        RunGroup("TableParser", TableTests.Run);
        RunGroup("Renderer", RendererTests.Run);
        RunGroup("Undo", UndoTests.Run);
        RunGroup("Clear", ClearTests.Run);
        RunGroup("InlineEditor", InlineTests.Run);
        RunGroup("LineEditor", LineTests.Run);
        RunGroup("DocumentCaret", CaretTests.Run);
        RunGroup("Features", FeatureTests.Run);
        RunGroup("PdfExporter", PdfTests.Run);
        RunGroup("ImageSupport", ImageTests.Run);
        RunGroup("AppInfo", AppInfoTests.Run);
        RunGroup("Settings", SettingsTests.Run);
        RunGroup("Theme", ThemeTests.Run);
        RunGroup("TableFit", TableFitTests.Run);
        RunGroup("TableClipboard", TableClipboardTests.Run);
        RunGroup("Update", UpdateTests.Run);
        RunGroup("UpdateCenter", UpdateCenterTests.Run);
        RunGroup("ExternalFileChange", ExternalFileChangeTests.Run);
        RunGroup("Windows", WindowTests.Run);
        RunGroup("Enhancements", EnhancementTests.Run);
        return T.Report();
    }

    private static void RunGroup(string name, Action body)
    {
        try { body(); }
        catch (Exception ex) { T.Ok(name + " threw", false, ex.ToString()); }
    }
}
