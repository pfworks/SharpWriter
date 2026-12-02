namespace SharpWriter.Model;

/// <summary>
/// Which of a box's edges are ruled: any of the four, as Word's borders. The
/// names .swdoc has always written (All, Left, TopBottom, None) read as they did.
/// </summary>
[System.Flags]
public enum BoxEdges
{
    /// <summary>None: shading alone.</summary>
    None = 0,
    Top = 1,

    /// <summary>A bar down the left, as a note in the margin of the text.</summary>
    Left = 2,
    Bottom = 4,
    Right = 8,

    /// <summary>Rules above and below, as a sidebar is set off.</summary>
    TopBottom = Top | Bottom,

    /// <summary>All four sides: a frame.</summary>
    All = Top | Left | Bottom | Right,
}

/// <summary>How a box's rules are drawn.</summary>
public enum BorderStyle
{
    Single,

    /// <summary>Two rules, each as wide as the border, a rule's width apart.</summary>
    Double,
    Dotted,
    Dashed,
}

/// <summary>
/// Shading and a border around a paragraph: read-aloud text, a sidebar.
///
/// Neighbouring paragraphs with an equal box share one, as Word joins
/// paragraphs whose borders are the same. Within one, paragraphs are
/// <see cref="Gap"/> apart, their own spacing between them set aside. The box
/// stands <see cref="Padding"/> above its first line and below its last,
/// inside the paragraphs' spacing there, and <see cref="Inset"/> outside the
/// text's indents across the column.
/// </summary>
public sealed record ParagraphBox
{
    /// <summary>How far the box's sides stand outside the text, in points.</summary>
    public const double Inset = 6;

    /// <summary>How far the box's top and bottom stand from the text, in points, within the paragraphs' spacing.</summary>
    public const double Padding = 5;

    /// <summary>The space between paragraphs within one box, in points.</summary>
    public const double Gap = 4;

    /// <summary>The shading, as #RRGGBB; empty for none.</summary>
    public string Fill { get; init; } = "";

    /// <summary>The rules' colour, as #RRGGBB.</summary>
    public string Border { get; init; } = "#000000";

    /// <summary>The rules' thickness in points; 0 for none.</summary>
    public double BorderWidth { get; init; } = 0.75;

    public BoxEdges Edges { get; init; } = BoxEdges.All;

    /// <summary>How the rules are drawn.</summary>
    public BorderStyle Style { get; init; }

    /// <summary>Whether a side is ruled.</summary>
    public bool Has(BoxEdges side) => HasBorder && (Edges & side) == side;

    /// <summary>Whether any rule is drawn.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasBorder => BorderWidth > 0 && Edges != BoxEdges.None;
}
