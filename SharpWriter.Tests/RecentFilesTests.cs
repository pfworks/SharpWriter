using SharpWriter;

namespace SharpWriter.Tests;

public class RecentFilesTests
{
    private static string Temp(string name) => Path.Combine(Path.GetTempPath(), name);

    [Fact]
    public void NewestGoesFirst()
    {
        var recent = new RecentFiles();
        recent.Add(Temp("a.swdoc"));
        recent.Add(Temp("b.swdoc"));

        Assert.Equal("b.swdoc", Path.GetFileName(recent.Paths[0]));
        Assert.Equal("a.swdoc", Path.GetFileName(recent.Paths[1]));
    }

    [Fact]
    public void ReopeningAFileMovesItToTheTopRatherThanDuplicating()
    {
        var recent = new RecentFiles();
        recent.Add(Temp("a.swdoc"));
        recent.Add(Temp("b.swdoc"));
        recent.Add(Temp("a.swdoc"));

        Assert.Equal(2, recent.Count);
        Assert.Equal("a.swdoc", Path.GetFileName(recent.Paths[0]));
    }

    [Fact]
    public void TheListIsCapped()
    {
        var recent = new RecentFiles();
        for (var i = 0; i < RecentFiles.Capacity + 5; i++) recent.Add(Temp($"f{i}.swdoc"));

        Assert.Equal(RecentFiles.Capacity, recent.Count);

        // The oldest fell off; the newest is still first.
        Assert.Equal($"f{RecentFiles.Capacity + 4}.swdoc", Path.GetFileName(recent.Paths[0]));
    }

    [Fact]
    public void PathsAreResolvedSoOneFileIsRecognisedHoweverItWasReached()
    {
        var recent = new RecentFiles();
        recent.Add(Temp("a.swdoc"));
        recent.Add(Path.Combine(Path.GetTempPath(), ".", "a.swdoc"));

        Assert.Equal(1, recent.Count);
    }

    [Fact]
    public void BlankPathsAreIgnored()
    {
        var recent = new RecentFiles();
        recent.Add(null);
        recent.Add("");
        recent.Add("   ");

        Assert.Equal(0, recent.Count);
    }

    [Fact]
    public void RemovingTakesAFileOutOfTheList()
    {
        var recent = new RecentFiles();
        recent.Add(Temp("a.swdoc"));
        recent.Add(Temp("b.swdoc"));

        recent.Remove(Temp("a.swdoc"));

        Assert.Equal(1, recent.Count);
        Assert.Equal("b.swdoc", Path.GetFileName(recent.Paths[0]));
    }

    [Fact]
    public void RestoringFromSavedPathsKeepsTheirOrderAndCap()
    {
        var saved = Enumerable.Range(0, RecentFiles.Capacity + 3)
            .Select(i => Temp($"g{i}.swdoc"));

        var recent = new RecentFiles(saved);

        Assert.Equal(RecentFiles.Capacity, recent.Count);
        Assert.Equal("g0.swdoc", Path.GetFileName(recent.Paths[0]));
    }

    [Fact]
    public void RestoringDropsDuplicates()
    {
        var recent = new RecentFiles(new[] { Temp("a.swdoc"), Temp("a.swdoc"), Temp("b.swdoc") });
        Assert.Equal(2, recent.Count);
    }

    [Fact]
    public void ExistingFiltersOutFilesThatHaveGone()
    {
        var real = Temp($"sw-recent-{Guid.NewGuid():N}.swdoc");
        File.WriteAllText(real, "{}");

        try
        {
            var recent = new RecentFiles();
            recent.Add(real);
            recent.Add(Temp($"sw-missing-{Guid.NewGuid():N}.swdoc"));

            Assert.Equal(2, recent.Count);
            Assert.Single(recent.Existing());
        }
        finally
        {
            File.Delete(real);
        }
    }

    // ========================================
    // Menu labels
    // ========================================

    [Fact]
    public void ALabelIsJustTheFileName()
    {
        var paths = new[] { @"C:\one\report.swdoc", @"C:\two\notes.swdoc" };
        Assert.Equal("report.swdoc", RecentFiles.Label(paths[0], paths));
    }

    [Fact]
    public void ClashingNamesAreDisambiguatedByFolder()
    {
        var paths = new[] { @"C:\one\report.swdoc", @"C:\two\report.swdoc" };

        var first = RecentFiles.Label(paths[0], paths);
        var second = RecentFiles.Label(paths[1], paths);

        Assert.NotEqual(first, second);
        Assert.Contains("one", first);
        Assert.Contains("two", second);
    }
}
