using SharpWriter.TextMode;

namespace SharpWriter.Tests;

public class TextDialogTests
{
    /// <summary>A Find-like dialog: a field, two boxes, a radio pair and three buttons.</summary>
    private static (TextDialog Dialog, TextField Field, TextCheck Case, TextCheck Word, TextRadioGroup Way) Find()
    {
        var dialog = new TextDialog("Find", 50, 10);
        dialog.Add(new TextLabel("_Find what:") { Column = 1, Row = 1 });
        var field = dialog.Add(new TextField("old") { Column = 13, Row = 1, Width = 30 });
        var matchCase = dialog.Add(new TextCheck("Match _case") { Column = 1, Row = 3 });
        var whole = dialog.Add(new TextCheck("_Whole word", true) { Column = 20, Row = 3 });
        var way = dialog.Add(new TextRadioGroup(new[] { "_Up", "_Down" }, 1) { Column = 1, Row = 4, Across = true });
        dialog.Buttons(("Find _Next", "next", true, false), ("_Replace", "replace", false, false), ("Cancel", "cancel", false, true));
        return (dialog, field, matchCase, whole, way);
    }

    [Fact]
    public void TheFirstControlThatCanHaveFocusHasIt()
    {
        var (dialog, field, _, _, _) = Find();
        Assert.Same(field, dialog.Focused);
    }

    [Fact]
    public void TypingReplacesTheDefaultTextFirst()
    {
        var (dialog, field, _, _, _) = Find();
        dialog.Type("n");
        dialog.Type("ew");

        Assert.Equal("new", field.Text);
    }

    [Fact]
    public void AFieldEditsLikeAField()
    {
        var (dialog, field, _, _, _) = Find();
        dialog.Key(DialogKey.End);          // keep the text this time
        dialog.Type("er");
        dialog.Key(DialogKey.Home);
        dialog.Key(DialogKey.Delete);
        dialog.Key(DialogKey.Right);
        dialog.Type("X");

        Assert.Equal("lXder", field.Text);
    }

    [Fact]
    public void TabMovesThroughTheControlsInOrder()
    {
        var (dialog, field, matchCase, whole, way) = Find();

        dialog.Key(DialogKey.Tab);
        Assert.Same(matchCase, dialog.Focused);
        dialog.Key(DialogKey.Tab);
        Assert.Same(whole, dialog.Focused);
        dialog.Key(DialogKey.Tab);
        Assert.Same(way, dialog.Focused);
        dialog.Key(DialogKey.BackTab);
        Assert.Same(whole, dialog.Focused);
    }

    [Fact]
    public void TabWrapsAroundPastTheButtons()
    {
        var (dialog, field, _, _, _) = Find();
        for (var i = 0; i < 7; i++) dialog.Key(DialogKey.Tab);   // field, 2 boxes, radio, 3 buttons

        Assert.Same(field, dialog.Focused);
    }

    [Fact]
    public void SpaceTogglesACheckbox()
    {
        var (dialog, _, matchCase, _, _) = Find();
        dialog.Focus(matchCase);
        dialog.Type(" ");

        Assert.True(matchCase.IsChecked);
    }

    [Fact]
    public void ALetterOutsideAFieldIsAnAccessKey()
    {
        var (dialog, _, matchCase, _, _) = Find();
        dialog.Focus(matchCase);
        dialog.Type("w");   // _Whole word

        Assert.False(dialog.Controls.OfType<TextCheck>().Last().IsChecked);   // it was on
    }

    [Fact]
    public void InsideAFieldALetterIsJustALetter()
    {
        var (dialog, field, _, whole, _) = Find();
        dialog.Type("w");

        Assert.Equal("w", field.Text);
        Assert.True(whole.IsChecked);
    }

    [Fact]
    public void AnAccessKeyWithAltWorksFromInsideAField()
    {
        var (dialog, _, matchCase, _, _) = Find();
        dialog.Hotkey('c');

        Assert.True(matchCase.IsChecked);
    }

    [Fact]
    public void ALabelsAccessKeyFocusesTheFieldAfterIt()
    {
        var (dialog, field, matchCase, _, _) = Find();
        dialog.Focus(matchCase);
        dialog.Hotkey('f');

        Assert.Same(field, dialog.Focused);
    }

    [Fact]
    public void ArrowsMoveWithinARadioGroupAndItsLettersPick()
    {
        var (dialog, _, _, _, way) = Find();
        dialog.Focus(way);
        dialog.Key(DialogKey.Left);
        Assert.Equal(0, way.Selected);

        dialog.Hotkey('d');
        Assert.Equal(1, way.Selected);
    }

    [Fact]
    public void EnterPressesTheDefaultButtonAndEscTheCancelOne()
    {
        var (dialog, _, _, _, _) = Find();
        dialog.Key(DialogKey.Enter);
        Assert.Equal("next", dialog.Result);

        var (other, _, _, _, _) = Find();
        other.Key(DialogKey.Escape);
        Assert.Equal("cancel", other.Result);
        Assert.False(other.IsOpen);
    }

    [Fact]
    public void AButtonCanKeepTheDialogOpen()
    {
        var (dialog, _, _, _, _) = Find();
        var presses = 0;
        dialog.OnButton = id => { presses++; return id != "next"; };

        dialog.Key(DialogKey.Enter);          // Find Next: finds, stays
        Assert.True(dialog.IsOpen);
        dialog.Hotkey('r');                   // Replace: closes
        Assert.False(dialog.IsOpen);
        Assert.Equal(2, presses);
    }

    [Fact]
    public void ADisabledButtonCannotBePressed()
    {
        var dialog = new TextDialog("Split", 30, 6);
        var buttons = dialog.Buttons(("_Split", "split", true, false), ("Cancel", "cancel", false, true));
        buttons[0].Enabled = false;

        dialog.Key(DialogKey.Enter);
        dialog.Hotkey('s');

        Assert.True(dialog.IsOpen);
    }

    [Fact]
    public void AListScrollsToKeepTheSelectionInView()
    {
        var dialog = new TextDialog("Open", 40, 14);
        var list = dialog.Add(new TextList(Enumerable.Range(1, 30).Select(i => $"file{i}.swdoc").ToList())
        {
            Column = 1, Row = 1, Width = 30, Height = 5,
        });

        dialog.Key(DialogKey.End);
        Assert.Equal(29, list.Selected);
        Assert.Equal((1, 1 + 4), list.Cursor);   // on the last visible row
    }

    [Fact]
    public void EnterOnAListOpensTheItem()
    {
        var dialog = new TextDialog("Open", 40, 14);
        var list = dialog.Add(new TextList(new[] { "..", "letters" }) { Column = 1, Row = 1 });
        var chosen = -1;
        list.Chosen += i => chosen = i;

        dialog.Key(DialogKey.Down);
        dialog.Key(DialogKey.Enter);

        Assert.Equal(1, chosen);
        Assert.True(dialog.IsOpen);   // the list had Enter, not the default button
    }

    [Fact]
    public void TheDialogIsDrawnCentredInADoubleFrameWithItsTitle()
    {
        var (dialog, _, _, _, _) = Find();
        var buffer = new CellBuffer(80, 25);
        dialog.Draw(buffer, new TextModePalette());

        var (left, top) = dialog.Origin(80, 25);
        Assert.Equal((15, 7), (left, top));
        Assert.Equal('╔', buffer[left, top]!.Value.Char);
        Assert.Contains(" Find ", buffer.RowText(top));
        Assert.Contains("[ ] Match case", buffer.RowText(top + 4));
        Assert.Contains("► Find Next ◄", buffer.RowText(top + 1 + dialog.Height - 3));
    }

    [Fact]
    public void AClickFocusesWhatIsUnderIt()
    {
        var (dialog, _, matchCase, _, _) = Find();
        dialog.Click(2, 3);

        Assert.Same(matchCase, dialog.Focused);
        Assert.True(matchCase.IsChecked);
    }

    [Fact]
    public void ScrollingTextScrolls()
    {
        var dialog = new TextDialog("Keys", 40, 10);
        var pane = dialog.Add(new TextPane(Enumerable.Range(1, 50).Select(i => $"line {i}").ToList())
        {
            Column = 1, Row = 0, Width = 30, Height = 6,
        });

        dialog.Key(DialogKey.PageDown);
        Assert.Equal(6, pane.Scroll);
        dialog.Key(DialogKey.End);
        Assert.Equal(44, pane.Scroll);
    }
}
