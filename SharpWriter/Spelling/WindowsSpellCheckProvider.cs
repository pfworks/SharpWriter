using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Versioning;

namespace SharpWriter.Spelling;

// ============================================================
// The Windows Spell Checking API (spellcheck.h), Windows 8 and later.
// Declared by hand because .NET has no projection for it.
// ============================================================

[ComImport, Guid("B6FD0B71-E2BC-4653-8D05-F197E412770B"),
 InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISpellChecker
{
    void GetLanguageTag([MarshalAs(UnmanagedType.LPWStr)] out string tag);
    IEnumSpellingError Check([MarshalAs(UnmanagedType.LPWStr)] string text);
    IEnumString Suggest([MarshalAs(UnmanagedType.LPWStr)] string word);
    void Add([MarshalAs(UnmanagedType.LPWStr)] string word);
    void Ignore([MarshalAs(UnmanagedType.LPWStr)] string word);
    void AutoCorrect([MarshalAs(UnmanagedType.LPWStr)] string from,
                     [MarshalAs(UnmanagedType.LPWStr)] string to);
}

[ComImport, Guid("803E3BD4-2828-4410-8290-418D1D73C762"),
 InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IEnumSpellingError
{
    [PreserveSig] int Next(out ISpellingError? error);
}

[ComImport, Guid("B7C82D61-FBE8-4B47-9B27-6C0D2E0DE0A3"),
 InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISpellingError
{
    uint StartIndex { get; }
    uint Length { get; }
    uint CorrectiveAction { get; }
}

[ComImport, Guid("8E018A9D-2415-4677-BF08-794EA61F94BB"),
 InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISpellCheckerFactory
{
    IEnumString SupportedLanguages { get; }
    [return: MarshalAs(UnmanagedType.Bool)] bool IsSupported([MarshalAs(UnmanagedType.LPWStr)] string tag);
    ISpellChecker CreateSpellChecker([MarshalAs(UnmanagedType.LPWStr)] string tag);
}

/// <summary>
/// Spell checking through the operating system.
///
/// This is why SharpWriter bundles no dictionary: Windows already has the
/// user's languages installed, along with their own custom dictionary, and
/// borrowing those avoids both a multi-megabyte download and a licensing
/// decision about whose word list to ship.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsSpellCheckProvider : ISpellCheckProvider
{
    private static readonly Guid SpellCheckerFactoryClsid =
        new("7AB36653-1796-484B-BDFA-E74F1DB7C1DC");

    private readonly ISpellChecker? _checker;

    public bool IsAvailable => _checker != null;
    public string Language { get; } = "";

    public WindowsSpellCheckProvider(string? preferredLanguage = null)
    {
        try
        {
            var type = Type.GetTypeFromCLSID(SpellCheckerFactoryClsid);
            if (type == null) return;

            if (Activator.CreateInstance(type) is not ISpellCheckerFactory factory) return;

            var language = ChooseLanguage(factory, preferredLanguage);
            if (language == null) return;

            _checker = factory.CreateSpellChecker(language);
            Language = language;
        }
        catch (Exception)
        {
            // No spell-checking facility, or no installed language. The feature
            // simply reports itself unavailable rather than failing startup.
            _checker = null;
        }
    }

    /// <summary>
    /// Picks a language: the caller's preference, else the current UI culture,
    /// else any English, else whatever is installed.
    /// </summary>
    private static string? ChooseLanguage(ISpellCheckerFactory factory, string? preferred)
    {
        var supported = ReadStrings(factory.SupportedLanguages).ToList();
        if (supported.Count == 0) return null;

        bool Has(string tag) => supported.Any(s => string.Equals(s, tag, StringComparison.OrdinalIgnoreCase));

        if (preferred != null && Has(preferred)) return preferred;

        var culture = CultureInfo.CurrentUICulture.Name;
        if (Has(culture)) return culture;

        var prefix = culture.Split('-')[0];
        var sameLanguage = supported.FirstOrDefault(
            s => s.StartsWith(prefix + "-", StringComparison.OrdinalIgnoreCase));
        if (sameLanguage != null) return sameLanguage;

        return supported.FirstOrDefault(
                   s => s.StartsWith("en", StringComparison.OrdinalIgnoreCase))
               ?? supported[0];
    }

    private static IEnumerable<string> ReadStrings(IEnumString source)
    {
        var buffer = new string[1];
        // Guarded: a misbehaving enumerator must not spin forever.
        for (var i = 0; i < 500; i++)
        {
            if (source.Next(1, buffer, IntPtr.Zero) != 0) yield break;
            if (buffer[0] == null) yield break;
            yield return buffer[0];
        }
    }

    public IReadOnlyList<SpellError> Check(string text)
    {
        if (_checker == null || string.IsNullOrWhiteSpace(text))
            return Array.Empty<SpellError>();

        var errors = new List<SpellError>();

        try
        {
            var enumerator = _checker.Check(text);
            while (enumerator.Next(out var error) == 0 && error != null)
            {
                var start = (int)error.StartIndex;
                var length = (int)error.Length;

                if (start < 0 || length <= 0 || start + length > text.Length) continue;

                errors.Add(new SpellError(start, length, text.Substring(start, length)));
            }
        }
        catch (Exception)
        {
            // A checking failure should not take the editor down with it.
            return errors;
        }

        return errors;
    }

    public IReadOnlyList<string> Suggest(string word)
    {
        if (_checker == null || word.Length == 0) return Array.Empty<string>();

        try
        {
            return ReadStrings(_checker.Suggest(word)).Take(8).ToList();
        }
        catch (Exception)
        {
            return Array.Empty<string>();
        }
    }

    public void Add(string word)
    {
        if (_checker == null || word.Length == 0) return;

        try
        {
            _checker.Add(word);
        }
        catch (Exception)
        {
            // Adding to the OS dictionary is best-effort; SharpWriter's own
            // user dictionary is the durable record either way.
        }
    }
}
