using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Input;
using SharpWriter.Model;

namespace SharpWriter;

// Hyperlinks (Phase 26): text whose format carries an address. Insert ▸
// Hyperlink (Ctrl+K) makes or edits one; Ctrl+click follows it, which the
// window does, and only for web and mail addresses (Hyperlinks.CanFollow).
// Pointing at one says where it goes.
public partial class DocumentEditor
{
    /// <summary>Raised on Ctrl+click on a link, with its address.</summary>
    public event Action<string>? LinkActivated;

    /// <summary>Raised when the pointer moves onto a link (its address) or off one (null).</summary>
    public event Action<string?>? LinkHovered;

    private string? _hoveredLink;

    /// <summary>
    /// The link the caret is in, or the selection lies in: its range and
    /// address. Null when there is none, or a selection reaches outside one.
    /// </summary>
    public (int Start, int Length, string Address)? CurrentLink
    {
        get
        {
            var (start, length) = Selection;
            if (Hyperlinks.At(_document, start) is not { } link) return null;
            return start + length <= link.Start + link.Length ? link : null;
        }
    }

    /// <summary>The text a link made here would show: the link's own, else the selection's.</summary>
    public string LinkText => CurrentLink is { } link ? _document.GetText(link.Start, link.Length) : SelectedText.Replace('\n', ' ');

    /// <summary>
    /// Makes a link, or changes the one at the caret, as one undo step. Text
    /// the same as what is there keeps its formatting, and only the address
    /// changes; new text takes the formatting at its start. The caret ends
    /// after the link.
    /// </summary>
    public void SetLink(string text, string address)
    {
        text = text.Replace("\r", "").Replace('\n', ' ');
        if (address.Length == 0) return;
        if (text.Length == 0) text = Hyperlinks.DisplayText(address);

        var (start, length) = CurrentLink is { } link ? (link.Start, link.Length) : Selection;
        if (length > 0 && _document.GetText(start, length) == text && !_document.GetText(start, length).Contains('\n'))
        {
            MapRangeFormat(start, length, f => f with { Link = address });
            SetSelection(start + length, start + length);
            return;
        }

        SetSelectionSilently(start, start + length);
        var inherited = length > 0 ? _document.CharacterFormatsIn(start, length).First() : Hyperlinks.ForTyping(_document, start, CurrentFormat);
        ReplaceSelection(DocumentFragment.FromText(text, inherited with { Link = address }, _document.ParagraphFormatAt(start)));
    }

    /// <summary>
    /// Takes the link off the text at the caret (or every link the selection
    /// touches), leaving the text, as one undo step. Text that only showed as
    /// a link because a Word file coloured it so is shown plain again.
    /// </summary>
    public void RemoveLink()
    {
        var (start, length) = CurrentLink is { } link ? (link.Start, link.Length) : Selection;
        if (length == 0) return;
        MapRangeFormat(start, length, f => f.Link == null ? f
            : string.Equals(f.Foreground, LinkColour, StringComparison.OrdinalIgnoreCase) && f.Underline
                ? f with { Link = null, Foreground = "", Underline = false }
                : f with { Link = null });
        RaiseSelectionChanged();
    }

    /// <summary>Raised when the right-click menu's Edit Hyperlink is chosen: the window opens the dialog.</summary>
    public event Action? LinkEditRequested;

    /// <summary>The right-click menu's items for a link: edit, open, copy its address, remove.</summary>
    private void AddLinkItems(List<Avalonia.Controls.Control> items, string address)
    {
        var edit = new Avalonia.Controls.MenuItem { Header = "_Edit Hyperlink..." };
        edit.Click += (_, _) => LinkEditRequested?.Invoke();
        items.Add(edit);

        var open = new Avalonia.Controls.MenuItem { Header = "_Open Hyperlink" };
        open.Click += (_, _) => LinkActivated?.Invoke(address);
        items.Add(open);

        var copy = new Avalonia.Controls.MenuItem { Header = "Copy Hyperlin_k" };
        copy.Click += (_, _) => _ = Avalonia.Controls.TopLevel.GetTopLevel(this)?.Clipboard?.SetTextAsync(address);
        items.Add(copy);

        var remove = new Avalonia.Controls.MenuItem { Header = "_Remove Hyperlink" };
        remove.Click += (_, _) => RemoveLink();
        items.Add(remove);
    }

    /// <summary>
    /// Inserts a cross-reference at the caret, replacing any selection, in
    /// the lettering there (never a link's: it goes to its heading by itself).
    /// One undo step.
    /// </summary>
    public void InsertCrossRef(CrossRefContent reference)
    {
        var start = Selection.Start;
        var format = Hyperlinks.ForTyping(_document, start, _pendingFormat ?? _document.CharacterFormatAt(start)) with { Link = null };
        ReplaceSelection(new DocumentFragment(new[]
        {
            new Paragraph(new[] { Run.ForCrossRef(reference, format) }, _document.ParagraphFormatAt(start)),
        }));
    }

    /// <summary>
    /// What a cross-reference shows, or would, at an offset: for the dialog's
    /// preview. A heading's page is the layout's, worked out here if no page
    /// reference has asked for it yet.
    /// </summary>
    public string ShownCrossRef(int offset, CrossRefContent reference)
    {
        if (reference.Kind == CrossRefKind.Page) EnsureLayout(Bounds.Width > 0 ? Bounds.Width : _builtForWidth + PadLeft + PadRight);
        return CrossReferences.Shown(_document, _document.Locate(offset).Index, reference,
                                     heading => _refPages.TryGetValue(heading, out var page) ? page : PageLabelOf(heading));
    }

    /// <summary>The page a cross-reference's heading is on, as last laid out; null before.</summary>
    public string? PageOfCrossRef(CrossRefContent reference) =>
        Hyperlinks.Target(_document, reference.Address) is { } heading ? _refPages.TryGetValue(heading, out var page) ? page : PageLabelOf(heading) : null;

    /// <summary>A character-format change to a range, as one undo step that restores the exact runs.</summary>
    private void MapRangeFormat(int start, int length, Func<CharacterFormat, CharacterFormat> transform)
    {
        var before = _document.Extract(start, length);
        _document.MapCharacterFormat(start, length, transform);
        var after = _document.Extract(start, length);
        _document.Replace(start, length, before);
        Undo.Apply(_document, start, length, after, _caretIndex);
        InvalidateLayoutCache();
        RaiseSelectionChanged();
    }

    /// <summary>The link under a point, if the point is over a character of one.</summary>
    private string? LinkAtPoint(Point point)
    {
        foreach (var placed in _lines)
        {
            if (point.Y < placed.Y || point.Y >= placed.Y + placed.Height) continue;
            if (point.X < placed.X || point.X > placed.X + placed.Line.WidthIncludingTrailingWhitespace) continue;
            var hit = placed.Line.GetCharacterHitFromDistance(point.X - placed.X);
            var inner = hit.FirstCharacterIndex;
            if (inner < placed.InnerStart || inner >= placed.InnerStart + placed.InnerLength) continue;
            return Hyperlinks.DestinationOfCharacter(_document, _paras[placed.Para].Start + inner);
        }
        foreach (var block in _noteBlocks)
            foreach (var (bounds, address) in NoteLinkBoxes(block))
                if (bounds.Contains(point)) return address;
        return null;
    }

    /// <summary>Ctrl+click on a link: says so and returns true.</summary>
    private bool ClickLink(Point point, KeyModifiers modifiers)
    {
        if (!modifiers.HasFlag(KeyModifiers.Control) || LinkAtPoint(point) is not { } address) return false;
        LinkActivated?.Invoke(address);
        return true;
    }

    /// <summary>Notes the link under the pointer, if it changed: the hand to show it can be followed, and the window told.</summary>
    private void HoverLink(Point point)
    {
        var address = _lines.Count == 0 ? null : LinkAtPoint(point);
        if (address == _hoveredLink) return;
        _hoveredLink = address;
        Cursor = address == null ? null : new Cursor(StandardCursorType.Hand);
        LinkHovered?.Invoke(address);
    }

    /// <summary>
    /// Every link as laid out, a box a line it is on: its page, the box on
    /// that page, and the address — for a PDF's link areas. None in draft view.
    /// </summary>
    public IReadOnlyList<(int Page, Rect Bounds, string Address)> LinkAreas()
    {
        var areas = new List<(int, Rect, string)>();
        foreach (var placed in _lines)
        {
            if (placed.Page < 0 || placed.Page >= _pages.Count) continue;
            var paragraph = _document.Paragraphs[placed.Para];
            var paper = _pages[placed.Page].Paper;
            var pos = 0;
            foreach (var run in paragraph.Runs)
            {
                var (from, to) = (Math.Max(pos, placed.InnerStart), Math.Min(pos + run.Length, placed.InnerStart + placed.InnerLength));
                pos += run.Length;
                if ((run.CrossRef?.Address ?? run.Format.Link) is not { } address || from >= to) continue;

                var left = XOnLine(placed, from);
                var right = XOnLine(placed, to);
                var box = new Rect(Math.Min(left, right) - paper.X, placed.Y - paper.Y, Math.Abs(right - left), placed.Height);

                // Neighbouring runs of one link on one line are one box.
                if (areas.Count > 0 && areas[^1] is var (page, last, lastAddress) && page == placed.Page && lastAddress == address &&
                    Math.Abs(last.Y - box.Y) < 0.01 && Math.Abs(last.Right - box.X) < 0.5)
                    areas[^1] = (page, last.Union(box), address);
                else
                    areas.Add((placed.Page, box, address));
            }
        }

        // And the notes' links, where the notes are set.
        foreach (var block in _noteBlocks)
        {
            if (block.Page < 0 || block.Page >= _pages.Count) continue;
            var paper = _pages[block.Page].Paper;
            foreach (var (bounds, address) in NoteLinkBoxes(block))
                areas.Add((block.Page, bounds.Translate(new Vector(-paper.X, -paper.Y)), address));
        }
        return areas;
    }

    /// <summary>A note's links as boxes where the note is set, a box a line.</summary>
    private static IEnumerable<(Rect Bounds, string Address)> NoteLinkBoxes(NoteBlock block)
    {
        var top = block.Bounds.Y;
        for (var k = 0; k < block.Layouts.Count; k++)
        {
            var layout = block.Layouts[k];
            foreach (var link in block.Links.Where(l => l.Layout == k))
                foreach (var box in layout.HitTestTextRange(link.Start, link.Length))
                    yield return (box.Translate(new Vector(block.Bounds.X, top)), link.Address);
            top += layout.Height;
        }
    }
}
