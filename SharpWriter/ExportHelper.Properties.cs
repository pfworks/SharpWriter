using System;
using System.Text;
using DocumentFormat.OpenXml.Packaging;
using SharpWriter.Model;

namespace SharpWriter;

// A document's properties (File ▸ Properties) where each format keeps them:
// - DOCX: the package's core properties (docProps/core.xml): dc:title,
//   dc:subject, dc:creator, cp:keywords, dc:description, dcterms:created and
//   modified, cp:lastModifiedBy.
// - RTF: {\info} with \title, \subject, \author, \keywords, \doccomm,
//   \operator, \creatim and \revtim.
// - PDF: its information dictionary (PdfExporter).
// LaTeX writes hyperref's (LatexWriter).
public static partial class ExportHelper
{
    private static void AddDocxProperties(WordprocessingDocument package, DocumentProperties properties)
    {
        if (properties.IsEmpty) return;
        var core = package.PackageProperties;
        if (properties.Title.Length > 0) core.Title = properties.Title;
        if (properties.Subject.Length > 0) core.Subject = properties.Subject;
        if (properties.Author.Length > 0) core.Creator = properties.Author;
        if (properties.Keywords.Length > 0) core.Keywords = properties.Keywords;
        if (properties.Description.Length > 0) core.Description = properties.Description;
        if (properties.LastModifiedBy.Length > 0) core.LastModifiedBy = properties.LastModifiedBy;
        if (properties.Created is { } created) core.Created = created.ToUniversalTime();
        if (properties.Modified is { } modified) core.Modified = modified.ToUniversalTime();
    }

    /// <summary>{\info ...}, when there are properties: after the style sheet, as Word writes it.</summary>
    private static void AppendRtfInfo(StringBuilder sb, DocumentProperties properties)
    {
        if (properties.IsEmpty) return;
        sb.Append(@"{\info");
        void Text(string word, string value) { if (value.Length > 0) sb.Append(@"{\").Append(word).Append(' ').Append(EscapeRtf(value.Replace("\r", "").Replace('\n', ' '))).Append('}'); }
        void Time(string word, DateTime? value)
        {
            if (value is not { } t) return;
            sb.Append(@"{\").Append(word).Append($@"\yr{t.Year}\mo{t.Month}\dy{t.Day}\hr{t.Hour}\min{t.Minute}").Append('}');
        }
        Text("title", properties.Title);
        Text("subject", properties.Subject);
        Text("author", properties.Author);
        Text("operator", properties.LastModifiedBy);
        Text("keywords", properties.Keywords);
        Text("doccomm", properties.Description);
        Time("creatim", properties.Created);
        Time("revtim", properties.Modified);
        sb.Append('}');
    }

    /// <summary>The document's mail merge, while an RTF is written: its fields go as MERGEFIELDs.</summary>
    private static MailMergeSettings? _rtfMergeFields;

    /// <summary>
    /// A run's text for RTF: escaped, and each mail merge field a \field with
    /// MERGEFIELD and «Name» as its result, in the run's formatting (the
    /// groups inherit it). Not in tracked text.
    /// </summary>
    private static string RtfRunText(string text, CharacterFormat format)
    {
        if (_rtfMergeFields is not { } merge || format.Revision != null || !text.Contains(MailMerge.Open)) return EscapeRtf(text);
        var sb = new StringBuilder();
        var at = 0;
        foreach (var (start, length, name) in MailMerge.Matches(text, merge))
        {
            sb.Append(EscapeRtf(text[at..start]));
            sb.Append(@"{\field{\*\fldinst ").Append(EscapeRtf(MailMerge.Instruction(name))).Append(@"}{\fldrslt ")
              .Append(EscapeRtf(text.Substring(start, length))).Append("}}");
            at = start + length;
        }
        sb.Append(EscapeRtf(text[at..]));
        return sb.ToString();
    }
}
