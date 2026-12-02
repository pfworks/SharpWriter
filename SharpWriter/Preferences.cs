using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SharpWriter;

/// <summary>
/// User settings that survive a restart. Persisted as JSON in the user's
/// roaming profile. Every load/save is best-effort: a missing, unreadable or
/// corrupt settings file must never stop the app from starting.
/// </summary>
public sealed class Preferences
{
    /// <summary>A theme's id, or <see cref="ThemeCatalog.MatchSystem"/> to follow Windows' light or dark setting.</summary>
    public string Theme { get; set; } = "modern";

    /// <summary>On Modern Dark, show the page white, as it prints, with the chrome still dark.</summary>
    public bool WhitePageInDark { get; set; }
    public string FontFamily { get; set; } = "Consolas";
    public double FontSize { get; set; } = 14;
    public double Zoom { get; set; } = 1.0;
    /// <summary>
    /// Superseded by <see cref="KeyboardMode"/>; still read, so a settings file
    /// from before WordStar arrived keeps emacs mode on. Never written true again.
    /// </summary>
    public bool EmacsMode { get; set; }

    /// <summary>Standard, Emacs or WordStar.</summary>
    public string KeyboardMode { get; set; } = "Standard";

    public bool ToolbarVisible { get; set; } = true;
    public bool StatusBarVisible { get; set; } = true;
    public bool RulerVisible { get; set; } = true;
    public bool ShowFormattingMarks { get; set; }
    public bool FunctionKeyBarVisible { get; set; } = true;

    /// <summary>Scanlines, glow and curvature on the retro themes. They redraw every frame, so they can be turned off.</summary>
    public bool CrtEffects { get; set; } = true;

    /// <summary>Keystrokes, carriage return and margin bell. Off unless asked for: a word processor that makes noise unbidden is a rude one.</summary>
    public bool TypewriterSounds { get; set; }

    public double WindowWidth { get; set; } = 900;
    public double WindowHeight { get; set; } = 650;
    public int WindowX { get; set; } = int.MinValue;   // MinValue = "never saved"
    public int WindowY { get; set; } = int.MinValue;
    public bool WindowMaximized { get; set; }

    // Find/Replace dialog options are sticky too — retyping them every session
    // is the kind of small friction that makes a tool feel unfinished.
    public bool FindMatchCase { get; set; }
    public bool FindWholeWord { get; set; }
    public bool FindWrapAround { get; set; } = true;
    public bool FindUseRegex { get; set; }
    public bool FindWildcards { get; set; }
    public bool FindPrefix { get; set; }
    public bool FindSuffix { get; set; }

    /// <summary>The navigation pane, and how wide it was left.</summary>
    public bool NavigationPaneVisible { get; set; }
    public double NavigationPaneWidth { get; set; } = 240;

    /// <summary>How wide the comments pane was left.</summary>
    public double CommentsPaneWidth { get; set; } = 280;

    /// <summary>The name tracked changes and comments are marked with; empty for the Windows account's.</summary>
    public string UserName { get; set; } = "";

    /// <summary>Envelopes and Labels (Phase 60): the return address last given, whether it was left off, the size and the label last used.</summary>
    public string ReturnAddress { get; set; } = "";
    public bool OmitReturnAddress { get; set; }
    public string EnvelopeSize { get; set; } = "Size 10";
    public string LabelProduct { get; set; } = "5160";

    /// <summary>AutoCorrect: on or off as a whole, each kind, and the replacement list (Tools ▸ AutoCorrect Options).</summary>
    public Model.AutoCorrectOptions AutoCorrect { get; set; } = Model.AutoCorrectOptions.Default;

    /// <summary>The symbols last inserted, newest first (Insert ▸ Symbol).</summary>
    public List<string> RecentSymbols { get; set; } = new(Model.RecentSymbols.Defaults);

    // View and page setup. Margins are in points, matching the document model.
    /// <summary>Most-recently-used files, newest first.</summary>
    public List<string> RecentFiles { get; set; } = new();

    public bool SpellCheckEnabled { get; set; } = true;
    public string ViewMode { get; set; } = "Draft";
    public bool ShowMarginGuides { get; set; } = true;
    public string PaperSize { get; set; } = "Letter";
    public string PageOrientation { get; set; } = "Portrait";
    public double MarginTop { get; set; } = 72;
    public double MarginBottom { get; set; } = 72;
    public double MarginLeft { get; set; } = 72;
    public double MarginRight { get; set; } = 72;

    [JsonIgnore]
    public static string FilePath => AppPaths.Settings;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
    };

    public static Preferences Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new Preferences();
            return FromJson(File.ReadAllText(FilePath));
        }
        catch
        {
            // Corrupt or unreadable settings: fall back to defaults rather than
            // failing startup.
            return new Preferences();
        }
    }

    /// <summary>Settings from their JSON, sanitised; throws on JSON that will not parse.</summary>
    public static Preferences FromJson(string json) =>
        JsonSerializer.Deserialize<Preferences>(json, JsonOptions)?.Sanitized() ?? new Preferences();

    public void Save()
    {
        try
        {
            var dir = Path.GetDirectoryName(FilePath);
            if (dir != null) Directory.CreateDirectory(dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOptions));
        }
        catch
        {
            // Losing preferences is not worth an error dialog on shutdown.
        }
    }

    /// <summary>
    /// Clamps values that a hand-edited or stale settings file could put out of
    /// range, so a bad value can't render the window unusable.
    /// </summary>
    private Preferences Sanitized()
    {
        if (!ThemeCatalog.All.ContainsKey(Theme) && Theme != ThemeCatalog.MatchSystem) Theme = "modern";

        // The old emacs switch becomes the mode it meant, once.
        if (EmacsMode && KeyboardMode == "Standard") KeyboardMode = "Emacs";
        EmacsMode = false;
        if (!Enum.TryParse<Keyboard.KeyboardMode>(KeyboardMode, ignoreCase: true, out _))
            KeyboardMode = "Standard";
        if (string.IsNullOrWhiteSpace(FontFamily)) FontFamily = "Consolas";
        FontSize = Math.Clamp(FontSize, 6, 144);
        Zoom = Math.Clamp(Zoom, 0.25, 5.0);
        WindowWidth = Math.Clamp(WindowWidth, 400, 10000);
        WindowHeight = Math.Clamp(WindowHeight, 300, 10000);

        // Margins are clamped properly against the chosen paper by
        // PageSetup.Sanitized(); this only rejects nonsense.
        MarginTop = Math.Clamp(MarginTop, 0, 720);
        MarginBottom = Math.Clamp(MarginBottom, 0, 720);
        MarginLeft = Math.Clamp(MarginLeft, 0, 720);
        MarginRight = Math.Clamp(MarginRight, 0, 720);

        // A settings file from before AutoCorrect, or a damaged one, gets the starting options.
        AutoCorrect ??= Model.AutoCorrectOptions.Default;
        if (AutoCorrect.Entries == null) AutoCorrect = AutoCorrect with { Entries = Model.AutoCorrect.DefaultEntries };
        RecentSymbols ??= new List<string>(Model.RecentSymbols.Defaults);

        return this;
    }
}
