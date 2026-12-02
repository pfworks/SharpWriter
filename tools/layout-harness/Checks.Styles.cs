using SharpWriter;
using SharpWriter.Model;

namespace wrap;

public static partial class Checks
{
    /// <summary>
    /// Typing takes the style's lettering: into an empty paragraph just given a
    /// style, and into the body paragraph Enter makes after a heading. Found
    /// while filming the tour: both kept the lettering the caret came from.
    /// </summary>
    static void TypingInStyles()
    {
        Console.WriteLine("Typing in a style");

        var body = CharacterFormat.Default with { FontFamily = "Georgia", FontSize = 12 };
        var styles = StyleSheet.CreateDefault(body);
        var document = new TextDocument(new[] { new Paragraph("", body) }) { Styles = styles };
        var (editor, _) = Laid(document, EditorViewMode.Page, 900, 900);

        editor.ApplyStyle("Title");
        editor.InsertText("Report");
        var title = styles.Get("Title").Character;
        var typed = editor.Document.Paragraphs[0].Runs[0].Format;
        Check("text typed into an empty paragraph given a style is in that style's lettering",
              typed.FontFamily == title.FontFamily && Math.Abs(typed.FontSize - title.FontSize) < 0.01 && typed.Bold == title.Bold,
              $"{typed.FontFamily} {typed.FontSize}{(typed.Bold ? " bold" : "")}");

        editor.InsertParagraphBreak();
        editor.InsertText("Body text");
        var after = editor.Document.Paragraphs[1];
        var run = after.Runs[0].Format;
        Check("Enter after it gives a Normal paragraph, and its text is in Normal's lettering",
              after.Format.StyleName == StyleSheet.NormalStyle && run.FontFamily == "Georgia" && Math.Abs(run.FontSize - 12) < 0.01 && !run.Bold,
              $"{after.Format.StyleName}: {run.FontFamily} {run.FontSize}{(run.Bold ? " bold" : "")}");

        Check("and the heading keeps its own", editor.Document.Paragraphs[0].Format.StyleName == "Title" &&
              editor.Document.Paragraphs[0].Runs[0].Format.FontSize > 20);

        // A list item nested with Tab before anything is typed in it keeps the font.
        editor.InsertParagraphBreak();
        editor.SetListKind(ListKind.Bullet);
        editor.InsertText("First item");
        editor.InsertParagraphBreak();
        editor.ChangeListLevel(1);
        editor.InsertText("Nested");
        var nested = editor.Document.Paragraphs[^1];
        Check("Tab in an empty list item, then typing, keeps the font of the text before",
              nested.Format.ListLevel == 1 && nested.Runs[0].Format.FontFamily == "Georgia" && Math.Abs(nested.Runs[0].Format.FontSize - 12) < 0.01,
              $"level {nested.Format.ListLevel}: {nested.Runs[0].Format.FontFamily} {nested.Runs[0].Format.FontSize}");
    }
}
