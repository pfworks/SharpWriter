using System.Linq;
using SharpWriter.Model;

namespace SharpWriter.Import;

/// <summary>
/// A header or footer read from a file, as the three slots SharpWriter has.
/// Shared by the importers: RTF and DOCX lay a header out the same way.
/// </summary>
public static class FurnitureSlots
{
    /// <summary>
    /// Left, centre and right sit between tabs, as SharpWriter writes them and
    /// as Word's default header tab stops lay them out. Text with no tab goes
    /// where its paragraph was aligned. A fourth piece or more joins the right.
    /// </summary>
    public static PageFurniture From(string text, ParagraphAlignment alignment)
    {
        var slots = text.Trim(' ').Split('\t').Select(s => s.Trim()).ToList();

        if (slots.Count == 1)
        {
            return alignment switch
            {
                ParagraphAlignment.Center => new PageFurniture { Center = slots[0] },
                ParagraphAlignment.Right => new PageFurniture { Right = slots[0] },
                _ => new PageFurniture { Left = slots[0] },
            };
        }

        return new PageFurniture
        {
            Left = slots[0],
            Center = slots[1],
            Right = string.Join(" ", slots.Skip(2)).Trim(),
        };
    }
}
