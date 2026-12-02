using System.Text;
using SharpWriter.Import;
using SharpWriter.Model;

namespace SharpWriter.Tests;

public class RtfImporterTests
{
    private const string Fonts = @"{\fonttbl{\f0\froman\fcharset0 Times New Roman;}{\f1\fswiss\fcharset0 Arial;}{\f2\fnil\fcharset128 MS Mincho;}}";
    private const string Colors = @"{\colortbl;\red0\green0\blue0;\red208\green32\blue32;\red255\green255\blue0;}";

    private static TextDocument Read(string body) =>
        RtfImporter.Read(@"{\rtf1\ansi\ansicpg1252\deff0" + Fonts + Colors + body + "}");

    private static string Texts(TextDocument d) => string.Join("|", d.Paragraphs.Select(p => p.Text));

    private static Run RunWith(TextDocument d, string text) =>
        d.Paragraphs.SelectMany(p => p.Runs).First(r => r.Text.Contains(text));

    // ---- text ---------------------------------------------------------------

    [Fact]
    public void ParagraphsAreSplitAtPar()
    {
        var d = Read(@"\pard One\par Two\par Three");
        Assert.Equal("One|Two|Three", Texts(d));
    }

    [Fact]
    public void EscapedCharactersAreText() =>
        Assert.Equal(@"a{b}c\d", Texts(Read(@"\pard a\{b\}c\\d")));

    [Fact]
    public void SpecialCharactersBecomeTheirUnicode() =>
        Assert.Equal("a\u2014b\u2013c\td\u00A0e \u201Cq\u201D \u2018s\u2019 \u2022",
                     Texts(Read(@"\pard a\emdash b\endash c\tab d\~e \ldblquote q\rdblquote  \lquote s\rquote  \bullet")));

    [Fact]
    public void ALineBreakStaysInTheParagraphAndAPageBreakStartsANewOne() =>
        Assert.Equal("a" + TextDocument.LineBreak + "b|c", Texts(Read(@"\pard a\line b\page c")));

    [Fact]
    public void HexEscapesAreReadInTheDocumentsCodePage() =>
        Assert.Equal("café", Texts(Read(@"\pard caf\'e9")));

    [Fact]
    public void AndInTheFontsOwnCharacterSet() =>
        // Shift-JIS 82 A0 is HIRAGANA LETTER A.
        Assert.Equal("\u3042", Texts(Read(@"\pard\f2 \'82\'a0")));

    [Fact]
    public void UnicodeEscapesSkipTheirFallback()
    {
        Assert.Equal("\u20AC5", Texts(Read(@"\pard\uc1\u8364?5")));
        Assert.Equal("\u20AC\u20AC", Texts(Read(@"\pard\uc2\u8364\'80\'80\u8364??")));
        Assert.Equal("\uFFFD", Texts(Read(@"\pard\u-3?")));   // negative: the upper half
    }

    [Fact]
    public void ADocumentWithNoTextStillHasAParagraph() =>
        Assert.Single(Read("").Paragraphs);

    // ---- character formatting -------------------------------------------

    [Fact]
    public void CharacterFormattingIsRead()
    {
        var d = Read(@"\pard\plain\f1\fs28\cf2\b\i\ul\strike\highlight3 styled\plain  plain");
        var styled = RunWith(d, "styled").Format;
        Assert.Equal("Arial", styled.FontFamily);
        Assert.Equal(14, styled.FontSize);
        Assert.Equal("#D02020", styled.Foreground);
        Assert.True(styled.Bold && styled.Italic && styled.Underline && styled.Strikethrough);
        Assert.Equal("#FFFF00", styled.Highlight);

        var plain = RunWith(d, "plain").Format;
        Assert.Equal("Times New Roman", plain.FontFamily);
        Assert.Equal(12, plain.FontSize);
        Assert.False(plain.Bold || plain.Italic || plain.Underline || plain.Strikethrough);
        Assert.Null(plain.Highlight);
    }

    [Fact]
    public void AGroupsFormattingEndsWithTheGroup()
    {
        var d = Read(@"\pard a {\b bold {\i both} bold} a");
        Assert.False(RunWith(d, "a ").Format.Bold);
        Assert.True(RunWith(d, "both").Format.Italic);
        Assert.True(RunWith(d, "bold").Format.Bold);
        Assert.False(RunWith(d, "bold").Format.Italic);
        Assert.Equal("a bold both bold a", Texts(d));
    }

    [Fact]
    public void BlackIsTheAutomaticColourAndFollowsTheTheme() =>
        Assert.Equal("", RunWith(Read(@"\pard\cf1 black"), "black").Format.Foreground);

    [Fact]
    public void ZeroTurnsAToggleOff()
    {
        var d = Read(@"\pard\b on\b0  off\ul under\ulnone  over");
        Assert.True(RunWith(d, "on").Format.Bold);
        Assert.False(RunWith(d, "off").Format.Bold);
        Assert.True(RunWith(d, "under").Format.Underline);
        Assert.False(RunWith(d, "over").Format.Underline);
    }

    [Fact]
    public void HiddenTextIsKeptAsHidden()
    {
        // Since Phase 43: kept, hidden, taking no room until formatting marks show it.
        var d = Read(@"\pard seen{\v  hidden}");
        Assert.Equal("seen hidden", Texts(d));
        Assert.True(d.Paragraphs[0].Runs.Single(r => r.Text == " hidden").Format.Hidden);
        Assert.False(d.Paragraphs[0].Runs[0].Format.Hidden);
    }

    // ---- paragraphs -------------------------------------------------------

    [Fact]
    public void ParagraphFormattingIsReadInPoints()
    {
        var f = Read(@"\pard\qc\li720\ri360\fi-180\sb240\sa120\sl360\slmult1 x\par").Paragraphs[0].Format;
        Assert.Equal(ParagraphAlignment.Center, f.Alignment);
        Assert.Equal(36, f.IndentLeft);
        Assert.Equal(18, f.IndentRight);
        Assert.Equal(-9, f.FirstLineIndent);
        Assert.Equal(12, f.SpaceBefore);
        Assert.Equal(6, f.SpaceAfter);
        Assert.Equal(1.5, f.LineSpacing, 3);
    }

    [Fact]
    public void PardResetsTheParagraph()
    {
        var d = Read(@"\pard\qr right\par\pard left\par");
        Assert.Equal(ParagraphAlignment.Right, d.Paragraphs[0].Format.Alignment);
        Assert.Equal(ParagraphAlignment.Left, d.Paragraphs[1].Format.Alignment);
    }

    [Fact]
    public void AStyleIsKeptByName()
    {
        var d = RtfImporter.Read(@"{\rtf1\ansi{\stylesheet{\s0 Normal;}{\s1\b\fs32 heading 1,H1;}{\s9 My Style;}}" +
                                 @"\pard\s1 Title\par\pard\s9 Body\par}");
        Assert.Equal("Heading 1", d.Paragraphs[0].Format.StyleName);
        Assert.Equal("My Style", d.Paragraphs[1].Format.StyleName);   // a style of the file's own, kept since Phase 42
        Assert.True(d.Styles.Contains("My Style"));
        Assert.Equal("Title|Body", Texts(d));
    }

    // ---- lists ------------------------------------------------------------

    [Fact]
    public void OldStyleListsAreRead()
    {
        var d = Read(@"\pard{\pntext\'b7\tab}{\*\pn\pnlvlblt\pnf0{\pntxtb\'b7}}\fi-360\li720 bullet\par" +
                     @"\pard{\pntext 1.\tab}{\*\pn\pnlvlbody\pndec{\pntxta .}}\fi-360\li720 number\par" +
                     @"\pard plain\par");
        Assert.Equal("bullet|number|plain", Texts(d));
        Assert.Equal(ListKind.Bullet, d.Paragraphs[0].Format.List);
        Assert.Equal(ListKind.Number, d.Paragraphs[1].Format.List);
        Assert.Equal(ListKind.None, d.Paragraphs[2].Format.List);

        // The list's own indent is not counted twice.
        Assert.Equal(12, d.Paragraphs[0].Format.IndentLeft);
        Assert.Equal(0, d.Paragraphs[0].Format.FirstLineIndent);
    }

    [Fact]
    public void OldStyleMultilevelListsKeepTheirLevel()
    {
        var d = Read(@"\pard{\*\pn\pnlvl2\pnf0{\pntxtb o}}\li1440 bullet\par" +
                     @"\pard{\*\pn\pndec\pnlvl3{\pntxta .}}\li2160 number\par");
        Assert.Equal((ListKind.Bullet, 1), (d.Paragraphs[0].Format.List, d.Paragraphs[0].Format.ListLevel));
        Assert.Equal((ListKind.Number, 2), (d.Paragraphs[1].Format.List, d.Paragraphs[1].Format.ListLevel));
    }

    [Fact]
    public void ListTableListsAreRead()
    {
        const string lists =
            @"{\*\listtable" +
            @"{\list\listtemplateid1{\listlevel\levelnfc23{\leveltext\'01\'b7;}}{\listlevel\levelnfc0{\leveltext\'02\'01.;}}\listid10}" +
            @"{\list\listtemplateid2{\listlevel\levelnfc0{\leveltext\'02\'00.;}}\listid20}}" +
            @"{\*\listoverridetable{\listoverride\listid10\listoverridecount0\ls1}{\listoverride\listid20\listoverridecount0\ls2}}";

        var d = RtfImporter.Read(@"{\rtf1\ansi" + lists +
                                 @"\pard\ls1 bullet\par\pard\ls1\ilvl1 nested\par\pard\ls2 numbered\par}");
        Assert.Equal(ListKind.Bullet, d.Paragraphs[0].Format.List);
        Assert.Equal((ListKind.Number, 1), (d.Paragraphs[1].Format.List, d.Paragraphs[1].Format.ListLevel));
        Assert.Equal(ListKind.Number, d.Paragraphs[2].Format.List);
        Assert.Equal("bullet|nested|numbered", Texts(d));
    }

    // ---- tables -----------------------------------------------------------

    [Fact]
    public void ATableBecomesCellsOfOneTable()
    {
        var d = Read(@"\pard before\par" +
                     @"\trowd\trgaph108\trhdr\clbrdrt\brdrs\brdrw15\brdrcf2\clcbpat3\cellx2880\cellx5760" +
                     @"\pard\intbl a\cell b\cell\row" +
                     @"\trowd\trgaph108\cellx2880\cellx5760" +
                     @"\pard\intbl c\cell d\par d2\cell\row" +
                     @"\pard after\par");

        Assert.Equal("before|a|b|c|d|d2|after", Texts(d));
        var table = d.Paragraphs[1].Format.Table!;
        Assert.Equal((2, 2), (table.RowCount, table.ColumnCount));
        Assert.Equal(new[] { 144.0, 144.0 }, table.ColumnWidths);
        Assert.True(table.HeaderRow);
        Assert.Equal("#FFFF00", table.HeaderShading);
        Assert.Equal(0.75, table.BorderWidth);
        Assert.Equal("#D02020", table.BorderColor);
        Assert.Equal(5.4, table.CellPadding, 3);

        var cells = d.Paragraphs.Skip(1).Take(5).Select(p => p.Format.Cell!.ToString());
        Assert.Equal(new[] { "r0c0", "r0c1", "r1c0", "r1c1", "r1c1" }, cells);
        Assert.False(d.Paragraphs[6].Format.InTable);
        Assert.Single(d.Tables());
    }

    [Fact]
    public void MergedCellsKeepTheirSpans()
    {
        // Row 0: one cell across both columns. Rows 1-2: a tall cell on the left.
        var d = Read(@"\trowd\clmgf\cellx2880\clmrg\cellx5760\pard\intbl wide\cell\cell\row" +
                     @"\trowd\clvmgf\cellx2880\cellx5760\pard\intbl tall\cell r1\cell\row" +
                     @"\trowd\clvmrg\cellx2880\cellx5760\pard\intbl\cell r2\cell\row");

        var region = d.Tables().Single();
        Assert.Equal("r0c0[1x2]", region.CellAt(0, 1)!.ToString());
        Assert.Equal("r1c0[2x1]", region.CellAt(2, 0)!.ToString());
        Assert.Equal("wide", d.Paragraphs[region.Cell(0, 0)[0]].Text);
        Assert.Equal("tall", d.Paragraphs[region.Cell(1, 0)[0]].Text);
        Assert.Empty(region.Cell(2, 0));
        Assert.Equal("r2", d.Paragraphs[region.Cell(2, 1)[0]].Text);
    }

    [Fact]
    public void AWideCellOverTwoNarrowOnesSpansThem()
    {
        // Word writes a horizontally merged cell as one wider cell.
        var d = Read(@"\trowd\cellx5760\pard\intbl wide\cell\row" +
                     @"\trowd\cellx2880\cellx5760\pard\intbl a\cell b\cell\row");
        var region = d.Tables().Single();
        Assert.Equal(2, region.ColumnCount);
        Assert.Equal("r0c0[1x2]", region.CellAt(0, 1)!.ToString());
    }

    [Fact]
    public void ATableAtTheEndGetsAParagraphAfterIt()
    {
        var d = Read(@"\trowd\cellx2880\pard\intbl only\cell\row");
        Assert.False(d.Paragraphs[0].Format.InTable);   // and one before, at the very start
        Assert.True(d.Paragraphs[1].Format.InTable);
        Assert.False(d.Paragraphs[^1].Format.InTable);
    }

    // ---- pictures ---------------------------------------------------------

    private static readonly byte[] TinyPngHeader =
    {
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, (byte)'I', (byte)'H', (byte)'D', (byte)'R',
        0x00, 0x00, 0x00, 0x30, 0x00, 0x00, 0x00, 0x18,   // 48 x 24
        0x08, 0x06, 0x00, 0x00, 0x00,
    };

    private static string Hex(byte[] bytes) => string.Concat(bytes.Select(b => b.ToString("x2")));

    [Fact]
    public void APngPictureIsAnImageRun()
    {
        var d = Read(@"\pard x{\pict\pngblip\picw48\pich24\picwgoal1440\pichgoal720 " + Hex(TinyPngHeader) + "}y");
        var image = d.Paragraphs[0].Runs.Single(r => r.IsImage).Image!;
        Assert.Equal("png", image.Format);
        Assert.Equal((48, 24), (image.PixelWidth, image.PixelHeight));
        Assert.Equal((72.0, 36.0), (image.Width, image.Height));
        Assert.Equal(TinyPngHeader, image.ToBytes());
        Assert.Equal("x" + Run.ObjectReplacementText + "y", d.Paragraphs[0].Text);
    }

    [Fact]
    public void BinaryPictureDataIsReadRaw()
    {
        var raw = Encoding.Latin1.GetString(TinyPngHeader);
        var d = Read(@"\pard{\pict\pngblip\bin" + TinyPngHeader.Length + " " + raw + "}");
        Assert.Equal(TinyPngHeader, d.Paragraphs[0].Runs.Single().Image!.ToBytes());
    }

    [Fact]
    public void ScalingAppliesToTheGoalSize()
    {
        var d = Read(@"\pard{\pict\pngblip\picwgoal1440\pichgoal720\picscalex50\picscaley50 " + Hex(TinyPngHeader) + "}");
        var image = d.Paragraphs[0].Runs.Single().Image!;
        Assert.Equal((36.0, 18.0), (image.Width, image.Height));
    }

    [Fact]
    public void AMetafileIsLeftOutAndItsFallbackNotDoubled()
    {
        // Word's pair: the picture for new readers, and a metafile for old ones.
        var d = Read(@"\pard a{\*\shppict{\pict\pngblip " + Hex(TinyPngHeader) + @"}}{\nonshppict{\pict\wmetafile8 0102}}b" +
                     @"{\pict\wmetafile8 0102}c");
        Assert.Equal(1, d.Paragraphs[0].Runs.Count(r => r.IsImage));
        Assert.Equal("a" + Run.ObjectReplacementText + "bc", d.Paragraphs[0].Text);
    }

    private static string Shape(string controls, string properties, bool picture = true) =>
        @"{\shp{\*\shpinst\shpleft0\shptop0\shpright1440\shpbottom720" + controls + properties +
        (picture ? @"{\sp{\sn pib}{\sv {\pict\pngblip " + Hex(TinyPngHeader) + "}}}" : "") +
        @"}{\shprslt {\pict\pngblip " + Hex(TinyPngHeader) + "}}}";

    private static ImageContent ShapePicture(string controls, string properties = "") =>
        Read(@"\pard " + Shape(controls, properties) + "text").Paragraphs[0].Runs.Single(r => r.IsImage).Image!;

    [Theory]
    [InlineData(@"\shpwr2\shpwrk0", @"{\sp{\sn posh}{\sv 1}}", ImageWrap.Left)]
    [InlineData(@"\shpwr2\shpwrk0", @"{\sp{\sn posh}{\sv 3}}", ImageWrap.Right)]
    [InlineData(@"\shpwr4\shpwrk1", "", ImageWrap.Right)]    // tight, text on the left only
    [InlineData(@"\shpwr2\shpwrk2", "", ImageWrap.Left)]     // text on the right only
    [InlineData(@"\shpwr3", @"{\sp{\sn posh}{\sv 3}}", ImageWrap.None)]    // in front of text: not a wrap
    [InlineData(@"\shpwr1", "", ImageWrap.None)]             // top and bottom
    public void APictureShapeFloatsWhereTextCanFlowBesideIt(string controls, string properties, ImageWrap expected) =>
        Assert.Equal(expected, ShapePicture(controls, properties).Wrap);

    [Fact]
    public void AShapeIsTheSizeItsBoundsSay()
    {
        var image = ShapePicture(@"\shpwr2");
        Assert.Equal((72.0, 36.0), (image.Width, image.Height));
        Assert.Equal((48, 24), (image.PixelWidth, image.PixelHeight));
    }

    [Fact]
    public void AShapeIsReadOnceNotAlsoAsItsFallback() =>
        Assert.Single(Read(@"\pard " + Shape(@"\shpwr2", "")).Paragraphs[0].Runs, r => r.IsImage);

    [Fact]
    public void AShapeWithNoPictureIsLeftOutTextBoxAndAll() =>
        Assert.Equal("before after",
                     Texts(Read(@"\pard before " + Shape(@"\shpwr2", @"{\shptxt boxed text}", picture: false) + "after")));

    // ---- headers, footers, fields ---------------------------------------

    [Fact]
    public void HeadersAndFootersFillTheirThreeSlots()
    {
        var d = Read(@"{\header\pard\plain\f1\fs18\cf2 Report\tab Draft\tab Page \chpgn  of {\field{\*\fldinst NUMPAGES }{\fldrslt 9}}\par}" +
                     @"{\footer\pard\qc\plain Confidential\par}\titlepg" +
                     @"\pard body\par");

        Assert.Equal("body", Texts(d));
        Assert.Equal(("Report", "Draft", "Page {page} of {pages}"), (d.Header.Left, d.Header.Center, d.Header.Right));
        Assert.Equal("Arial", d.Header.Format.FontFamily);
        Assert.Equal(9, d.Header.Format.FontSize);
        Assert.Equal(("", "Confidential", ""), (d.Footer.Left, d.Footer.Center, d.Footer.Right));
        Assert.False(d.Header.ShowOnFirstPage);
        Assert.Equal(ParagraphAlignment.Left, d.Paragraphs[0].Format.Alignment);   // the footer's centring stays there
    }

    [Fact]
    public void AFieldInTheBodyShowsItsResult() =>
        Assert.Equal("see the site now",
                     Texts(Read(@"\pard see {\field{\*\fldinst HYPERLINK ""https://example.com""}{\fldrslt the site}} now")));

    // ---- what is skipped --------------------------------------------------

    [Fact]
    public void WhatTheModelCannotHoldIsLeftOutQuietly()
    {
        var d = Read(@"{\info{\title A title}{\author Someone}}{\*\generator Writer;}{\*\unknownthing secret}" +
                     @"\pard text{\footnote\pard footnote text}{\*\annotation comment} more\par");

        // A footnote is held now (Phase 11.3): its reference in the text, its text in the note.
        Assert.Equal("text" + SharpWriter.Model.Run.ObjectReplacement + " more", Texts(d));
        Assert.Equal("footnote text", d.Notes().Single().Note.Text);
    }

    [Theory]
    [InlineData(@"\pard text{\super\chftn}{\footnote\pard {\super\chftn} footnote text} more\par")]
    [InlineData(@"\pard text{\footnote\pard\plain\fs22 footnote text}\plain  more\par")]
    [InlineData(@"\pard text{\footnote\pard\plain {\plain\fs22\super\chftn} \plain\fs22 footnote text} more\par")]
    public void AGroupOrPlainInsideANoteDoesNotEndIt(string body)
    {
        var d = Read(body);
        Assert.Equal("text" + SharpWriter.Model.Run.ObjectReplacement + " more", Texts(d));
        Assert.Equal("footnote text", d.Notes().Single().Note.Text);
    }

    // ---- what is not RTF, or broken ---------------------------------------

    [Fact]
    public void RecognisesRtfWithABomOrLeadingSpace()
    {
        Assert.True(RtfImporter.LooksLikeRtf(Encoding.UTF8.GetPreamble().Concat(Encoding.ASCII.GetBytes(@"{\rtf1}")).ToArray()));
        Assert.True(RtfImporter.LooksLikeRtf(Encoding.ASCII.GetBytes("\r\n  {\\rtf1}")));
        Assert.False(RtfImporter.LooksLikeRtf(Encoding.ASCII.GetBytes("{\\rt")));
        Assert.False(RtfImporter.LooksLikeRtf(Encoding.ASCII.GetBytes("Hello")));
    }

    [Fact]
    public void TextThatIsNotRtfIsRefused() =>
        Assert.Throws<FormatException>(() => RtfImporter.Read("Hello"));

    [Theory]
    [InlineData(@"{\rtf1\ansi \pard unclosed {\b group")]
    [InlineData(@"{\rtf1\ansi \pard extra}}} braces\par}")]
    [InlineData(@"{\rtf1\ansi \pard truncated\")]
    [InlineData(@"{\rtf1\ansi \pard bad hex \'zz and \u99999999999? done}")]
    [InlineData(@"{\rtf1\ansi \trowd\cellx-5\cellx-10\pard\intbl a\cell\row\cell\row}")]
    [InlineData(@"{\rtf1\ansi {\pict\pngblip\bin999999 short}}")]
    public void BrokenFilesStillOpen(string rtf)
    {
        var d = RtfImporter.Read(rtf);
        Assert.NotEmpty(d.Paragraphs);
    }
}
