using SharpWriter.Model;
using SharpWriter.Spelling;

namespace SharpWriter.Tests;

/// <summary>
/// A provider that flags an explicit set of words, so the service's own
/// behaviour — caching, filtering, offset mapping, the user dictionary — is
/// tested without depending on whichever dictionaries the machine happens to
/// have installed.
/// </summary>
internal sealed class FakeSpellProvider : ISpellCheckProvider
{
    private readonly HashSet<string> _wrong;

    public FakeSpellProvider(params string[] wrong)
        => _wrong = new HashSet<string>(wrong, StringComparer.OrdinalIgnoreCase);

    public bool IsAvailable { get; set; } = true;
    public string Language => "test";

    /// <summary>How many times the backend was actually consulted.</summary>
    public int CheckCalls { get; private set; }

    public List<string> Added { get; } = new();

    public IReadOnlyList<SpellError> Check(string text)
    {
        CheckCalls++;

        var errors = new List<SpellError>();
        var index = 0;

        while (index < text.Length)
        {
            if (!char.IsLetterOrDigit(text[index])) { index++; continue; }

            var start = index;
            while (index < text.Length && !char.IsWhiteSpace(text[index])) index++;

            var word = text[start..index].Trim('.', ',', '!', '?', ';', ':', '"', '\'');
            if (word.Length > 0 && _wrong.Contains(word))
            {
                var at = text.IndexOf(word, start, StringComparison.Ordinal);
                if (at >= 0) errors.Add(new SpellError(at, word.Length, word));
            }
        }

        return errors;
    }

    public IReadOnlyList<string> Suggest(string word) => new[] { word + "-fixed" };

    public void Add(string word) => Added.Add(word);
}

public class SpellCheckTests
{
    private static SpellCheckService Service(FakeSpellProvider provider) =>
        new(provider, UserDictionary.Transient()) { Enabled = true };

    // ========================================
    // Finding misspellings
    // ========================================

    [Fact]
    public void MisspellingsAreReportedWithAbsoluteOffsets()
    {
        var doc = TextDocument.FromText("the quik fox\nran teh way");
        var service = Service(new FakeSpellProvider("quik", "teh"));

        var errors = service.Check(doc).ToList();

        Assert.Equal(2, errors.Count);
        Assert.Equal("quik", errors[0].Word);
        Assert.Equal(4, errors[0].Start);

        // Second paragraph: offsets carry across the break.
        Assert.Equal("teh", errors[1].Word);
        Assert.Equal(17, errors[1].Start);
        Assert.Equal("teh", doc.GetText(errors[1].Start, errors[1].Length));
    }

    [Fact]
    public void EveryReportedRangeMatchesTheDocumentText()
    {
        var doc = TextDocument.FromText("alpha wrng beta\nwrng gamma\n\nwrng");
        var service = Service(new FakeSpellProvider("wrng"));

        foreach (var error in service.Check(doc))
            Assert.Equal(error.Word, doc.GetText(error.Start, error.Length));
    }

    [Fact]
    public void NothingIsReportedWhenDisabled()
    {
        var service = Service(new FakeSpellProvider("quik"));
        service.Enabled = false;

        Assert.Empty(service.Check(TextDocument.FromText("quik")));
    }

    [Fact]
    public void NothingIsReportedWithoutAProvider()
    {
        var service = new SpellCheckService(NullSpellCheckProvider.Instance, UserDictionary.Transient())
        {
            Enabled = true,
        };

        Assert.Empty(service.Check(TextDocument.FromText("quik teh")));
        Assert.False(service.IsAvailable);
    }

    // ========================================
    // What should not be flagged
    // ========================================

    [Fact]
    public void AnEmbeddedImageDoesNotMakeItsNeighbourLookWrong()
    {
        // The image character sits against "fox"; if it were passed through it
        // would join the word and the dictionary would reject the result.
        var doc = new TextDocument(new[]
        {
            new Paragraph(new[]
            {
                new Run("a "),
                Run.ForImage(new ImageContent { Data = "AAAA" }),
                new Run("fox"),
            }),
        });

        var service = Service(new FakeSpellProvider("\uFFFCfox"));
        Assert.Empty(service.Check(doc));
    }

    [Theory]
    [InlineData("https://example.com/wrng")]
    [InlineData("www.wrng.com")]
    [InlineData("someone@wrng.com")]
    [InlineData("C:\\wrng\\path")]
    [InlineData("folder/wrng")]
    public void AddressesAreNotFlagged(string token)
    {
        var doc = TextDocument.FromText($"see {token} today");
        var service = Service(new FakeSpellProvider("wrng"));

        Assert.Empty(service.Check(doc));
    }

    [Fact]
    public void WordsWithDigitsAreNotFlagged()
    {
        var doc = TextDocument.FromText("build wrng2 now");
        var service = Service(new FakeSpellProvider("wrng2"));

        Assert.Empty(service.Check(doc));
    }

    [Fact]
    public void AcronymsAreNotFlagged()
    {
        var doc = TextDocument.FromText("the HTTP and XYZQ specs");
        var service = Service(new FakeSpellProvider("HTTP", "XYZQ"));

        Assert.Empty(service.Check(doc));
    }

    [Fact]
    public void AnOrdinaryWordIsStillFlaggedNextToAnAddress()
    {
        var doc = TextDocument.FromText("visit https://example.com for teh news");
        var service = Service(new FakeSpellProvider("teh"));

        var errors = service.Check(doc);
        Assert.Single(errors);
        Assert.Equal("teh", errors[0].Word);
    }

    // ========================================
    // The user dictionary
    // ========================================

    [Fact]
    public void AddedWordsStopBeingFlagged()
    {
        var doc = TextDocument.FromText("Kubernetes is fine");
        var service = Service(new FakeSpellProvider("Kubernetes"));

        Assert.Single(service.Check(doc));

        service.AddToDictionary("Kubernetes");
        Assert.Empty(service.Check(doc));
    }

    [Fact]
    public void AddingAlsoTellsTheBackend()
    {
        var provider = new FakeSpellProvider("Kubernetes");
        var service = Service(provider);

        service.AddToDictionary("Kubernetes");
        Assert.Contains("Kubernetes", provider.Added);
    }

    [Fact]
    public void AcceptanceIsCaseInsensitive()
    {
        var doc = TextDocument.FromText("kubernetes and Kubernetes");
        var service = Service(new FakeSpellProvider("kubernetes", "Kubernetes"));

        service.AddToDictionary("Kubernetes");
        Assert.Empty(service.Check(doc));
    }

    [Fact]
    public void IgnoringAcceptsWithoutTellingTheBackend()
    {
        var provider = new FakeSpellProvider("Zyxwv");
        var service = Service(provider);

        service.Ignore("Zyxwv");

        Assert.Empty(service.Check(TextDocument.FromText("Zyxwv here")));
        Assert.Empty(provider.Added);
    }

    [Fact]
    public void TheDictionaryFileRoundTrips()
    {
        var path = Path.Combine(Path.GetTempPath(), $"sw-dict-{Guid.NewGuid():N}.txt");
        try
        {
            var first = new UserDictionary(path);
            first.Add("Kubernetes");
            first.Add("Avalonia");

            var second = new UserDictionary(path);

            Assert.True(second.Contains("kubernetes"));
            Assert.True(second.Contains("Avalonia"));
            Assert.Equal(2, second.Words.Count);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void AnIgnoredWordIsNotWrittenToTheFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"sw-dict-{Guid.NewGuid():N}.txt");
        try
        {
            var first = new UserDictionary(path);
            first.Ignore("Temporary");

            Assert.True(first.Contains("Temporary"));
            Assert.False(new UserDictionary(path).Contains("Temporary"));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void AMissingDictionaryFileIsNotAnError()
    {
        var path = Path.Combine(Path.GetTempPath(), $"sw-missing-{Guid.NewGuid():N}.txt");
        Assert.Empty(new UserDictionary(path).Words);
    }

    // ========================================
    // Caching
    // ========================================

    [Fact]
    public void UnchangedParagraphsAreNotRechecked()
    {
        var doc = TextDocument.FromText("one wrng\ntwo\nthree");
        var provider = new FakeSpellProvider("wrng");
        var service = Service(provider);

        service.Check(doc);
        var afterFirst = provider.CheckCalls;

        service.Check(doc);

        // Nothing changed, so the backend should not be consulted again.
        Assert.Equal(afterFirst, provider.CheckCalls);
    }

    [Fact]
    public void OnlyTheEditedParagraphIsRechecked()
    {
        var doc = TextDocument.FromText("one\ntwo\nthree");
        var provider = new FakeSpellProvider("wrng");
        var service = Service(provider);

        service.Check(doc);
        var afterFirst = provider.CheckCalls;

        doc.Insert(0, DocumentFragment.FromText("X"));   // touches paragraph one only
        service.Check(doc);

        Assert.Equal(afterFirst + 1, provider.CheckCalls);
    }

    [Fact]
    public void AddingToTheDictionaryForcesARecheck()
    {
        var doc = TextDocument.FromText("Kubernetes");
        var provider = new FakeSpellProvider("Kubernetes");
        var service = Service(provider);

        service.Check(doc);
        var afterFirst = provider.CheckCalls;

        service.AddToDictionary("Kubernetes");
        service.Check(doc);

        Assert.True(provider.CheckCalls > afterFirst);
    }

    // ========================================
    // Helpers
    // ========================================

    [Theory]
    [InlineData("a bcd e", 2, "bcd")]
    [InlineData("hello", 0, "hello")]
    [InlineData("one two", 6, "two")]
    [InlineData("", 0, "")]
    public void TokenAroundFindsTheWholeToken(string text, int index, string expected)
        => Assert.Equal(expected, SpellCheckService.TokenAround(text, index));

    [Theory]
    [InlineData("https://x.com", true)]
    [InlineData("a@b.com", true)]
    [InlineData("www.x.com", true)]
    [InlineData("C:\\x", true)]
    [InlineData("ordinary", false)]
    [InlineData("a/b", false)]        // too short to be a path
    public void AddressDetection(string token, bool expected)
        => Assert.Equal(expected, SpellCheckService.LooksLikeAddress(token));
}
