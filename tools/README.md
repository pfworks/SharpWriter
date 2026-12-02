# Verification harnesses

Four standalone programs that check things the unit tests cannot reach. The
xunit suite covers the UI-free logic; these cover the parts that only exist once
something has actually been laid out, rendered or exported.

They are **not** in `SharpWriter.sln` — they are run directly, and none of them
is needed to build or ship the app.

Everything here runs headlessly. That is deliberate: an earlier session drove
the real window with input automation, which brought SharpWriter to the
foreground and swallowed keystrokes meant for another program. Nothing in this
folder opens a window.

## layout-harness — the editor's geometry and rendering

```powershell
dotnet run --project tools/layout-harness            # compare, then check
dotnet run --project tools/layout-harness -- rebase  # accept current behaviour
dotnet run --project tools/layout-harness -c Release -- bench   # long-document timings
dotnet run --project tools/layout-harness -c Release -- bench one-thread   # without lines formatted ahead (34)
```

Two halves:

**A regression report, compared against `baseline.txt`.** It lays out a document
that exercises every layout feature at once — wrapping, all four alignments,
space before/after, indents, 1.5 line spacing, nested bullets and numbers, a
table, an inline picture, mixed runs, and enough text for two pages — then
records, in draft view, page view and print:

- total width and height, page count, lines per paragraph
- the caret rectangle at sampled offsets
- **every** offset's caret → point → offset round trip
- Down-then-Up for sampled offsets, which must come back to the same line
- visual line bounds
- pixel measurements of text, the coloured run, the picture, three selections
  and the spelling squiggles

Any difference is printed as `was:` / `now:`. Most changes to `DocumentEditor`
should produce **no** diff; one that does is either a bug or a decision.

`rebase` overwrites the baseline. Only do that once a difference has been
understood and is wanted — and say so in the commit message.

The baseline was rebased after Phase 4.6 (image text wrap), which changed
justification deliberately, and in Phase 27 for Phase 25's fix to lines holding an
inline picture (each 4.8 px taller, for the text's descenders, and all below moved down),
and in Phase 35 for #Writer's own inter-word justification (Avalonia's gave a line's
whole stretch to its first run): only the selection's pixel counts moved, by 0.1%. Rebased again in Phase 36 for widow and orphan control: the sample's first page break leaves a line fewer on page 1, so its last paragraph splits two and two onto a third page.

**460 assertions** (as of Phase 36), which fail the process with a non-zero exit code:

- justified lines fill the column, except the last, and never overrun it
- a floated picture's geometry on both sides, with nothing overlapping it
- text flows beside a float in *later* paragraphs too, then widens again below
- by sampling rendered pixels: no text is drawn inside a picture's rectangle
- a floated picture is still one character — selectable, deletable, undoable,
  and not counted as a word
- merged table cells: the boxes tile the table, the last spanned row grows to
  hold a tall cell, text wraps to the merged width, and — by sampling pixels —
  no grid line is painted through a merged cell
- Tab and Up/Down skip covered positions; merge, split and undo through the
  editor; deleting a tall cell's row takes every row it spans
- across 40 page positions, no cell is ever cut by a page break
- text mode: line length, pages, tables on the grid, emphasis as attributes
- sections: each page its own section's size; a next-page break starts a sheet
  and a continuous one carries on down the same page, but not onto a page of
  another size; each page shows its section's header, links followed, and a
  section's first page can leave it off; draft view's labelled break rule; text
  mode's line length per section; a break inserted and undone; print sizes per
  page
- columns: text down each column in turn and inside it, a full second column
  before the next page, three columns, balancing before a continuous break, draft
  view at full width, text-mode columns on whole cells, a float narrowing only its
  own column, a table at the column's width, a table too long for its column running
  on at the next column's left (35), footnotes at the foot of their own column with no
  text over them (35), and a Word table's rows with no room above and below the text (35)
- rows taller than a page: a tall row, and rows a tall merged cell ties together,
  run on across pages with every character placed once, in order, a box on each
  page, the caret reaching the later pages, and the text after following; a row
  that fits is still kept whole; the same on the text screen
- header rows (one or several): repeated at the top of each later page and column, drawn only (the
  header's text placed once, the caret never on a copy), rows below it; not repeated
  without a header row or when a merged cell ties it to row 1; above each piece of a
  row taller than a page
- page numbers: counting on through sections, a section restarting at 1, at 10 and
  at 0, a continuous section restarting on its own first page, set through the editor
  and set back; {pages} the whole count; roman and lettered numbering
- widow and orphan control (36): a paragraph slid down a page a line at a time is split
  with two lines at least on each side (and found with a lone line when the control is
  off), every line placed; three lines never split; a heading kept with all of a
  three-line paragraph; the same in two columns
- lettering (39), by the ink between the caret's places: superscript smaller and raised,
  subscript lowered, raised in print too; a small capital between a capital and a
  lower-case letter on the baseline, all caps the capital itself; an underline in its own
  colour, double, thick, wavy, and none under the spaces for words only; Change Case in
  one undo, on the caret's word; and `shots/lettering.png` to look at
- tab stops and first-line indents (40), by the caret against the ruler's margin: left,
  centre, right and decimal stops; the half-inch defaults, gone before a stop of the
  paragraph's own and back after its last; text already past a stop; first-line, hanging
  (a stop of its own) and list indents; a tab on a wrapped line; page view; a dot leader in
  print (`shots/tab-leader-print.png`); a tab ending on a text-screen cell; undo
- line spacing rules and borders (41): exactly and at least, above and below the text's own
  line, against a multiple, by the lines' heights; a box's sides alone and together, double,
  dotted and dashed, by the ink along each side; `shots/spacing-borders.png`
- page and column breaks: where each sends the text, a blank first page from a break
  before everything (27) and none from one at the top of a later page, inserted and removed (Backspace, Delete) through the editor with undo, none in a
  table, draft view's marks; the line between columns placed, only beside text, and
  checked in pixels on screen and in print
- tight and through wrapping, with pictures of real transparency drawn for the purpose:
  lines come in to the outline but never onto it, run across transparent bands, and a
  picture with no transparency wraps square; floating pictures in table cells, drawn in
  their cell, wrapping only its text, growing it to fit
- line breaks within a paragraph: one paragraph, the caret never after the break,
  justified text not stretched before one, in draft, page view and the text screen
- undo for section properties: a page-number restart, a header and whole-document
  page setup undone (and redone) through the editor, in turn with typing
- unequal columns: each column's own edge and width, the line in the real gap, the text
  screen in proportion, tables sized to the narrower, no balancing
- kept lines (9.6): after each of ten edits and changes, in every view, the layout is
  exactly a fresh editor's, text colours included
- nested tables: inner cells inside the outer cell in every view, text in its own cell,
  the cell growing to hold them, Tab within the inner table, three deep, in a tall row
- equations (10.1): as wide as they typeset, a fraction making its line taller, the caret
  stepping over one in one move, ink where it sits on screen and in print, a display
  equation splitting its paragraph into a centred one with one undo, replacing in place,
  broken LaTeX shown as its source, and the text screen's dollar label
- notes (11.1–11.2): references, numbering, footnotes at the foot of their page and
  endnotes at the end, in every view and in print
- regular expressions (12.1, `Checks.Search.cs`): Replace All with groups keeping each
  match's formatting, `^` per paragraph, one undo, `\n` splitting and joining paragraphs,
  Find Next walking whole matches
- tracked changes (16.2, `Checks.Revisions.cs`):
  - editing while tracking: typing over a selection, Backspace, Delete, Enter, Replace All;
  - Next, Previous, Accept, Reject and Accept All, with undo;
  - the Final and Original views, measured against plain copies of the text, on the page
    and on the text screen;
  - each author's colour and the margin bar, in pixels
- comments (16.3): on the word at the caret or a selection, replies, edits, resolving,
  deleting, each undone; the shading in pixels, and resolving one taking only its own away
- the small gaps (27, `Checks.SmallGaps.cs`): a blank first page; odd- and even-page
  section starts, blank pages with no footer numbered as the section before's, and none
  where a restart makes the number right; a tall row below an opening in two columns,
  every piece within its page; a picture in a cut row at fifteen positions, never across
  the cut; a table beside a picture, narrowed, its cells' text within, in page and draft
  views, and below a picture that leaves too little room
- keep with next and keep lines together (33, `Checks.Keep.cs`): each case first found by
  adding filler lines until, with the settings off, the page breaks badly — a heading at a
  page's foot, a heading and subheading, a paragraph split, a heading before a table, a
  heading at a column's foot — then mended with them on; more than a page kept is placed
  as it comes
- lines formatted ahead (34, `Checks.Prefetch.cs`): a long mixed document laid out with and
  without, every line the same in page and draft views

It also writes `shots/wrap-*.png`, `shots/merged-*.png` and
`shots/sections-*.png`, `shots/columns-*.png`, `shots/tall-band.png`, `shots/header-rows.png`, `shots/column-line.png`, `shots/tight-wrap.png`, `shots/cell-float.png` and `shots/line-breaks.png`, `shots/nested-tables.png`, `shots/equations.png`, so they can be looked at and not only
measured.

### Why a harness rather than more unit tests

It was built *before* merging layout and arrangement in Phase 4.6, to make a
risky refactor safe. It paid for itself immediately: it caught a justification
bug that pre-dated the work, proved two navigation behaviours had improved
rather than regressed, and showed that the one thing which did change was the
thing that was meant to.

## export-harness — PDF, DOCX and RTF

```powershell
dotnet run --project tools/export-harness
```

It builds against the app and starts Avalonia headless first: a PDF is the editor's own
pages, so exporting one needs the editor (Phase 25).

Exports a document with a picture inline, floated left and floated right, then
checks the DOCX against `OpenXmlValidator` — Open XML fixes the order of
children, and getting it wrong is what Word reports as corrupt. Also asserts
that an inline picture is `wp:inline`, a floated one is `wp:anchor` with
`wp:wrapSquare` and the correct side, that the PDF has a real header, and that
the RTF's braces balance. Tight and through floats are exported with a wrap polygon
following a transparent picture's outline (`wp:wrapTight`/`wp:wrapThrough`, RTF
`\shpwr4`/`\shpwr5`), validated and read back; so is a float inside a table cell. A PDF with an inline picture
mid-sentence, a float with the paragraphs after it, and pictures in a table cell is
written and the pictures its pages draw counted (`pictures.pdf`, for looking at; the one
picture is stored once and drawn four times).

Then exports a table with a header merged across it and a cell merged down three
rows, and checks each format's own encoding of the merge: in DOCX, `gridSpan`,
a `vMerge` restart followed by continuations, and every row covering the whole
grid; in RTF, one wider cell for the header, `\clvmgf` then `\clvmrg`, and every
row ending at the same right edge.

These are structural checks. The merged DOCX and RTF were also opened in Word
itself, invisibly through COM, when merges were built — Word reported the same
eight cells for both. That is a one-off check, not part of the harness, because
it needs Word installed. The same was done on 2026-10-13 for every file Phases 8
and 9 write. It covered sections, numbering, columns, breaks, header rows, tight
and through floats, and nested tables. Word's reading of the nested RTF led to the
harness's "as Word writes them" check, because the structural checks alone had passed
RTF that Word misread.

Then the import round trip — 40 checks for RTF, 42 for DOCX: a document using everything the format can carry
— every character format, alignment, spacing and indents, bullets and numbers
at several levels, Unicode, braces and tabs, a picture, a header with page
fields, and for DOCX a floated picture — is exported and read back with the matching importer, and compared paragraph by
paragraph and run by run; then the merged table, which must come back with the
same cells, spans, text, header row, shading and borders.

Equations get their own section (`Equations.cs`): a sentence with an inline equation and a
display one, through PDF, DOCX and RTF, with Word equations both ways: 36 kinds of equation valid
as OMML and identical through OMML -> LaTeX -> OMML, the PDF all vector, the RTF read back as
equations; and 40 everyday amsmath commands CSharpMath lacks, all typesetting once translated.

Then LaTeX (`Latex.cs`): four documents written as .tex, checked for balance, compiled with
Tectonic when `SHARPWRITER_TECTONIC` names a tectonic.exe (skipped, and said so, when not), and
read back with the LaTeX importer and compared with the documents they came from — text,
styles, lists, equations, tables and cells, pictures, formatting, alignment and sections.

Then notes (`Notes.cs`): two sections with four footnotes (one of two formatted paragraphs,
one in a table cell) and two endnotes, through DOCX (validated, with its notes parts and
references checked), RTF and LaTeX (compiled when Tectonic is there), each read back and
compared note by note — kind, text, bold and italic, and where it stood; and as PDF,
written for a look.

Then the table of contents (`Contents.cs`): a title, a table of contents two levels deep
and headings at three levels, one with a word that is not bold. DOCX is validated, with
its styles part, the heading `pStyle`s, Word's content control and TOC field, the links,
bookmarks and page numbers checked. RTF has its style sheet and field checked. LaTeX is
compiled when Tectonic is there. Each is read back and compared paragraph by paragraph:
style, text, boldness, and the table of contents' title and depth. A bare TOC field (no
content control) is read back too. The PDF is checked for a link per entry. An empty
table of contents is written to DOCX and PDF.

Then adventures (`Adventure.cs`): a new 5e adventure with more read-aloud text, a sidebar
and a DM note. DOCX is validated, with its adventure variable and the borders and shading
on paragraphs and styles checked. RTF has its `\docvar`, borders and shading checked.
LaTeX is checked for one tcolorbox per run of boxed paragraphs, and compiled when Tectonic
is there. Each is read back and compared paragraph by paragraph: style, text and box,
and that it is an adventure for the same system. An ordinary document must stay ordinary.

Then stat blocks (`StatBlocks.cs`): a goblin and a legendary dragon with every field
filled, including saves and characters the formats must escape. DOCX is validated, with
a content control and a variable for each, and the numbers Word shows checked. RTF is
checked for its markers. LaTeX is compiled when Tectonic is there. Each is read back and
compared stat block by stat block, as whole JSON.

Then tracked changes and comments (`Review.cs`):
- **The sample:** changes by two authors, one named with an "ë", an apostrophe and braces; a deleted and an inserted paragraph mark; an insertion in a table cell; overlapping comments and one that crosses a paragraph; a reply and a resolved comment.
- **DOCX:** validated, with `w:ins`, `w:del` and `w:delText`, the marks' changes, comment ranges and references, `comments.xml`, `commentsExtended.xml` and `w:trackRevisions` checked.
- **RTF:** its `\revtbl`, `\revised`, `\deleted`, `\atrfstart` and `\annotation` checked, and its groups (not its escaped braces) balanced. Since the Word check (2026-10-22): each reply has its own range and `\atnparent`, no `\revised0` or `\deleted0` is written (Word reads them as on), and names are `\'xx`-escaped. Without the first, Word would not open the file.
- **Read back:** DOCX, RTF and `.swdoc` are each read back and compared character by character: every change with its author and time, every comment id on the text, every comment with its words, reply and state.
- **LaTeX and PDF** get the final text. LaTeX is compiled when Tectonic is there.

Then document properties (`Properties.cs`, Phase 20): a title, author and keywords with
characters to escape, through DOCX (validated; core properties), RTF (`{\info}`), PDF (its
info dictionary, looked for in compressed streams too and as UTF-16) and LaTeX (hyperref,
compiled), each read back; and a document without any writing none.

Then Markdown (`Markdown.cs`, Phase 23): the repository's own README, FEATURES, HANDOFF
and the manual's source, each read, written, read again to the same text and written again
the same; and a document with everything Markdown can say, written beside its picture and
read back.

Then mail merge fields (`MergeFields.cs`, Phase 22): a list's fields as Word's MERGEFIELDs
in DOCX (validated) and RTF, a word in guillemets left as text, each read back; and a
DOCX made as Word leaves one after previewing a recipient, read as «fields».

Then the PDF itself (`PdfExport.cs`, Phase 25), from the table of contents sample: two
pages; a named destination at every heading, the last chapter's on page 2; a link from
each entry and only those, each to a destination that is there; a nested bookmark a
heading, counted, titles escaped, shown on opening; every font a subset (`ABCDEF+`) with
the tables a PDF needs and a ToUnicode map, none over 150 KB, and cut only once; the
file under 120 KB; the metadata.

Then hyperlinks (`Hyperlinks.cs`, Phase 26): five links — one with a bold word and an
address with `&`, a mail link, one in a table cell, one in a footnote, one with `_ ~ % #`
— through DOCX (validated; a `w:hyperlink` each to an external relationship, the note's
in the footnotes part, Word's Hyperlink style defined and used), a DOCX made as Word
writes fields (complex and simple HYPERLINK, and a bookmark-only link read as text), RTF,
Markdown, LaTeX (compiled when Tectonic is there, each address looked for inside the
PDF's packed objects), .swdoc and PDF (a link area each, the guide's two runs one area);
each read back with every link as it was. Then links to places in the document (29): a
link on to a heading and one back, through DOCX (validated: each `w:hyperlink` to a bookmark
on its heading), RTF (`HYPERLINK \l`, `\bkmkstart`), Markdown (`#slug`), LaTeX (`\hyperlink`,
`\hypertarget`, compiled), PDF (the heading's destination) and .swdoc, each read back.

Then cross-references (`CrossRefs.cs`, Phase 30): a heading's words, its page and the way
to it, and one back up, the heading on page 2. Laid out first, so the page is the editor's;
then DOCX (validated: each `REF`/`PAGEREF`/`REF \p` field, its result and its bookmark on the
heading), RTF, Markdown (links to the anchors), LaTeX (`\pageref` to a `\label`, compiled
when Tectonic is there to two pages with no reference undefined), PDF (each a link to the
heading), plain text and .swdoc, each read back.

Then rich copy and paste (`RichClipboard.cs`, Phase 31): a document with every kind of
lettering, a heading, a link, a list, a table, a footnote and a picture, as a copy's RTF
(ASCII, no mark after the last paragraph) read back as a paste from another program, run
for run; a whole paragraph's copy with its mark; the HTML and its CF_HTML. Writes
`clipboard.rtf` and `clipboard.html`, the bytes a copy offers, for the Word check.

Then keep with next and keep lines together (`Keep.cs`, Phase 33): a kept heading placed
where it would fall at a page's foot, one with keep with next turned off, a body paragraph
kept together, through DOCX (validated: the style's and the paragraphs' `keepNext`/`keepLines`,
one said to be off), RTF (`\keepn`, `\keep`), the PDF's pages and .swdoc, each read back.
Writes `keep.docx` and `keep.rtf` for the Word check.

Then odd- and even-page sections and a blank first page (`SmallGaps.cs`, Phase 27): a
page break before everything, a section starting on an odd page and one on an even page,
through DOCX (validated: `w:type`, the leading `w:br`), RTF (`\sbkodd`, `\sbkeven`), LaTeX
(compiled when Tectonic is there, its pages counted inside the PDF's packed objects, the
same as the editor's PDF: 4, and 3 where a blank page is needed) and .swdoc, each read
back; and Word's `pageBreakBefore` and RTF's `\pagebb` on a first paragraph read as
nothing, as Word reads them.

Last, sections: a three-section document — different pages, a continuous and a
next-page break, a linked header, a linked footer, a first page without its
header — through RTF and through DOCX and back, section by section, with the DOCX
checked by `OpenXmlValidator`; and as PDF, with each page's size read from its
MediaBox — and a one-, two- and one-column document sharing a single PDF page, and a
table cell taller than a page running on across PDF pages.

Files are written to the project's own `bin` directory, never the repo.

## input-harness — the real window, driven by keystrokes

```powershell
dotnet run --project tools/input-harness
```

Constructs the real `MainWindow` on Avalonia's **headless platform** and sends it
real key and mouse events. There is no OS window at all — not merely an unshown
one — so nothing can take focus from the user or swallow keystrokes meant for
another program. That is what makes it safe to test keyboard behaviour end to end.

It sets `SHARPWRITER_DATA_DIR` to a throwaway directory before the window exists,
so settings, autosave snapshots and the user dictionary never touch the real
profile, and deletes it afterwards.

**143 checks**: every menu item has a unique access key; Alt+letter opens every
menu; a letter inside an open menu picks that menu's item; F10 opens and closes
the bar and works in emacs mode; the F-key legend follows the held modifier; F-keys
and clicked cells run their commands; the WordStar keymap end to end — motions,
prefixes that never type their second key, blocks that copy, move and delete as one
undo step, and markers that follow the text through edits; editing in text mode;
and the 80×25 text screen — exactly 80×25 cells, its menus by F10, Alt+letter, a
lone Alt and the mouse, letters never typed into the document, and the graphical
chrome and zoom restored on the way out; and every dialog's text-mode rendition,
asserted by its effect — a file saved and opened again through the text file
dialog, a margin that changes the line length, a colour applied — with no
graphical window opening; and palette fidelity and the CRT — CGA and phosphor
colours on screen while the document keeps its own, the glow and warp paths taken,
and a flat screen when the effects are off; and typewriter sounds — which keystrokes
make which sound (heard by a recording stand-in, so nothing plays), and the margin
bell ringing once, eight characters before the end of a line; and opening RTF —
formatted, not as control words, even when the file is called .doc — and saving
it back, asked once per document whether to keep RTF, with Cancel leaving the
file untouched and the other answer leading to Save As; the same for a .docx; and a
Word 97-2003 .doc refused with its reason rather than opened as binary noise;
sections — the Insert menu, the status bar's section count, Page Setup for one
section or all and as the default for new documents, a linked header, a
sectioned document saved and reopened, a new document on the default page; and a
window started with a file, as Windows starts one for a double-clicked document,
opening it unmodified, or saying so when it is not there; and printing — real jobs
through Microsoft Print to PDF, only ever to a file in `shots/` (every page, even pages,
two and four to a sheet, greyscale, 50%, fit), each counted in sheets and checked to be
vectors (fonts in the PDF, no pictures; Phase 24); the Report template; "as an image"
giving pictures; a document with a landscape section falling back to pictures; with the
text-screen Print dialog's options checked and cancelled; and dark mode by its pixels —
Modern Dark's dark page with navy turned light blue and a highlight kept, the white
page under dark chrome, and Match Windows saved as the choice; and each experimental
theme's few colours — its page, a document red as the machine shows it, and a highlight
never the page's colour — with `shots/theme-*-page.png` and `theme-*-text.png` to look at;
and Find with regular expressions in both dialogs (12.1); and several documents in tabs
(12.2) — Ctrl+N, Ctrl+Tab, Ctrl+W, the Window menu on both screens, opening into new or
untouched tabs, a file already open brought forward, the unsaved prompt, edits, undo and
Replace All touching only the front document, and "Doc 2/2" on the text screen; and
Move to New Window (12.3) — the document, its unsaved changes and undo carried into a
second window, each Window menu listing the other's, and closing that window asking
first — with `shots/tabs*.png`.

Tracked changes and comments (16) have checks of their own:
- Ctrl+Shift+E and `TRK`, typing over a word and backspacing a phrase;
- Review ▸ Show ▸ Final, Next, Accept, Reject All, undo and Accept All;
- Ctrl+Alt+M with the words typed into the pane's box and posted with Ctrl+Enter;
- a reply through the card's own buttons, a click on a card, Resolve and Ctrl+Z;
- the text screen's Comments box and New Comment;
- Tools ▸ User Name in both its forms.

They write `shots/track-changes*.png`, `shots/comment*.png` and `shots/dialog-user-name.png`.

The format painter (17) is driven with real clicks: the brush clicked, then a drag over a
word, then one Ctrl+Z; the brush double-clicked, two words clicked, then Esc;
Ctrl+Shift+C / V over a tracked insertion with a comment; the text screen's menu and
`FMT`. Points are taken from the caret drawn at each offset, after any painting that
moves the text. Writes `shots/format-painter*.png`.

Markdown (23): the project's README opened through File ▸ Open and looked at in page view
(`shots/markdown-readme.png`); Save to `.md` with the keep-format prompt, and the file
read back; the Export menu item.

Mail merge (22): the dialog with no list; a list attached directly (a file picker cannot
be driven headless) and its columns as fields; Insert at the caret; the preview and Next;
Merge to New Document; PDF names by a field; the text-screen box; Detach. Writes
`shots/dialog-mail-merge.png` and `shots/mail-merge-text.png`.

Templates (21): the gallery with its preview; Letter created, its placeholder selected and
typed over; Save as Template into the sandbox's `templates` folder; the gallery listing it
under Yours; Delete asking, then deleting; a `.swdot` opened as an untitled document; the
text-screen gallery. Writes `shots/dialog-templates.png` and `shots/templates-text.png`.

Document properties (20): File ▸ Properties empty and "not saved yet", OK setting them
and marking the document changed, a save stamping the dates and author, the file keeping
them, the text-screen box. Writes `shots/dialog-properties.png` and `shots/properties-text.png`.

AutoCorrect (19) types key by key (one `KeyTextInput` a character: a string at once is
taken as pasted, which AutoCorrect leaves alone): a slip corrected and capitalised, then
Ctrl+Z; quotes, dashes, symbols and a fraction; `1. ` making a list and its undo; Tools ▸
AutoCorrect off and on; the options dialog (quotes off, an entry added and used); the
settings saved and read back from disk; the text-screen box. It puts the starting options
back at the end. Writes `shots/dialog-autocorrect.png` and `shots/autocorrect-text.png`.
The other sections run with AutoCorrect on, as a user's window starts.

Hyperlinks (26), last: Ctrl+K on a selected word, the address made whole; typing after
the link; pointing at it (the hand, the status bar), a plain click and a Ctrl+click,
which goes to `MainWindow.OpenAddress` — replaced for the run, so no browser starts; the
right-click menu; editing text and address, and Ctrl+Z; Remove Link; a link to a file
not followed; a typed address made a link by AutoCorrect, and its undo; the text-screen
box. Writes `shots/dialog-hyperlink.png`, `shots/hyperlink-page.png` and
`shots/hyperlink-text.png`.

Links to places (29): the Hyperlink dialog's headings, one chosen, the status, pointing, and
Ctrl+click going to the heading. Writes `shots/dialog-hyperlink-place.png`.

Cross-references (30): Insert ▸ Cross-reference, the headings offered, the page chosen and
previewed, inserted with the status; the page shown, and copied; the page following when
lines push the heading on; pointing, Ctrl+click to the heading, undo; the text-screen box.
Writes `shots/dialog-cross-reference.png`, `shots/cross-reference-page.png` and
`shots/cross-reference-text.png`.

Rich copy and paste (31): Ctrl+C offering text, RTF and HTML (the bold word in each);
#Writer's own copy pasted back bold; another program's RTF pasted into the line in its own
font, size, colour and italic, and Ctrl+Z; Paste Text Only pasting the text only; the menu.

Paste Special (50): Ctrl+Alt+V's dialog listing #Writer's own copy, another program's RTF, a PNG and a
Windows bitmap (CF_DIB, 'Unknown_Format_8' to Avalonia) under Word's names; each pasted as chosen; Ctrl+V
pasting a picture when that is all there is; undo; nothing to paste.

Split window (51): Ctrl+Alt+S making a second pane on the same document and undo stack; working in the lower
pane (`DocumentTab.FocusPane`); typing shown in both, the other caret tracked; undo across panes; a view each;
layout followed; marks in both; a new document in both; removing it keeping the pane worked in; text mode.

Date fields (52): Insert > Date and Time's list of Word's formats (the clock held at 2:23:14 PM, 15 November 2026), as text and undo,
as a field and updated a day later, the dialog remembering, the created date, Alt+Shift+D and Alt+Shift+T, the caret after a field
at a line's end. Export harness DateFieldExport.cs: Word's fields with MERGEFORMAT in DOCX and RTF, read back; its files go to Word.

Watermarks and page borders (53): Insert > Watermark and File > Page Borders through their dialogs (Word's defaults, Box
and Custom), drawn on the page and where (`PageBackgroundsForTesting`, by reflection), undo, taking a watermark off, a
picture watermark, draft view. Export harness PageBackgroundExport.cs: words and a picture, DOCX and RTF both ways; its
files go to Word.

Line numbers (54): Format > Paragraph > Line Numbers' dialog with Word's defaults, the numbers shown
(`LineNumbersForTesting`, by reflection), Suppress Line Numbers, a quarter inch from the text, count by, undo, draft view,
off. Export harness LineNumbersExport.cs: Word's w:lnNumType and \linemod both ways; its files go to Word.

Hyphenation (55): Tools > Hyphenation's dialog with Word's defaults, words broken (`HyphenatedForTesting`, by
reflection), Don't hyphenate and undo, Ctrl+- and Ctrl+Shift+-, zoom out on the keypad. Layout harness
Checks.Hyphenation.cs: breaks by the patterns, the zone, capitals, the limit, optional hyphens (shots hyphenation.png,
optional-hyphens.png). Export harness HyphenationExport.cs: Word's settings and both hyphens; its files go to Word.

OpenDocument (56): the Export menu item, an .odt opened through the window and saved back as one. Export harness
OdtExport.cs: a document with a little of everything written and read back exactly (`Describe` compares them line by
line); its opendocument.odt goes to Word, and Word's own .odt of it is the tests' Fixtures/word-saved.odt.

Web pages (57): the Export menu item, a page saved as .html opened again whole, another program's page as text. Export
harness HtmlExport.cs: OdtExport's document of everything (with contents and a link to a heading) as a page, its tags
checked closed in order (`Unbalanced`); web-page.html goes to Word and to headless Edge.

Citations (58): the menu, Insert Citation with New (Create Source's fields found by their labels), the preview, Style and
its tick, Bibliography, a .docx saved and opened again (shots dialog-source.png, dialog-sources.png, citations-page.png).
Layout harness Checks.Citations.cs: citations and entries as Word words them, the hang, IEEE's numbers, changes followed,
sixty entries over pages, editing and undo (shot citations.png). Export harness CitationsExport.cs: Word's customXml
part, fields and content controls, the Bibliography style, each style through DOCX; it writes citations-<Style>.docx with
citations-<Style>.expected.txt, what #Writer shows, for the Word check to hold Word's updated fields against.

The thesaurus (59): Tools > Thesaurus and Shift+F7 with the word at the caret; meanings, antonyms last, Look Up,
Previous, Replace and undo; a word it lacks; the text screen's text dialog (shots dialog-thesaurus.png,
screen-thesaurus.png). Keyboard modes now cycle with Ctrl+F7. Layout harness Checks.Thesaurus.cs: the word looked
up, replaced in its lettering and capitals, one undo, the right-click Synonyms menu (`ContextItemsForTesting`).

Envelopes and labels (60): Tools > Envelopes and Labels: an envelope added (its section, page 0, one undo), Change
Document, a place that is no distance refused, Print through the Print dialog (`MainWindow.PrintDocument`, replaced
so nothing reaches a printer), the selection as the delivery address and the return address remembered; labels as a
new document, a product's details, a custom label, a single label past the sheet refused; the text screen's text
dialog (shots dialog-envelopes.png, envelope-added.png, dialog-labels.png, labels-document.png, screen-envelopes.png).
Layout harness Checks.Envelopes.cs: the envelope's page, its addresses where Word's frame puts them (`FramesOnPage`),
a place of one's own, draft view, and a sheet of 5160 labels: its exact rows and columns and its text's place.
Export harness EnvelopesExport.cs: valid DOCX with Word's framePr and trHeight, read back through DOCX, RTF and ODT,
HTML row heights, the PDF's pages. The Word check renders Word's pages of envelope.docx and labels.docx beside
Word's own envelope and labels (`tools/corpus-harness/word-pages.ps1`): text in the same places.

Convert and AutoFit (61.1): Table > Convert > Text to Table (the dialog's guess, Paragraphs instead, OK) and Table to
Text, Ctrl+Z; Table > AutoFit; the text screen (shots dialog-text-to-table.png, table-converted.png,
dialog-table-to-text.png, screen-text-to-table.png). Layout harness Checks.TableFit.cs: the conversions and undo, fixed
widths, fitted to the contents and refitted as text is typed, the share-out when the text is too wide, the window
following the margins (`LaidOutWidths`). Export harness TableFitExport.cs writes tables-fit.docx/.rtf/.odt, a table of
each fit, and checks Word's tblLayout/tblW/tcW; the Word check reads each table's AllowAutoFit and widths back from Word.

Table styles (61.2): Table > Table Styles, the gallery, the preview, OK, Ctrl+Z, Clear, the text screen (shots
dialog-table-styles.png, table-styled.png, screen-table-styles.png). Layout harness Checks.TableStyles.cs: each cell's
look (`CellLooksForTesting`), the style's lettering shown in `_laid` but not in the runs. Export harness
TableStylesExport.cs writes table-styles.docx/.rtf/.odt/.pdf.

Table formulas (61.3): Table > Formula (Word's guess, what it will show, Paste function, OK), a number changed and
Update Formulas, Ctrl+Z (shots dialog-formula.png, table-formula.png). Export harness TableFormulaExport.cs writes
table-formulas.docx/.rtf/.odt with each formula's result as Word gives it; the Word check updates every field in Word
(`Fields.Update`) and compares Word's results with #Writer's.

Word's Find (62): the input harness drives the Find and Replace window — wildcards and Word's greying, a Replace All
with \2-\1, Special into the box last typed in, ^p, Match suffix, ^$, ^m said (shot find-wildcards.png); Format...,
bold words and bold alone, formatting only, words in red, No Formatting (shots dialog-find-format.png,
find-formatting.png); footnotes counted, Find Next into one, Replace All through it, one undo. The text screen's Find
check picks its Regex box by place (the fourth check box). `WordSearchTests` hold every rule to hidden Word's
`Find.Execute` on the same text.

## tablestyles — the table style gallery's data

```
dotnet run --project tools/tablestyles -- <table-styles.xml> SharpWriter/Assets/table-styles.json
```

Reads Word's table style definitions from the flat XML of a document in which hidden Word applied each of its table
styles (`$doc.WordOpenXML` after setting `Table.Style` to each of `$doc.Styles` of type 3), keeps the 105 Word's
gallery offers, in its order, and writes them as `Model/TableStyles.cs` reads them: rules, fills and emphasis, colours
as Word resolved them for the Office theme. The probe script lived in the session scratchpad (`tstyles.ps1`); it
takes a minute in hidden Word.
Avalonia's headless clipboard runs its tasks on the thread pool and answers `GetDataAsync`
with the whole data object, so the section pumps while it waits and asks that object.

Dice (32): Tools ▸ Dice Roller with loaded dice (`Dice.Throw`, put back after): a typed
roll, the die buttons, d7 with a count and a minus, advantage and its natural 20, up the
chain, the history, Insert; Ctrl+click on "2d6" in the text and the status bar; the
right-click menu's Roll 2d6; the text-screen box, Roll staying open. Writes
`shots/dialog-dice.png` and `shots/dice-text.png`.

Keep with next and keep lines together (33): Format ▸ Line and Page Breaks, both ticked on
a heading from its style, neither on body text, each turned on with the status bar, and
Ctrl+Z.

Odd- and even-page section breaks (27): Insert ▸ Section Break's four kinds; Odd Page
inserted, the status bar, the section on page 3 in page view, and Ctrl+Z. Writes
`shots/section-odd-page.png`.

Symbols (18): Insert ▸ Symbol's 20 named items, one clicked and moved first; Alt+X both
ways and undone; More Symbols opening at the last used, "em dash" typed and found, Enter
inserting with the dialog left open; a Wingdings character inserted in Wingdings and not
kept among the recent; Esc; and the text screen's code page 437 box, by arrows and by a
typed code. Writes `shots/dialog-symbol*.png` and `shots/symbol-text.png`. (Esc closes the
dialog on the key's press, so only the press is sent: a release would go to a closed window.)

`editor` in the harness is always the front document's: `Pump()` refreshes it, since
opening a file can bring a new tab forward.

Writes `shots/fkeys-*.png`, `shots/help-*.png`, `shots/screen-*.png`,
`shots/dialog-*.png` and `shots/crt-*.png`, and every synthesised sound to
`sounds/*.wav` — plus `sounds/typing.wav`, a line typed with its bell and return —
for listening to. It also reports whether waveOut opens on the machine, without
playing anything.

*A limit worth knowing:* headless popups are overlays inside the window, whereas
on Windows a menu's dropdown is a separate OS window. Behaviour inside an open
dropdown is checked here, but only as the headless platform routes it.

## chrome-harness — the real windows

```powershell
dotnet run --project tools/chrome-harness
```

References the app proper and renders real windows and dialogs to PNG by
constructing them without ever showing them. Used to check that new chrome picks
up the app's own styles rather than Fluent's defaults, and to see a dialog's
layout. Extend it when you change the chrome; it currently renders the Picture
Size dialog, Split Cells both accepting and refusing a request — the latter
is how the missing disabled style for a dialog's default button was found — and
Print, as it opens and with four pages to a sheet, and the equation dialog with its preview and with broken LaTeX. Pump the dispatcher
(`Dispatcher.UIThread.RunJobs()`) after setting a text box, or its TextChanged
will not have arrived.

## manual — the user manual

```powershell
dotnet run --project tools/manual              # screenshots, then the PDF
dotnet run --project tools/manual -- --reuse   # the PDF only, with the last screenshots
dotnet run --project tools/manual -- --look     # and the first three pages as PNGs, beside the shots
```

Builds `docs/SharpWriter-User-Manual.pdf` from `docs/manual/manual.md`. Not a check
but a build, kept here because it drives the real window the same way:

- **Screenshots** (`Shots.cs`) are of the real `MainWindow` on the headless platform,
  with settings in a throwaway directory. The sample documents are built from the model
  with a Georgia style sheet, so they don't depend on the user's fonts. The print
  dialog shows Microsoft Print to PDF, never a real printer's name.
- **The cover** (`Cover.cs`, 2026-11-07) is drawn with Skia as the front of a 90s software
  box: chrome lettering, Memphis confetti, a starburst with the version, the real window
  (`window-page`) in a bevelled frame, and a black band of features. It is the size of the
  page, on a cover section with no margins.
- **The text** is a small Markdown dialect (`Markdown.cs`): chapters, sections, lists,
  tables, `![Caption](shot:name 60%)`, `> Tip:` boxes, `[[Ctrl+S]]` keycaps and
  `@ref(id)` cross-references with page numbers.
- **Tables made from the app** (`ManualDocument.cs`): `@functionkeys` from `FunctionKeyMap`,
  `@wordstar` and `@emacs` from the keymaps' own reference tables, `@menus` from
  `MainWindow.axaml`, and `@structures` and `@symbols` from the equation dialog's palette,
  as #Writer equations. Change the app and these follow.
- **The PDF is #Writer's own** (`ManualDocument.cs`, since 2026-10-31; QuestPDF is gone
  from the repository's code): the manual is built as a #Writer document and exported by
  `PdfExporter`, as File ▸ Export as PDF does. A cover, a live table of contents (its page
  numbers the layout's, each line a link), a section a chapter (the running header names
  it, the footer numbers the page), numbered headings, and lettered appendices after
  `@appendices`. An `@ref` is two cross-references, the heading's words and its page, so
  it is a link with the right page. A figure and its caption sit in a borderless table, so
  they are never parted; callouts and code are boxed paragraphs; keys are highlighted
  text. Then `KeepHeadingsWithText` lays it out and moves to a new page any section or
  topic heading too near a page's foot, again until none is (the model has no "keep with
  next"). Headless Avalonia is started once (`Headless.cs`), with or without screenshots.

It exits 1 and lists the problem if a screenshot is missing, a `@ref` has no heading,
or an `@ref` names a heading whose words another heading has (it would go to the first). Rebuild the manual when a feature changes what it
describes, and look at the pages with `pdf-to-png.ps1`.

## corpus-harness — real Word documents, beside Word

```
dotnet run --project tools/corpus-harness -c Release -- <folder> <sharpwriter.jsonl> [--pdf <dir>] [--dump]
powershell -File tools/corpus-harness/run-word-facts.ps1 -Folder <folder> -Out <word.jsonl>
powershell -File tools/corpus-harness/compare.ps1 -SharpWriter <sharpwriter.jsonl> -Word <word.jsonl> -Report <report.txt>
powershell -File tools/corpus-harness/word-pages.ps1 -Folder <folder> -Out <dir> -Files a.docx,b.docx [-Pages 3]
powershell -File tools/corpus-harness/side-by-side.ps1 -Word <a-word-1.png> -SharpWriter <a-p1.png> -Out <a-1.png>
powershell -File tools/corpus-harness/word-positions.ps1 -Folder <folder> -Files a.docx [-Most 12]
```

Reads every `.docx` in a folder as #Writer opens one and writes what it made of each, a
JSON line a file: whether it opened, the words, and the counts of paragraphs, tables (and
their sizes), pictures, notes, sections, links, list items, headings and pages. A file that
cannot be read is reported, never fatal. `run-word-facts.ps1` asks an invisible Word the
same of the same files — read-only, a wrong password so a protected one fails rather than
asks, nothing saved — restarting Word past a file it hangs on; `compare.ps1` lists every
difference worth a look: a file only one can open, words missing, counts that disagree,
pages more than a quarter apart.

To look at the pages themselves: `--dump` prints each paragraph's format in brief, as
read; `--pdf` exports each document as #Writer prints it. `word-pages.ps1` draws Word's
own pages as PNG, 816 px wide — each page's picture from Word's object model
(`Pages(n).EnhMetaFileBits`), read-only, nothing saved (`ExportAsFixedFormat` hangs a
hidden Word). `side-by-side.ps1` sets one of Word's pages and #Writer's together,
labelled. The metafile draws Word's text a little narrow and low, so compare where
things break and how tall they are, not the lettering. For the exact answer,
`word-positions.ps1` asks Word for each of the first paragraphs' page, top (in points),
space after and first characters: how Phase 35 found that Word gives an empty
section-break paragraph no height.

Run the Word scripts as the Word check is run: in a job with a timeout, killing any Word
the job started.

The documents are not kept in the repository. First run (2026-11-01): Apache POI's 130 test
documents (`test-data/document`), and 30 made by Word from a seeded generator (headings,
lists, tables, merged cells, pictures, footnotes, page and section breaks, columns, links,
lettering, headers, page numbers). See FEATURES.md's Phase 35 for what it found.

## unicode — the symbol picker's names

```
dotnet run --project tools/unicode -- <folder with UnicodeData.txt, Blocks.txt, ReadMe.txt>
```

Makes `SharpWriter/Assets/unicode-names.txt.gz` from the Unicode Character Database
(download the three files from https://www.unicode.org/Public/UCD/latest/ucd/; they are
not kept in the repository). One line per block, per named character (with its category
and Unicode 1.0 name) and per code-named range; Hangul syllables are named by the
standard's algorithm. It reads its output back with `Model/UnicodeCatalog.cs`, as the app
does, and checks five names. The data is under the Unicode License V3, whose notice is in
`THIRD-PARTY-NOTICES.txt`.

## pathfinder — the Pathfinder libraries' data

```powershell
dotnet run --project tools/pathfinder -- <data folder> SharpWriter/Assets           # writes the three pathfinder-*.json.gz
dotnet run --project tools/pathfinder -- --show <library.json.gz> <name>...          # entries as text, to read what it made
dotnet run --project tools/pathfinder -- --notices SharpWriter/Assets <out.txt>      # the credits and licences, for THIRD-PARTY-NOTICES
```

Builds the three Pathfinder libraries (Phase 37) from the community Foundry VTT data,
downloaded into one folder, never committed: `pf2e-remaster` (the pf2e system at 7.8.0)
and `pf2e-legacy` (at 5.8.3, the last before the remaster renamed its spells), sparse
clones of `packs/`; `pf1` (the pf1 system) and `pf1-statblocks` (the PF1 Statblock
Library, whose entries are the books' finished stat blocks); and `licences`, holding the
Archives of Nethys licence pages for both editions as text and the pf1 system's source
list. Uses YamlDotNet (MIT), only here.

What it takes: creatures, spells, items and conditions, only from Paizo's rulebooks
(allowlists in `Program.cs` and `Pf1.cs`), only records whose licence field says OGL or
ORC, and never a creature's lore or a description past the stat block. A book whose
copyright notice cannot be found on either page is left out and said so (Bestiary 6 and
NPC Guide, for the first edition). Each library carries its credit and the licence text a
document using it must carry: the OGL's whole text with section 15's notices for the books
used, the ORC's attribution notices. Foundry's HTML enrichers become the words a book
prints (`Html.cs`). `PathfinderTests` checks the built files: every kind there, the
licences whole, no lore.

## srd — the SRD library's data

```powershell
dotnet run --project tools/srd -- <SRD_CC_v5.2.1.pdf>                      # writes SharpWriter/Assets/srd-5.2.1.json
dotnet run --project tools/srd -- <pdf> --dump <from> <to> <out.txt>         # pages' lines with their fonts, to look at
```

Builds the SRD library from Wizards' SRD 5.2.1 PDF (CC-BY-4.0,
https://www.dndbeyond.com/srd). The PDF is not kept in the repository; the JSON is.
Uses PdfPig (Apache-2.0), only here.

It reads by font: monsters from their 15-point GillSans names, with each field from its
Optima Bold label and the ability rows' numbers. Spells, magic items and conditions come
from their 12-point GillSans headings, with paragraphs at first-line indents. It prints
the counts (330 monsters, 339 spells, 258 items, 15 conditions) and any PROBLEM: a
modifier that does not follow from its score, a save that is not modifier plus PB, an
unknown CR, a monster with no actions. Two problems are expected; both are the SRD's own
(see FEATURES.md, 14.3). `SrdLibraryTests` pins the counts and some entries, so a change
to the extractor that reads the PDF differently fails the unit tests.

## wordnet — the thesaurus's data

```powershell
dotnet run --project tools/wordnet -- <WordNet-3.0\dict>                  # writes SharpWriter/Assets/thesaurus-en.gz
```

Builds the thesaurus (Phase 59) from Princeton WordNet 3.0's database
(https://wordnet.princeton.edu; the full WordNet-3.0.tar.gz, which has the `*.exc` lists
of irregular forms the database-only download lacks). WordNet is not kept in the
repository; the gzipped file is, with WordNet's licence at its top and in
THIRD-PARTY-NOTICES. One record a line: `S` a synset (its words most used first, by
index.sense's tag counts; its also-see and similar-to synsets; its hypernyms; its
definition's first clause), `W` a word (its synsets in WordNet's order, its antonyms,
its tag count), `X` an irregular form. `Model/Thesaurus.cs` reads it; `ThesaurusTests`
holds the result to Word's own thesaurus (Fixtures/word-thesaurus*.txt, from Word's
`SynonymInfo` in hidden Word).

## video — the tour

```powershell
dotnet run --project tools/video                              # docs/SharpWriter-Tour.mp4, about 5½ minutes
dotnet run --project tools/video -- --scenes typing,tables    # some scenes, to bin/.../preview.mp4
dotnet run --project tools/video -- --scenes find --dump      # and every refreshed frame as a PNG
```

A captioned tour of the features with sound, made from the real window on the
headless platform (nothing on screen, settings in a throwaway directory).

- **`Tour.cs`** has the scenes: typing, formatting, the format painter, styles and lists,
  tables, equations, notes, pictures, symbols and Alt+X, AutoCorrect, hyperlinks, Find with
  a pattern, page setup, headers and footers, the navigation pane, tabs and Move to New
  Window, tracked changes and comments, mail merge, templates, adventures (5e, stat
  blocks, the SRD library, encounters, DCC), printing, spelling, every theme, the text
  screen and keyboards. Each scene can be run alone, and starts by closing any dialog left
  open. Changes and comments are marked "A. Gardener", never the account's name, and a
  followed link opens no browser (`MainWindow.OpenAddress` is replaced).
- **`Recorder.cs`** films it. Keys and clicks are real input events; a pointer glides to
  what is clicked; dialogs are drawn centred over the window, as they would sit; captions
  sit at the foot, or along the top while a dialog is open. The app's typewriter sounds go
  to the recorder (it is the window's `SoundOutput`, never the speakers) and are mixed in
  at the frame they happen.
- **`Mp4Writer.cs`** encodes with Windows' own Media Foundation H.264 and AAC encoders,
  so nothing is downloaded. Software encoding by default; `SHARPWRITER_VIDEO_HARDWARE=1`
  uses the GPU's.

**Headless quirks it works round:** the frame buffer is RGBA, not BGRA; a dialog
must be activated before it takes typing (and a `TextBox` is filled directly if it
still does not); a simulated key's modifiers are never released, so the F-key legend is
reset after each; and the word count's timer never fires, so the recorder updates it.

The MP4 is not committed (it is 24 MB, and rebuilt by the command above).

## video-frame.ps1 — looking at a video

```powershell
powershell -NoProfile -File tools/video-frame.ps1 -Video tour.mp4 -Png frame.jpg -Seconds 42
```

Prints a video's length, size and audio tracks, and saves the frame at a time, with
Windows' own media APIs (no ffmpeg). Small text in a full frame can look misleading
at reading size; crop and enlarge before deciding it is wrong.

## pdf-to-png.ps1 — looking at a PDF

```powershell
powershell -NoProfile -File tools/pdf-to-png.ps1 -Pdf out.pdf -Png page.png -Page 0
```

Renders one page of a PDF (0-based; paths may be relative) to PNG with Windows' own PDF renderer
(`Windows.Data.Pdf`), from Windows PowerShell 5.1, and prints the page count. A PDF's text
is compressed and written as glyph numbers, so some things — a repeated
header row, restarted page numbers, a column break — can only be checked by rendering
the export-harness's PDFs and looking. Windows only.
