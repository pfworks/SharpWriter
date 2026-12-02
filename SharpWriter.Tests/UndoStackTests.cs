using SharpWriter.Model;

namespace SharpWriter.Tests;

public class UndoStackTests
{
    private static TextDocument Doc(string text) => TextDocument.FromText(text);

    /// <summary>A stack with coalescing disabled, so each edit is its own entry.</summary>
    private static UndoStack Discrete() => new() { CoalesceWindow = TimeSpan.Zero };

    private static int Type(UndoStack stack, TextDocument doc, int at, string text, bool coalesce = false)
        => stack.Apply(doc, at, 0, DocumentFragment.FromText(text), at, coalesce);

    [Fact]
    public void NothingToUndoInitially()
    {
        var stack = Discrete();
        Assert.False(stack.CanUndo);
        Assert.False(stack.CanRedo);
    }

    [Fact]
    public void UndoRestoresThePreviousText()
    {
        var doc = Doc("hello");
        var stack = Discrete();

        Type(stack, doc, 5, " world");
        Assert.Equal("hello world", doc.GetText());

        stack.Undo(doc);
        Assert.Equal("hello", doc.GetText());
    }

    [Fact]
    public void RedoReappliesTheEdit()
    {
        var doc = Doc("hello");
        var stack = Discrete();

        Type(stack, doc, 5, " world");
        stack.Undo(doc);
        stack.Redo(doc);

        Assert.Equal("hello world", doc.GetText());
    }

    [Fact]
    public void UndoReturnsTheCaretToWhereItWas()
    {
        var doc = Doc("hello");
        var stack = Discrete();

        stack.Apply(doc, 5, 0, DocumentFragment.FromText("!"), caretBefore: 5);
        Assert.Equal(5, stack.Undo(doc));
        Assert.Equal(6, stack.Redo(doc));
    }

    [Fact]
    public void MultipleEditsUnwindInOrder()
    {
        var doc = Doc("");
        var stack = Discrete();

        Type(stack, doc, 0, "a");
        Type(stack, doc, 1, "b");
        Type(stack, doc, 2, "c");
        Assert.Equal("abc", doc.GetText());

        stack.Undo(doc);
        Assert.Equal("ab", doc.GetText());
        stack.Undo(doc);
        Assert.Equal("a", doc.GetText());
        stack.Undo(doc);
        Assert.Equal("", doc.GetText());
        Assert.False(stack.CanUndo);
    }

    [Fact]
    public void DeletionUndoesBackToTheOriginalText()
    {
        var doc = Doc("one\ntwo\nthree");
        var stack = Discrete();

        stack.Apply(doc, 2, 8, DocumentFragment.Empty, caretBefore: 10);
        Assert.Equal("onree", doc.GetText());   // removed "e\ntwo\nth"

        stack.Undo(doc);
        Assert.Equal("one\ntwo\nthree", doc.GetText());
    }

    [Fact]
    public void UndoRestoresFormattingNotJustText()
    {
        var doc = Doc("abcdef");
        doc.MapCharacterFormat(2, 2, f => f.WithBold(true));
        var before = TextDocumentTests.Snapshot(doc);

        var stack = Discrete();
        stack.Apply(doc, 1, 4, DocumentFragment.FromText("X"), caretBefore: 5);
        stack.Undo(doc);

        Assert.Equal(before, TextDocumentTests.Snapshot(doc));
    }

    [Fact]
    public void ANewEditDiscardsTheRedoBranch()
    {
        var doc = Doc("");
        var stack = Discrete();

        Type(stack, doc, 0, "a");
        Type(stack, doc, 1, "b");
        stack.Undo(doc);
        Assert.True(stack.CanRedo);

        Type(stack, doc, 1, "c");
        Assert.False(stack.CanRedo);
        Assert.Equal("ac", doc.GetText());
    }

    [Fact]
    public void ConsecutiveTypingCoalescesIntoOneEntry()
    {
        var doc = Doc("");
        var stack = new UndoStack();

        Type(stack, doc, 0, "h", coalesce: true);
        Type(stack, doc, 1, "i", coalesce: true);
        Assert.Equal("hi", doc.GetText());

        stack.Undo(doc);
        Assert.Equal("", doc.GetText());
        Assert.False(stack.CanUndo);
    }

    [Fact]
    public void TypingDoesNotCoalesceOntoANonAdjacentEdit()
    {
        var doc = Doc("abcd");
        var stack = new UndoStack();

        Type(stack, doc, 0, "X", coalesce: true);
        Type(stack, doc, 4, "Y", coalesce: true);   // elsewhere in the document

        stack.Undo(doc);
        Assert.Equal("Xabcd", doc.GetText());
    }

    [Fact]
    public void BreakCoalescingStartsAFreshEntry()
    {
        var doc = Doc("");
        var stack = new UndoStack();

        Type(stack, doc, 0, "a", coalesce: true);
        stack.BreakCoalescing();
        Type(stack, doc, 1, "b", coalesce: true);

        stack.Undo(doc);
        Assert.Equal("a", doc.GetText());
    }

    [Fact]
    public void ParagraphBreaksAreNotCoalesced()
    {
        var doc = Doc("");
        var stack = new UndoStack();

        Type(stack, doc, 0, "a", coalesce: true);
        stack.Apply(doc, 1, 0, DocumentFragment.ParagraphBreak(), 1, coalescable: true);
        Type(stack, doc, 2, "b", coalesce: true);

        stack.Undo(doc);
        Assert.Equal("a\n", doc.GetText());
        stack.Undo(doc);
        Assert.Equal("a", doc.GetText());
    }

    [Fact]
    public void HistoryIsCappedAtCapacity()
    {
        var doc = Doc("");
        var stack = new UndoStack { Capacity = 3, CoalesceWindow = TimeSpan.Zero };

        for (var i = 0; i < 10; i++) Type(stack, doc, i, "x");

        var undone = 0;
        while (stack.CanUndo) { stack.Undo(doc); undone++; }

        Assert.Equal(3, undone);
        Assert.Equal("xxxxxxx", doc.GetText());   // the 7 dropped entries stay applied
    }

    [Fact]
    public void ClearDropsTheHistoryButKeepsTheDocument()
    {
        var doc = Doc("");
        var stack = Discrete();
        Type(stack, doc, 0, "abc");

        stack.Clear();

        Assert.False(stack.CanUndo);
        Assert.False(stack.CanRedo);
        Assert.Equal("abc", doc.GetText());
    }

    [Fact]
    public void RoundTrippingManyEditsReturnsTheOriginal()
    {
        var doc = Doc("The quick brown fox");
        var original = TextDocumentTests.Snapshot(doc);
        var stack = Discrete();

        stack.Apply(doc, 4, 5, DocumentFragment.FromText("slow"), 9);
        stack.Apply(doc, 0, 0, DocumentFragment.FromText("Look: "), 0);
        stack.Apply(doc, 10, 0, DocumentFragment.ParagraphBreak(), 10);
        doc.MapCharacterFormat(0, 4, f => f.WithBold(true));
        stack.Apply(doc, 2, 3, DocumentFragment.FromText("ZZ"), 5);

        while (stack.CanUndo) stack.Undo(doc);

        // The bare MapCharacterFormat was not recorded, so undo cannot revert it.
        doc.MapCharacterFormat(0, 4, f => f.WithBold(false));
        Assert.Equal(original, TextDocumentTests.Snapshot(doc));
    }
}
