using SharpWriter.TextMode;

namespace SharpWriter.Tests;

/// <summary>The pieces the text-mode dialogs stand on: searching, file browsing, popups, swatches.</summary>
public class TextDialogsTests
{
    // ========================================
    // FindSession, against a document in a string
    // ========================================

    private sealed class FakeTarget : IFindTarget
    {
        public string DocumentText { get; set; } = "";
        public (int Start, int Length) Selection { get; set; }
        public int CaretIndex => Selection.Start + Selection.Length;

        public void SelectRange(int start, int length) => Selection = (start, length);

        public void ReplaceRange(int start, int length, string replacement)
        {
            DocumentText = DocumentText.Remove(start, length).Insert(start, replacement);
            Selection = (start + replacement.Length, 0);
        }

        public void ReplaceSpans(IReadOnlyList<TextReplacement> replacements)
        {
            foreach (var r in replacements.Reverse())
                DocumentText = DocumentText.Remove(r.Start, r.Length).Insert(r.Start, r.Text);
        }
    }

    [Fact]
    public void FindNextSelectsTheNextMatchAndSaysWhichItIs()
    {
        var doc = new FakeTarget { DocumentText = "cat dog cat dog cat" };
        var find = new FindSession(doc) { Term = "cat" };

        Assert.Equal("Match 1 of 3.", find.FindNext());
        Assert.Equal((0, 3), doc.Selection);
        Assert.Equal("Match 2 of 3.", find.FindNext());
        Assert.Equal((8, 3), doc.Selection);
    }

    [Fact]
    public void FindNextWrapsAndSaysSo()
    {
        var doc = new FakeTarget { DocumentText = "cat dog", Selection = (0, 3) };
        var find = new FindSession(doc) { Term = "cat" };

        Assert.Equal("Match 1 of 1 (wrapped to top).", find.FindNext());
    }

    [Fact]
    public void WithoutWrapAroundItSaysWhyNothingWasFound()
    {
        var doc = new FakeTarget { DocumentText = "cat dog", Selection = (0, 3) };
        var find = new FindSession(doc) { Term = "cat", WrapAround = false };

        Assert.Equal("Cannot find “cat” (wrap-around is off).", find.FindNext());
    }

    [Fact]
    public void ReplaceFindsFirstThenReplaces()
    {
        var doc = new FakeTarget { DocumentText = "cat dog cat" };
        var find = new FindSession(doc) { Term = "cat", Replacement = "cow" };

        find.ReplaceOne();                              // nothing selected: find
        Assert.Equal("cat dog cat", doc.DocumentText);

        var message = find.ReplaceOne();                // a match selected: replace, then advance
        Assert.Equal("cow dog cat", doc.DocumentText);
        Assert.StartsWith("Replaced 1 occurrence — Match 1 of 1", message);
    }

    [Fact]
    public void ReplaceAllCounts()
    {
        var doc = new FakeTarget { DocumentText = "a cat, a cat" };
        var find = new FindSession(doc) { Term = "cat", Replacement = "dog" };

        Assert.Equal("Replaced 2 occurrences.", find.ReplaceAll());
        Assert.Equal("a dog, a dog", doc.DocumentText);
    }

    [Fact]
    public void ASingleLineSelectionSeedsTheSearch()
    {
        var doc = new FakeTarget { DocumentText = "find me\nnot me", Selection = (0, 7) };
        var find = new FindSession(doc);

        Assert.Equal("find me", find.SeedFromSelection());

        doc.Selection = (0, 10);   // across the break
        Assert.Null(new FindSession(doc).SeedFromSelection());
    }

    // ========================================
    // FileBrowser, against a real directory
    // ========================================

    private static string Scratch()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sw-browse-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.Combine(dir, "letters"));
        Directory.CreateDirectory(Path.Combine(dir, "Accounts"));
        File.WriteAllText(Path.Combine(dir, "zebra.swdoc"), "");
        File.WriteAllText(Path.Combine(dir, "apple.swdoc"), "");
        File.WriteAllText(Path.Combine(dir, "notes.txt"), "");
        File.WriteAllText(Path.Combine(dir, "photo.png"), "");
        return dir;
    }

    [Fact]
    public void AListingIsUpThenDirectoriesThenMatchingFilesByName()
    {
        var dir = Scratch();
        try
        {
            var browser = new FileBrowser(dir, new[] { "*.swdoc", "*.txt" });
            var shown = browser.Entries().Select(e => e.Display).ToList();

            Assert.Equal(new[] { "[..]", "[Accounts]", "[letters]", "apple.swdoc", "notes.txt", "zebra.swdoc" }, shown);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void AllFilesShowsEverything()
    {
        var dir = Scratch();
        try
        {
            var browser = new FileBrowser(dir, new[] { "*.*" });
            Assert.Contains(browser.Entries(), e => e.Name == "photo.png");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void EnteringADirectoryListsItAndUpComesBack()
    {
        var dir = Scratch();
        try
        {
            var browser = new FileBrowser(dir, Array.Empty<string>());
            browser.Enter(browser.Entries().Single(e => e.Name == "letters"));
            Assert.Equal(Path.Combine(dir, "letters"), browser.Directory);

            browser.Enter(browser.Entries().First());   // [..]
            Assert.Equal(Path.GetFullPath(dir), browser.Directory);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void ATypedNameIsAFileHereOrADirectoryToGoInto()
    {
        var dir = Scratch();
        try
        {
            var browser = new FileBrowser(dir, Array.Empty<string>());

            Assert.Equal((FileBrowser.Outcome.File, Path.Combine(dir, "apple.swdoc")),
                         browser.Resolve("apple.swdoc", mustExist: true));

            Assert.Equal(FileBrowser.Outcome.Navigated, browser.Resolve("letters", mustExist: true).Outcome);
            Assert.EndsWith("letters", browser.Directory);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void OpeningAFileThatIsNotThereIsRefused()
    {
        var dir = Scratch();
        try
        {
            var browser = new FileBrowser(dir, Array.Empty<string>());
            Assert.Equal(FileBrowser.Outcome.NotFound, browser.Resolve("missing.swdoc", mustExist: true).Outcome);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void SavingANameWithNoExtensionGetsTheDefaultOne()
    {
        var dir = Scratch();
        try
        {
            var browser = new FileBrowser(dir, Array.Empty<string>());
            var (outcome, path) = browser.Resolve("report", mustExist: false, defaultExtension: "swdoc");

            Assert.Equal(FileBrowser.Outcome.File, outcome);
            Assert.Equal(Path.Combine(dir, "report.swdoc"), path);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void PatternsAreGlobsAndIgnoreCase()
    {
        var browser = new FileBrowser(Path.GetTempPath(), new[] { "*.swdoc" });
        Assert.True(browser.Matches("Letter.SWDOC"));
        Assert.False(browser.Matches("letter.swdoc.bak"));
    }

    // ========================================
    // A popup menu
    // ========================================

    [Fact]
    public void APopupOpensAtItsCellAndLeftRightStayInIt()
    {
        var ran = new List<string>();
        var menu = new TextMenu(() => new[] { MenuNode.FromHeader("_File", children: new[] { MenuNode.FromHeader("_New") }) });
        menu.OpenPopup(new[]
        {
            MenuNode.FromHeader("Cu_t", activate: () => ran.Add("cut")),
            MenuNode.FromHeader("_Copy", activate: () => ran.Add("copy")),
        }, 30, 10);

        var (column, row, _, _) = menu.Boxes(80, 25)[0];
        Assert.Equal((30, 11), (column, row));

        menu.Press(TextMenu.Key.Right);
        Assert.True(menu.IsPopup);

        menu.PressLetter('c');
        Assert.Equal(new[] { "copy" }, ran);
        Assert.False(menu.Active);
    }

    [Fact]
    public void EscapeClosesAPopupOutright()
    {
        var menu = new TextMenu(() => Array.Empty<MenuNode>());
        menu.OpenPopup(new[] { MenuNode.FromHeader("_Paste") }, 5, 5);
        menu.Press(TextMenu.Key.Escape);

        Assert.False(menu.Active);
    }

    // ========================================
    // Swatches
    // ========================================

    [Fact]
    public void SwatchesMoveAlongAndBetweenTheirTwoRows()
    {
        var dialog = new TextDialog("Colour", 48, 9);
        var swatches = dialog.Add(new TextSwatches(3) { Column = 1, Row = 1 });

        dialog.Key(DialogKey.Right);
        Assert.Equal(4, swatches.Selected);
        dialog.Key(DialogKey.Down);
        Assert.Equal(12, swatches.Selected);   // light red under red
        dialog.Key(DialogKey.Up);
        Assert.Equal(4, swatches.Selected);
    }

    [Fact]
    public void EachSwatchIsDrawnInItsOwnColour()
    {
        var dialog = new TextDialog("Colour", 48, 9);
        dialog.Add(new TextSwatches() { Column = 1, Row = 1 });
        var buffer = new CellBuffer(80, 25);
        dialog.Draw(buffer, new TextModePalette());

        var (left, top) = dialog.Origin(80, 25);
        var blue = buffer[left + 2 + 1 * 5 + 1, top + 2];   // the second swatch's block
        Assert.Equal(TextModePalette.Cga[1], blue!.Value.Background);
    }
}
