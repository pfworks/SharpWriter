namespace SharpWriter.Tests;

public class CommandLineTests
{
    private static readonly string Here = Path.Combine(Path.GetTempPath(), "sw-cmd");

    [Fact]
    public void NoArgumentsIsNoDocument()
    {
        Assert.Null(CommandLine.DocumentPath(null));
        Assert.Null(CommandLine.DocumentPath(Array.Empty<string>()));
        Assert.Null(CommandLine.DocumentPath(new[] { "", "  " }));
    }

    [Fact]
    public void AFullPathIsTakenAsItIs()
    {
        var path = Path.Combine(Here, "My Report.docx");
        Assert.Equal(path, CommandLine.DocumentPath(new[] { path }, Here));
    }

    [Fact]
    public void ARelativePathIsTakenFromTheStartingDirectory() =>
        Assert.Equal(Path.Combine(Here, "letters", "draft.swdoc"),
                     CommandLine.DocumentPath(new[] { Path.Combine("letters", "draft.swdoc") }, Here));

    [Fact]
    public void SwitchesAreSkipped() =>
        Assert.Equal(Path.Combine(Here, "notes.rtf"), CommandLine.DocumentPath(new[] { "--verbose", "notes.rtf" }, Here));

    [Fact]
    public void QuotesLeftAroundAPathAreRemoved() =>
        Assert.Equal(Path.Combine(Here, "a b.txt"), CommandLine.DocumentPath(new[] { "\"a b.txt\"" }, Here));

    [Fact]
    public void OnlyTheFirstDocumentIsOpened() =>
        Assert.Equal(Path.Combine(Here, "first.swdoc"), CommandLine.DocumentPath(new[] { "first.swdoc", "second.swdoc" }, Here));
}
