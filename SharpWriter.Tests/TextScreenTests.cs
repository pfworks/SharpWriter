using SharpWriter.TextMode;

namespace SharpWriter.Tests;

public class TextScreenTests
{
    // ========================================
    // The cell buffer
    // ========================================

    [Fact]
    public void TextIsWrittenAndClippedAtTheEdge()
    {
        var buffer = new CellBuffer(10, 2);
        buffer.Write(7, 0, "hello", "#FFF", "#000");

        Assert.Equal("       hel", buffer.RowText(0));
    }

    [Fact]
    public void ABoxIsFramedAndFilled()
    {
        var buffer = new CellBuffer(6, 4);
        buffer.Box(0, 0, 6, 4, "#FFF", "#000");

        Assert.Equal("┌────┐", buffer.RowText(0));
        Assert.Equal("│    │", buffer.RowText(1));
        Assert.Equal("└────┘", buffer.RowText(3));
    }

    [Fact]
    public void ADoubleRuledBoxForDialogs()
    {
        var buffer = new CellBuffer(4, 3);
        buffer.Box(0, 0, 4, 3, "#FFF", "#000", doubleRule: true);

        Assert.Equal("╔══╗", buffer.RowText(0));
        Assert.Equal("╚══╝", buffer.RowText(2));
    }

    [Fact]
    public void AShadowDimsWhatIsThereAndSeesThroughWhatIsNot()
    {
        var buffer = new CellBuffer(8, 5);
        buffer.Write(3, 2, "ab", "#FFF", "#00F");
        buffer.Box(0, 0, 3, 2, "#FFF", "#000");
        buffer.Shadow(0, 0, 3, 2, "#555");

        // A cell with text keeps its character, loses its colour.
        Assert.Equal(new Cell('a', "#555", "#000000"), buffer[3, 2]);

        // An empty cell becomes see-through dark, so what is beneath shows dimmed.
        Assert.Equal(CellBuffer.SeeThroughShadow, buffer[2, 2]!.Value.Background);
        Assert.Equal('\0', buffer[2, 2]!.Value.Char);
    }

    [Fact]
    public void WritesInABatchRepaintOnce()
    {
        var buffer = new CellBuffer(20, 5);
        var repaints = 0;
        buffer.Changed += () => repaints++;

        using (buffer.Batch()) buffer.Box(0, 0, 10, 4, "#FFF", "#000");

        Assert.Equal(1, repaints);
    }

    // ========================================
    // The text menu
    // ========================================

    private static List<string> Ran = new();

    private static IReadOnlyList<MenuNode> Menus() => new[]
    {
        MenuNode.FromHeader("_File", children: new[]
        {
            MenuNode.FromHeader("_New", "Ctrl+N", activate: () => Ran.Add("new")),
            MenuNode.FromHeader("_Open...", "Ctrl+O", activate: () => Ran.Add("open")),
            MenuNode.Separator(),
            MenuNode.FromHeader("E_xit", activate: () => Ran.Add("exit")),
        }),
        MenuNode.FromHeader("_View", children: new[]
        {
            MenuNode.FromHeader("_Draft", activate: () => Ran.Add("draft")),
            MenuNode.FromHeader("Disabled", enabled: false),
            MenuNode.FromHeader("T_heme", children: new[]
            {
                MenuNode.FromHeader("_Amber", activate: () => Ran.Add("amber")),
                MenuNode.FromHeader("_Green", activate: () => Ran.Add("green")),
            }),
        }),
        MenuNode.FromHeader("_Help", children: new[]
        {
            MenuNode.FromHeader("_About", activate: () => Ran.Add("about")),
        }),
    };

    private static TextMenu Menu()
    {
        Ran = new List<string>();
        return new TextMenu(Menus);
    }

    [Fact]
    public void TheHeaderConventionGivesLabelAndKey()
    {
        var node = MenuNode.FromHeader("T_heme");
        Assert.Equal("Theme", node.Label);
        Assert.Equal('H', node.Hotkey);
    }

    [Fact]
    public void ActivatingTheBarOpensNothingYet()
    {
        var menu = Menu();
        menu.ActivateBar();

        Assert.True(menu.Active);
        Assert.Equal(0, menu.Depth);
    }

    [Fact]
    public void DownOpensTheHighlightedMenuAtItsFirstItem()
    {
        var menu = Menu();
        menu.ActivateBar();
        menu.Press(TextMenu.Key.Down);

        Assert.Equal(1, menu.Depth);
        Assert.Equal(0, menu.Highlight);
    }

    [Fact]
    public void ALetterInsideAMenuPicksThatMenusItem()
    {
        var menu = Menu();
        menu.OpenTopByKey('V');
        menu.PressLetter('h');   // View's T_heme, not the bar's _Help

        Assert.Equal(2, menu.Depth);
        menu.PressLetter('a');

        Assert.Equal(new[] { "amber" }, Ran);
        Assert.False(menu.Active);
    }

    [Fact]
    public void ALetterTheMenuDoesNotUseDoesNothing()
    {
        var menu = Menu();
        menu.OpenTopByKey('F');
        menu.PressLetter('q');

        Assert.Equal(1, menu.Depth);
        Assert.Empty(Ran);
    }

    [Fact]
    public void ArrowsSkipSeparatorsAndDisabledItems()
    {
        var menu = Menu();
        menu.OpenTopByKey('F');
        menu.Press(TextMenu.Key.Down);   // Open
        menu.Press(TextMenu.Key.Down);   // over the separator to Exit

        Assert.Equal(3, menu.Highlight);

        menu.OpenTopByKey('V');
        menu.Press(TextMenu.Key.Down);   // over Disabled to Theme
        Assert.Equal(2, menu.Highlight);
    }

    [Fact]
    public void UpFromTheTopWrapsToTheBottom()
    {
        var menu = Menu();
        menu.OpenTopByKey('F');
        menu.Press(TextMenu.Key.Up);

        Assert.Equal(3, menu.Highlight);
    }

    [Fact]
    public void RightOpensASubmenuAndLeftClosesIt()
    {
        var menu = Menu();
        menu.OpenTopByKey('V');
        menu.Press(TextMenu.Key.Down);
        menu.Press(TextMenu.Key.Right);   // into Theme

        Assert.Equal(2, menu.Depth);

        menu.Press(TextMenu.Key.Left);
        Assert.Equal(1, menu.Depth);
        Assert.Equal(1, menu.Top);   // still View
    }

    [Fact]
    public void RightOnAPlainItemMovesToTheNextMenu()
    {
        var menu = Menu();
        menu.OpenTopByKey('F');
        menu.Press(TextMenu.Key.Right);

        Assert.Equal(1, menu.Top);
        Assert.Equal(1, menu.Depth);   // and opens it, since one was open
    }

    [Fact]
    public void EscapeClosesOneLevelAtATime()
    {
        var menu = Menu();
        menu.OpenTopByKey('V');
        menu.PressLetter('h');

        menu.Press(TextMenu.Key.Escape);
        Assert.Equal(1, menu.Depth);
        menu.Press(TextMenu.Key.Escape);
        Assert.Equal(0, menu.Depth);
        Assert.True(menu.Active);       // the bar keeps the keyboard
        menu.Press(TextMenu.Key.Escape);
        Assert.False(menu.Active);
    }

    [Fact]
    public void EnterRunsTheHighlightedItem()
    {
        var menu = Menu();
        menu.OpenTopByKey('F');
        menu.Press(TextMenu.Key.Down);
        menu.Press(TextMenu.Key.Enter);

        Assert.Equal(new[] { "open" }, Ran);
    }

    [Fact]
    public void ADropdownHangsUnderItsTitle()
    {
        var menu = Menu();
        menu.OpenTopByKey('V');

        var slot = menu.BarSlots()[1];
        var box = menu.Boxes(80, 25)[0];

        Assert.Equal(slot.Column - 1, box.Column);
        Assert.Equal(1, box.Row);
    }

    [Fact]
    public void ASubmenuOpensBesideItsItem()
    {
        var menu = Menu();
        menu.OpenTopByKey('V');
        menu.PressLetter('h');

        var boxes = menu.Boxes(80, 25);
        var parent = boxes[0];
        var child = boxes[1];

        Assert.Equal(parent.Column + parent.Width - 1, child.Column);
        Assert.Equal(parent.Row + 1 + 2, child.Row);   // level with Theme
    }

    [Fact]
    public void AMenuNearTheEdgeIsPushedBackOnScreen()
    {
        var menu = Menu();
        menu.OpenTopByKey('H');

        var (column, _, width, _) = menu.Boxes(14, 25)[0];
        Assert.True(column + width + 2 <= 14);   // room for its shadow too
    }

    [Fact]
    public void ClickingATitleOpensItAndClickingAnItemRunsIt()
    {
        var menu = Menu();
        menu.ActivateBar();

        var slot = menu.BarSlots()[0];
        menu.Click(slot.Column + 1, 0, 80, 25);
        Assert.Equal(1, menu.Depth);

        var box = menu.Boxes(80, 25)[0];
        menu.Click(box.Column + 2, box.Row + 1, 80, 25);   // New
        Assert.Equal(new[] { "new" }, Ran);
        Assert.False(menu.Active);
    }

    [Fact]
    public void ClickingAwayClosesTheMenu()
    {
        var menu = Menu();
        menu.OpenTopByKey('F');
        menu.Click(70, 20, 80, 25);

        Assert.False(menu.Active);
        Assert.Empty(Ran);
    }

    private static TextMenu LongMenu() =>
        new(() => new[]
        {
            MenuNode.FromHeader("_Long", children: Enumerable.Range(1, 30)
                .Select(i => MenuNode.FromHeader($"Item {i}", activate: () => Ran.Add($"item {i}")))
                .ToList()),
        });

    [Fact]
    public void AMenuTallerThanTheScreenIsCutToFit()
    {
        var menu = LongMenu();
        menu.OpenTop(0);

        var (_, row, _, height) = menu.Boxes(80, 25)[0];
        Assert.Equal(1, row);
        Assert.True(row + height <= 25, $"ends at {row + height}");
    }

    [Fact]
    public void ScrollingKeepsTheHighlightInView()
    {
        var menu = LongMenu();
        menu.OpenTop(0);
        menu.Press(TextMenu.Key.Up);   // wraps to item 30

        var (_, _, _, height) = menu.Boxes(80, 25)[0];
        var visible = height - 2;
        Assert.Equal(29, menu.Highlight);
        Assert.InRange(menu.Highlight, menu.ScrollOf(0), menu.ScrollOf(0) + visible - 1);

        menu.Press(TextMenu.Key.Down); // wraps back to item 1
        Assert.Equal(0, menu.ScrollOf(0));
    }

    [Fact]
    public void AScrolledMenuShowsWhichWayTheRestIs()
    {
        var menu = LongMenu();
        var overlay = new CellBuffer(80, 25);
        var palette = new TextModePalette();

        menu.OpenTop(0);
        menu.DrawMenus(overlay, palette);
        var (_, row, _, height) = menu.Boxes(80, 25)[0];
        Assert.DoesNotContain("▲", overlay.RowText(row));
        Assert.Contains("▼", overlay.RowText(row + height - 1));

        menu.Press(TextMenu.Key.Up);
        overlay.Clear();
        menu.DrawMenus(overlay, palette);
        Assert.Contains("▲", overlay.RowText(row));
        Assert.Contains("Item 30", string.Concat(Enumerable.Range(0, 25).Select(overlay.RowText)));
    }

    [Fact]
    public void AClickOnAScrolledMenuChoosesTheItemShowing()
    {
        Ran = new List<string>();
        var menu = LongMenu();
        menu.OpenTop(0);
        menu.Press(TextMenu.Key.Up);   // scrolled to the bottom

        var (column, row, _, height) = menu.Boxes(80, 25)[0];
        menu.Click(column + 2, row + height - 2, 80, 25);   // the last row showing

        Assert.Equal(new[] { "item 30" }, Ran);
    }

    [Fact]
    public void TheBarShowsEveryTitleAndTheMenuItsItems()
    {
        var menu = Menu();
        var palette = new TextModePalette();
        var bar = new CellBuffer(80, 1);
        var overlay = new CellBuffer(80, 25);

        menu.OpenTopByKey('F');
        menu.DrawBar(bar, 0, palette);
        menu.DrawMenus(overlay, palette);

        Assert.StartsWith("  File  View  Help", bar.RowText(0));

        var box = menu.Boxes(80, 25)[0];
        Assert.Contains("New", overlay.RowText(box.Row + 1));
        Assert.Contains("Ctrl+N", overlay.RowText(box.Row + 1));
        Assert.Contains("├", overlay.RowText(box.Row + 3));   // the separator joins the frame
    }
}
