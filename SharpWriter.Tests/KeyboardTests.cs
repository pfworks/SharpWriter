using SharpWriter.Keyboard;
using SharpWriter.Model;

namespace SharpWriter.Tests;

public class KeyboardTests
{
    // ========================================
    // Offsets that follow the text
    // ========================================

    [Theory]
    [InlineData(5, 10, 0, 3, false, 5)]    // before an insertion: unmoved
    [InlineData(15, 10, 0, 3, false, 18)]  // after it: shifted
    [InlineData(10, 10, 0, 3, false, 10)]  // at it: stays before the new text...
    [InlineData(10, 10, 0, 3, true, 13)]   // ...unless it sticks to the end
    [InlineData(12, 10, 5, 0, false, 10)]  // inside a deletion: to its start
    [InlineData(15, 10, 5, 0, false, 10)]  // just past it: pulled back
    [InlineData(20, 10, 5, 2, false, 17)]  // after a replacement: net change
    public void AnOffsetFollowsAnEdit(int offset, int start, int removed, int inserted, bool stick, int expected)
    {
        var change = new TextChange(start, removed, inserted);
        Assert.Equal(expected, change.Track(offset, stick));
    }

    [Fact]
    public void TheDocumentReportsEveryEdit()
    {
        var doc = TextDocument.FromText("hello world");
        var seen = new List<TextChange>();
        doc.Changed += seen.Add;

        doc.Replace(6, 5, DocumentFragment.FromText("there"));

        Assert.Equal(new TextChange(6, 5, 5), Assert.Single(seen));
    }

    [Fact]
    public void UndoIsReportedToo()
    {
        var doc = TextDocument.FromText("abc");
        var stack = new UndoStack { CoalesceWindow = TimeSpan.Zero };
        stack.Apply(doc, 3, 0, DocumentFragment.FromText("def"), caretBefore: 3);

        var seen = new List<TextChange>();
        doc.Changed += seen.Add;
        stack.Undo(doc);

        // Undo is the same primitive, so a marker tracking it needs nothing extra.
        Assert.Equal(new TextChange(3, 3, 0), Assert.Single(seen));
    }

    // ========================================
    // The function-key table
    // ========================================

    [Fact]
    public void NoKeyIsBoundTwiceOnALayer()
    {
        var duplicates = FunctionKeyMap.All
            .GroupBy(b => (b.Number, b.Layer))
            .Where(g => g.Count() > 1)
            .Select(g => g.Key);

        Assert.Empty(duplicates);
    }

    [Fact]
    public void EveryKeyIsAFunctionKeyAndEveryLabelFitsItsCell()
    {
        Assert.All(FunctionKeyMap.All, b =>
        {
            Assert.InRange(b.Number, 1, 10);
            Assert.InRange(b.Label.Length, 1, FunctionKeyMap.MaxLabel);
            Assert.NotEqual(AppCommand.None, b.Command);
        });
    }

    [Fact]
    public void TheConventionsEveryProgramSharesAreKept()
    {
        Assert.Equal(AppCommand.Help, FunctionKeyMap.Find(1, FunctionKeyLayer.Plain)?.Command);
        Assert.Equal(AppCommand.FindNext, FunctionKeyMap.Find(3, FunctionKeyLayer.Plain)?.Command);
        Assert.Equal(AppCommand.FindPrevious, FunctionKeyMap.Find(3, FunctionKeyLayer.Shift)?.Command);
        Assert.Equal(AppCommand.Menu, FunctionKeyMap.Find(10, FunctionKeyLayer.Plain)?.Command);
        Assert.Equal(AppCommand.Exit, FunctionKeyMap.Find(4, FunctionKeyLayer.Alt)?.Command);
    }

    [Fact]
    public void ALayerAlwaysHasTenCells()
    {
        foreach (var layer in Enum.GetValues<FunctionKeyLayer>())
            Assert.Equal(10, FunctionKeyMap.Layer(layer).Count);
    }

    [Theory]
    [InlineData(false, false, false, FunctionKeyLayer.Plain)]
    [InlineData(true, false, false, FunctionKeyLayer.Shift)]
    [InlineData(true, true, false, FunctionKeyLayer.Ctrl)]
    [InlineData(true, true, true, FunctionKeyLayer.Alt)]
    public void TheHeldModifierPicksTheLayer(bool shift, bool ctrl, bool alt, FunctionKeyLayer expected) =>
        Assert.Equal(expected, FunctionKeyMap.LayerFor(shift, ctrl, alt));

    // ========================================
    // WordStar
    // ========================================

    private static WordStarStep Ctrl(WordStarKeys keys, char key) => keys.Feed(key, ctrl: true);
    private static WordStarStep Plain(WordStarKeys keys, char key) => keys.Feed(key, ctrl: false);

    [Theory]
    [InlineData('E', WordStarCommand.LineUp)]
    [InlineData('X', WordStarCommand.LineDown)]
    [InlineData('S', WordStarCommand.CharLeft)]
    [InlineData('D', WordStarCommand.CharRight)]
    [InlineData('A', WordStarCommand.WordLeft)]
    [InlineData('F', WordStarCommand.WordRight)]
    [InlineData('R', WordStarCommand.PageUp)]
    [InlineData('C', WordStarCommand.PageDown)]
    [InlineData('G', WordStarCommand.DeleteChar)]
    [InlineData('T', WordStarCommand.DeleteWord)]
    [InlineData('Y', WordStarCommand.DeleteLine)]
    [InlineData('U', WordStarCommand.Undo)]
    public void TheDiamondAndItsNeighbours(char key, WordStarCommand expected)
    {
        var step = Ctrl(new WordStarKeys(), key);
        Assert.Equal(WordStarStepKind.Command, step.Kind);
        Assert.Equal(expected, step.Command);
    }

    [Fact]
    public void PlainTypingIsNotWordStars()
    {
        Assert.Equal(WordStarStepKind.NotMine, Plain(new WordStarKeys(), 'E').Kind);
    }

    [Fact]
    public void AnUnusedControlKeyIsLeftAlone()
    {
        // Ctrl+1 means nothing to WordStar, so the editor may have it.
        Assert.Equal(WordStarStepKind.NotMine, Ctrl(new WordStarKeys(), '1').Kind);
    }

    [Fact]
    public void APrefixWaitsForItsSecondKey()
    {
        var keys = new WordStarKeys();
        var step = Ctrl(keys, 'K');

        Assert.Equal(WordStarStepKind.Pending, step.Kind);
        Assert.Equal("^K", step.Echo);
        Assert.Equal('K', keys.Prefix);
    }

    [Fact]
    public void TheSecondKeyWorksWithOrWithoutCtrl()
    {
        var keys = new WordStarKeys();

        Ctrl(keys, 'K');
        Assert.Equal(WordStarCommand.BlockBegin, Plain(keys, 'B').Command);

        Ctrl(keys, 'K');
        Assert.Equal(WordStarCommand.BlockBegin, Ctrl(keys, 'B').Command);
    }

    [Fact]
    public void LowerCaseIsTheSameKey()
    {
        var keys = new WordStarKeys();
        Ctrl(keys, 'q');
        Assert.Equal(WordStarCommand.DocumentStart, Plain(keys, 'r').Command);
    }

    [Fact]
    public void AKeyWithNoCharacterEndsAPrefixAsUnknown()
    {
        var keys = new WordStarKeys();
        Ctrl(keys, 'K');

        Assert.Equal(WordStarStepKind.Unknown, Plain(keys, WordStarKeys.Other).Kind);
        Assert.Null(keys.Prefix);
    }

    [Fact]
    public void EscapeCancelsAPrefix()
    {
        var keys = new WordStarKeys();
        Ctrl(keys, 'K');

        Assert.Equal(WordStarStepKind.Cancelled, Plain(keys, WordStarKeys.Escape).Kind);
        Assert.Null(keys.Prefix);
    }

    [Fact]
    public void AnUnknownPairIsSwallowedNotTyped()
    {
        var keys = new WordStarKeys();
        Ctrl(keys, 'K');

        var step = Plain(keys, 'Z');
        Assert.Equal(WordStarStepKind.Unknown, step.Kind);
        Assert.Equal("^KZ", step.Echo);
        Assert.Null(keys.Prefix);
    }

    [Fact]
    public void PlaceMarkersTakeADigit()
    {
        var keys = new WordStarKeys();

        Ctrl(keys, 'K');
        var set = Plain(keys, '5');
        Assert.Equal((WordStarCommand.SetMarker, 5), (set.Command, set.Marker));

        Ctrl(keys, 'Q');
        var go = Plain(keys, '5');
        Assert.Equal((WordStarCommand.GoToMarker, 5), (go.Command, go.Marker));
    }

    [Theory]
    [InlineData('Q', 'F', AppCommand.Find)]
    [InlineData('Q', 'A', AppCommand.Replace)]
    [InlineData('K', 'S', AppCommand.Save)]
    [InlineData('K', 'Q', AppCommand.Exit)]
    [InlineData('P', 'B', AppCommand.Bold)]
    [InlineData('P', 'S', AppCommand.Underline)]
    [InlineData('P', 'Y', AppCommand.Italic)]
    [InlineData('O', 'C', AppCommand.AlignCenter)]
    public void WindowCommandsAreHandedUp(char prefix, char key, AppCommand expected)
    {
        var keys = new WordStarKeys();
        Ctrl(keys, prefix);
        var step = Plain(keys, key);

        Assert.Equal(WordStarCommand.App, step.Command);
        Assert.Equal(expected, step.App);
    }

    [Fact]
    public void FindAgainIsASingleKey()
    {
        var step = Ctrl(new WordStarKeys(), 'L');
        Assert.Equal((WordStarCommand.App, AppCommand.FindNext), (step.Command, step.App));
    }

    [Fact]
    public void TheReferenceListsEveryBindingOnce()
    {
        var reference = WordStarKeys.Reference().ToList();

        Assert.Contains(reference, r => r.Keys == "^KB");
        Assert.Contains(reference, r => r.Keys == "^E");
        Assert.Contains(reference, r => r.Keys == "^K0-9");
        Assert.Equal(reference.Count, reference.Select(r => r.Keys).Distinct().Count());
    }

    // ========================================
    // Settings: the old emacs switch
    // ========================================

    [Fact]
    public void AnOldEmacsSettingBecomesTheEmacsKeymap()
    {
        var prefs = Preferences.FromJson("""{ "EmacsMode": true }""");

        Assert.Equal("Emacs", prefs.KeyboardMode);
        Assert.False(prefs.EmacsMode);
    }

    [Fact]
    public void AnUnknownKeymapFallsBackToStandard()
    {
        var prefs = Preferences.FromJson("""{ "KeyboardMode": "Vi" }""");
        Assert.Equal("Standard", prefs.KeyboardMode);
    }

    [Fact]
    public void ANewerKeymapIsNotOverriddenByTheOldSwitch()
    {
        var prefs = Preferences.FromJson("""{ "EmacsMode": true, "KeyboardMode": "WordStar" }""");
        Assert.Equal("WordStar", prefs.KeyboardMode);
    }
}

