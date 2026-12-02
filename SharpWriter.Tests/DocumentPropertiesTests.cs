using SharpWriter.Import;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>Document properties (Phase 20): the save's stamp, .swdoc, and reading them from RTF and LaTeX.</summary>
public class DocumentPropertiesTests
{
    static readonly DateTime Monday = new(2026, 10, 26, 9, 30, 15);

    [Fact]
    public void A_save_records_when_and_by_whom_and_names_an_author_if_there_is_none()
    {
        var first = DocumentProperties.Empty.Saved("Rory", Monday);
        Assert.Equal(("Rory", Monday, Monday, "Rory"), (first.Author, first.Created, first.Modified, first.LastModifiedBy));

        var later = first with { Author = "A. Writer" };
        var second = later.Saved("Zoe", Monday.AddDays(1));
        Assert.Equal(("A. Writer", Monday, Monday.AddDays(1), "Zoe"), (second.Author, second.Created, second.Modified, second.LastModifiedBy));
    }

    [Fact]
    public void Swdoc_keeps_them_and_writes_nothing_for_none()
    {
        var d = TextDocument.FromText("Text");
        Assert.DoesNotContain("Properties", DocumentFile.Serialize(d));
        d.Properties = new DocumentProperties { Title = "T", Subject = "S", Author = "A", Keywords = "k1, k2", Description = "Two\nlines", Created = Monday, Modified = Monday, LastModifiedBy = "B" };
        Assert.Equal(d.Properties, DocumentFile.Deserialize(DocumentFile.Serialize(d)).Properties);
    }

    [Fact]
    public void The_final_text_keeps_them()
    {
        var d = TextDocument.FromText("Text");
        d.Properties = new DocumentProperties { Title = "Kept" };
        var (s, l, f, _) = Revisions.TrackedReplace(d, 0, 0, DocumentFragment.FromText("New ", CharacterFormat.Default), "Rory", Monday);
        d.Replace(s, l, f);
        Assert.Equal("Kept", Revisions.Resolved(d).Properties.Title);
    }

    [Fact]
    public void Rtf_info_is_read_as_Word_writes_it()
    {
        var d = RtfImporter.Read(
            @"{\rtf1\ansi{\info{\title The Garden}{\subject Roses}{\author Zo\'eb \{ed\}}{\operator Rory}{\keywords roses, soil}" +
            @"{\doccomm A note.}{\creatim\yr2026\mo10\dy19\hr9\min30}{\revtim\yr2026\mo10\dy26\hr14\min5}{\nofpages1}}\pard Body text.\par}");
        Assert.Equal("Body text.", d.GetText());
        Assert.Equal(new DocumentProperties
        {
            Title = "The Garden", Subject = "Roses", Author = "Zoë {ed}", LastModifiedBy = "Rory", Keywords = "roses, soil", Description = "A note.",
            Created = new DateTime(2026, 10, 19, 9, 30, 0), Modified = new DateTime(2026, 10, 26, 14, 5, 0),
        }, d.Properties);
    }

    [Fact]
    public void Latex_hypersetup_is_read_and_a_named_author_too()
    {
        var path = Path.Combine(Path.GetTempPath(), $"props-{Guid.NewGuid():N}.tex");
        try
        {
            File.WriteAllText(path, @"\documentclass{article}" + "\n" + @"\usepackage[hidelinks]{hyperref}" + "\n" +
                @"\hypersetup{pdftitle={The Garden \& More}, pdfsubject={Roses}, pdfkeywords={roses, soil}}" + "\n" +
                @"\author{Rory Toma}" + "\n" + @"\begin{document}Text.\end{document}");
            var d = LatexImporter.Load(path);
            Assert.Equal(("The Garden & More", "Roses", "roses, soil", "Rory Toma"), (d.Properties.Title, d.Properties.Subject, d.Properties.Keywords, d.Properties.Author));
        }
        finally { File.Delete(path); }
    }
}
