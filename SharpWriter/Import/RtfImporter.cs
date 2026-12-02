using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using SharpWriter.Model;

namespace SharpWriter.Import;

/// <summary>
/// Reads RTF into a document: text, character and paragraph formatting,
/// named styles, both kinds of list, tables (merged cells included), inline
/// PNG and JPEG pictures, and headers and footers.
///
/// RTF is groups, control words and text. Character formatting belongs to the
/// group and is restored when it closes, as the specification says. Paragraph
/// and table-row properties are kept across groups and reset by \pard and
/// \trowd, which is what every writer actually relies on, and what lets a list
/// definition inside its own group reach the paragraph it describes.
///
/// What the model has no place for is dropped quietly rather than shown as
/// noise: footnotes, comments, drawing shapes, floating frames, metafile
/// pictures (Windows draws them; nothing here can), page breaks and
/// section-level layout. Page size and margins are SharpWriter's preferences,
/// not the document's, so those are not read either.
/// </summary>
public static partial class RtfImporter
{
    static RtfImporter()
    {
        // RTF from anywhere may be in any Windows code page.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    /// <summary>Whether bytes look like RTF, whatever the file is called.</summary>
    public static bool LooksLikeRtf(byte[] data)
    {
        var start = 0;
        if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF) start = 3;
        while (start < data.Length && data[start] is (byte)' ' or (byte)'\r' or (byte)'\n' or (byte)'\t') start++;
        return data.Length - start >= 5 && Encoding.ASCII.GetString(data, start, 5) == @"{\rtf";
    }

    /// <summary>
    /// Reads RTF. <paramref name="defaultSetup"/> is the page for a file that
    /// does not say what its page is.
    /// </summary>
    public static TextDocument Read(byte[] data, PageSetup? defaultSetup = null)
    {
        if (!LooksLikeRtf(data)) throw new FormatException("This is not an RTF file.");

        // Latin-1 maps every byte to the char of the same value, so the reader
        // can treat the file as text and still see each raw byte exactly.
        var document = new Reader(Encoding.Latin1.GetString(data), defaultSetup ?? PageSetup.Default).Parse();
        document.RecalculateFormulas();   // table formulas, worked out from the table as read (Phase 61.3)
        return document;
    }

    public static TextDocument Read(string rtf) => Read(Encoding.Latin1.GetBytes(rtf));

    /// <summary>
    /// RTF from the clipboard, and whether it ends inside a paragraph (a copy
    /// of part of one) rather than with a paragraph mark (whole paragraphs).
    /// </summary>
    public static TextDocument ReadForPaste(byte[] data, out bool endsInParagraph)
    {
        if (!LooksLikeRtf(data)) throw new FormatException("This is not RTF.");
        var reader = new Reader(Encoding.Latin1.GetString(data), PageSetup.Default);
        var document = reader.Parse();
        endsInParagraph = reader.EndedInParagraph;
        return document;
    }

    // ---------------------------------------------------------------------

    private enum Destination
    {
        Body,
        Skip,
        ListLevelText,   // {\leveltext ...}: a list level's text, its numbers' places as bytes 0 to 8
        ListLevelNumbers,// {\levelnumbers ...}: where in it those places are
        ListName,        // {\listname ...;}: a list's name, a list style's
        IndexEntry,      // {\xe ...}: an index mark's entry, its levels apart by \:
        IndexSee,        // {\txe ...} in it: its cross-reference
        FontTable,
        ColorTable,
        StyleSheet,
        ListTable,
        ListOverrides,
        LegacyList,
        Picture,
        Furniture,
        FieldInstruction,
        CrossRefResult,
        DateResult,      // a date field's result (Phase 52): only its lettering is kept, the date is worked out anew
        BookmarkName,
        Shape,           // a drawing shape's own properties (\shpinst)
        ShapeName,       // one property's name (\sn)
        ShapeValue,      // and its value (\sv), which may hold a picture
        NestTableProps,  // a nested table row's definition, ended by \nestrow
        Equation,        // #Writer's {\*\swequation}: an equation's LaTeX, ahead of its picture
        DocVar,          // {\*\docvar {name}{value}}: a document variable, as Word keeps them
        StatBlock,       // #Writer's {\*\swstatblock}: a stat block whole, ahead of the paragraphs that show it
        Sources,         // #Writer's {\*\swsources}: the sources citations name, Word's XML (Phase 58)
        TableStyle,      // #Writer's {\*\swtablestyle name;look}: the next table's style (Phase 61.2)
        DataStore,       // Word's {\*\datastore}: its custom XML, the sources among it, in hex
        RevisionTable,   // {\*\revtbl {name;}...}: who made the tracked changes, by number
        CommentStart,    // {\*\atrfstart key}: a comment's text begins
        CommentEnd,      // {\*\atrfend key}: and ends
        CommentAuthor,   // {\*\atnauthor name}: the next comment's author
        CommentInitials, // {\*\atnid initials}
        Annotation,      // {\*\annotation ...}: a comment's words
        CommentRef,      // {\*\atnref key}, in it: whose text it is on
        CommentDate,     // {\*\atndate n}, in it: when
        CommentExtra,    // #Writer's {\*\swcomment id parent done}, in it: which reply to which, and resolved
        CommentParent,   // {\*\atnparent -n}, in it: a reply, to the annotation n before it
        Info,            // {\info ...}: the document's properties
        InfoField,       // {\title ...}, {\author ...} and the rest, in it
        InfoTime,        // {\creatim\yr..\mo..\dy..\hr..\min..} and \revtim, in it
    }

    /// <summary>What a group carries and restores when it closes.</summary>
    private sealed class GroupState
    {
        public Destination Destination = Destination.Body;

        /// <summary>This group is the one that entered <see cref="Destination"/>, so closing it finishes it.</summary>
        public bool Opens;

        /// <summary>This group is a {\footnote}: closing it finishes the note.</summary>
        public bool NoteStart;

        public int Font = -1;            // -1: the document's default font
        public double Size = 12;
        public bool Bold, Italic, Underline, Strike, Hidden, SmallCaps, AllCaps;
        public UnderlineStyle UnderlineStyle;
        public int UnderlineColor;       // colour table index; 0 is the text's own
        public VerticalPosition Position;
        public int Color;                // colour table index; 0 is "auto"
        public int Highlight;            // 0 is none
        public int SkipAfterUnicode = 1; // \uc

        // A tracked change: \revised (inserted) or \deleted, by \revtbl's author, at a packed time.
        public bool Revised, Deleted;
        public int RevisedBy, DeletedBy;
        public long RevisedAt, DeletedAt;

        /// <summary>The address of the HYPERLINK field whose result this group is in; \plain keeps it.</summary>
        public string? Link;

        public GroupState Clone() => (GroupState)MemberwiseClone();
    }

    private enum Merge { None, First, Continue }

    private sealed class CellDefinition
    {
        public int Right;                // twips
        public Merge Vertical, Horizontal;
        public int Shading;              // colour index, 0 for none
        public bool AutoWidth;           // \clftsWidth1: an auto width, as a table fitted to its contents has
    }

    private sealed class RowDefinition
    {
        public int Left;
        public int Gap = 108;
        public int? PadTop;          // \trpaddt: the room above a cell's text
        public bool PadSides;        // \trpaddl: Word's own padding, with none above unless it says
        public bool Header;
        public int Height;           // \trrh: positive at least, negative exactly, in twips (Phase 60)
        public bool AutoFit;         // \trautofit1
        public int WidthType, Width; // \trftsWidth (2 a share in fiftieths of a percent), \trwWidth
        public double? BorderWidth;
        public int BorderColor;
        public List<CellDefinition> Cells = new();

        public RowDefinition Clone() => new()
        {
            Left = Left, Gap = Gap, PadTop = PadTop, PadSides = PadSides, Header = Header, Height = Height, AutoFit = AutoFit, WidthType = WidthType, Width = Width, BorderWidth = BorderWidth, BorderColor = BorderColor,
            Cells = Cells.Select(c => new CellDefinition
            {
                Right = c.Right, Vertical = c.Vertical, Horizontal = c.Horizontal, Shading = c.Shading, AutoWidth = c.AutoWidth,
            }).ToList(),
        };
    }

    /// <summary>A \list of the list table: its id, name and levels (Phase 46: each read whole).</summary>
    private sealed class RtfList
    {
        public int Id;
        public string Name = "";
        public List<RtfLevel> Levels = new();
        public List<int> Formats => Levels.Select(l => l.Nfc).ToList();   // \levelnfc per level
    }

    /// <summary>A \listlevel: its number style, alignment, start, legal numbering, text and numbers' places, font and indents.</summary>
    private sealed class RtfLevel
    {
        public int Nfc, Jc, Start = 1, Font = -1, Fi, Li;
        public bool Legal;
        public readonly StringBuilder Text = new();
        public readonly List<int> Numbers = new();
    }

    private sealed class Picture
    {
        public string? Format;   // png, jpeg, or null for one that cannot be shown
        public int PixelWidth, PixelHeight;
        public int GoalWidth, GoalHeight;     // twips
        public int ScaleX = 100, ScaleY = 100;
        public readonly List<byte> Bytes = new();
        public int? HighNibble;
    }

    private sealed partial class Reader
    {
        private readonly string _s;
        private int _pos;

        private readonly Stack<GroupState> _stack = new();
        private GroupState _state = new();
        private bool _groupFresh;     // nothing yet read in the group just opened
        private bool _starred;        // that group began \*
        private int _skipChars;       // fallback characters still to drop after \u

        // Character set.
        private int _codePage = 1252;
        private readonly List<byte> _pendingBytes = new();
        private int _pendingCodePage;

        // Tables read from the header.
        private int _defaultFont;
        private readonly Dictionary<int, string> _fonts = new();
        private readonly Dictionary<int, int> _fontCharsets = new();
        private int _fontNumber;
        private readonly StringBuilder _fontName = new();
        private readonly List<string> _colors = new();   // "" for auto
        private int _red, _green, _blue;
        private bool _colorSet;
        private readonly Dictionary<int, string> _styleNames = new();
        private int _styleNumber;
        private readonly StringBuilder _styleName = new();
        private readonly List<RtfList> _lists = new();
        private readonly Dictionary<int, int> _overrides = new();   // \ls -> \listid
        private int _overrideList, _overrideLs;
        private readonly Dictionary<int, Dictionary<int, int>> _overrideStarts = new();   // \ls -> level -> its start, from \lfolevel
        private readonly Dictionary<int, int> _pendingStarts = new();   // the override being read, before its \ls
        private int _lfoLevel = -1;
        private bool _lfoStartAt;
        private readonly HashSet<(int Ls, int Level)> _overridesUsed = new();
        private readonly Dictionary<int, (int Ls, int Level)> _styleLists = new();   // a style's \ls and \ilvl: a numbered heading
        private readonly Dictionary<int, SharpWriter.Model.ListDefinition> _listDefinitions = new();   // \listid -> the list as a definition

        // Paragraph properties, reset by \pard.
        private ParagraphAlignment _align;
        private int _li, _ri, _fi, _sb, _sa, _sl;
        private bool _slMultiple;
        private bool _keepNext, _keepTogether, _noLine, _noHyphens;

        // A frame (Phase 60): \absw, \absh, the anchors, \posx and its kin, the room beside. Null for none.
        private ParagraphFrame? _frame;

        // The style #Writer named for the next table (Phase 61.2), until that table is built.
        private (string Name, TableLook? Look)? _nextTableStyle;
        private HyphenationSettings _hyphenation = HyphenationSettings.Default;

        // Tab stops: those set so far in the paragraph, and the alignment and leader the next \tx takes.
        private TabStops? _tabs;
        private TabAlignment _tabAlign;
        private TabLeader _tabLeader;
        private bool _widows, _widowDefault;
        private bool _inTable;
        private int _style;
        private int _ls, _ilvl;
        private ListKind _legacyKind;
        private int _legacyLevel;

        // Table rows, reset by \trowd.
        /// <summary>
        /// A table being read, one per nesting level: the row definition
        /// being built, the current cell and row, and the rows read so far.
        /// </summary>
        private sealed class TableBuilder
        {
            public RowDefinition Row = new();
            public CellDefinition PendingCell = new();
            public bool BorderContext;
            public List<Paragraph> Cell = new();
            public List<List<Paragraph>> RowCells = new();
            public readonly List<(RowDefinition Definition, List<List<Paragraph>> Cells)> Rows = new();

            public bool Open => Rows.Count > 0 || RowCells.Count > 0 || Cell.Count > 0;
        }

        /// <summary>Tables by nesting level: [0] the body's, [1] one nested in its cell (\itap2), and so on.</summary>
        private readonly List<TableBuilder> _levels = new() { new TableBuilder() };

        private TableBuilder Level(int level)
        {
            level = Math.Max(1, level);
            while (_levels.Count < level) _levels.Add(new TableBuilder());
            return _levels[level - 1];
        }

        /// <summary>\itapN: the paragraph's nesting level; 0 when not given.</summary>
        private int _itap;

        /// <summary>The table level the paragraph being read belongs to: 0 outside any.</summary>
        private int TableLevel => _itap > 0 ? _itap : _inTable ? 1 : 0;

        // Output.
        private readonly List<Paragraph> _body = new();
        private List<Run> _runs = new();
        private readonly StringBuilder _text = new();
        private CharacterFormat? _textFormat;
        private bool _paragraphOpen;


        private int _tableId;

        private Picture? _picture;
        private readonly StringBuilder _instruction = new();

        // An equation's LaTeX as it is read, and whether it is display style;
        // then the picture written after it for other readers, which is dropped.
        private readonly StringBuilder _equation = new();
        private bool _equationDisplay;
        private bool _skipEquationPicture;
        private string _lastInstruction = "";

        /// <summary>An index mark's entry and cross-reference, as its \xe group is read.</summary>
        private readonly StringBuilder _indexEntry = new();
        private readonly StringBuilder _indexSee = new();

        /// <summary>Set after an index in columns, until the next paragraph ends: its section words are not read.</summary>
        private bool _indexSectionHold;

        private static readonly HashSet<string> IndexSectionWords = new(StringComparer.Ordinal)
        {
            "sectd", "sbknone", "sbkpage", "sbkcol", "sbkodd", "sbkeven", "pgwsxn", "pghsxn", "marglsxn", "margrsxn", "margtsxn", "margbsxn",
            "lndscpsxn", "cols", "colsx", "colno", "colw", "colsr", "linebetcol", "pgnrestart", "pgnstarts", "pgncont", "pgndec",
            "pgnlcrm", "pgnucrm", "pgnlcltr", "pgnucltr", "titlepg",
        };

        /// <summary>An index mark in the text where it is being read.</summary>
        private void AddIndexMark(IndexMarkContent mark)
        {
            FlushText();
            _runs.Add(Run.ForIndexMark(mark, CurrentFormat()));
            _paragraphOpen = true;
        }

        /// <summary>Each bookmark's name, and the paragraph it starts in.</summary>
        private readonly Dictionary<string, int> _bookmarks = new();

        // A table of contents' title paragraph being read, then its text and format.
        private bool _tocTitlePending;
        private (string Text, CharacterFormat Format)? _tocTitle;

        private readonly StringBuilder _furniture = new();
        private CharacterFormat? _furnitureFormat;
        private string _furnitureKind = "";
        private bool _furnitureLeftOnly, _headerLeftOnly, _footerLeftOnly;
        private PageFurniture? _header, _footer;
        private bool _titlePage;
        private bool _facingPages;   // \facingp: different odd and even pages (Phase 47)
        private int _dropCapKind, _dropCapLines = 3, _dropCapDistance;   // the paragraph's \dropcapt, \dropcapli, \dxfrtext (Phase 48)
        private (List<Run> Letter, DropCap Cap)? _pendingDropCap;
        private readonly Dictionary<string, PageFurniture> _otherFurniture = new();   // the section's firstheader, firstfooter, evenheader, evenfooter

        /// <summary>\pgnrestart and \pgnstarts: the section restarts its page numbers, at this one.</summary>
        private bool _pageRestart;
        private int _pageStart = 1;

        /// <summary>\pgnlcrm and the rest: how the section writes its page numbers.</summary>
        private PageNumberFormat _pageFormat;

        private static readonly IReadOnlyList<string> DefaultStyleNames = StyleSheet.CreateDefault().Names;

        // A stat block's base64 as it is read; then the block, while the paragraphs showing it are passed over.
        private readonly StringBuilder _statText = new();
        private StatBlockContent? _pendingStatBlock;

        // A document variable being read, its parts ended by '|'; and the adventure one names.
        private readonly StringBuilder _docVar = new();
        private AdventureSettings? _adventure;
        private StyleSheet? _adventureStyles;

        /// <summary>The styles paragraphs are read into: an adventure's system's, once its variable is read, or the built-in set.</summary>
        private IReadOnlyList<string> StyleNames => _adventureStyles?.Names ?? DefaultStyleNames;

        private void FinishDocVar()
        {
            var parts = _docVar.ToString().Split('|', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim()).ToList();
            _docVar.Clear();
            if (parts.Count < 2 || parts[0] != AdventureSettings.DocumentVariable) return;
            _adventure = new AdventureSettings { System = parts[1] };
            _adventureStyles = _adventure.Definition.Styles(StyleSheet.CreateDefault(_adventure.Definition.BodyFormat));
        }

        // A paragraph's box: the borders defined so far (the side the next
        // \brdrw and \brdrcf apply to, and each side's width and colour), and
        // its shading. \pard clears them.
        private char? _boxSide;
        private readonly Dictionary<char, (double Width, int Colour)> _boxSides = new();
        private int _boxFill;
        private BorderStyle _boxStyle;

        private ParagraphBox? CurrentBox()
        {
            var fill = _boxFill > 0 ? ColorAt(_boxFill) : "";
            if (_boxSides.Count == 0 && string.IsNullOrEmpty(fill)) return null;
            bool Has(char side) => _boxSides.ContainsKey(side);
            var edges = (Has('t') ? BoxEdges.Top : 0) | (Has('l') ? BoxEdges.Left : 0) |
                        (Has('b') ? BoxEdges.Bottom : 0) | (Has('r') ? BoxEdges.Right : 0);
            var first = "tlbr".FirstOrDefault(Has);
            var rule = first == default ? (Width: 0.0, Colour: 0) : _boxSides[first];
            var colour = rule.Colour > 0 ? ColorAt(rule.Colour) : "";
            return new ParagraphBox
            {
                Fill = fill ?? "",
                Border = string.IsNullOrEmpty(colour) ? "#000000" : colour,
                BorderWidth = rule.Width,
                Edges = edges,
                Style = _boxStyle,
            };
        }

        // Tracked changes and comments: the authors' table, whether changes are
        // tracked, the comments whose text is being read (by the file's key),
        // and the one being read.
        private readonly List<string> _revisionAuthors = new();
        private bool _trackChanges;
        private readonly StringBuilder _reviewText = new();
        private readonly Dictionary<string, int> _commentKeys = new(StringComparer.Ordinal);
        private readonly List<int> _openComments = new();
        private readonly List<Comment> _comments = new();
        private readonly HashSet<int> _replies = new();
        private readonly StringBuilder _annotation = new();
        private string _commentAuthor = "";
        private string _annotationRef = "";
        private long _annotationDate;
        private (int Id, int Parent, bool Done)? _annotationExtra;
        private int _annotationParent;   // \atnparent: how many annotations back its comment's is
        private DocumentProperties _properties = DocumentProperties.Empty;
        private readonly List<string> _mergeFields = new();   // MERGEFIELDs met: the document is a mail merge with them
        private string _infoField = "";
        private readonly int[] _infoTime = new int[5];   // year, month, day, hour, minute

        /// <summary>A comment's id by the file's key for it: the number itself when it is one, as #Writer writes them.</summary>
        private int CommentId(string key)
        {
            if (_commentKeys.TryGetValue(key, out var id)) return id;
            id = int.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n > 0 && !_commentKeys.ContainsValue(n)
                ? n
                : _commentKeys.Values.Concat(_comments.Select(c => c.Id)).DefaultIfEmpty(0).Max() + 1;
            _commentKeys[key] = id;
            return id;
        }

        private Revision? CurrentRevision() =>
            _state.Deleted ? new Revision(RevisionKind.Delete, RevisionAuthor(_state.DeletedBy), Revisions.FromDttm(_state.DeletedAt))
            : _state.Revised ? new Revision(RevisionKind.Insert, RevisionAuthor(_state.RevisedBy), Revisions.FromDttm(_state.RevisedAt))
            : null;

        private string RevisionAuthor(int index) => index >= 0 && index < _revisionAuthors.Count ? _revisionAuthors[index] : "Unknown";

        /// <summary>A comment's words have been read: the comment, by its own id when #Writer wrote one.</summary>
        private void FinishAnnotation()
        {
            var id = _annotationExtra is { Id: > 0 } extra && _comments.All(c => c.Id != extra.Id)
                ? extra.Id
                : _annotationRef.Length > 0 && _comments.All(c => c.Id != CommentId(_annotationRef))
                    ? CommentId(_annotationRef)
                    : _comments.Select(c => c.Id).Concat(_commentKeys.Values).DefaultIfEmpty(0).Max() + 1;
            // Word's \atnparent counts back through the annotations; a reply to a reply belongs to the comment.
            var parent = _annotationExtra is { Parent: > 0 } withParent ? withParent.Parent
                : _annotationParent < 0 && _comments.Count + _annotationParent >= 0
                    ? _comments[_comments.Count + _annotationParent] is var before && before.ParentId is { } root ? root : before.Id
                    : (int?)null;
            if (parent != null) _replies.Add(id);
            _comments.Add(new Comment
            {
                Id = id, Author = _commentAuthor, Date = Revisions.FromDttm(_annotationDate),
                Text = _annotation.ToString().Trim(), ParentId = parent, Done = _annotationExtra?.Done == true,
            });
            _annotation.Clear();
            _commentAuthor = _annotationRef = "";
            _annotationDate = 0;
            _annotationExtra = null;
            _annotationParent = 0;
        }

        private readonly PageSetup _defaultSetup;

        public Reader(string s, PageSetup defaultSetup)
        {
            _s = s;
            _defaultSetup = defaultSetup;
        }

        // ---- the parse loop ----------------------------------------------

        public TextDocument Parse()
        {
            while (_pos < _s.Length)
            {
                var c = _s[_pos];
                switch (c)
                {
                    case '{':
                        FlushBytes();
                        _stack.Push(_state);
                        _state = _state.Clone();
                        _state.Opens = false;
                        _state.NoteStart = false;   // a group inside a note does not end it
                        _groupFresh = true;
                        _starred = false;
                        _pos++;
                        break;

                    case '}':
                        FlushBytes();
                        CloseGroup();
                        _pos++;
                        break;

                    case '\\':
                        ReadControl();
                        break;

                    case '\r':
                    case '\n':
                        _pos++;
                        break;

                    default:
                        _pos++;
                        _groupFresh = false;
                        if (c > 127)
                        {
                            AddByte((byte)c);
                        }
                        else
                        {
                            FlushBytes();
                            Character(c);
                        }
                        break;
                }
            }

            FlushBytes();
            return Finish();
        }

        private void CloseGroup()
        {
            var closing = _state;
            if (_stack.Count == 0) return;   // an unbalanced brace: ignore it
            _state = _stack.Pop();
            _skipChars = 0;

            if (closing.NoteStart) FinishNote();

            // A document variable's name and value are groups of their own: mark where each ends.
            if (closing.Destination == Destination.DocVar && !closing.Opens) _docVar.Append('|');

            if (!closing.Opens) return;
            switch (closing.Destination)
            {
                case Destination.FontTable:
                    FinishFontName();
                    break;
                case Destination.StyleSheet:
                    FinishStyleName();
                    break;
                case Destination.Picture:
                    FinishPicture();
                    break;
                case Destination.BookmarkName:
                    // A bookmark: its name, and the paragraph it starts in (the next to be added).
                    if (_noteParagraphs == null && TableLevel == 0) _bookmarks[_instruction.ToString().Trim()] = _body.Count;
                    _instruction.Clear();
                    break;
                case Destination.FieldInstruction:
                    _lastInstruction = _instruction.ToString().Trim();
                    _instruction.Clear();
                    // An index mark as a field (XE), which has no result.
                    if (_state.Destination == Destination.Body && Indexing.FromField(_lastInstruction) is { } fieldMark)
                    {
                        AddIndexMark(fieldMark);
                        _lastInstruction = "";
                    }
                    break;
                case Destination.IndexEntry:
                    if (_indexEntry.ToString().Trim() is { Length: > 0 } entry)
                        AddIndexMark(new IndexMarkContent(entry, _indexSee.ToString().Trim() is { Length: > 0 } see ? see : null));
                    _indexEntry.Clear();
                    _indexSee.Clear();
                    break;
                case Destination.DateResult when _citation is { } citation:
                    FlushText();
                    _runs.Add(Run.ForCitation(citation, _dateFormat ?? CurrentFormat()));
                    _paragraphOpen = true;
                    (_citation, _dateFormat) = (null, null);
                    break;
                case Destination.TableStyle:
                {
                    // "Grid Table 4 - Accent 1;hr-f--": the name, then the look's six switches.
                    var text = _statText.ToString();
                    var cut = text.LastIndexOf(';');
                    var flags = cut >= 0 ? text[(cut + 1)..] : "";
                    bool On(int at, char letter) => flags.Length > at ? flags[at] == letter : TableLook.Default switch
                    {
                        var d => at switch { 0 => d.HeaderRow, 1 => d.TotalRow, 2 => d.BandedRows, 3 => d.FirstColumn, 4 => d.LastColumn, _ => d.BandedColumns },
                    };
                    var look = new TableLook { HeaderRow = On(0, 'h'), TotalRow = On(1, 't'), BandedRows = On(2, 'r'), FirstColumn = On(3, 'f'), LastColumn = On(4, 'l'), BandedColumns = On(5, 'c') };
                    _nextTableStyle = (cut >= 0 ? text[..cut] : text, look == TableLook.Default ? null : look);
                    _statText.Clear();
                    break;
                }
                case Destination.Sources or Destination.DataStore:
                    try
                    {
                        var xml = closing.Destination == Destination.Sources ? _statText.ToString() : SourcesXml.FromDataStore(_statText.ToString());
                        if (xml == null || (closing.Destination == Destination.DataStore && _sources.Count > 0)) { _statText.Clear(); break; }
                        var (sources, style) = SourcesXml.Read(System.Xml.Linq.XElement.Parse(xml));
                        (_sources, _citationStyle) = (sources, style ?? _citationStyle);
                    }
                    catch (System.Xml.XmlException) { /* not ours after all */ }
                    _statText.Clear();
                    break;
                case Destination.DateResult when _dateField is { } dateField:
                    FlushText();
                    _runs.Add(Run.ForDateField(dateField, _dateFormat ?? CurrentFormat()));
                    _paragraphOpen = true;
                    (_dateField, _dateFormat) = (null, null);
                    break;
                case Destination.CrossRefResult when _crossRef is { } finished:
                    // A cross-reference: to its bookmark, named once all is read; its result what it last showed.
                    FlushText();
                    _runs.Add(Run.ForCrossRef(new CrossRefContent("bm:" + finished.Bookmark, finished.Kind, _crossRefText.ToString()),
                                              _crossRefFormat ?? CurrentFormat()));
                    _paragraphOpen = true;
                    (_crossRef, _crossRefFormat) = (null, null);
                    _crossRefText.Clear();
                    break;
                case Destination.DocVar:
                    FinishDocVar();
                    break;
                case Destination.StatBlock:
                    // The paragraphs that show it, up to {\*\swstatblockend}, are not read.
                    _pendingStatBlock = StatBlockContent.FromBase64(_statText.ToString());
                    _statText.Clear();
                    break;
                case Destination.Furniture:
                    FinishFurniture();
                    break;
                case Destination.ShapeName:
                    _shapeProperty = _shapeText.ToString().Trim();
                    break;
                case Destination.ShapeValue:
                    if (_shape != null && _shapeProperty.Length > 0) _shape.Properties[_shapeProperty] = _shapeText.ToString().Trim();
                    break;
                case Destination.Shape:
                    FinishShape();
                    break;
                case Destination.RevisionTable:
                    if (_reviewText.ToString().Trim() is { Length: > 0 } lastAuthor) _revisionAuthors.Add(lastAuthor);
                    _reviewText.Clear();
                    break;
                case Destination.CommentStart:
                    var started = CommentId(_reviewText.ToString().Trim());
                    if (!_openComments.Contains(started)) _openComments.Add(started);
                    break;
                case Destination.CommentEnd:
                    _openComments.Remove(CommentId(_reviewText.ToString().Trim()));
                    break;
                case Destination.CommentAuthor:
                    _commentAuthor = _reviewText.ToString().Trim();
                    break;
                case Destination.CommentRef:
                    _annotationRef = _reviewText.ToString().Trim();
                    break;
                case Destination.CommentDate:
                    long.TryParse(_reviewText.ToString().Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out _annotationDate);
                    break;
                case Destination.CommentExtra:
                    var parts = _reviewText.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)
                        .Select(s => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0).ToList();
                    if (parts.Count >= 3) _annotationExtra = (parts[0], parts[1], parts[2] != 0);
                    break;
                case Destination.CommentParent:
                    if (int.TryParse(_reviewText.ToString().Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var back) && back < 0)
                        _annotationParent = back;
                    break;
                case Destination.InfoField:
                    var value = _reviewText.ToString().Trim();
                    _properties = _infoField switch
                    {
                        "title" => _properties with { Title = value },
                        "subject" => _properties with { Subject = value },
                        "author" => _properties with { Author = value },
                        "operator" => _properties with { LastModifiedBy = value },
                        "keywords" => _properties with { Keywords = value },
                        "doccomm" => _properties with { Description = value },
                        _ => _properties,
                    };
                    break;
                case Destination.InfoTime:
                    if (_infoTime[0] is >= 1 and <= 9999 && _infoTime[1] is >= 1 and <= 12 && _infoTime[2] >= 1 &&
                        _infoTime[2] <= DateTime.DaysInMonth(_infoTime[0], _infoTime[1]))
                    {
                        var time = new DateTime(_infoTime[0], _infoTime[1], _infoTime[2], Math.Clamp(_infoTime[3], 0, 23), Math.Clamp(_infoTime[4], 0, 59), 0);
                        _properties = _infoField == "creatim" ? _properties with { Created = time } : _properties with { Modified = time };
                    }
                    break;
                case Destination.Annotation:
                    FinishAnnotation();
                    break;
                case Destination.Equation:
                    FlushText();
                    _runs.Add(Run.ForEquation(new EquationContent { Latex = _equation.ToString().Trim(), Display = _equationDisplay }, CurrentFormat()));
                    _paragraphOpen = true;
                    _equation.Clear();
                    _equationDisplay = false;
                    _skipEquationPicture = true;
                    break;
            }
        }

        private void ReadControl()
        {
            _pos++;   // the backslash
            if (_pos >= _s.Length) return;

            var c = _s[_pos];
            if (!char.IsAsciiLetter(c))
            {
                _pos++;
                ControlSymbol(c);
                return;
            }

            var start = _pos;
            while (_pos < _s.Length && char.IsAsciiLetter(_s[_pos]) && _pos - start < 32) _pos++;
            var word = _s[start.._pos];

            int? parameter = null;
            if (_pos < _s.Length && (_s[_pos] == '-' || char.IsAsciiDigit(_s[_pos])))
            {
                var negative = _s[_pos] == '-';
                if (negative) _pos++;
                long value = 0;
                var digits = 0;
                while (_pos < _s.Length && char.IsAsciiDigit(_s[_pos]))
                {
                    if (digits++ < 10) value = value * 10 + (_s[_pos] - '0');
                    _pos++;
                }
                parameter = (int)Math.Clamp(negative ? -value : value, int.MinValue, int.MaxValue);
            }

            // A single space ends a control word and is not text.
            if (_pos < _s.Length && _s[_pos] == ' ') _pos++;

            if (word == "bin")
            {
                // Raw bytes follow, not text: take them whole.
                var count = Math.Clamp(parameter ?? 0, 0, _s.Length - _pos);
                if (_state.Destination == Destination.Picture && _picture != null)
                    for (var i = 0; i < count; i++) _picture.Bytes.Add((byte)_s[_pos + i]);
                _pos += count;
                return;
            }

            if (word != "u") FlushBytes();
            var first = _groupFresh;
            _groupFresh = false;
            ControlWord(word, parameter, first);
        }

        private void ControlSymbol(char c)
        {
            if (c == '\'')
            {
                if (_pos + 2 <= _s.Length &&
                    byte.TryParse(_s.AsSpan(_pos, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
                {
                    _pos += 2;
                    AddByte(b);
                }
                _groupFresh = false;
                return;
            }

            FlushBytes();
            if (c == '*')
            {
                // Only marks the group; the next control word still opens it.
                _starred = true;
                return;
            }

            _groupFresh = false;
            switch (c)
            {
                case '\\':
                case '{':
                case '}':
                    Character(c);
                    break;
                case '~':
                    Character('\u00A0');
                    break;
                case '_':
                    Character('\u2011');
                    break;
                case '-':
                    if (_skipChars > 0) _skipChars--;
                    else Character('\u00AD');   // an optional hyphen (Phase 55), shown when a line ends at it
                    break;
                case ':':
                    // In an index entry, the next level: its subentry.
                    if (_state.Destination == Destination.IndexEntry) _indexEntry.Append(':');
                    break;
                case '\r':
                case '\n':
                    ControlWord("par", null, false);
                    break;
            }
        }

        // ---- characters --------------------------------------------------

        private void AddByte(byte b)
        {
            if (_skipChars > 0) { _skipChars--; return; }

            var codePage = CodePageOfFont();
            if (_pendingBytes.Count > 0 && codePage != _pendingCodePage) FlushBytes();
            _pendingCodePage = codePage;
            _pendingBytes.Add(b);
        }

        private void FlushBytes()
        {
            if (_pendingBytes.Count == 0) return;
            var text = Decode(_pendingBytes.ToArray(), _pendingCodePage);
            _pendingBytes.Clear();
            foreach (var ch in text) Emit(ch);
        }

        private static string Decode(byte[] bytes, int codePage)
        {
            try { return Encoding.GetEncoding(codePage).GetString(bytes); }
            catch { return Encoding.Latin1.GetString(bytes); }
        }

        private int CodePageOfFont()
        {
            var font = _state.Font >= 0 ? _state.Font : _defaultFont;
            if (_state.Destination == Destination.FontTable) font = _fontNumber;
            if (!_fontCharsets.TryGetValue(font, out var charset)) return _codePage;

            return charset switch
            {
                0 or 1 or 2 => _codePage,
                77 => 10000,
                128 => 932,
                129 => 949,
                130 => 1361,
                134 => 936,
                136 => 950,
                161 => 1253,
                162 => 1254,
                163 => 1258,
                177 => 1255,
                178 => 1256,
                186 => 1257,
                204 => 1251,
                222 => 874,
                238 => 1250,
                254 => 437,
                _ => _codePage,
            };
        }

        /// <summary>A character from the file, after any \uc fallback has been dropped.</summary>
        private void Character(char c)
        {
            if (_skipChars > 0) { _skipChars--; return; }
            Emit(c);
        }

        /// <summary>A character, wherever the current destination sends text.</summary>
        private void Emit(char c)
        {
            switch (_state.Destination)
            {
                case Destination.Body:
                    // Hidden text is kept, as hidden text (since Phase 43).
                    if (c == '\t' || !char.IsControl(c)) AppendText(c.ToString());
                    break;

                case Destination.FontTable:
                    if (c == ';') FinishFontName();
                    else _fontName.Append(c);
                    break;

                case Destination.ColorTable:
                    if (c == ';')
                    {
                        _colors.Add(_colorSet ? $"#{_red:X2}{_green:X2}{_blue:X2}" : "");
                        _red = _green = _blue = 0;
                        _colorSet = false;
                    }
                    break;

                case Destination.StyleSheet:
                    if (c == ';') FinishStyleName();
                    else _styleName.Append(c);
                    break;

                case Destination.Picture:
                    PictureHex(c);
                    break;

                case Destination.FieldInstruction or Destination.BookmarkName:
                    _instruction.Append(c);
                    break;

                case Destination.DateResult:
                    if (!_state.Hidden && !char.IsControl(c)) _dateFormat ??= CurrentFormat();
                    break;

                case Destination.CrossRefResult:
                    if (_state.Hidden) return;
                    _crossRefFormat ??= CurrentFormat();
                    if (!char.IsControl(c)) _crossRefText.Append(c);
                    break;

                case Destination.Equation:
                    _equation.Append(c);
                    break;

                case Destination.DocVar:
                    _docVar.Append(c);
                    break;

                // A colon as text in an entry is its words', not a new level.
                case Destination.IndexEntry:
                    if (c == ':') _indexEntry.Append(@"\:");
                    else if (!char.IsControl(c)) _indexEntry.Append(c);
                    break;

                case Destination.IndexSee:
                    if (!char.IsControl(c)) _indexSee.Append(c);
                    break;

                // A list level's text, its bytes kept (0 to 8 are the levels' numbers), and where those are.
                case Destination.ListLevelText:
                    if (c != ';' && _lists.LastOrDefault()?.Levels.LastOrDefault() is { } textLevel) textLevel.Text.Append(c);
                    break;

                case Destination.ListLevelNumbers:
                    if (c != ';' && _lists.LastOrDefault()?.Levels.LastOrDefault() is { } numbersLevel) numbersLevel.Numbers.Add(c);
                    break;

                case Destination.ListName:
                    if (c != ';' && !char.IsControl(c) && _lists.LastOrDefault() is { } named) named.Name += c;
                    break;

                case Destination.StatBlock or Destination.Sources or Destination.DataStore or Destination.TableStyle:
                    _statText.Append(c);
                    break;

                case Destination.ShapeName:
                case Destination.ShapeValue:
                    _shapeText.Append(c);
                    break;

                case Destination.Furniture:
                    if (_state.Hidden) return;
                    _furnitureFormat ??= CurrentFormat();
                    if (c == '\t' || !char.IsControl(c)) _furniture.Append(c);
                    break;

                case Destination.RevisionTable:
                    if (c == ';')
                    {
                        _revisionAuthors.Add(_reviewText.ToString().Trim());
                        _reviewText.Clear();
                    }
                    else _reviewText.Append(c);
                    break;

                case Destination.CommentStart or Destination.CommentEnd or Destination.CommentAuthor or Destination.CommentInitials or
                     Destination.CommentRef or Destination.CommentDate or Destination.CommentExtra or Destination.CommentParent or
                     Destination.InfoField:
                    _reviewText.Append(c);
                    break;

                case Destination.Annotation:
                    if (!_state.Hidden && (c == '\t' || !char.IsControl(c))) _annotation.Append(c);
                    break;
            }
        }

        private void AppendText(string text)
        {
            // Text after an equation means its picture is not coming: the next picture is a real one.
            _skipEquationPicture = false;
            var format = CurrentFormat();
            if (_textFormat != null && _textFormat != format) FlushText();
            _textFormat = format;
            _text.Append(text);
            _paragraphOpen = true;
        }

        /// <summary>The REF or PAGEREF field whose result is being read, and that result.</summary>
        private (string Bookmark, CrossRefKind Kind)? _crossRef;
        private readonly StringBuilder _crossRefText = new();
        private CharacterFormat? _crossRefFormat;

        /// <summary>The date field whose result is being read, and the lettering of that result.</summary>
        private DateFieldContent? _dateField;

        // Citations (Phase 58): one whose result is being skipped, and the sources and style read.
        private CitationContent? _citation;
        private List<Source> _sources = new();
        private CitationStyle _citationStyle = CitationStyle.Apa;
        private CharacterFormat? _dateFormat;

        private void FlushText()
        {
            if (_text.Length > 0 && _textFormat != null) _runs.Add(new Run(_text.ToString(), _textFormat));
            _text.Clear();
            _textFormat = null;
        }

        private CharacterFormat CurrentFormat() => Hyperlinks.WithoutLinkLook(new()
        {
            FontFamily = FontName(_state.Font >= 0 ? _state.Font : _defaultFont),
            FontSize = _state.Size,
            Bold = _state.Bold,
            Italic = _state.Italic,
            Underline = _state.Underline,
            Strikethrough = _state.Strike,
            // Black is how writers say "automatic" (SharpWriter's own export
            // included), and automatic is what follows the theme here.
            Foreground = ColorAt(_state.Color) is var ink && ink != "#000000" ? ink : "",
            Highlight = _state.Highlight > 0 && ColorAt(_state.Highlight) is { Length: > 0 } h ? h : null,
            UnderlineStyle = _state.UnderlineStyle,
            UnderlineColour = _state.UnderlineColor > 0 ? ColorAt(_state.UnderlineColor) : "",
            Position = _state.Position,
            SmallCaps = _state.SmallCaps,
            AllCaps = _state.AllCaps,
            Hidden = _state.Hidden,
            Revision = CurrentRevision(),
            Comments = _noteParagraphs == null ? Revisions.Joined(_openComments) : null,
            Link = _state.Link,
        });

        private string FontName(int number) =>
            _fonts.TryGetValue(number, out var name) && name.Length > 0 ? name : "Times New Roman";

        /// <summary>A colour-table entry: 1-based in the file, with entry 0 conventionally "auto".</summary>
        private string ColorAt(int index) =>
            index > 0 && index < _colors.Count ? _colors[index] :
            index == 0 && _colors.Count > 0 ? _colors[0] : "";

        // ---- control words -----------------------------------------------

        private void ControlWord(string word, int? parameter, bool firstInGroup)
        {
            var p = parameter ?? 0;

            // Everything inside a skipped group is ignored, groups and all.
            if (_state.Destination == Destination.Skip) return;

            // After an index set in columns: Word's section words for its columns are the index's.
            if (_indexSectionHold && _state.Destination == Destination.Body)
            {
                if (word is "par" or "sect") _indexSectionHold = false;
                else if (IndexSectionWords.Contains(word)) return;
            }

            if (firstInGroup && OpensDestination(word)) return;

            switch (_state.Destination)
            {
                case Destination.FontTable:
                    if (word == "f") { FinishFontName(); _fontNumber = p; }
                    else if (word == "fcharset") _fontCharsets[_fontNumber] = p;
                    return;

                case Destination.ColorTable:
                    if (word == "red") { _red = p; _colorSet = true; }
                    else if (word == "green") { _green = p; _colorSet = true; }
                    else if (word == "blue") { _blue = p; _colorSet = true; }
                    return;

                case Destination.StyleSheet:
                    if (word == "s") _styleNumber = p;
                    // A style with a list: a numbered heading's.
                    else if (word == "ls") _styleLists[_styleNumber] = (p, _styleLists.TryGetValue(_styleNumber, out var had) ? had.Level : 0);
                    else if (word == "ilvl") _styleLists[_styleNumber] = (_styleLists.TryGetValue(_styleNumber, out var had2) ? had2.Ls : 0, Math.Clamp(p, 0, 8));
                    return;

                case Destination.ListTable:
                    var levelNow = _lists.LastOrDefault()?.Levels.LastOrDefault();
                    if (word == "list") _lists.Add(new RtfList());
                    else if (word == "listlevel") _lists.LastOrDefault()?.Levels.Add(new RtfLevel());
                    else if (word == "listid" && _lists.LastOrDefault() is { } current) current.Id = p;
                    else if (levelNow != null)
                        switch (word)
                        {
                            case "levelnfc" or "levelnfcn": levelNow.Nfc = p; break;
                            case "leveljc" or "leveljcn": levelNow.Jc = p; break;
                            case "levelstartat": levelNow.Start = p; break;
                            case "levellegal": levelNow.Legal = parameter != 0; break;
                            case "f": levelNow.Font = p; break;
                            case "fi": levelNow.Fi = p; break;
                            case "li" or "lin": levelNow.Li = p; break;
                        }
                    return;

                case Destination.ListLevelNumbers:
                    return;

                case Destination.ListOverrides:
                    if (word == "listoverride") { _overrideList = 0; _overrideLs = 0; _lfoLevel = -1; _pendingStarts.Clear(); }
                    else if (word == "listid") { _overrideList = p; if (_overrideLs != 0) _overrides[_overrideLs] = p; }
                    else if (word == "ls")
                    {
                        _overrideLs = p;
                        _overrides[p] = _overrideList;
                        if (_pendingStarts.Count > 0) _overrideStarts[p] = new Dictionary<int, int>(_pendingStarts);
                    }
                    // A level's override, by its place: its start when it says \listoverridestartat.
                    else if (word == "lfolevel") { _lfoLevel++; _lfoStartAt = false; }
                    else if (word == "listoverridestartat") _lfoStartAt = true;
                    else if (word == "levelstartat" && _lfoStartAt && _lfoLevel >= 0) _pendingStarts[_lfoLevel] = p;
                    return;

                case Destination.LegacyList:
                    // \pnlvlN is a level of a multilevel list: numbered if it
                    // names a numbering style, a bullet if it does not.
                    if (word == "pnlvlblt") { _legacyKind = ListKind.Bullet; _legacyLevel = 0; }
                    else if (word is "pnlvlbody" or "pnlvlcont") { _legacyKind = ListKind.Number; _legacyLevel = 0; }
                    else if (word == "pnlvl")
                    {
                        if (_legacyKind != ListKind.Number) _legacyKind = ListKind.Bullet;
                        _legacyLevel = Math.Clamp(p - 1, 0, 8);
                    }
                    else if (word is "pndec" or "pnucrm" or "pnlcrm" or "pnucltr" or "pnlcltr" or "pncard" or "pnord" or "pnordt")
                        _legacyKind = ListKind.Number;
                    return;

                case Destination.Picture:
                    PictureWord(word, p);
                    return;

                case Destination.Equation:
                    if (word == "swdisplay") _equationDisplay = true;
                    return;

                case Destination.NestTableProps:
                    if (word == "nestrow") EndRow(Math.Max(2, _itap));
                    else TableWord(word, p);
                    return;

                // A comment's words: text and its line breaks, nothing that would
                // reach the paragraph being read around it (\pard, say).
                case Destination.Annotation:
                    if (word is "par" or "line") _annotation.Append('\n');
                    else Unicode(word, parameter);
                    return;
                case Destination.RevisionTable or Destination.CommentStart or Destination.CommentEnd or Destination.CommentAuthor or
                     Destination.CommentInitials or Destination.CommentRef or Destination.CommentDate or Destination.CommentExtra or Destination.CommentParent or
                     Destination.InfoField:
                    Unicode(word, parameter);
                    return;

                // The properties: nothing between their groups is the document's; a time is its parts.
                case Destination.Info:
                    return;
                case Destination.InfoTime:
                    var part = word switch { "yr" => 0, "mo" => 1, "dy" => 2, "hr" => 3, "min" => 4, _ => -1 };
                    if (part >= 0) _infoTime[part] = p;
                    return;

                case Destination.Shape:
                    if (_shape == null) return;
                    if (word == "shpwr") _shape.Wrap = p;
                    else if (word == "shpwrk") _shape.WrapSide = p;
                    else if (word == "shpleft") _shape.Left = p;
                    else if (word == "shpright") _shape.Right = p;
                    else if (word == "shptop") _shape.Top = p;
                    else if (word == "shpbottom") _shape.Bottom = p;
                    return;
            }

            if (Unicode(word, parameter)) return;
            if (CharacterWord(word, parameter)) return;
            // Keep with next and keep lines together: flags, on unless \keepn0.
            if (word == "noline")
            {
                _noLine = true;
                return;
            }
            // Don't hyphenate: \hyphpar0 (Phase 55); \hyphpar alone hyphenates.
            if (word == "hyphpar")
            {
                _noHyphens = parameter == 0;
                return;
            }
            if (word is "keepn" or "keep")
            {
                if (word == "keepn") _keepNext = parameter != 0;
                else _keepTogether = parameter != 0;
                return;
            }
            // Widow/orphan control: a paragraph's \widctlpar or \nowidctlpar, else the
            // document's \widowctrl; RTF's own default is off.
            if (word is "widctlpar" or "nowidctlpar" or "widowctrl")
            {
                if (word == "widowctrl") _widowDefault = _widows = true;
                else _widows = word == "widctlpar";
                return;
            }
            if (PageBorderWord(word, p)) return;
            if (ParagraphWord(word, p)) return;
            if (TableWord(word, p)) return;
            if (SpecialCharacter(word)) return;

            switch (word)
            {
                case "par":
                    if (_state.Destination == Destination.Furniture) _furniture.Append(' ');
                    else EndParagraph();
                    break;

                // A line break within the paragraph (Word's Shift+Enter).
                case "line":
                    if (_state.Destination == Destination.Furniture) _furniture.Append(' ');
                    else if (_state.Destination == Destination.Body) AppendText(TextDocument.LineBreak.ToString());
                    break;

                // A page or column break: what follows starts the next page or
                // column. Mid-paragraph it splits the paragraph there; at its
                // start it is a break before it. A table cell keeps no breaks.
                case "page":
                case "column":
                    if (_state.Destination == Destination.Furniture) { _furniture.Append(' '); break; }
                    if (_inTable) break;
                    FlushText();
                    if (_runs.Count > 0) EndParagraph();
                    _breakBefore = word == "page" ? BreakKind.Page : BreakKind.Column;
                    break;
                case "pagebb":
                    // Not on the document's first paragraph, where Word does nothing with it
                    // (a \page character there is a blank first page).
                    if (!_inTable && _state.Destination != Destination.Furniture && (_body.Count > 0 || _runs.Count > 0)) _breakBefore = BreakKind.Page;
                    break;

                case "sect":
                    // The section's last paragraph mark, as Word writes it:
                    // the paragraph ends, and its mark ends the section.
                    if (_state.Destination == Destination.Furniture) { _furniture.Append(' '); break; }
                    var inTable = _inTable;
                    EndParagraph();
                    if (!inTable) EndSection();
                    break;

                // The document's page, the default for every section...
                case "paperw": _page.DocWidth = p; break;
                case "facingp": _facingPages = true; break;   // different odd and even pages, the document's
                // Hyphenation, the document's (Phase 55): Word's \hyphauto, \hyphcaps, \hyphhotz, \hyphconsec.
                case "hyphauto": _hyphenation = _hyphenation with { Automatic = p != 0 }; break;
                case "hyphcaps": _hyphenation = _hyphenation with { Caps = p != 0 }; break;
                case "hyphhotz": _hyphenation = _hyphenation with { Zone = p / 20.0 }; break;
                case "hyphconsec": _hyphenation = _hyphenation with { ConsecutiveLimit = p }; break;
                case "paperh": _page.DocHeight = p; break;
                case "margl": _page.DocLeft = p; break;
                case "margr": _page.DocRight = p; break;
                case "margt": _page.DocTop = p; break;
                case "margb": _page.DocBottom = p; break;

                // ...and a section's own, until the next \sectd.
                case "sectd":
                    _page.ResetSection();
                    _titlePage = false;
                    _pageRestart = false;
                    _pageStart = 1;
                    _pageFormat = PageNumberFormat.Decimal;
                    break;
                case "pgnrestart": _pageRestart = true; break;
                case "pgndec": _pageFormat = PageNumberFormat.Decimal; break;
                case "pgnlcrm": _pageFormat = PageNumberFormat.LowerRoman; break;
                case "pgnucrm": _pageFormat = PageNumberFormat.UpperRoman; break;
                case "pgnlcltr": _pageFormat = PageNumberFormat.LowerLetter; break;
                case "pgnucltr": _pageFormat = PageNumberFormat.UpperLetter; break;
                case "pgncont": _pageRestart = false; break;
                case "pgnstarts": _pageStart = p; break;
                case "pgwsxn": _page.Width = p; break;
                case "pghsxn": _page.Height = p; break;
                case "marglsxn": _page.Left = p; break;
                case "margrsxn": _page.Right = p; break;
                case "margtsxn": _page.Top = p; break;
                case "margbsxn": _page.Bottom = p; break;
                case "cols": _page.Columns = p; break;
                case "colsx": _page.ColumnSpacing = p; break;
                case "linebetcol": _page.LineBetween = true; break;

                // Unequal columns: \colnoN names a column, \colw gives its width.
                case "colno": _page.ColumnNumber = p; break;
                case "colw": if (_page.ColumnNumber > 0) _page.ColumnWidths[_page.ColumnNumber] = p; break;

                // How this section begins; the break that ended the last one says so.
                case "sbknone" or "sbkodd" or "sbkeven":
                    if (_lastBreak >= 0 && _lastBreak < _body.Count && _body[_lastBreak].Format.SectionEnd is { } ended)
                        _body[_lastBreak] = _body[_lastBreak].WithFormat(_body[_lastBreak].Format with
                        {
                            SectionEnd = ended with
                            {
                                Break = word switch { "sbkodd" => SectionStart.OddPage, "sbkeven" => SectionStart.EvenPage, _ => SectionStart.Continuous },
                            },
                        });
                    break;

                // A cell of the body's table, or of one nested at \itapN.
                case "cell":
                    EndCell(1);
                    break;
                case "nestcell":
                    EndCell(Math.Max(2, _itap));
                    break;

                case "row":
                    EndRow(1);
                    break;

                case "chpgn":
                    if (_state.Destination == Destination.Furniture) _furniture.Append(PageFields.Page);
                    break;

                case "deff":
                    _defaultFont = p;
                    break;

                case "ansicpg":
                    if (p > 0) _codePage = p;
                    break;
                case "mac":
                    _codePage = 10000;
                    break;
                case "pc":
                    _codePage = 437;
                    break;
                case "pca":
                    _codePage = 850;
                    break;

                case "titlepg":
                    _titlePage = true;
                    break;

                case "revisions":
                    _trackChanges = true;
                    break;

                // In a note: it is an endnote.
                case "ftnalt" when _noteParagraphs != null:
                    _noteKind = NoteKind.Endnote;
                    break;
            }
        }

        /// <summary>The first control word of a group can send the group's text somewhere other than the body.</summary>
        private bool OpensDestination(string word)
        {
            Destination? destination = word switch
            {
                "fonttbl" => Destination.FontTable,
                "colortbl" => Destination.ColorTable,
                "stylesheet" => Destination.StyleSheet,
                "listtable" => Destination.ListTable,
                "leveltext" when _state.Destination == Destination.ListTable => Destination.ListLevelText,
                "levelnumbers" when _state.Destination == Destination.ListTable => Destination.ListLevelNumbers,
                "listname" when _state.Destination == Destination.ListTable => Destination.ListName,
                "listoverridetable" => Destination.ListOverrides,
                "pn" => Destination.LegacyList,
                "pict" => Destination.Picture,
                "fldinst" => Destination.FieldInstruction,
                "bkmkstart" => Destination.BookmarkName,
                "shpinst" => Destination.Shape,
                "sn" when _state.Destination == Destination.Shape => Destination.ShapeName,
                "sv" when _state.Destination == Destination.Shape => Destination.ShapeValue,
                "header" or "headerl" or "headerr" or "headerf" or
                "footer" or "footerl" or "footerr" or "footerf" => Destination.Furniture,

                // An index entry's mark, {\xe {Apples\:Green}{\txe See Fruit}}, in the text.
                "xe" when _state.Destination == Destination.Body => Destination.IndexEntry,
                "txe" when _state.Destination == Destination.IndexEntry => Destination.IndexSee,

                // Text that is not the document's: the marker drawn for a list
                // item, fallbacks for readers that cannot do better, and
                // whatever the model has nowhere to keep.
                // The document's properties: title, author and the rest, and two times.
                "info" when _state.Destination == Destination.Body => Destination.Info,
                "title" or "subject" or "author" or "operator" or "keywords" or "doccomm" when _state.Destination == Destination.Info => Destination.InfoField,
                "creatim" or "revtim" when _state.Destination == Destination.Info => Destination.InfoTime,

                // Word's custom XML store: the sources among it (Phase 58).
                "datastore" => Destination.DataStore,

                "pntext" or "listtext" or "nonshppict" or "shprslt" or "shptxt" or "picprop" or "info" or "filetbl" or
                "comment" or
                "xe" or "tc" or "txe" or "object" or "do" or "template" or "author" or
                "operator" or "title" or "subject" or "keywords" or "doccomm" or "pgdsctbl" or
                "rsidtbl" or "generator" or "themedata" or "colorschememapping" or
                "latentstyles" or "xmlnstbl" or "mmathPr" or "fldtype" or
                "nonesttables" or "bkmkend" or "pnseclvl" or "listpicture" => Destination.Skip,

                // A nested row's definition, given after its cells.
                "nesttableprops" => Destination.NestTableProps,

                // An equation's LaTeX, written by #Writer; other readers skip it.
                "swequation" => Destination.Equation,

                // A document variable: #Writer's says the document is an adventure.
                "docvar" => Destination.DocVar,

                // A stat block whole, written by #Writer.
                "swstatblock" when _state.Destination == Destination.Body && _noteParagraphs == null => Destination.StatBlock,

                // The sources, written by #Writer (Phase 58).
                "swsources" => Destination.Sources,
                "swtablestyle" => Destination.TableStyle,

                // Tracked changes' authors, and comments: where their text begins and ends, who wrote them, their words.
                "revtbl" => Destination.RevisionTable,
                "atrfstart" when _state.Destination == Destination.Body && _noteParagraphs == null => Destination.CommentStart,
                "atrfend" when _state.Destination == Destination.Body && _noteParagraphs == null => Destination.CommentEnd,
                "atnauthor" when _state.Destination == Destination.Body => Destination.CommentAuthor,
                "atnid" when _state.Destination == Destination.Body => Destination.CommentInitials,
                "annotation" when _state.Destination == Destination.Body && _noteParagraphs == null => Destination.Annotation,
                "atnref" when _state.Destination == Destination.Annotation => Destination.CommentRef,
                "atndate" when _state.Destination == Destination.Annotation => Destination.CommentDate,
                "swcomment" when _state.Destination == Destination.Annotation => Destination.CommentExtra,
                "atnparent" when _state.Destination == Destination.Annotation => Destination.CommentParent,
                "atrfstart" or "atrfend" or "atnauthor" or "atnid" or "annotation" or "atnref" or "atndate" or "atnparent" => Destination.Skip,

                _ => null,
            };

            // The end of a stat block's paragraphs: the stat block itself, in their place.
            if (word == "swstatblockend")
            {
                if (_pendingStatBlock is { } block)
                {
                    _runs = new List<Run>();
                    _paragraphOpen = false;
                    CloseDeeper(0);
                    var format = _adventureStyles?.Get(StyleSheet.NormalStyle).Character ?? CurrentFormat();
                    _body.Add(new Paragraph(new[] { Run.ForStatBlock(block, format) }, ParagraphFormat.Default));
                    _pendingStatBlock = null;
                }
                Enter(Destination.Skip);
                return true;
            }

            // #Writer's mark on a table of contents' heading: the paragraph it
            // is in is the contents' title, not a paragraph of its own.
            if (word == "swtoctitle")
            {
                if (_state.Destination == Destination.Body && _noteParagraphs == null) _tocTitlePending = true;
                Enter(Destination.Skip);
                return true;
            }

            // A table of contents field in the body: a table of contents, its
            // entries as they were written dropped.
            if (word == "fldrslt" && _state.Destination == Destination.Body && _noteParagraphs == null && TableLevel == 0 &&
                _lastInstruction.StartsWith("TOC", StringComparison.OrdinalIgnoreCase))
            {
                FlushText();
                if (_runs.Count > 0 || _paragraphOpen) EndParagraph();
                var toc = new TocContent { Title = _tocTitle?.Text ?? "Contents", Levels = TocContent.LevelsOfField(_lastInstruction), Caption = TocContent.CaptionOfField(_lastInstruction) };
                var format = _tocTitle?.Format is { } titleFormat ? titleFormat with { Bold = false } : CurrentFormat();
                CloseDeeper(0);
                _body.Add(new Paragraph(new[] { Run.ForToc(toc, format) }, ParagraphFormat.Default));
                _tocTitle = null;
                _lastInstruction = "";
                Enter(Destination.Skip);
                return true;
            }

            // An index (INDEX): one paragraph, its entries the editor's to make. Set in
            // columns, Word puts section breaks in and after its result: those are
            // its columns, so the section words up to the next paragraph's end are not this section's.
            if (word == "fldrslt" && _state.Destination == Destination.Body && _noteParagraphs == null && TableLevel == 0 &&
                IndexContent.FromField(_lastInstruction) is { } index)
            {
                FlushText();
                if (_runs.Count > 0 || _paragraphOpen) EndParagraph();
                CloseDeeper(0);
                _body.Add(new Paragraph(new[] { Run.ForIndex(index, CurrentFormat()) }, ParagraphFormat.Default));
                _indexSectionHold = index.Columns > 1;
                _lastInstruction = "";
                Enter(Destination.Skip);
                return true;
            }

            // A mail merge field in the text: «Name», whatever result it last showed.
            if (word == "fldrslt" && _state.Destination == Destination.Body && MailMerge.FieldNameOf(_lastInstruction) is { } mergeName)
            {
                AppendText(MailMerge.FieldText(mergeName));
                if (!_mergeFields.Contains(mergeName, StringComparer.OrdinalIgnoreCase)) _mergeFields.Add(mergeName);
                _lastInstruction = "";
                Enter(Destination.Skip);
                return true;
            }

            // A bibliography (BIBLIOGRAPHY; Phase 58): one paragraph, its entries the editor's to make from the sources.
            if (word == "fldrslt" && _state.Destination == Destination.Body && _noteParagraphs == null && TableLevel == 0 &&
                Citations.IsBibliographyField(_lastInstruction))
            {
                FlushText();
                if (_runs.Count > 0 || _paragraphOpen) EndParagraph();
                CloseDeeper(0);
                _body.Add(new Paragraph(new[] { Run.ForBibliography(new BibliographyContent(), CurrentFormat()) }, ParagraphFormat.Default));
                _lastInstruction = "";
                Enter(Destination.Skip);
                return true;
            }

            // A citation (CITATION; Phase 58): worked out anew from its source; what Word cached is skipped.
            if (word == "fldrslt" && _state.Destination == Destination.Body && Citations.FromField(_lastInstruction) is { } cite)
            {
                FlushText();
                (_citation, _dateFormat) = (cite, null);
                _lastInstruction = "";
                Enter(Destination.DateResult);
                return true;
            }

            // A date field (DATE, TIME, CREATEDATE, SAVEDATE; Phase 52): worked out anew; the date Word cached is skipped.
            if (word == "fldrslt" && _state.Destination == Destination.Body && DateFields.FromField(_lastInstruction) is { } date)
            {
                FlushText();
                (_dateField, _dateFormat) = (date, null);
                _lastInstruction = "";
                Enter(Destination.DateResult);
                return true;
            }

            // A caption's number (SEQ): one that counts itself; the number Word cached is skipped.
            if (word == "fldrslt" && _state.Destination == Destination.Body && Captions.FromField(_lastInstruction) is { } sequence)
            {
                FlushText();
                _runs.Add(Run.ForSequence(sequence, CurrentFormat()));
                _paragraphOpen = true;
                _lastInstruction = "";
                Enter(Destination.Skip);
                return true;
            }

            // A cross-reference (REF or PAGEREF): its result gathered as what it showed.
            if (word == "fldrslt" && _state.Destination == Destination.Body && _crossRef == null &&
                CrossReferences.FromField(_lastInstruction) is { } reference)
            {
                FlushText();
                (_crossRef, _crossRefFormat) = (reference, null);
                _crossRefText.Clear();
                _lastInstruction = "";
                Enter(Destination.CrossRefResult);
                return true;
            }

            // A link: the field's result is its text, each run of it carrying the address.
            if (word == "fldrslt" && _state.Destination == Destination.Body && Hyperlinks.FieldTarget(_lastInstruction) is { } address)
            {
                _state.Link = address;
                _lastInstruction = "";
                return true;
            }

            if (word == "fldrslt")
            {
                // A page field in a header stays a field; its current value is dropped.
                if (_state.Destination == Destination.Furniture)
                {
                    var field = FieldToken(_lastInstruction);
                    if (field != null)
                    {
                        _furniture.Append(field);
                        Enter(Destination.Skip);
                    }
                }
                return true;
            }

            // A footnote or endnote: its paragraphs are the note's, not the body's. One in a note is not read.
            if (word == "footnote")
            {
                if (_state.Destination != Destination.Body || _noteParagraphs != null) { Enter(Destination.Skip); return true; }
                BeginNote();
                _state.NoteStart = true;
                return true;
            }

            // Groups that only wrap their contents.
            if (word is "shppict" or "field" or "shp") return true;
            if (word == "sp" && _state.Destination == Destination.Shape) return true;

            if (destination == null)
            {
                if (!_starred) return false;
                destination = Destination.Skip;   // \* and unknown: the specification says ignore it
            }

            if (destination == Destination.Furniture)
            {
                // The first page's own (Phase 47), and with facing pages (\facingp) the
                // even pages': the left-page variant. Without facing pages, Word still
                // writes a left-page variant before the right one, often empty: then the
                // all-pages or right-page variant is the one that shows.
                var basis = word.StartsWith("header") ? "header" : "footer";
                var left = word.EndsWith('l');
                _furnitureKind = word.EndsWith('f') ? "first" + basis : left && _facingPages ? "even" + basis : basis;
                _furnitureLeftOnly = left && !_facingPages;
                _furniture.Clear();
                _furnitureFormat = null;
            }

            if (destination == Destination.Picture) _picture = new Picture();
            if (destination == Destination.Shape) { _shape = new Shape(); _shapeProperty = ""; }
            if (destination is Destination.ShapeName or Destination.ShapeValue) _shapeText.Clear();
            if (destination is Destination.FieldInstruction or Destination.BookmarkName) _instruction.Clear();
            if (destination == Destination.DocVar) _docVar.Clear();
            if (destination is Destination.StatBlock or Destination.Sources or Destination.DataStore or Destination.TableStyle) _statText.Clear();
            if (destination == Destination.LegacyList) { _legacyKind = ListKind.None; _legacyLevel = 0; }
            if (destination is Destination.RevisionTable or Destination.CommentStart or Destination.CommentEnd or Destination.CommentAuthor or
                Destination.CommentInitials or Destination.CommentRef or Destination.CommentDate or Destination.CommentExtra or Destination.CommentParent)
                _reviewText.Clear();
            if (destination is Destination.InfoField or Destination.InfoTime)
            {
                _infoField = word;
                _reviewText.Clear();
                Array.Clear(_infoTime);
            }
            if (destination == Destination.Annotation) _annotation.Clear();

            Enter(destination.Value);
            return true;
        }

        private void Enter(Destination destination)
        {
            _state.Destination = destination;
            _state.Opens = true;
        }

        private static string? FieldToken(string instruction)
        {
            var name = instruction.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.ToUpperInvariant();
            return name switch
            {
                "PAGE" => PageFields.Page,
                "NUMPAGES" or "SECTIONPAGES" => PageFields.PageCount,
                _ => null,
            };
        }

        private bool Unicode(string word, int? parameter)
        {
            if (word == "uc")
            {
                _state.SkipAfterUnicode = Math.Clamp(parameter ?? 1, 0, 8);
                return true;
            }
            if (word != "u") return false;

            FlushBytes();
            var code = parameter ?? 0;
            if (code < 0) code += 65536;
            Emit((char)Math.Clamp(code, 0, 0xFFFF));
            _skipChars = _state.SkipAfterUnicode;
            return true;
        }

        private bool CharacterWord(string word, int? parameter)
        {
            var on = parameter != 0;
            var p = parameter ?? 0;
            switch (word)
            {
                case "plain":
                    var keep = _state.SkipAfterUnicode;
                    var destination = _state.Destination;
                    var opens = _state.Opens;
                    var noteStart = _state.NoteStart;
                    var link = _state.Link;
                    _state = new GroupState { SkipAfterUnicode = keep, Destination = destination, Opens = opens, NoteStart = noteStart, Link = link };
                    return true;
                case "b": _state.Bold = on; return true;
                case "i": _state.Italic = on; return true;
                case "ul" or "uld" or "uldb" or "uldash" or "uldashd" or "uldashdd" or "ulth" or "ulw" or "ulwave"
                    or "ulldash" or "ulthd" or "ulthdash" or "ulthdashd" or "ulthdashdd" or "ulthldash" or "ululdbwave" or "ulhwave":
                    _state.Underline = on;
                    _state.UnderlineStyle = word switch
                    {
                        "uldb" => UnderlineStyle.Double,
                        "ulth" => UnderlineStyle.Thick,
                        "uld" or "ulthd" => UnderlineStyle.Dotted,
                        "uldash" or "uldashd" or "uldashdd" or "ulldash" or "ulthdash" or "ulthdashd" or "ulthdashdd" or "ulthldash" => UnderlineStyle.Dashed,
                        "ulwave" or "ululdbwave" or "ulhwave" => UnderlineStyle.Wavy,
                        "ulw" => UnderlineStyle.Words,
                        _ => UnderlineStyle.Single,
                    };
                    return true;
                case "ulnone": _state.Underline = false; return true;
                case "ulc": _state.UnderlineColor = p; return true;
                case "strike" or "striked": _state.Strike = on; return true;
                case "super": _state.Position = on ? VerticalPosition.Superscript : VerticalPosition.Normal; return true;
                case "sub": _state.Position = on ? VerticalPosition.Subscript : VerticalPosition.Normal; return true;
                case "nosupersub": _state.Position = VerticalPosition.Normal; return true;
                case "scaps": _state.SmallCaps = on; return true;
                case "caps": _state.AllCaps = on; return true;

                // A tracked change: who, by \revtbl's number, and when, packed; a time may use the sign bit.
                case "revised": _state.Revised = on; return true;
                case "deleted": _state.Deleted = on; return true;
                case "revauth": _state.RevisedBy = p; return true;
                case "revauthdel": _state.DeletedBy = p; return true;
                case "revdttm": _state.RevisedAt = (uint)p; return true;
                case "revdttmdel": _state.DeletedAt = (uint)p; return true;
                case "v": _state.Hidden = on; return true;
                case "f": _state.Font = p; return true;
                case "fs": if (p > 0) _state.Size = p / 2.0; return true;
                case "cf": _state.Color = p; return true;
                case "highlight" or "cb" or "chcbpat": _state.Highlight = p; return true;
            }
            return false;
        }

        private bool ParagraphWord(string word, int p)
        {
            switch (word)
            {
                // A drop cap's frame paragraph (Phase 48): dropped (1) or in the margin (2), its lines, its distance.
                case "dropcapt": _dropCapKind = p; return true;
                case "dropcapli": _dropCapLines = p; return true;
                case "dxfrtext": _dropCapDistance = p; return true;

                // A frame (Phase 60): RTF's positioned paragraph, any of its words starting one.
                case "absw": _frame = (_frame ?? new ParagraphFrame()) with { Width = Math.Clamp(p / 20.0, 0, 31680) }; return true;
                case "absh":
                    _frame = (_frame ?? new ParagraphFrame()) with { Height = Math.Clamp(Math.Abs(p) / 20.0, 0, 31680), ExactHeight = p < 0 };
                    return true;
                case "phpg" or "phmrg" or "phcol":
                    _frame = (_frame ?? new ParagraphFrame()) with { HorizontalAnchor = word == "phpg" ? FrameAnchor.Page : word == "phmrg" ? FrameAnchor.Margin : FrameAnchor.Text };
                    return true;
                case "pvpg" or "pvmrg" or "pvpara":
                    _frame = (_frame ?? new ParagraphFrame()) with { VerticalAnchor = word == "pvpg" ? FrameAnchor.Page : word == "pvmrg" ? FrameAnchor.Margin : FrameAnchor.Text };
                    return true;
                case "posx" or "posnegx":
                    _frame = (_frame ?? new ParagraphFrame()) with { HorizontalAlign = FrameAlign.None, X = Math.Clamp(p / 20.0, -31680, 31680) };
                    return true;
                case "posy" or "posnegy":
                    _frame = (_frame ?? new ParagraphFrame()) with { VerticalAlign = FrameAlign.None, Y = Math.Clamp(p / 20.0, -31680, 31680) };
                    return true;
                case "posxl" or "posxi" or "posxc" or "posxr" or "posxo":
                    _frame = (_frame ?? new ParagraphFrame()) with { HorizontalAlign = word is "posxc" ? FrameAlign.Center : word is "posxr" or "posxo" ? FrameAlign.End : FrameAlign.Start };
                    return true;
                case "posyt" or "posyin" or "posyc" or "posyb" or "posyout":
                    _frame = (_frame ?? new ParagraphFrame()) with { VerticalAlign = word is "posyc" ? FrameAlign.Center : word is "posyb" or "posyout" ? FrameAlign.End : FrameAlign.Start };
                    return true;
                case "dfrmtxtx" when _frame != null: _frame = _frame with { HorizontalSpace = Math.Clamp(p / 20.0, 0, 1584) }; return true;
                case "dfrmtxty" when _frame != null: _frame = _frame with { VerticalSpace = Math.Clamp(p / 20.0, 0, 1584) }; return true;

                case "pard":
                    _frame = null;
                    _dropCapKind = 0;
                    _dropCapLines = 3;
                    _dropCapDistance = 0;
                    _itap = 0;
                    _align = ParagraphAlignment.Left;
                    _li = _ri = _fi = _sb = _sa = _sl = 0;
                    _slMultiple = false;
                    _keepNext = _keepTogether = false;
                    _noLine = false;
                    _noHyphens = false;
                    _tabs = null;
                    _tabAlign = TabAlignment.Left;
                    _tabLeader = TabLeader.None;
                    _widows = _widowDefault;
                    _inTable = false;
                    _style = 0;
                    _ls = _ilvl = 0;
                    _legacyKind = ListKind.None;
                    _legacyLevel = 0;
                    _boxSide = null;
                    _boxSides.Clear();
                    _boxFill = 0;
                    _boxStyle = BorderStyle.Single;
                    return true;

                // A paragraph's borders: a side, then its rule's style, width, space and colour.
                case "brdrt" or "brdrl" or "brdrb" or "brdrr":
                    _boxSide = word[4];
                    _boxSides[word[4]] = (0.5, 0);
                    return true;
                case "brdrw" when _boxSide is { } widthSide:
                    _boxSides[widthSide] = (p / 20.0, _boxSides[widthSide].Colour);
                    return true;
                case "brdrcf" when _boxSide is { } colourSide:
                    _boxSides[colourSide] = (_boxSides[colourSide].Width, p);
                    return true;
                case "brdrnone" or "brdrnil" when _boxSide is { } noSide:
                    _boxSides.Remove(noSide);
                    return true;
                case "brsp" when _boxSide != null:
                    return true;
                case "brdrdb" or "brdrtriple" or "brdrtnthsg" or "brdrthtnsg" when _boxSide != null: _boxStyle = BorderStyle.Double; return true;
                case "brdrdot" or "brdrdashd" or "brdrdashdd" when _boxSide != null: _boxStyle = BorderStyle.Dotted; return true;
                case "brdrdash" or "brdrdashsm" when _boxSide != null: _boxStyle = BorderStyle.Dashed; return true;
                case var rule when _boxSide != null && rule.StartsWith("brdr", StringComparison.Ordinal):
                    return true;   // the rule's style: single, double, dotted — all read as single
                case var tableRule when tableRule.StartsWith("clbrdr", StringComparison.Ordinal) || tableRule.StartsWith("trbrdr", StringComparison.Ordinal):
                    _boxSide = null;   // a table's borders follow, not the paragraph's
                    return false;
                case "cbpat": _boxFill = p; return true;

                case "ql": _align = ParagraphAlignment.Left; return true;
                case "qc": _align = ParagraphAlignment.Center; return true;
                case "qr": _align = ParagraphAlignment.Right; return true;
                case "qj" or "qd": _align = ParagraphAlignment.Justify; return true;
                case "li" or "lin": _li = p; return true;
                case "ri" or "rin": _ri = p; return true;
                case "fi": _fi = p; return true;
                case "tqc": _tabAlign = TabAlignment.Center; return true;
                case "tqr": _tabAlign = TabAlignment.Right; return true;
                case "tqdec": _tabAlign = TabAlignment.Decimal; return true;
                case "tldot" or "tlmdot": _tabLeader = TabLeader.Dots; return true;
                case "tlhyph": _tabLeader = TabLeader.Dashes; return true;
                case "tlul" or "tlth" or "tleq": _tabLeader = TabLeader.Line; return true;
                case "tx":
                    _tabs = (_tabs ?? TabStops.None).With(new TabStop(Math.Max(0, p / 20.0), _tabAlign, _tabLeader));
                    _tabAlign = TabAlignment.Left;
                    _tabLeader = TabLeader.None;
                    return true;
                case "tb":   // a bar tab: no stop of ours; its alignment and leader end with it
                    _tabAlign = TabAlignment.Left;
                    _tabLeader = TabLeader.None;
                    return true;
                case "sb": _sb = p; return true;
                case "sa": _sa = p; return true;
                case "sl": _sl = p; return true;
                case "slmult": _slMultiple = p == 1; return true;
                case "intbl": _inTable = true; return true;
                case "itap": _itap = Math.Max(0, p); if (p > 0) _inTable = true; return true;
                case "s": _style = p; return true;
                case "ls": _ls = p; return true;
                case "ilvl": _ilvl = Math.Clamp(p, 0, 8); return true;
            }
            return false;
        }

        private bool TableWord(string word, int p)
        {
            // Row definitions in {\*\nesttableprops} are a nested table's; any
            // other is the body's table's.
            var t = Level(_state.Destination == Destination.NestTableProps ? Math.Max(2, _itap) : 1);
            ref var _row = ref t.Row;
            ref var _pendingCell = ref t.PendingCell;
            ref var _borderContext = ref t.BorderContext;

            switch (word)
            {
                case "trowd":
                    _row = new RowDefinition();
                    _pendingCell = new CellDefinition();
                    _borderContext = false;
                    return true;
                case "trgaph": _row.Gap = p; return true;
                case "trpaddt": _row.PadTop = Math.Max(0, p); return true;
                case "trpaddl": _row.PadSides = true; return true;
                case "trleft": _row.Left = p; return true;
                case "trhdr": _row.Header = true; return true;
                case "trrh": _row.Height = p; return true;
                case "clvmgf": _pendingCell.Vertical = Merge.First; return true;
                case "clvmrg": _pendingCell.Vertical = Merge.Continue; return true;
                case "clmgf": _pendingCell.Horizontal = Merge.First; return true;
                case "clmrg": _pendingCell.Horizontal = Merge.Continue; return true;
                case "clcbpat": _pendingCell.Shading = p; return true;
                case "clbrdrt" or "clbrdrl" or "clbrdrb" or "clbrdrr" or
                     "trbrdrt" or "trbrdrl" or "trbrdrb" or "trbrdrr" or "trbrdrh" or "trbrdrv":
                    _borderContext = true;
                    _row.BorderWidth ??= 0.5;
                    return true;
                case "brdrw" when _borderContext:
                    _row.BorderWidth = Math.Max(_row.BorderWidth ?? 0, p / 20.0);
                    return true;
                case "brdrcf" when _borderContext:
                    _row.BorderColor = p;
                    return true;
                case "brdrnone" or "brdrnil" when _borderContext:
                    return true;
                // How the columns are fitted (Phase 61).
                case "trautofit": _row.AutoFit = p != 0; return true;
                case "trftsWidth": _row.WidthType = p; return true;
                case "trwWidth": _row.Width = p; return true;
                case "clftsWidth": _pendingCell.AutoWidth = p == 1; return true;
                case "cellx":
                    _pendingCell.Right = p;
                    _row.Cells.Add(_pendingCell);
                    _pendingCell = new CellDefinition();
                    _borderContext = false;
                    return true;
            }
            return false;
        }

        private bool SpecialCharacter(string word)
        {
            var text = word switch
            {
                "tab" => "\t",
                "emdash" => "\u2014",
                "endash" => "\u2013",
                "bullet" => "\u2022",
                "lquote" => "\u2018",
                "rquote" => "\u2019",
                "ldblquote" => "\u201C",
                "rdblquote" => "\u201D",
                "emspace" => "\u2003",
                "enspace" => "\u2002",
                "qmspace" => "\u2005",
                "zwj" => "\u200D",
                "zwnj" => "\u200C",
                _ => null,
            };
            if (text == null) return false;
            foreach (var c in text) Character(c);
            return true;
        }

        // ---- header tables -----------------------------------------------

        private void FinishFontName()
        {
            var name = _fontName.ToString().Trim().TrimEnd(';').Trim();
            if (name.Length > 0) _fonts[_fontNumber] = name;
            _fontName.Clear();
        }

        private void FinishStyleName()
        {
            var name = _styleName.ToString().Trim();
            var comma = name.IndexOf(',');
            if (comma > 0) name = name[..comma];
            if (name.Length > 0) _styleNames[_styleNumber] = name.Trim();
            _styleName.Clear();
            _styleNumber = 0;
        }

        // ---- paragraphs --------------------------------------------------

        private void EndParagraph()
        {
            FlushText();

            // In a note: the note's paragraph. In the body: its own format, or the one
            // it had when a note in it began, which the note's \pard did not keep.
            var paragraph = new Paragraph(_runs, _noteParagraphs == null && _pinnedFormat != null ? _pinnedFormat : CurrentParagraphFormat());

            // The mark takes the change in force at \par, as the text before it would.
            if (_noteParagraphs == null && CurrentRevision() is { } mark)
                paragraph = paragraph.WithFormat(paragraph.Format with { MarkRevision = mark });
            _runs = new List<Run>();
            _paragraphOpen = false;
            if (_noteParagraphs != null)
            {
                _noteParagraphs.Add(paragraph);
                return;
            }
            _pinnedFormat = null;

            // A paragraph showing a stat block read whole: not kept.
            if (_pendingStatBlock != null)
            {
                _breakBefore = BreakKind.None;
                return;
            }

            // A drop cap's frame (Phase 48): its letter goes to the front of the next paragraph, which has the drop cap.
            if (_dropCapKind > 0 && TableLevel == 0)
            {
                var letter = paragraph.Runs.Where(r => !r.IsObject && r.Text.Length > 0).ToList();
                if (letter.Count > 0)
                    _pendingDropCap = (letter, new DropCap(_dropCapKind == 2 ? DropCapKind.InMargin : DropCapKind.Dropped,
                                                           Math.Clamp(_dropCapLines, 1, DropCap.MaximumLines), _dropCapDistance / 20.0, letter[0].Format.FontFamily));
                _dropCapKind = 0;
                return;
            }
            if (_pendingDropCap is { } dropping && paragraph.Runs.Count > 0)
            {
                _pendingDropCap = null;
                var firstFont = paragraph.Runs.FirstOrDefault(r => !r.IsObject)?.Format;
                var letters = dropping.Letter.Select(r => new Run(r.Text, firstFont ?? r.Format)).ToList();
                var drop = dropping.Cap with { Font = dropping.Cap.Font != null && dropping.Cap.Font != firstFont?.FontFamily ? dropping.Cap.Font : null };
                paragraph = new Paragraph(letters.Concat(paragraph.Runs).ToList(), paragraph.Format with { DropCap = drop });
            }

            // A table of contents' title: kept for the field that follows.
            if (_tocTitlePending)
            {
                _tocTitlePending = false;
                var text = string.Concat(paragraph.Runs.Where(r => !r.IsObject).Select(r => r.Text)).Trim();
                _tocTitle = (text, paragraph.Runs.FirstOrDefault()?.Format ?? CurrentFormat());
                return;
            }

            var breakBefore = _breakBefore;
            _breakBefore = BreakKind.None;

            // In a table: the cell of the table at this paragraph's level â€”
            // any table nested deeper having ended, and joined that cell.
            var level = TableLevel;
            if (level > 0)
            {
                CloseDeeper(level);
                Level(level).Cell.Add(paragraph);
                return;
            }

            CloseDeeper(0);
            _body.Add(breakBefore == BreakKind.None
                ? paragraph
                : paragraph.WithFormat(paragraph.Format with { BreakBefore = breakBefore }));
        }

        // A note being read: its paragraphs, its kind, and the body's paragraph it stands in.
        private List<Paragraph>? _noteParagraphs;
        private NoteKind _noteKind;
        private List<Run> _bodyRuns = new();
        private ParagraphFormat? _pinnedFormat;

        private void BeginNote()
        {
            FlushText();
            _pinnedFormat ??= CurrentParagraphFormat();
            _bodyRuns = _runs;
            _runs = new List<Run>();
            _paragraphOpen = false;
            _noteParagraphs = new List<Paragraph>();
            _noteKind = NoteKind.Footnote;
        }

        /// <summary>The note's group has closed: its paragraphs become a note, in the body paragraph it stood in.</summary>
        private void FinishNote()
        {
            FlushText();
            if (_runs.Count > 0 || _paragraphOpen) EndParagraph();
            var paragraphs = _noteParagraphs ?? new List<Paragraph>();
            _noteParagraphs = null;
            _runs = _bodyRuns;
            _paragraphOpen = true;
            if (paragraphs.Count == 0) return;

            // The space after the note's own number is not its text.
            var first = paragraphs[0];
            if (first.Runs.Count > 0 && !first.Runs[0].IsObject && first.Runs[0].Text.StartsWith(' '))
            {
                var runs = first.Runs.ToList();
                runs[0] = runs[0].WithText(runs[0].Text.TrimStart(' '));
                paragraphs[0] = new Paragraph(runs, first.Format);
            }
            var note = new NoteContent { Kind = _noteKind, Paragraphs = paragraphs.Select(p => p.WithFormat(ParagraphFormat.Default)).ToList() };
            _runs.Add(Run.ForNote(note, CurrentFormat()));
        }

        /// <summary>A page or column break met before the paragraph being read has any text.</summary>
        private BreakKind _breakBefore;

        private ParagraphFormat CurrentParagraphFormat()
        {
            var (kind, level, definition, startAt, fromStyle) = ListOfWord(count: true);
            var points = (int twips) => twips / 20.0;

            // A multiple in 240ths of a line; else at least (positive) or exactly (negative) a height in twips.
            var rule = _sl == 0 || _slMultiple ? LineSpacingRule.Multiple : _sl > 0 ? LineSpacingRule.AtLeast : LineSpacingRule.Exactly;
            var spacing = _sl != 0 && _slMultiple ? Math.Abs(_sl) / 240.0 : 1.0;

            var format = new ParagraphFormat
            {
                Alignment = _align,
                LineSpacing = Math.Clamp(spacing, 0.5, 4),
                LineRule = rule,
                LinePoints = rule == LineSpacingRule.Multiple ? 0 : Math.Clamp(Math.Abs(_sl) / 20.0, 1, 1584),
                SpaceBefore = Math.Max(0, points(_sb)),
                SpaceAfter = Math.Max(0, points(_sa)),
                IndentLeft = Math.Max(0, points(_li)),
                IndentRight = Math.Max(0, points(_ri)),
                FirstLineIndent = points(_fi),
                Tabs = _tabs is { Count: > 0 } ? _tabs : null,
                StyleName = StyleNameOf(_style),
                List = kind,
                ListLevel = level,
                Box = _inTable ? null : CurrentBox(),
                KeepWithNext = _keepNext,
                KeepTogether = _keepTogether,
                SuppressLineNumbers = _noLine,
                NoHyphenation = _noHyphens,
                WidowControl = _widows,
                // A frame, unless it is a drop cap's (read as one) or in a table.
                Frame = _dropCapKind == 0 && !_inTable ? _frame : null,
            };

            // A list's own indent comes with its level; what the file gives is
            // the total, with a hanging first line for the marker.
            if (kind != ListKind.None)
            {
                // A list's definition gives its level's text position (Phase 46); a plain one, #Writer's 24pt a level.
                var textAt = definition?.Level(level).TextAt ?? (level + 1) * ParagraphFormat.ListIndentPerLevel;
                format = format with
                {
                    IndentLeft = Math.Max(0, points(_li) - textAt),
                    FirstLineIndent = 0,
                    ListId = definition?.Id,
                    ListTextAt = definition != null ? textAt : null,
                    ListStartAt = startAt,
                    ListFromStyle = fromStyle,
                };
            }

            return format;
        }

        private (ListKind Kind, int Level) ListOf()
        {
            var (kind, level, _, _, _) = ListOfWord(count: false);
            return (kind, level);
        }

        /// <summary>
        /// The paragraph's list (Phase 46): its kind and level, the definition
        /// its \list is (each \ls of one list counting on, as Word's do), a
        /// restart where its \ls overrides the level's start and this is its
        /// first item there, and whether it is its style's list (a numbered heading).
        /// </summary>
        private (ListKind Kind, int Level, SharpWriter.Model.ListDefinition? Definition, int? StartAt, bool FromStyle) ListOfWord(bool count)
        {
            if (_ls > 0 && _overrides.TryGetValue(_ls, out var listId) && _lists.FirstOrDefault(l => l.Id == listId) is { } list)
            {
                var definition = DefinitionOf(list);
                var own = definition.Level(_ilvl);
                if (own.Style == ListNumberStyle.None && own.Pattern.Length == 0) return (ListKind.None, 0, null, null, false);
                int? startAt = _overrideStarts.TryGetValue(_ls, out var starts) && starts.TryGetValue(_ilvl, out var start) && (!count || _overridesUsed.Add((_ls, _ilvl)))
                    ? start : null;
                var fromStyle = _styleLists.TryGetValue(_style, out var styled) && _overrides.TryGetValue(styled.Ls, out var styleList) && styleList == listId && startAt == null;
                return (own.IsBullet ? ListKind.Bullet : ListKind.Number, _ilvl, definition, count ? startAt : null, fromStyle);
            }

            return _legacyKind != ListKind.None ? (_legacyKind, _legacyLevel, null, null, false) : (ListKind.None, 0, null, null, false);
        }

        /// <summary>A \list as a list definition: each level's number style, pattern (from its text and its numbers' places), start, alignment, positions, font.</summary>
        private SharpWriter.Model.ListDefinition DefinitionOf(RtfList list)
        {
            if (_listDefinitions.TryGetValue(list.Id, out var known)) return known;
            var levels = Enumerable.Range(0, ListLibrary.Levels).Select(l => LevelOf(list.Levels.ElementAtOrDefault(l), l)).ToList();
            return _listDefinitions[list.Id] = new SharpWriter.Model.ListDefinition
            {
                Id = $"rtf-{list.Id}",
                Name = list.Name.Trim() is { Length: > 0 } name ? name : null,
                Levels = levels,
            };
        }

        private ListLevelFormat LevelOf(RtfLevel? level, int index)
        {
            if (level == null) return ListLibrary.DefaultNumbers.Level(index);
            var style = level.Nfc switch
            {
                1 => ListNumberStyle.UpperRoman, 2 => ListNumberStyle.LowerRoman, 3 => ListNumberStyle.UpperLetter, 4 => ListNumberStyle.LowerLetter,
                22 => ListNumberStyle.DecimalZero, 23 => ListNumberStyle.Bullet, 255 => ListNumberStyle.None, _ => ListNumberStyle.Decimal,
            };
            // Its text after the length; at each of its numbers' places, a level's number.
            var text = level.Text.ToString();
            var pattern = new StringBuilder();
            for (var i = 1; i < text.Length; i++)
            {
                if (style != ListNumberStyle.Bullet && level.Numbers.Contains(i) && text[i] < 9) pattern.Append('%').Append((char)('1' + text[i]));
                else pattern.Append(text[i]);
            }
            var shown = text.Length == 0 ? (style == ListNumberStyle.Bullet ? "•" : $"%{index + 1}.") : pattern.ToString();
            var font = level.Font >= 0 && _fonts.TryGetValue(level.Font, out var name) ? name : null;
            if (style == ListNumberStyle.Bullet && font == "Symbol" && shown is "" or "·") (shown, font) = ("•", null);
            else if (style == ListNumberStyle.Bullet && font == "Wingdings" && shown is "" or "§") (shown, font) = ("▪", null);
            var textAt = level.Li / 20.0;
            return new ListLevelFormat
            {
                Style = style,
                Pattern = shown,
                Font = style == ListNumberStyle.Bullet ? font : null,
                Start = level.Start,
                NumberAt = textAt + level.Fi / 20.0,
                TextAt = textAt,
                Align = level.Jc switch { 1 => ListNumberAlign.Center, 2 => ListNumberAlign.Right, _ => ListNumberAlign.Left },
                Legal = level.Legal,
            };
        }

        private string StyleNameOf(int number)
        {
            if (number == 0 || !_styleNames.TryGetValue(number, out var name)) return StyleSheet.NormalStyle;
            if (StyleNames.FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) is { } known) return known;

            // A style of the file's own: kept by its name, made a style from the first paragraph that uses it (OwnStyles).
            if (name.StartsWith("toc ", StringComparison.OrdinalIgnoreCase) || name.Equals("TOC Heading", StringComparison.OrdinalIgnoreCase) ||
                name.Length == 0 || name.Length > 60)
                return StyleSheet.NormalStyle;
            return _ownStyles.FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) ?? AddOwn(name);
        }

        private readonly List<string> _ownStyles = new();
        private string AddOwn(string name) { _ownStyles.Add(name); return name; }

        /// <summary>The sheet paragraphs were read into, with each style of the file's own as its first paragraph looks.</summary>
        private StyleSheet SheetWithOwn(StyleSheet sheet, IReadOnlyList<Paragraph> body)
        {
            foreach (var name in _ownStyles)
            {
                if (sheet.Contains(name)) continue;
                var first = body.FirstOrDefault(p => string.Equals(p.Format.StyleName, name, StringComparison.OrdinalIgnoreCase));
                if (first == null) continue;
                var lettering = first.Runs.FirstOrDefault(r => !r.IsObject)?.Format ?? first.Format.MarkFormat ?? sheet.Get(StyleSheet.NormalStyle).Character;
                sheet = sheet.With(StyleSheet.FromFormatting(name, lettering, first.Format, new ParagraphStyle()));
            }
            return sheet;
        }

        // ---- tables ------------------------------------------------------

        /// <summary>Ends a cell of the table at <paramref name="level"/> (1 for the body's, 2 for \nestcell at \itap2...).</summary>
        private void EndCell(int level)
        {
            var t = Level(level);

            // After a table nested in the cell, the cell ends on a paragraph of
            // its own level, even an empty one: Word writes one there.
            var afterNested = _levels.Count > level && _levels[level].Open;
            if (_paragraphOpen || _runs.Count > 0 || _text.Length > 0 || t.Cell.Count == 0 || afterNested)
            {
                _inTable = true;
                if (_itap > 0 && _itap != level) _itap = level;
                EndParagraph();
            }
            CloseDeeper(level);
            t.RowCells.Add(t.Cell);
            t.Cell = new List<Paragraph>();
        }

        private void EndRow(int level)
        {
            var t = Level(level);
            if (t.Cell.Count > 0 || _paragraphOpen) EndCell(level);
            t.Rows.Add((t.Row.Clone(), t.RowCells));
            t.RowCells = new List<List<Paragraph>>();
        }

        /// <summary>
        /// Ends every table nested deeper than <paramref name="level"/>: each
        /// one's paragraphs join the cell of the table around it â€” or the body,
        /// for the body's own table at level 0.
        /// </summary>
        private void CloseDeeper(int level)
        {
            for (var n = _levels.Count; n > level; n--)
                if (_levels[n - 1].Open) FlushTable(n);
        }

        private sealed class Owner
        {
            public int Row, Column, RowSpan = 1, ColumnSpan = 1;
            public List<Paragraph> Paragraphs = new();
        }

        /// <summary>
        /// Turns the rows read into the model's table: a grid from every
        /// column edge any row uses, each cell spanning the columns between its
        /// edges, and vertical merges joined to the cell they continue.
        /// </summary>
        private void FlushTable(int level = 1)
        {
            var t = Level(level);
            if (t.Cell.Count > 0 && t.RowCells.Count == 0) { t.RowCells.Add(t.Cell); t.Cell = new List<Paragraph>(); }
            if (t.RowCells.Count > 0) EndRow(level);
            if (t.Rows.Count == 0) return;

            var rows = t.Rows.ToList();
            t.Rows.Clear();

            // A row with no definitions takes the last one that had them, or
            // an even split of six and a half inches.
            RowDefinition? previous = null;
            for (var r = 0; r < rows.Count; r++)
            {
                var (definition, cells) = rows[r];
                if (definition.Cells.Count == 0)
                {
                    definition = previous?.Clone() ?? new RowDefinition();
                    if (definition.Cells.Count == 0)
                    {
                        var count = Math.Max(1, cells.Count);
                        for (var i = 1; i <= count; i++) definition.Cells.Add(new CellDefinition { Right = 9360 * i / count });
                    }
                    rows[r] = (definition, cells);
                }
                previous = definition;
            }

            // Every edge any row uses, with near-misses treated as one.
            var raw = new List<int>();
            foreach (var (definition, _) in rows)
            {
                raw.Add(definition.Left);
                raw.AddRange(definition.Cells.Select(c => c.Right));
            }
            var edges = new List<int>();
            foreach (var edge in raw.Distinct().OrderBy(e => e))
                if (edges.Count == 0 || edge - edges[^1] > 30) edges.Add(edge);
            if (edges.Count < 2) edges.Add(edges.Count == 0 ? 9360 : edges[0] + 9360);

            int Column(int edge)
            {
                var best = 0;
                for (var i = 1; i < edges.Count; i++)
                    if (Math.Abs(edges[i] - edge) < Math.Abs(edges[best] - edge)) best = i;
                return best;
            }

            var columnCount = edges.Count - 1;
            var rowCount = rows.Count;
            var grid = new Owner?[rowCount, columnCount];
            var anchors = new List<Owner>();

            for (var r = 0; r < rowCount; r++)
            {
                var (definition, cells) = rows[r];
                var left = definition.Left;
                Owner? last = null;

                for (var k = 0; k < definition.Cells.Count; k++)
                {
                    var cell = definition.Cells[k];
                    var startColumn = Math.Clamp(Column(left), 0, columnCount - 1);
                    var endColumn = Math.Clamp(Column(cell.Right) - 1, startColumn, columnCount - 1);
                    left = cell.Right;

                    // Text for this cell; any surplus cells' text goes to the last one.
                    var content = k < cells.Count ? cells[k] : new List<Paragraph>();
                    if (k == definition.Cells.Count - 1)
                        for (var extra = k + 1; extra < cells.Count; extra++) content.AddRange(cells[extra]);

                    Owner owner;
                    if (cell.Horizontal == Merge.Continue && last != null)
                    {
                        owner = last;
                        owner.ColumnSpan = Math.Max(owner.ColumnSpan, endColumn - owner.Column + 1);
                    }
                    else if (cell.Vertical == Merge.Continue && r > 0 && grid[r - 1, startColumn] is { } above &&
                             above.Column == startColumn)
                    {
                        owner = above;
                        owner.RowSpan = r - owner.Row + 1;
                    }
                    else
                    {
                        owner = new Owner { Row = r, Column = startColumn, ColumnSpan = endColumn - startColumn + 1 };
                        anchors.Add(owner);
                    }

                    if (grid[r, startColumn] != null && grid[r, startColumn] != owner) continue;
                    for (var c = startColumn; c <= Math.Max(endColumn, owner.Column + owner.ColumnSpan - 1) && c < columnCount; c++)
                        grid[r, c] ??= owner;

                    owner.Paragraphs.AddRange(owner.Paragraphs.Count > 0
                        ? content.Where(p => p.Length > 0)
                        : content);
                    last = owner;
                }

                // Positions no cell reached still need a cell to put the caret in.
                for (var c = 0; c < columnCount; c++)
                {
                    if (grid[r, c] != null) continue;
                    var filler = new Owner { Row = r, Column = c };
                    grid[r, c] = filler;
                    anchors.Add(filler);
                }
            }

            var header = rows[0].Definition;
            var firstShading = header.Cells.Select(c => c.Shading).FirstOrDefault(s => s > 0);
            var borderRow = rows.Select(r => r.Definition).FirstOrDefault(d => d.BorderWidth != null);

            var format = new TableFormat
            {
                Id = ++_tableId,
                RowCount = rowCount,
                ColumnCount = columnCount,
                ColumnWidths = edges.Zip(edges.Skip(1), (a, b) => (b - a) / 20.0).ToList(),
                BorderWidth = borderRow?.BorderWidth ?? 0,
                BorderColor = borderRow != null && ColorAt(borderRow.BorderColor) is { Length: > 0 } ink ? ink : "#000000",
                CellPadding = Math.Clamp(header.Gap / 20.0, 0, 36),
                CellPaddingVertical = header.PadTop is { } top ? Math.Clamp(top / 20.0, 0, 36) : header.PadSides ? 0 : null,
                HeaderRows = rows.TakeWhile(r => r.Definition.Header).Count(),   // \trhdr rows, from the top
                // Its style, when #Writer wrote one (Phase 61.2): the cells' own rules and fills are the style's, drawn again.
                StyleName = level == 1 && _nextTableStyle is { } named && TableStyles.Find(named.Name) != null ? TableStyles.Find(named.Name)!.Name : null,
                Look = level == 1 ? _nextTableStyle?.Look : null,
                // Fitted to the window (100% of the text), to the contents (AutoFit with auto cells), or fixed (Phase 61).
                Fit = header.WidthType == 2 && header.Width >= 4900 ? TableFit.Window
                    : header.AutoFit && header.Cells.Count > 0 && header.Cells.All(c => c.AutoWidth) ? TableFit.Contents
                    : TableFit.Fixed,
                HeaderShading = firstShading > 0 ? ColorAt(firstShading) : "",
                RowHeights = rows.Count == rowCount && rows.Any(r => r.Definition.Height != 0)
                    ? rows.Select(r => Math.Clamp(r.Definition.Height / 20.0, -1584, 1584)).ToList()
                    : new List<double>(),
            };

            if (format.ColumnWidths.Any(w => w <= 0)) format = format with { ColumnWidths = Array.Empty<double>() };
            if (level == 1) _nextTableStyle = null;   // the style named before this table was its own

            // The model keeps a body paragraph before a table at the very
            // start, and always one after; the table operations rely on both.
            if (level == 1 && _body.Count == 0) _body.Add(new Paragraph(Array.Empty<Run>(), new ParagraphFormat()));

            // A nested table's paragraphs join the cell of the table around it;
            // the body's go to the body. Each takes this table's level above
            // any it has from tables nested in it.
            var into = level == 1 ? _body : Level(level - 1).Cell;
            foreach (var owner in anchors.OrderBy(a => a.Row).ThenBy(a => a.Column))
            {
                var paragraphs = owner.Paragraphs.Count > 0 ? owner.Paragraphs : new List<Paragraph> { new(Array.Empty<Run>(), new ParagraphFormat()) };
                var reference = new TableCellRef
                {
                    Row = owner.Row,
                    Column = owner.Column,
                    RowSpan = Math.Clamp(owner.RowSpan, 1, rowCount - owner.Row),
                    ColumnSpan = Math.Clamp(owner.ColumnSpan, 1, columnCount - owner.Column),
                };
                var here = new TableLevel(format, reference);
                foreach (var paragraph in paragraphs)
                    into.Add(paragraph.WithFormat(paragraph.Format
                        .WithTableLevels(new[] { here }.Concat(paragraph.Format.TableLevels()).ToArray())));
            }

        }

        // ---- pictures ----------------------------------------------------

        private void PictureWord(string word, int p)
        {
            if (_picture == null) return;
            switch (word)
            {
                case "pngblip": _picture.Format = "png"; break;
                case "jpegblip": _picture.Format = "jpeg"; break;
                case "emfblip" or "wmetafile" or "macpict" or "dibitmap" or "wbitmap" or "pmmetafile":
                    _picture.Format = null;
                    break;
                case "picw": _picture.PixelWidth = p; break;
                case "pich": _picture.PixelHeight = p; break;
                case "picwgoal": _picture.GoalWidth = p; break;
                case "pichgoal": _picture.GoalHeight = p; break;
                case "picscalex": _picture.ScaleX = p; break;
                case "picscaley": _picture.ScaleY = p; break;
            }
        }

        private void PictureHex(char c)
        {
            if (_picture == null) return;
            var value = c switch
            {
                >= '0' and <= '9' => c - '0',
                >= 'a' and <= 'f' => c - 'a' + 10,
                >= 'A' and <= 'F' => c - 'A' + 10,
                _ => -1,
            };
            if (value < 0) return;

            if (_picture.HighNibble is { } high)
            {
                _picture.Bytes.Add((byte)(high << 4 | value));
                _picture.HighNibble = null;
            }
            else
            {
                _picture.HighNibble = value;
            }
        }

        private void FinishPicture()
        {
            var picture = _picture;
            _picture = null;
            if (picture?.Format == null || picture.Bytes.Count == 0) return;
            if (_state.Destination is not (Destination.Body or Destination.ShapeValue)) return;

            var bytes = picture.Bytes.ToArray();
            var (pixelWidth, pixelHeight) = ImageSize.Of(bytes, picture.Format);
            if (pixelWidth <= 0) (pixelWidth, pixelHeight) = (picture.PixelWidth, picture.PixelHeight);
            if (pixelWidth <= 0 || pixelHeight <= 0) return;

            var (naturalWidth, naturalHeight) = ImageContent.NaturalSize(pixelWidth, pixelHeight);
            var width = picture.GoalWidth > 0 ? picture.GoalWidth / 20.0 : naturalWidth;
            var height = picture.GoalHeight > 0 ? picture.GoalHeight / 20.0 : naturalHeight;
            width *= Math.Clamp(picture.ScaleX, 1, 1000) / 100.0;
            height *= Math.Clamp(picture.ScaleY, 1, 1000) / 100.0;

            var image = new ImageContent
            {
                Data = Convert.ToBase64String(bytes),
                Format = picture.Format,
                PixelWidth = pixelWidth,
                PixelHeight = pixelHeight,
                Width = Math.Clamp(width, 4, 4000),
                Height = Math.Clamp(height, 4, 4000),
            };

            // A shape's picture waits for the shape to say how it sits.
            if (_state.Destination == Destination.ShapeValue)
            {
                if (_shape != null) _shape.Picture = image;
                return;
            }

            // The picture written after an equation for other readers: the equation is already in.
            if (_skipEquationPicture) { _skipEquationPicture = false; return; }

            FlushText();
            _runs.Add(Run.ForImage(image, CurrentFormat()));
            _paragraphOpen = true;
        }

        // ---- shapes ------------------------------------------------------

        private sealed class Shape
        {
            public int Wrap = -1, WrapSide;
            public int Left, Top, Right, Bottom;
            public readonly Dictionary<string, string> Properties = new(StringComparer.OrdinalIgnoreCase);
            public ImageContent? Picture;
        }

        private Shape? _shape;
        private string _shapeProperty = "";
        private readonly StringBuilder _shapeText = new();

        /// <summary>
        /// A picture held in a drawing shape (\shp), as Word writes a floating
        /// one. Square, tight and through wrapping (\shpwr2, 4, 5) float it
        /// to the side the shape names; any other wrapping puts it in the line.
        /// A shape with no picture â€” a text box, a line â€” is left out.
        /// </summary>
        private void FinishShape()
        {
            var shape = _shape;
            _shape = null;
            // A watermark (Phase 53): Word's shape of words or a picture in a header.
            if (shape != null && _state.Destination == Destination.Furniture && WatermarkOf(shape) is { } watermark)
            {
                _watermark = watermark;
                return;
            }
            if (shape?.Picture is not { } image || _state.Destination != Destination.Body) return;

            if (shape.Right > shape.Left && shape.Bottom > shape.Top)
                image = image with { Width = (shape.Right - shape.Left) / 20.0, Height = (shape.Bottom - shape.Top) / 20.0 };

            if (shape.Wrap is 2 or 4 or 5)
            {
                shape.Properties.TryGetValue("posh", out var posh);
                var side = shape.WrapSide switch
                {
                    1 => ImageWrap.Right,    // text on the left only: the picture is on the right
                    2 => ImageWrap.Left,
                    _ => posh is "3" or "5" ? ImageWrap.Right : ImageWrap.Left,
                };
                // \shpwr4 is tight and 5 through: text follows the outline.
                var style = shape.Wrap switch { 4 => ImageWrapStyle.Tight, 5 => ImageWrapStyle.Through, _ => ImageWrapStyle.Square };
                image = image with { Wrap = side, WrapStyle = style };
            }

            // The picture written after an equation for other readers: the equation is already in.
            if (_skipEquationPicture) { _skipEquationPicture = false; return; }

            FlushText();
            _runs.Add(Run.ForImage(image, CurrentFormat()));
            _paragraphOpen = true;
        }

        // ---- headers and footers -----------------------------------------

        private void FinishFurniture()
        {
            var furniture = FurnitureSlots.From(_furniture.ToString(), _align);
            _furniture.Clear();

            if (_furnitureFormat != null)
                furniture = furniture with { Format = _furnitureFormat with { Highlight = null } };

            // The first page's and the even pages' own.
            if (_furnitureKind.StartsWith("first") || _furnitureKind.StartsWith("even"))
                _otherFurniture[_furnitureKind] = furniture;
            // A left-page variant is kept only until a better one turns up.
            else if (_furnitureKind == "header")
            {
                if (_header == null || (_headerLeftOnly && !_furnitureLeftOnly) || (_header.IsEmpty && !furniture.IsEmpty))
                {
                    _header = furniture;
                    _headerLeftOnly = _furnitureLeftOnly;
                }
            }
            else if (_footer == null || (_footerLeftOnly && !_furnitureLeftOnly) || (_footer.IsEmpty && !furniture.IsEmpty))
            {
                _footer = furniture;
                _footerLeftOnly = _furnitureLeftOnly;
            }

            // The header's paragraph properties must not leak into the body.
            ParagraphWord("pard", 0);
        }

        // ---- the end -----------------------------------------------------

        /// <summary>Whether text was still open when the RTF ended: no paragraph mark after the last of it.</summary>
        public bool EndedInParagraph { get; private set; }

        private TextDocument Finish()
        {
            EndedInParagraph = _paragraphOpen || _runs.Count > 0 || _text.Length > 0;
            if (EndedInParagraph) EndParagraph();
            CloseDeeper(0);   // every table still open, innermost first

            // A table cannot be the last thing: the caret needs somewhere after it.
            if (_body.Count == 0 || _body[^1].Format.InTable)
                _body.Add(new Paragraph(Array.Empty<Run>(), new ParagraphFormat()));

            // A reply's range is its comment's: the text carries only the comment's id.
            var body = Revisions.WithoutCommentIds(_body, _replies);
            var sheet = SheetWithOwn(_adventureStyles ?? StyleSheet.CreateDefault(), body);

            // The lists (Phase 46): each \list a definition, a named one a list style too; and a
            // numbered heading's style carrying its list, so a new heading numbers itself.
            foreach (var definition in _listDefinitions.Values)
            {
                sheet = sheet.WithList(definition);
                if (definition.Name is { } named && sheet.List(ListLibrary.StylePrefix + named) == null)
                    sheet = sheet.WithList(definition with { Id = ListLibrary.StylePrefix + named });
            }
            foreach (var p in body.Where(p => p.Format.IsList && p.Format.ListFromStyle && p.Format.StyleName != null && sheet.Contains(p.Format.StyleName)))
            {
                var style = sheet.Get(p.Format.StyleName);
                if (style.Paragraph.IsList) continue;
                sheet = sheet.With(style with
                {
                    Paragraph = style.Paragraph with { List = p.Format.List, ListId = p.Format.ListId, ListLevel = p.Format.ListLevel, ListTextAt = p.Format.ListTextAt, ListFromStyle = true },
                });
            }
            var document = _adventure == null
                ? new TextDocument(body) { FinalSection = CurrentSection(), Styles = sheet }
                : new TextDocument(body) { FinalSection = CurrentSection(), Styles = sheet, Adventure = _adventure };
            document.Comments = _comments;
            document.TrackChanges = _trackChanges;
            document.Hyphenation = _hyphenation.Sanitized();
            document.Properties = _properties;
            document.Sources = _sources;
            document.CitationStyle = _citationStyle;
            if (_mergeFields.Count > 0) document.MailMerge = new MailMergeSettings { Fields = _mergeFields.ToList() };

            // Links to a bookmark (HYPERLINK \l): to the heading it marks, by that paragraph's text.
            Hyperlinks.ResolvePlaces(document, _bookmarks.Where(b => b.Value < document.Paragraphs.Count)
                                                         .ToDictionary(b => b.Key, b => document.Paragraphs[b.Value].Text));
            return document;
        }

        // ---- sections ----------------------------------------------------

        /// <summary>Page measurements in twips: the document's, and the current section's own.</summary>
        private sealed class PageState
        {
            public int? DocWidth, DocHeight, DocLeft, DocRight, DocTop, DocBottom;
            public int? Width, Height, Left, Right, Top, Bottom;
            public int? Columns, ColumnSpacing;
            public bool LineBetween;
            public int ColumnNumber;
            public readonly SortedDictionary<int, int> ColumnWidths = new();

            public void ResetSection()
            {
                Width = Height = Left = Right = Top = Bottom = null;
                Columns = ColumnSpacing = null;
                LineBetween = false;
                ColumnNumber = 0;
                ColumnWidths.Clear();
            }
        }

        private readonly PageState _page = new();
        private int _sectionIndex;
        private int _lastBreak = -1;

        private PageSetup CurrentSetup()
        {
            static double? Points(int? twips) => twips / 20.0;
            var setup = ImportedPage.From(_defaultSetup with { Columns = 1, ColumnSpacing = 36 },
                Points(_page.Width ?? _page.DocWidth), Points(_page.Height ?? _page.DocHeight),
                Points(_page.Left ?? _page.DocLeft), Points(_page.Right ?? _page.DocRight),
                Points(_page.Top ?? _page.DocTop), Points(_page.Bottom ?? _page.DocBottom));

            // Newspaper columns: RTF's default gap is \colsx720, half an inch.
            return _page.Columns is > 1 and var columns
                ? (setup with
                {
                    Columns = columns,
                    ColumnSpacing = (_page.ColumnSpacing ?? 720) / 20.0,
                    LineBetween = _page.LineBetween,
                    ColumnShares = _page.ColumnWidths.Count == columns && _page.ColumnWidths.Keys.SequenceEqual(Enumerable.Range(1, columns))
                        ? new ColumnShares(_page.ColumnWidths.Values.Select(w => w / 20.0).ToList())
                        : null,
                }).Sanitized()
                : setup;
        }

        /// <summary>
        /// The section being read, as it stands: its page, and its header and
        /// footer â€” or, after the first section, the previous ones' when it
        /// has none of its own, which is how RTF carries them on.
        /// </summary>
        private SectionFormat CurrentSection()
        {
            PageFurniture? Other(string kind) => _otherFurniture.TryGetValue(kind, out var f) ? f : null;
            // A first page with something of its own is a different first page; a bare one is the header left off it, as before.
            var differentFirst = _titlePage && (Other("firstheader") is { IsEmpty: false } || Other("firstfooter") is { IsEmpty: false });
            PageFurniture Own(PageFurniture? furniture) =>
                furniture is { IsEmpty: false } f ? (differentFirst ? f : f with { ShowOnFirstPage = !_titlePage }) : PageFurniture.Empty;

            return new SectionFormat
            {
                Setup = CurrentSetup(),
                Header = Own(_header),
                Footer = Own(_footer),
                DifferentFirst = differentFirst,
                FirstHeader = differentFirst ? Other("firstheader") ?? PageFurniture.Empty : null,
                FirstFooter = differentFirst ? Other("firstfooter") ?? PageFurniture.Empty : null,
                OddEven = _facingPages,
                EvenHeader = Other("evenheader"),
                EvenFooter = Other("evenfooter"),
                HeaderLinked = _header == null && _sectionIndex > 0,
                FooterLinked = _footer == null && _sectionIndex > 0,
                PageNumberStart = _pageRestart ? Math.Clamp(_pageStart, 0, SectionFormat.MaximumPageNumberStart) : null,
                PageNumberFormat = _pageFormat,
                Watermark = _watermark ?? (_header == null && _sectionIndex > 0 ? _lastWatermark : null),
                PageBorder = PageBorderNow(),
                LineNumbers = LineNumbersNow(),
            };
        }

        /// <summary>The paragraph just ended ends a section; the next begins with no header or footer of its own yet.</summary>
        private void EndSection()
        {
            var last = _body.Count - 1;
            if (last < 0 || _body[last].Format.InTable) return;

            _body[last] = _body[last].WithFormat(_body[last].Format with { SectionEnd = CurrentSection() });
            _lastBreak = last;
            _lastWatermark = _body[last].Format.SectionEnd?.Watermark;
            _watermark = null;
            _sectionIndex++;
            _header = _footer = null;
            _headerLeftOnly = _footerLeftOnly = false;
            _otherFurniture.Clear();
            _titlePage = false;
            _pageRestart = false;
            _pageStart = 1;
            _pageFormat = PageNumberFormat.Decimal;
        }
    }
}

/// <summary>The pixel size an encoded picture declares, read from its header.</summary>
public static class ImageSize
{
    public static (int Width, int Height) Of(byte[] bytes, string format)
    {
        try
        {
            return format switch
            {
                "png" => Png(bytes),
                "jpeg" or "jpg" => Jpeg(bytes),
                "gif" => bytes.Length >= 10 ? (bytes[6] | bytes[7] << 8, bytes[8] | bytes[9] << 8) : (0, 0),
                "bmp" => bytes.Length >= 26 ? (BitConverter.ToInt32(bytes, 18), Math.Abs(BitConverter.ToInt32(bytes, 22))) : (0, 0),
                _ => (0, 0),
            };
        }
        catch
        {
            return (0, 0);
        }
    }

    private static (int, int) Png(byte[] b) =>
        b.Length >= 24 && b[12] == 'I' && b[13] == 'H' && b[14] == 'D' && b[15] == 'R'
            ? (b[16] << 24 | b[17] << 16 | b[18] << 8 | b[19], b[20] << 24 | b[21] << 16 | b[22] << 8 | b[23])
            : (0, 0);

    private static (int, int) Jpeg(byte[] b)
    {
        var i = 2;
        while (i + 9 < b.Length)
        {
            if (b[i] != 0xFF) { i++; continue; }
            var marker = b[i + 1];
            if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
                return (b[i + 7] << 8 | b[i + 8], b[i + 5] << 8 | b[i + 6]);
            var length = b[i + 2] << 8 | b[i + 3];
            i += 2 + length;
        }
        return (0, 0);
    }
}
