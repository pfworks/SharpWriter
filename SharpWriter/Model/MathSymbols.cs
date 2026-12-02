using System.Collections.Generic;
using System.Linq;

namespace SharpWriter.Model;

/// <summary>
/// LaTeX's math commands and the Unicode characters they stand for: what a
/// Word equation stores as text, and what a .tex file spells out. Read both
/// ways — Word's characters become commands on import, and a document's
/// characters become commands when written as LaTeX.
/// </summary>
public static class MathSymbols
{
    /// <summary>Command (without its backslash) to character.</summary>
    public static readonly IReadOnlyDictionary<string, string> Characters = new Dictionary<string, string>
    {
        // Greek, lower then upper.
        ["alpha"] = "α", ["beta"] = "β", ["gamma"] = "γ", ["delta"] = "δ", ["epsilon"] = "ϵ", ["varepsilon"] = "ε",
        ["zeta"] = "ζ", ["eta"] = "η", ["theta"] = "θ", ["vartheta"] = "ϑ", ["iota"] = "ι", ["kappa"] = "κ",
        ["lambda"] = "λ", ["mu"] = "μ", ["nu"] = "ν", ["xi"] = "ξ", ["pi"] = "π", ["varpi"] = "ϖ", ["rho"] = "ρ",
        ["varrho"] = "ϱ", ["sigma"] = "σ", ["varsigma"] = "ς", ["tau"] = "τ", ["upsilon"] = "υ", ["phi"] = "ϕ",
        ["varphi"] = "φ", ["chi"] = "χ", ["psi"] = "ψ", ["omega"] = "ω",
        ["Gamma"] = "Γ", ["Delta"] = "Δ", ["Theta"] = "Θ", ["Lambda"] = "Λ", ["Xi"] = "Ξ", ["Pi"] = "Π",
        ["Sigma"] = "Σ", ["Upsilon"] = "Υ", ["Phi"] = "Φ", ["Psi"] = "Ψ", ["Omega"] = "Ω",

        // Operators.
        ["pm"] = "±", ["mp"] = "∓", ["times"] = "×", ["div"] = "÷", ["cdot"] = "·", ["ast"] = "∗", ["star"] = "⋆",
        ["circ"] = "∘", ["bullet"] = "∙", ["oplus"] = "⊕", ["ominus"] = "⊖", ["otimes"] = "⊗", ["odot"] = "⊙",
        ["cup"] = "∪", ["cap"] = "∩", ["setminus"] = "∖", ["wedge"] = "∧", ["vee"] = "∨", ["neg"] = "¬",

        // Relations.
        ["leq"] = "≤", ["geq"] = "≥", ["neq"] = "≠", ["approx"] = "≈", ["equiv"] = "≡", ["sim"] = "∼",
        ["simeq"] = "≃", ["cong"] = "≅", ["propto"] = "∝", ["ll"] = "≪", ["gg"] = "≫", ["prec"] = "≺", ["succ"] = "≻",
        ["in"] = "∈", ["notin"] = "∉", ["ni"] = "∋", ["subset"] = "⊂", ["supset"] = "⊃", ["subseteq"] = "⊆",
        ["supseteq"] = "⊇", ["perp"] = "⊥", ["parallel"] = "∥", ["mid"] = "∣", ["models"] = "⊨", ["vdash"] = "⊢",

        // Arrows.
        ["to"] = "→", ["rightarrow"] = "→", ["leftarrow"] = "←", ["leftrightarrow"] = "↔", ["Rightarrow"] = "⇒",
        ["Leftarrow"] = "⇐", ["Leftrightarrow"] = "⇔", ["mapsto"] = "↦", ["uparrow"] = "↑", ["downarrow"] = "↓",
        ["longrightarrow"] = "⟶", ["implies"] = "⟹", ["iff"] = "⟺",

        // Others.
        ["infty"] = "∞", ["partial"] = "∂", ["nabla"] = "∇", ["forall"] = "∀", ["exists"] = "∃", ["emptyset"] = "∅",
        ["hbar"] = "ℏ", ["ell"] = "ℓ", ["Re"] = "ℜ", ["Im"] = "ℑ", ["aleph"] = "ℵ", ["angle"] = "∠", ["prime"] = "′",
        ["ldots"] = "…", ["cdots"] = "⋯", ["vdots"] = "⋮", ["ddots"] = "⋱", ["langle"] = "⟨", ["rangle"] = "⟩",
        ["lfloor"] = "⌊", ["rfloor"] = "⌋", ["lceil"] = "⌈", ["rceil"] = "⌉", ["degree"] = "°",
    };

    /// <summary>Large operators: command to character.</summary>
    public static readonly IReadOnlyDictionary<string, string> LargeOperators = new Dictionary<string, string>
    {
        ["sum"] = "∑", ["prod"] = "∏", ["coprod"] = "∐", ["int"] = "∫", ["iint"] = "∬", ["iiint"] = "∭",
        ["oint"] = "∮", ["bigcup"] = "⋃", ["bigcap"] = "⋂", ["bigoplus"] = "⨁", ["bigotimes"] = "⨂",
        ["bigvee"] = "⋁", ["bigwedge"] = "⋀",
    };

    /// <summary>Named functions written upright: \sin, \log, \lim...</summary>
    public static readonly IReadOnlySet<string> Functions = new HashSet<string>
    {
        "sin", "cos", "tan", "cot", "sec", "csc", "arcsin", "arccos", "arctan", "sinh", "cosh", "tanh", "coth",
        "log", "ln", "lg", "exp", "lim", "liminf", "limsup", "max", "min", "sup", "inf", "det", "dim", "ker",
        "deg", "gcd", "hom", "arg", "Pr",
    };

    /// <summary>Accents: command to the combining character Word stores (m:acc's chr).</summary>
    public static readonly IReadOnlyDictionary<string, string> Accents = new Dictionary<string, string>
    {
        ["hat"] = "\u0302", ["widehat"] = "\u0302", ["bar"] = "\u0304", ["tilde"] = "\u0303", ["widetilde"] = "\u0303",
        ["vec"] = "\u20D7", ["dot"] = "\u0307", ["ddot"] = "\u0308", ["acute"] = "\u0301", ["grave"] = "\u0300",
        ["breve"] = "\u0306", ["check"] = "\u030C",
    };

    private static readonly Dictionary<string, string> Commands =
        Characters.Concat(LargeOperators)
                  .GroupBy(p => p.Value)
                  .ToDictionary(g => g.Key, g => g.Select(p => p.Key).OrderBy(k => k == "rightarrow" ? 1 : 0).First());

    /// <summary>
    /// The command for a character, or null when LaTeX writes it as itself.
    /// Where two commands give one character the first listed wins, but → is
    /// the shorter \to rather than \rightarrow.
    /// </summary>
    public static string? CommandFor(string character) =>
        Commands.TryGetValue(character, out var command) ? command : null;

    /// <summary>The accent command for a combining character, or null.</summary>
    public static string? AccentFor(string character) =>
        Accents.FirstOrDefault(p => p.Value == character && !p.Key.StartsWith("wide")).Key;
}
