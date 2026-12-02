using SharpWriter;
using SharpWriter.Model;

namespace SharpWriter.Tests;

public class AutosaveTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), $"sw-recovery-{Guid.NewGuid():N}");

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
        }
        catch
        {
            // A leftover temp directory is not worth failing a test over.
        }
    }

    /// <summary>
    /// A store that treats the writing process as gone — which is what a crash
    /// looks like, and what a test cannot otherwise arrange, since it writes
    /// its snapshots from the very process that is asking.
    /// </summary>
    private AutosaveStore Store(string id) => new(_directory, id, isProcessAlive: _ => false);

    /// <summary>A store using the real liveness check.</summary>
    private AutosaveStore StoreWithRealLiveness(string id) => new(_directory, id);

    [Fact]
    public void WritingASnapshotCreatesARecoverableDocument()
    {
        Store("writer").Write(TextDocument.FromText("work in progress"), @"C:\docs\report.swdoc");

        // A different session id: the writer's own snapshot is not offered to it.
        var found = Store("reader").FindRecoverable();

        Assert.Single(found);
        Assert.Equal(@"C:\docs\report.swdoc", found[0].OriginalPath);
        Assert.Equal("report.swdoc", found[0].DisplayName);
    }

    [Fact]
    public void ASnapshotIsAnOrdinaryDocumentThatCanBeReopened()
    {
        var original = TextDocument.FromText("heading\nbody");
        original.ApplyStyle(0, 0, original.Styles.Get("Heading 1"));

        Store("writer").Write(original, null);
        var found = Store("reader").FindRecoverable();

        var restored = DocumentFile.Deserialize(File.ReadAllText(found[0].SnapshotPath));

        Assert.Equal("heading\nbody", restored.GetText());
        Assert.Equal("Heading 1", restored.Paragraphs[0].Format.StyleName);
    }

    [Fact]
    public void AnUnsavedDocumentIsNamedForThePrompt()
    {
        Store("writer").Write(TextDocument.FromText("x"), originalPath: null);
        var found = Store("reader").FindRecoverable();

        Assert.Null(found[0].OriginalPath);
        Assert.Equal("Untitled document", found[0].DisplayName);
    }

    [Fact]
    public void ASessionDoesNotOfferToRecoverItsOwnSnapshot()
    {
        var store = Store("same");
        store.Write(TextDocument.FromText("x"), null);

        Assert.Empty(store.FindRecoverable());
    }

    [Fact]
    public void ClearingRemovesTheSnapshot()
    {
        var writer = Store("writer");
        writer.Write(TextDocument.FromText("x"), null);
        writer.Clear();

        Assert.Empty(Store("reader").FindRecoverable());
    }

    [Fact]
    public void WritingAgainReplacesTheEarlierSnapshot()
    {
        var writer = Store("writer");
        writer.Write(TextDocument.FromText("first"), null);
        writer.Write(TextDocument.FromText("second"), null);

        var found = Store("reader").FindRecoverable();

        Assert.Single(found);
        Assert.Equal("second", DocumentFile.Deserialize(File.ReadAllText(found[0].SnapshotPath)).GetText());
    }

    [Fact]
    public void DiscardingARecoveredDocumentRemovesItForGood()
    {
        Store("writer").Write(TextDocument.FromText("x"), null);

        var reader = Store("reader");
        var found = reader.FindRecoverable();
        reader.Discard(found[0]);

        Assert.Empty(reader.FindRecoverable());
    }

    [Fact]
    public void SeveralSnapshotsComeBackNewestFirst()
    {
        Store("older").Write(TextDocument.FromText("older"), null);
        Thread.Sleep(20);
        Store("newer").Write(TextDocument.FromText("newer"), null);

        var found = Store("reader").FindRecoverable();

        Assert.Equal(2, found.Count);
        Assert.True(found[0].SavedAt >= found[1].SavedAt);
    }

    [Fact]
    public void MetadataWithoutItsSnapshotIsCleanedUpRatherThanOffered()
    {
        Store("writer").Write(TextDocument.FromText("x"), null);
        File.Delete(Path.Combine(_directory, "writer.swdoc"));

        var reader = Store("reader");

        Assert.Empty(reader.FindRecoverable());
        Assert.False(File.Exists(Path.Combine(_directory, "writer.meta.json")));
    }

    [Fact]
    public void CorruptMetadataIsSkippedRatherThanThrowing()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, "broken.swdoc"), "{}");
        File.WriteAllText(Path.Combine(_directory, "broken.meta.json"), "not json at all");

        Assert.Empty(Store("reader").FindRecoverable());
    }

    [Fact]
    public void AnAbsentRecoveryDirectoryIsNotAnError()
        => Assert.Empty(new AutosaveStore(Path.Combine(_directory, "nope"), "reader").FindRecoverable());

    [Fact]
    public void ASnapshotFromALiveProcessIsNotOfferedForRecovery()
    {
        // Write() records the current process id, which really is alive, so the
        // real predicate must not mistake it for a crash — that is how a second
        // open window would otherwise be treated.
        StoreWithRealLiveness("writer").Write(TextDocument.FromText("x"), null);

        Assert.Empty(StoreWithRealLiveness("reader").FindRecoverable());
    }
}
