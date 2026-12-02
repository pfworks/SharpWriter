using System.Collections.Generic;

namespace SharpWriter;

/// <summary>
/// One complete look for the app: editor, window chrome, title bar and menus.
/// Colors are hex strings so palettes stay easy to read and tweak.
/// </summary>
public sealed class ThemePalette
{
    public string Id = "modern";
    public string Label = "Modern";

    // Fluent variant that unthemed bits (scrollbars, dialogs) should follow.
    public bool Dark;
    /// <summary>A cathode-ray screen: scanlines, glow, and curvature in text mode.</summary>
    public bool Crt;

    /// <summary>What colours the screen can show, so the editor draws only those.</summary>
    public TextMode.DisplayColours Colours = TextMode.DisplayColours.Full;

    /// <summary>For <see cref="TextMode.DisplayColours.Limited"/>: every colour the machine could show.</summary>
    public IReadOnlyList<string>? ScreenColours;

    /// <summary>Beta: listed under View > Theme > Experimental, and left out of Shift+F6's cycle.</summary>
    public bool Experimental;

    public string EditorFont = "Consolas";
    public string ChromeFont = "Segoe UI";

    // Editor
    public string EditorBg = "#FFFFFF";
    public string EditorFg = "#000000";
    public string EditorCaret = "#000000";

    // Page view: the desk the sheets sit on, and the guides on them.
    public string Desk = "#7A7A7A";
    public string SpellError = "#D13438";
    public string PageBorder = "#555555";
    public string MarginGuide = "#B8B8B8";

    // Menu bar / toolbar / status bar
    public string ChromeBg = "#F5F5F5";
    public string ChromeFg = "#1A1A1A";
    public string ChromeBorder = "#E0E0E0";
    public string ChromeHover = "#E4E4E4";
    public string Separator = "#CCCCCC";

    // Highlight: open menu item, checked B/I/U, text selection
    public string Accent = "#0078D4";
    public string AccentFg = "#FFFFFF";

    // Title bar
    public string TitleBg = "#EAEAEA";
    public string TitleFg = "#1A1A1A";

    // Dropdown menus / combo popups
    public string PopupBg = "#FFFFFF";
    public string PopupFg = "#1A1A1A";

    // Status bar text
    public string StatusFg = "#444444";
    public string StatusDim = "#888888";

    /// <summary>The same look as a character-cell screen: sixteen colours, or a monochrome monitor.</summary>
    public TextMode.TextModePalette Text = new();
}

public static class ThemeCatalog
{
    private static IReadOnlyList<string> Cga => TextMode.TextModePalette.Cga;

    public static readonly Dictionary<string, ThemePalette> All = new()
    {
        ["modern"] = new ThemePalette
        {
            Id = "modern",
            Label = "Modern",
            Dark = false,
            Crt = false,
            ChromeFont = "Segoe UI",
            EditorBg = "#FFFFFF", EditorFg = "#000000", EditorCaret = "#000000",
            Desk = "#7A7A7A", PageBorder = "#555555", MarginGuide = "#C0C0C0", SpellError = "#D13438",
            ChromeBg = "#F5F5F5", ChromeFg = "#1A1A1A",
            ChromeBorder = "#E0E0E0", ChromeHover = "#E4E4E4", Separator = "#CCCCCC",
            Accent = "#0078D4", AccentFg = "#FFFFFF",
            TitleBg = "#EAEAEA", TitleFg = "#1A1A1A",
            PopupBg = "#FFFFFF", PopupFg = "#1A1A1A",
            StatusFg = "#444444", StatusDim = "#888888",

            // VGA's own default: light grey on black.
            Text = new TextMode.TextModePalette
            {
                Background = Cga[0], Normal = Cga[7], Bright = Cga[15], Italic = Cga[11],
                SelectionBackground = Cga[7], SelectionForeground = Cga[0],
                Rule = Cga[8], Cursor = Cga[7],
                BarBackground = Cga[7], BarForeground = Cga[0], BarHotkey = Cga[4],
                DialogBackground = Cga[7], DialogForeground = Cga[0], Shadow = Cga[8],
            },
        },

        // Modern's dark twin: dark chrome and a dark page, as Word's dark mode.
        // The document's colours are turned for the page as it is drawn
        // (DisplayColours.Dark); printing and export keep them as they are.
        ["modern-dark"] = new ThemePalette
        {
            Id = "modern-dark",
            Label = "Modern Dark",
            Dark = true,
            Crt = false,
            Colours = TextMode.DisplayColours.Dark,
            ChromeFont = "Segoe UI",
            EditorBg = "#1F1F1F", EditorFg = "#E8E8E8", EditorCaret = "#FFFFFF",
            Desk = "#121212", PageBorder = "#3C3C3C", MarginGuide = "#4A4A4A", SpellError = "#F1707B",
            ChromeBg = "#2B2B2B", ChromeFg = "#E6E6E6",
            ChromeBorder = "#3C3C3C", ChromeHover = "#3A3A3A", Separator = "#4A4A4A",
            Accent = "#4CA0E0", AccentFg = "#000000",
            TitleBg = "#202020", TitleFg = "#E6E6E6",
            PopupBg = "#2B2B2B", PopupFg = "#E6E6E6",
            StatusFg = "#CCCCCC", StatusDim = "#8A8A8A",

            // The text screen is a screen either way: VGA grey on black, as Modern.
            Text = new TextMode.TextModePalette
            {
                Background = Cga[0], Normal = Cga[7], Bright = Cga[15], Italic = Cga[11],
                SelectionBackground = Cga[7], SelectionForeground = Cga[0],
                Rule = Cga[8], Cursor = Cga[7],
                BarBackground = Cga[7], BarForeground = Cga[0], BarHotkey = Cga[4],
                DialogBackground = Cga[7], DialogForeground = Cga[0], Shadow = Cga[8],
            },
        },

        // CGA 16-color look: blue page, light-gray menu bar, cyan highlight.
        ["dos"] = new ThemePalette
        {
            Id = "dos",
            Label = "DOS Blue",
            Dark = false,
            Crt = true,
            Colours = TextMode.DisplayColours.Cga,
            ChromeFont = "Consolas",
            EditorBg = "#0000AA", EditorFg = "#FFFFFF", EditorCaret = "#FFFFFF",
            Desk = "#000055", PageBorder = "#00AAAA", MarginGuide = "#5555AA", SpellError = "#FF5555",
            ChromeBg = "#AAAAAA", ChromeFg = "#000000",
            ChromeBorder = "#555555", ChromeHover = "#00AAAA", Separator = "#555555",
            Accent = "#00AAAA", AccentFg = "#000000",
            TitleBg = "#0000AA", TitleFg = "#FFFFFF",
            PopupBg = "#AAAAAA", PopupFg = "#000000",
            StatusFg = "#000000", StatusDim = "#555555",

            // Word for DOS: grey on blue, bold in white, a cyan bar.
            Text = new TextMode.TextModePalette
            {
                Background = Cga[1], Normal = Cga[7], Bright = Cga[15], Italic = Cga[11],
                SelectionBackground = Cga[3], SelectionForeground = Cga[0],
                Rule = Cga[3], Cursor = Cga[15],
                BarBackground = Cga[7], BarForeground = Cga[0], BarHotkey = Cga[4],
                DialogBackground = Cga[7], DialogForeground = Cga[0], Shadow = Cga[0],
            },
        },

        ["amber"] = new ThemePalette
        {
            Id = "amber",
            Label = "Amber Phosphor",
            Dark = true,
            Crt = true,
            Colours = TextMode.DisplayColours.Monochrome,
            ChromeFont = "Consolas",
            EditorBg = "#1A1000", EditorFg = "#FFB000", EditorCaret = "#FFB000",
            Desk = "#0A0600", PageBorder = "#8A5A00", MarginGuide = "#5A3A00", SpellError = "#FF6B3D",
            ChromeBg = "#2B1B00", ChromeFg = "#FFC34D",
            ChromeBorder = "#8A5A00", ChromeHover = "#4A2F00", Separator = "#8A5A00",
            Accent = "#FFB000", AccentFg = "#1A1000",
            TitleBg = "#8A5A00", TitleFg = "#FFE0A3",
            PopupBg = "#241600", PopupFg = "#FFC34D",
            StatusFg = "#FFB000", StatusDim = "#A87A2A",

            // A monochrome monitor: two intensities, reverse video, underline.
            Text = new TextMode.TextModePalette
            {
                Monochrome = true,
                Background = "#1A1000", Normal = "#C88400", Bright = "#FFC34D", Italic = "#C88400",
                SelectionBackground = "#FFB000", SelectionForeground = "#1A1000",
                Rule = "#8A5A00", Cursor = "#FFB000",
                BarBackground = "#FFB000", BarForeground = "#1A1000", BarHotkey = "#7A4A00",
                DialogBackground = "#2B1B00", DialogForeground = "#FFC34D", DialogHotkey = "#FFE7A8", Shadow = "#000000",
            },
        },

        ["green"] = new ThemePalette
        {
            Id = "green",
            Label = "Green Phosphor",
            Dark = true,
            Crt = true,
            Colours = TextMode.DisplayColours.Monochrome,
            ChromeFont = "Consolas",
            EditorBg = "#001A00", EditorFg = "#33FF33", EditorCaret = "#33FF33",
            Desk = "#000A00", PageBorder = "#0B7A0B", MarginGuide = "#0B5A0B", SpellError = "#FF5555",
            ChromeBg = "#002B00", ChromeFg = "#5CFF5C",
            ChromeBorder = "#0B7A0B", ChromeHover = "#004A00", Separator = "#0B7A0B",
            Accent = "#33FF33", AccentFg = "#001A00",
            TitleBg = "#0B7A0B", TitleFg = "#C8FFC8",
            PopupBg = "#002400", PopupFg = "#5CFF5C",
            StatusFg = "#33FF33", StatusDim = "#2A9E2A",

            Text = new TextMode.TextModePalette
            {
                Monochrome = true,
                Background = "#001A00", Normal = "#1FB31F", Bright = "#66FF66", Italic = "#1FB31F",
                SelectionBackground = "#33FF33", SelectionForeground = "#001A00",
                Rule = "#0B7A0B", Cursor = "#33FF33",
                BarBackground = "#33FF33", BarForeground = "#001A00", BarHotkey = "#0B6A0B",
                DialogBackground = "#002B00", DialogForeground = "#66FF66", DialogHotkey = "#CCFFCC", Shadow = "#000000",
            },
        },
        // ---- Experimental (beta): machines of the mid-80s and after ----

        // The original compact Mac: one bit per pixel, black on white, menus
        // inverted when chosen, a grey desktop.
        ["mac"] = new ThemePalette
        {
            Id = "mac",
            Label = "Classic Mac (Beta)",
            Experimental = true,
            Dark = false,
            Crt = false,   // a sharp little monochrome tube; no scanlines to speak of
            Colours = TextMode.DisplayColours.Limited,
            ScreenColours = new[] { "#000000", "#FFFFFF" },
            ChromeFont = "Microsoft Sans Serif",
            EditorBg = "#FFFFFF", EditorFg = "#000000", EditorCaret = "#000000",
            Desk = "#808080", PageBorder = "#000000", MarginGuide = "#808080", SpellError = "#000000",
            ChromeBg = "#FFFFFF", ChromeFg = "#000000",
            ChromeBorder = "#000000", ChromeHover = "#DDDDDD", Separator = "#000000",
            Accent = "#000000", AccentFg = "#FFFFFF",
            TitleBg = "#FFFFFF", TitleFg = "#000000",
            PopupBg = "#FFFFFF", PopupFg = "#000000",
            StatusFg = "#000000", StatusDim = "#555555",

            Text = new TextMode.TextModePalette
            {
                Monochrome = true,
                Background = "#FFFFFF", Normal = "#000000", Bright = "#000000", Italic = "#000000",
                SelectionBackground = "#000000", SelectionForeground = "#FFFFFF",
                Rule = "#000000", Cursor = "#000000",
                BarBackground = "#FFFFFF", BarForeground = "#000000", BarHotkey = "#555555",
                DialogBackground = "#FFFFFF", DialogForeground = "#000000", DialogHotkey = "#555555", Shadow = "#000000",
            },
        },

        // NeXT's MegaPixel display: two bits of grey. Light grey chrome, a
        // black title bar on the key window, a dark grey workspace.
        ["next"] = new ThemePalette
        {
            Id = "next",
            Label = "NeXT Greyscale (Beta)",
            Experimental = true,
            Dark = false,
            Crt = false,
            Colours = TextMode.DisplayColours.Limited,
            ScreenColours = new[] { "#000000", "#555555", "#AAAAAA", "#FFFFFF" },
            ChromeFont = "Arial",
            EditorBg = "#FFFFFF", EditorFg = "#000000", EditorCaret = "#000000",
            Desk = "#555555", PageBorder = "#000000", MarginGuide = "#AAAAAA", SpellError = "#555555",
            ChromeBg = "#AAAAAA", ChromeFg = "#000000",
            ChromeBorder = "#555555", ChromeHover = "#FFFFFF", Separator = "#555555",
            Accent = "#555555", AccentFg = "#FFFFFF",
            TitleBg = "#000000", TitleFg = "#FFFFFF",
            PopupBg = "#AAAAAA", PopupFg = "#000000",
            StatusFg = "#000000", StatusDim = "#555555",

            Text = new TextMode.TextModePalette
            {
                Monochrome = true,
                Background = "#FFFFFF", Normal = "#000000", Bright = "#000000", Italic = "#000000",
                SelectionBackground = "#AAAAAA", SelectionForeground = "#000000",
                Rule = "#555555", Cursor = "#000000",
                BarBackground = "#AAAAAA", BarForeground = "#000000", BarHotkey = "#FFFFFF",
                DialogBackground = "#AAAAAA", DialogForeground = "#000000", DialogHotkey = "#FFFFFF", Shadow = "#000000",
            },
        },

        // The Atari ST's GEM desktop in medium resolution: four colours,
        // white windows on the green desk, menus inverted black.
        ["atari"] = new ThemePalette
        {
            Id = "atari",
            Label = "Atari ST (Beta)",
            Experimental = true,
            Dark = false,
            Crt = true,
            Colours = TextMode.DisplayColours.Limited,
            ScreenColours = new[] { "#FFFFFF", "#EE0000", "#00EE00", "#000000" },
            ChromeFont = "Lucida Console",
            EditorBg = "#FFFFFF", EditorFg = "#000000", EditorCaret = "#000000",
            Desk = "#00A000", PageBorder = "#000000", MarginGuide = "#000000", SpellError = "#EE0000",
            ChromeBg = "#FFFFFF", ChromeFg = "#000000",
            ChromeBorder = "#000000", ChromeHover = "#00EE00", Separator = "#000000",
            Accent = "#000000", AccentFg = "#FFFFFF",
            TitleBg = "#FFFFFF", TitleFg = "#000000",
            PopupBg = "#FFFFFF", PopupFg = "#000000",
            StatusFg = "#000000", StatusDim = "#555555",

            // The text screen as the mono monitor showed TOS: black on white.
            Text = new TextMode.TextModePalette
            {
                Monochrome = true,
                Background = "#FFFFFF", Normal = "#000000", Bright = "#000000", Italic = "#000000",
                SelectionBackground = "#000000", SelectionForeground = "#FFFFFF",
                Rule = "#000000", Cursor = "#000000",
                BarBackground = "#FFFFFF", BarForeground = "#000000", BarHotkey = "#EE0000",
                DialogBackground = "#FFFFFF", DialogForeground = "#000000", DialogHotkey = "#EE0000", Shadow = "#000000",
            },
        },

        // Workbench 1.3: blue, white, black and orange, and nothing else.
        ["amiga"] = new ThemePalette
        {
            Id = "amiga",
            Label = "Amiga Workbench (Beta)",
            Experimental = true,
            Dark = true,
            Crt = true,
            Colours = TextMode.DisplayColours.Limited,
            ScreenColours = new[] { "#0055AA", "#FFFFFF", "#000022", "#FF8800" },
            ChromeFont = "Lucida Console",
            EditorBg = "#0055AA", EditorFg = "#FFFFFF", EditorCaret = "#FF8800",
            Desk = "#000022", PageBorder = "#FFFFFF", MarginGuide = "#FF8800", SpellError = "#FF8800",
            ChromeBg = "#0055AA", ChromeFg = "#FFFFFF",
            ChromeBorder = "#FFFFFF", ChromeHover = "#FF8800", Separator = "#FFFFFF",
            Accent = "#FF8800", AccentFg = "#000022",
            TitleBg = "#FFFFFF", TitleFg = "#0055AA",
            PopupBg = "#FFFFFF", PopupFg = "#0055AA",
            StatusFg = "#FFFFFF", StatusDim = "#FF8800",

            // The CLI: white on blue, bold in orange.
            Text = new TextMode.TextModePalette
            {
                Monochrome = true,
                Background = "#0055AA", Normal = "#FFFFFF", Bright = "#FF8800", Italic = "#FFFFFF",
                SelectionBackground = "#FF8800", SelectionForeground = "#000022",
                Rule = "#FFFFFF", Cursor = "#FF8800",
                BarBackground = "#FFFFFF", BarForeground = "#0055AA", BarHotkey = "#FF8800",
                DialogBackground = "#FFFFFF", DialogForeground = "#0055AA", DialogHotkey = "#FF8800", Shadow = "#000022",
            },
        },
    };

    /// <summary>The theme choice that follows Windows' light or dark setting rather than naming a palette.</summary>
    public const string MatchSystem = "system";

    public static ThemePalette Get(string id) =>
        All.TryGetValue(id, out var p) ? p : All["modern"];

    /// <summary>The palette a choice stands for: Match Windows is Modern or Modern Dark by the system's setting.</summary>
    public static ThemePalette Resolve(string choice, bool systemDark) =>
        choice == MatchSystem ? All[systemDark ? "modern-dark" : "modern"] : Get(choice);

    /// <summary>
    /// The same palette with a white page: Modern Dark's chrome and desk, but
    /// the page as it prints, for those who want to see the document's own colours.
    /// </summary>
    public static ThemePalette WithWhitePage(ThemePalette dark)
    {
        if (dark.Colours != TextMode.DisplayColours.Dark) return dark;
        var light = All["modern"];
        return new ThemePalette
        {
            Id = dark.Id, Label = dark.Label, Dark = dark.Dark, Crt = dark.Crt,
            Colours = TextMode.DisplayColours.Full,
            EditorFont = dark.EditorFont, ChromeFont = dark.ChromeFont,
            EditorBg = light.EditorBg, EditorFg = light.EditorFg, EditorCaret = light.EditorCaret,
            Desk = dark.Desk, PageBorder = dark.PageBorder, MarginGuide = light.MarginGuide, SpellError = light.SpellError,
            ChromeBg = dark.ChromeBg, ChromeFg = dark.ChromeFg, ChromeBorder = dark.ChromeBorder,
            ChromeHover = dark.ChromeHover, Separator = dark.Separator,
            Accent = dark.Accent, AccentFg = dark.AccentFg,
            TitleBg = dark.TitleBg, TitleFg = dark.TitleFg,
            PopupBg = dark.PopupBg, PopupFg = dark.PopupFg,
            StatusFg = dark.StatusFg, StatusDim = dark.StatusDim,
            Text = dark.Text,
        };
    }
}
