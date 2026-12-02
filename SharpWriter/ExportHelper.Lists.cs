using System;
using System.Collections.Generic;
using System.Linq;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using SharpWriter.Model;

using Style = DocumentFormat.OpenXml.Wordprocessing.Style;

namespace SharpWriter;

// Lists in Word's own terms (Phase 46): each of #Writer's lists an abstract
// numbering of its levels and a numbering instance of it; a restart a new
// instance overriding the level's start, which Word counts on from; numbered
// headings the numbering on their styles; a list style Word's numbering
// style, linked from its lists' definitions. #Writer's plain lists are lists
// of its default schemes, one a run of items, so Word restarts them where
// #Writer does.
public static partial class ExportHelper
{
    /// <summary>Which numbering each list paragraph and each numbered style names, while a DOCX is written.</summary>
    private sealed class DocxLists
    {
        public readonly Dictionary<SharpWriter.Model.Paragraph, int> NumOfParagraph = new(ReferenceEqualityComparer.Instance);
        public readonly Dictionary<string, int> NumOfList = new(StringComparer.Ordinal);
        public readonly Numbering Numbering = new();
        public readonly List<Style> NumberingStyles = new();
    }

    private static DocxLists? _docxLists;

    private const int FirstAbstractId = 200;

    /// <summary>
    /// The document's lists as Word's numbering: an abstract numbering a list,
    /// a numbering instance a list and one more a restart, the paragraphs'
    /// instances, and the numbering styles of its list styles.
    /// </summary>
    private static DocxLists PlanDocxLists(TextDocument document)
    {
        var plan = new DocxLists();
        var sheet = document.Styles;
        var abstracts = new List<AbstractNum>();
        var instances = new List<NumberingInstance>();
        var abstractOf = new Dictionary<string, int>(StringComparer.Ordinal);
        var nextNum = 1;

        // A list style: Word's numbering style, its definition holding the levels and linked to it.
        var styleIds = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var style in sheet.Lists.Where(ListLibrary.IsListStyle))
        {
            var id = "List" + new string(style.Name!.Where(char.IsLetterOrDigit).ToArray());
            styleIds[style.Name!] = id;
            var abstractId = FirstAbstractId + abstracts.Count;
            abstracts.Add(DocxAbstract(abstractId, style, styleLink: id));
            abstractOf[style.Id] = abstractId;
            var num = nextNum++;
            instances.Add(new NumberingInstance(new AbstractNumId { Val = abstractId }) { NumberID = num });
            plan.NumOfList[style.Id] = num;
            plan.NumberingStyles.Add(new Style(
                new StyleName { Val = style.Name },
                new UIPriority { Val = 99 },
                new UnhideWhenUsed(),
                new StyleParagraphProperties(new NumberingProperties(new NumberingId { Val = num })))
            { Type = StyleValues.Numbering, StyleId = id });
        }

        // A list's definition and its first instance, made when it is first needed.
        int Instance(string key, ListDefinition definition)
        {
            if (plan.NumOfList.TryGetValue(key, out var known)) return known;
            var abstractId = FirstAbstractId + abstracts.Count;
            var link = definition.Name != null && styleIds.TryGetValue(definition.Name, out var styleId) ? styleId : null;
            abstracts.Add(DocxAbstract(abstractId, definition, numStyleLink: link));
            abstractOf[key] = abstractId;
            var num = nextNum++;
            instances.Add(new NumberingInstance(new AbstractNumId { Val = abstractId }) { NumberID = num });
            return plan.NumOfList[key] = num;
        }

        // Numbered headings: their styles' lists.
        foreach (var style in sheet.Styles.Where(s => s.Paragraph.IsList && s.Paragraph.ListId != null))
            if (sheet.List(style.Paragraph.ListId) is { } list) Instance(list.Id, list);

        // Each list paragraph: its list's instance, or a restart's.
        var current = new Dictionary<string, int>(StringComparer.Ordinal);
        var plainRun = 0;
        var wasPlain = false;
        string? place = null;
        for (var i = 0; i < document.Paragraphs.Count; i++)
        {
            var f = document.Paragraphs[i].Format;
            var defined = f.IsList ? sheet.List(f.ListId) : null;
            var plain = f.IsList && defined == null;
            if (!f.IsList) { wasPlain = false; continue; }
            // A plain list runs until a paragraph that is not one of its items, or into another cell, as #Writer counts it.
            var here = ListNumbering.PlaceOf(f);
            if (plain && (!wasPlain || here != place)) plainRun++;
            wasPlain = plain;
            place = here;

            var key = defined?.Id ?? $"plain{plainRun}-{f.List}";
            var definition = defined ?? (f.List == ListKind.Bullet ? ListLibrary.DefaultBullets : ListLibrary.DefaultNumbers);
            var num = current.TryGetValue(key, out var going) ? going : Instance(key, definition);

            // A restart: a new instance of the same definition, its level starting at the number, as Word's do.
            if (f.ListStartAt is { } start)
            {
                num = nextNum++;
                instances.Add(new NumberingInstance(
                    new AbstractNumId { Val = abstractOf[key] },
                    new LevelOverride(new StartOverrideNumberingValue { Val = start }) { LevelIndex = Math.Clamp(f.ListLevel, 0, 8) })
                { NumberID = num });
            }
            current[key] = num;
            // A numbered heading counting on needs nothing of its own: its style names its list.
            if (!(f.ListFromStyle && f.ListStartAt == null)) plan.NumOfParagraph[document.Paragraphs[i]] = num;
        }

        foreach (var a in abstracts) plan.Numbering.Append(a);
        foreach (var n in instances) plan.Numbering.Append(n);
        return plan;
    }

    /// <summary>A definition as Word's abstract numbering: its nine levels, or a link to the numbering style holding them.</summary>
    private static AbstractNum DocxAbstract(int id, ListDefinition definition, string? styleLink = null, string? numStyleLink = null)
    {
        var abstractNum = new AbstractNum { AbstractNumberId = id };
        abstractNum.Append(new MultiLevelType { Val = MultiLevelValues.Multilevel });
        if (styleLink != null) abstractNum.Append(new StyleLink { Val = styleLink });
        if (numStyleLink != null)
        {
            abstractNum.Append(new NumberingStyleLink { Val = numStyleLink });
            return abstractNum;
        }
        for (var l = 0; l < ListLibrary.Levels; l++)
        {
            var level = definition.Level(l);
            var lvl = new Level { LevelIndex = l };
            lvl.Append(new StartNumberingValue { Val = level.Start });
            lvl.Append(new NumberingFormat { Val = DocxNumberFormat(level.Style) });
            if (level.LinkedStyle != null) lvl.Append(new ParagraphStyleIdInLevel { Val = DocxStyleId(level.LinkedStyle) });
            if (level.Legal) lvl.Append(new IsLegalNumberingStyle());
            lvl.Append(new LevelText { Val = level.Style == ListNumberStyle.None && !level.Pattern.Contains('%') ? level.Pattern : level.Pattern });
            lvl.Append(new LevelJustification
            {
                Val = level.Align switch { ListNumberAlign.Right => LevelJustificationValues.Right, ListNumberAlign.Center => LevelJustificationValues.Center, _ => LevelJustificationValues.Left },
            });
            var hanging = level.TextAt - level.NumberAt;
            lvl.Append(new PreviousParagraphProperties(hanging >= 0
                ? new Indentation { Left = Twips(level.TextAt), Hanging = Twips(hanging) }
                : new Indentation { Left = Twips(level.TextAt), FirstLine = Twips(-hanging) }));
            if (level.Font != null)
                lvl.Append(new NumberingSymbolRunProperties(new RunFonts { Ascii = level.Font, HighAnsi = level.Font, Hint = FontTypeHintValues.Default }));
            abstractNum.Append(lvl);
        }
        return abstractNum;
    }

    private static NumberFormatValues DocxNumberFormat(ListNumberStyle style) => style switch
    {
        ListNumberStyle.DecimalZero => NumberFormatValues.DecimalZero,
        ListNumberStyle.LowerLetter => NumberFormatValues.LowerLetter,
        ListNumberStyle.UpperLetter => NumberFormatValues.UpperLetter,
        ListNumberStyle.LowerRoman => NumberFormatValues.LowerRoman,
        ListNumberStyle.UpperRoman => NumberFormatValues.UpperRoman,
        ListNumberStyle.Bullet => NumberFormatValues.Bullet,
        ListNumberStyle.None => NumberFormatValues.None,
        _ => NumberFormatValues.Decimal,
    };

    /// <summary>The numbering part: the plan's definitions and instances.</summary>
    private static void AddDocxNumbering(MainDocumentPart mainPart, DocxLists plan)
    {
        if (!plan.Numbering.HasChildren) return;
        mainPart.AddNewPart<NumberingDefinitionsPart>().Numbering = plan.Numbering;
    }

    /// <summary>A list paragraph's numbering: its level and instance.</summary>
    private static NumberingProperties? DocxNumbering(SharpWriter.Model.Paragraph paragraph, ParagraphFormat pf) =>
        _docxLists != null && _docxLists.NumOfParagraph.TryGetValue(paragraph, out var num)
            ? new NumberingProperties(new NumberingLevelReference { Val = Math.Clamp(pf.ListLevel, 0, 8) }, new NumberingId { Val = num })
            : null;

    /// <summary>A numbered heading style's numbering, for its style definition; null for any other style.</summary>
    private static NumberingProperties? DocxStyleNumbering(ParagraphStyle style) =>
        _docxLists != null && style.Paragraph.IsList && style.Paragraph.ListId is { } id && _docxLists.NumOfList.TryGetValue(id, out var num)
            ? new NumberingProperties(new NumberingLevelReference { Val = Math.Clamp(style.Paragraph.ListLevel, 0, 8) }, new NumberingId { Val = num })
            : null;

    // ========================================
    // RTF
    // ========================================

    /// <summary>Each list paragraph's and each list's \ls, and the list tables, while an RTF is written.</summary>
    private sealed class RtfLists
    {
        public readonly Dictionary<SharpWriter.Model.Paragraph, int> LsOfParagraph = new(ReferenceEqualityComparer.Instance);
        public readonly Dictionary<string, int> LsOfList = new(StringComparer.Ordinal);
        public readonly System.Text.StringBuilder Lists = new();
        public readonly System.Text.StringBuilder Overrides = new();
    }

    private static RtfLists? _rtfLists;

    /// <summary>The fonts the lists' bullets are in, for the font table.</summary>
    private static IEnumerable<string> RtfListFonts(TextDocument document) =>
        document.Paragraphs.Select(p => p.Format).Concat(document.Styles.Styles.Select(s => s.Paragraph))
            .Where(f => f.IsList).Select(f => document.Styles.List(f.ListId)).OfType<ListDefinition>()
            .SelectMany(d => d.Levels).Select(l => l.Font).OfType<string>().Distinct();

    /// <summary>
    /// The lists as Word's RTF list tables: a \list a list, its nine
    /// \listlevel s; a \listoverride (an \ls) for each list and one more for a
    /// restart, its level's start overridden. As DOCX: plain lists one a run.
    /// </summary>
    private static RtfLists PlanRtfLists(TextDocument document, List<string> fonts)
    {
        var plan = new RtfLists();
        var sheet = document.Styles;
        var listIdOf = new Dictionary<string, int>(StringComparer.Ordinal);
        var nextLs = 1;

        int Ls(string key, ListDefinition definition)
        {
            if (plan.LsOfList.TryGetValue(key, out var known)) return known;
            var listId = 1000 + listIdOf.Count;
            listIdOf[key] = listId;
            AppendRtfList(plan.Lists, definition, listId, fonts);
            var ls = nextLs++;
            plan.Overrides.Append(@"{\listoverride\listid").Append(listId).Append(@"\listoverridecount0\ls").Append(ls).Append('}');
            return plan.LsOfList[key] = ls;
        }

        foreach (var style in sheet.Styles.Where(s => s.Paragraph.IsList && s.Paragraph.ListId != null))
            if (sheet.List(style.Paragraph.ListId) is { } list) Ls(list.Id, list);

        var current = new Dictionary<string, int>(StringComparer.Ordinal);
        var plainRun = 0;
        var wasPlain = false;
        string? place = null;
        foreach (var paragraph in document.Paragraphs)
        {
            var f = paragraph.Format;
            if (!f.IsList) { wasPlain = false; continue; }
            var defined = sheet.List(f.ListId);
            var plain = defined == null;
            var here = ListNumbering.PlaceOf(f);
            if (plain && (!wasPlain || here != place)) plainRun++;
            wasPlain = plain;
            place = here;
            var key = defined?.Id ?? $"plain{plainRun}-{f.List}";
            var ls = current.TryGetValue(key, out var going) ? going : Ls(key, defined ?? (f.List == ListKind.Bullet ? ListLibrary.DefaultBullets : ListLibrary.DefaultNumbers));
            if (f.ListStartAt is { } start)
            {
                // A restart: a new \ls of the list, its level's start overridden. Word reads an \lfolevel by its
                // place, so the levels above come first, overriding nothing.
                ls = nextLs++;
                var level = Math.Clamp(f.ListLevel, 0, 8);
                plan.Overrides.Append(@"{\listoverride\listid").Append(listIdOf[key]).Append(@"\listoverridecount").Append(level + 1);
                for (var above = 0; above < level; above++) plan.Overrides.Append(@"{\lfolevel}");
                plan.Overrides.Append(@"{\lfolevel\listoverridestartat\levelstartat").Append(start).Append(@"}\ls").Append(ls).Append('}');
            }
            current[key] = ls;
            plan.LsOfParagraph[paragraph] = ls;
        }
        return plan;
    }

    /// <summary>One \list: its nine levels, each its number style, text with the levels' places, start, alignment, positions.</summary>
    private static void AppendRtfList(System.Text.StringBuilder sb, ListDefinition definition, int listId, List<string> fonts)
    {
        sb.Append(@"{\list\listtemplateid").Append(listId);
        for (var l = 0; l < ListLibrary.Levels; l++)
        {
            var level = definition.Level(l);
            var nfc = level.Style switch
            {
                ListNumberStyle.UpperRoman => 1, ListNumberStyle.LowerRoman => 2, ListNumberStyle.UpperLetter => 3, ListNumberStyle.LowerLetter => 4,
                ListNumberStyle.DecimalZero => 22, ListNumberStyle.Bullet => 23, ListNumberStyle.None => 255, _ => 0,
            };
            var jc = level.Align switch { ListNumberAlign.Center => 1, ListNumberAlign.Right => 2, _ => 0 };

            // The level text: its length, then its characters, each level's number a placeholder byte (\'00 is level 1's).
            var text = new System.Text.StringBuilder();
            var numbers = new System.Text.StringBuilder();
            var count = 0;
            var pattern = level.Pattern;
            for (var i = 0; i < pattern.Length; i++)
            {
                if (!level.IsBullet && pattern[i] == '%' && i + 1 < pattern.Length && pattern[i + 1] is >= '1' and <= '9')
                {
                    count++;
                    text.Append(@"\'").Append((pattern[i + 1] - '1').ToString("x2"));
                    numbers.Append(@"\'").Append(count.ToString("x2"));
                    i++;
                    continue;
                }
                count++;
                text.Append(EscapeRtf(pattern[i].ToString()));
            }
            sb.Append(@"{\listlevel\levelnfc").Append(nfc).Append(@"\levelnfcn").Append(nfc).Append(@"\leveljc").Append(jc).Append(@"\leveljcn").Append(jc)
              .Append(@"\levelfollow0\levelstartat").Append(level.Start).Append(@"\levelspace0\levelindent0");
            if (level.Legal) sb.Append(@"\levellegal1");
            sb.Append(@"{\leveltext\'").Append(count.ToString("x2")).Append(text).Append(";}{\\levelnumbers").Append(numbers).Append(";}");
            if (level.Font != null && fonts.IndexOf(level.Font) is >= 0 and var font) sb.Append(@"\f").Append(font);
            sb.Append(@"\fi").Append((int)Math.Round((level.NumberAt - level.TextAt) * 20)).Append(@"\li").Append((int)Math.Round(level.TextAt * 20))
              .Append(@"\lin").Append((int)Math.Round(level.TextAt * 20)).Append('}');
        }
        sb.Append(@"{\listname ").Append(EscapeRtf(definition.Name ?? "")).Append(@";}\listid").Append(listId).Append('}');
    }

    /// <summary>The list tables, after the style sheet.</summary>
    private static void AppendRtfListTables(System.Text.StringBuilder sb, RtfLists plan)
    {
        if (plan.Lists.Length == 0) return;
        sb.Append(@"{\*\listtable").Append(plan.Lists).AppendLine("}");
        sb.Append(@"{\*\listoverridetable").Append(plan.Overrides).AppendLine("}");
    }

    /// <summary>A numbered heading style's \ls and level, for its style sheet entry; empty for any other.</summary>
    private static string RtfStyleNumbering(ParagraphStyle style) =>
        _rtfLists != null && style.Paragraph.IsList && style.Paragraph.ListId is { } id && _rtfLists.LsOfList.TryGetValue(id, out var ls)
            ? $@"\ls{ls}\ilvl{Math.Clamp(style.Paragraph.ListLevel, 0, 8)}"
            : "";

    /// <summary>A list item: its list and level, its indents, and its marker as text for readers that know no list tables.</summary>
    private static void AppendRtfListItem(System.Text.StringBuilder sb, SharpWriter.Model.Paragraph paragraph, string marker)
    {
        var pf = paragraph.Format;
        if (_rtfLists != null && _rtfLists.LsOfParagraph.TryGetValue(paragraph, out var ls)) sb.Append(@"\ls").Append(ls).Append(@"\ilvl").Append(Math.Clamp(pf.ListLevel, 0, 8));
        sb.Append(@"\fi-").Append((int)Math.Round(ListHanging(pf, _rtfSheet) * 20)).Append(@"\li").Append((int)Math.Round(pf.EffectiveIndentLeft * 20));
        sb.Append(@"{\listtext ").Append(EscapeRtf(marker)).Append(@"\tab}");
    }

    /// <summary>The level a list paragraph's hanging indent comes from: its definition's, or the plain lists'.</summary>
    private static double DocxHanging(ParagraphFormat pf) => ListHanging(pf, _docxStyles);

    /// <summary>The document's sheet while an RTF is written, for its lists' levels.</summary>
    private static StyleSheet? _rtfSheet;

    private static double ListHanging(ParagraphFormat pf, StyleSheet? sheet)
    {
        var definition = sheet?.List(pf.ListId) ?? (pf.List == ListKind.Bullet ? ListLibrary.DefaultBullets : ListLibrary.DefaultNumbers);
        var level = definition.Level(pf.ListLevel);
        return level.TextAt - level.NumberAt;
    }
}
