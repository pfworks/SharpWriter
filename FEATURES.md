# SharpWriter — Feature Roadmap

Working list for taking #Writer from "styled text editor" to "functional word processor."
Status audited against source on 2026-09-23.
**Phases 1-9 complete as of 2026-10-13.**

**Option C is built.** The `TextBox` is gone; the editor is now a custom control
rendering a run-based document model.

---

## 0. The gating decision: the document model — RESOLVED

The editor *was* a plain Avalonia `TextBox` holding a single `string`, with one
`FontWeight`, one `FontStyle`, one `FontFamily` and one `FontSize` for the whole
control — which is why Bold/Italic applied to the entire document and Underline did
nothing at all.

It is now `DocumentEditor`, a custom control that renders a `TextDocument`
(paragraphs → runs) through one Avalonia `TextLayout` per paragraph, with per-run
style overrides. The options considered were:

| Option | Effort | Ceiling |
|---|---|---|
| **A.** Stay on `TextBox` | none | Plain-text editor forever. Tier 1 is mostly unreachable. |
| **B.** Move to AvaloniaEdit | small | Better caret/line APIs, still one font for the whole buffer. Raises the floor, not the ceiling. |
| **C.** Custom document model + `TextLayout` rendering | large | Real rich text. Runs/spans, per-selection formatting, tables, images, pagination. |
| **D.** Markdown-backed, styled preview | medium | Rich *output* via markup, not WYSIWYG editing. Sidesteps the model problem. |

**Chosen and built: C** — a run-based model (`Paragraph` → `List<Run>`, each run
carrying its own formatting), rendered with Avalonia's `TextLayout`.

The two `TextBox` constraints that drove Phase 1 workarounds are now gone: the custom
control renders a selection whether or not it has focus, and it owns its own caret, so
neither the Find dialog nor emacs mode has to fight the control any more.

### How it fits together

| Piece | Role |
|---|---|
| `Model/CharacterFormat`, `ParagraphFormat` | Formatting as records. Colours are hex strings, so the model stays UI-free and serialisable. |
| `Model/Run`, `Paragraph` | Immutable. Paragraphs normalise their runs, so repeated edits cannot shatter text into per-character runs. |
| `Model/DocumentFragment` | One or more paragraphs; N paragraphs carry N-1 breaks. |
| `Model/TextDocument` | Mutable list of immutable paragraphs. Offsets are absolute and count a break as one character, so they index `GetText()` directly. |
| `Model/UndoStack` | Every edit is `Replace(start, length, fragment)` returning what it displaced, so each is exactly invertible — and undo restores formatting, not just text. |
| `Model/DocumentFile` | The native `.swdoc` format (JSON). |
| `DocumentEditor` | Rendering, caret, selection, mouse and keyboard. Formats and places one line at a time, so a line can take the width left free by a floating picture. |
| `TextJustification` | Stretches one line. Avalonia justifies inside `TextLayout`, which the editor no longer uses. |
| `EmacsKeyHandler` | Emacs bindings, tunnelling in ahead of the editor's own keys. |
| `RecentFiles` | MRU rules — move-to-front, de-duplicate, cap, disambiguate by folder. UI-free. |
| `AutosaveStore` | Crash snapshots on disk. File-system only: no timer, no UI, so the policy is testable. |
| `ColorPalette` | The swatches and the hex handling. UI-free, so `"f00"` → `#FF0000` is tested. |
| `ColorPickerFlyout` | The palette as a flyout, shared by the toolbar and the Format menu. |

**Offsets index the plain text.** That was a deliberate constraint: it means
`TextSearch` and `DocumentStats` kept working unchanged, with no second coordinate
system to keep in sync.

---

## Tier 1 — Required to call it a word processor

Ordered by dependency. Everything here needs the document model (option C) except
Find/Replace and the dirty-state guard.

1. ~~**Rich text document model**~~ — **done (Phase 2).** Paragraph/run tree with an
   undo/redo stack rebuilt on top of it, replacing the one lost with the `TextBox`.
2. ~~**Per-selection character formatting**~~ — **done (Phase 2, colour UI in
   Phase 4.5).** Bold, italic, underline, strikethrough, font family, size, colour and
   highlight, each applying to the selection. The toolbar reflects the formatting at the
   caret, and a toggle with no selection arms the format for whatever gets typed next.
   Colour and highlight have a 40-swatch palette with Automatic / No Highlight and a hex
   box; the bar under each toolbar glyph shows the colour in force at the caret.
3. ~~**Paragraph formatting**~~ — **done (Phase 2).** Left/centre/right/justify,
   line spacing, space before/after, left/right and first-line indent. The menus expose
   alignment, three line spacings, and indent/outdent; the rest is in the model and
   exporters, waiting on a paragraph dialog to drive it.
4. ~~**Find and Replace**~~ — **done (Phase 1).** Modeless dialog with find
   next/previous, replace, replace all, match case, whole word, wrap-around and a live
   "Match 3 of 12" readout. Search logic lives in `TextSearch.cs`, UI-free and tested.
5. ~~**Unsaved-changes guard**~~ — **done (Phase 1).** Save / Don't Save / Cancel on
   New, Open and window close.
6. ~~**Page layout model**~~ — **done (Phase 3).** Paper, orientation and margins in
   points, with a Page Setup dialog and a live thumbnail. PDF and DOCX export honour it.
7. ~~**Page view**~~ — **done (Phase 3).** Sheets on a desk with margin guides.
   Pagination breaks between lines, so a paragraph longer than a page splits.
8. ~~**Real printing**~~ — **done (Phase 3).** Themed print dialog with printer
   selection, page range and copies. Windows only; elsewhere it still falls back to
   handing a PDF to the system viewer.
9. ~~**Print preview**~~ — **done (Phase 3).** Paged WYSIWYG preview with navigation
   and zoom, driving a second editor in page view so it cannot drift from the real layout.
10. ~~**Lists**~~ — **done (Phase 4).** Bulleted and numbered, nested with Tab/Shift+Tab,
    Enter on an empty item leaves the list. Markers are derived by walking the document,
    never stored, so editing one item cannot leave the rest numbered wrongly. DOCX gets
    real numbering definitions rather than literal marker text.
11. ~~**Formatting-aware export**~~ — **done (Phase 2).** PDF, DOCX and RTF all walk
    the run tree and carry fonts, sizes, bold/italic/underline/strikethrough, colour,
    alignment, indents and line spacing. The DOCX output is checked against the Open XML
    schema by `OpenXmlValidator`.
12. ~~**Native format round-trip**~~ — **done (Phase 2).** `.swdoc` is the run tree as
    JSON, offered first in Save As. Opening one restores formatting exactly; `.txt` is
    still available and still lossy. DOCX *import* remains to do.

## Tier 2 — Expected of a modern word processor

13. ~~**Named styles**~~ — **done (Phase 4).** Normal, Title, Heading 1-3 and Quote, on
    the toolbar and Format menu, with Ctrl+Alt+1/2/3. Editing a style re-stamps every
    paragraph using it *by delta*: a run that differed from the old style keeps its
    direct formatting, so making Heading 1 bigger does not flatten the italic word
    inside one. Headings carry an outline level, ready for a navigation pane and TOC.
14. ~~**Tables**~~ — **done (Phase 4; merged and split cells in Phase 4.7).** Insert with
    a sized preview, Tab between cells (tabbing off the end grows a row), insert/delete
    rows and columns, header row with shading, borders, even column distribution. Rows
    stay whole across a page break. Exports as a real table in all three formats — the
    DOCX is schema-valid.
    **Merge Cells** joins the block the selection reaches, widened so it never cuts an
    existing merge in half, keeping every non-empty cell's text. **Split Cells** divides
    a cell into rows × columns as Word does, opening new grid lines where the cell has
    none. Merges export as `gridSpan`/`vMerge` in DOCX, `\clvmgf`/`\clvmrg` and wider
    cells in RTF, and spans in PDF — the DOCX and RTF both checked by opening them in
    Word itself.
15. ~~**Images, including text wrap**~~ — **done (Phase 4; wrap in Phase 4.6).** Insert
    from file, resize by inches with an aspect lock, aligned by the paragraph's own
    alignment. A picture is a single object-replacement character whose run carries the
    bytes, so selection, deletion, undo and Find treat it as an ordinary character. Bytes
    are embedded base64, so a `.swdoc` stays self-contained.
    **Text wrap**: a picture can be floated left or right, and text flows beside it —
    not only in its own paragraph but in every paragraph its rectangle crosses, as Word
    does. Exports to all three formats; the DOCX is schema-valid, with a real
    `wp:anchor`/`wp:wrapSquare` float rather than an inline picture.
    **Not implemented**: tight/through wrapping that follows the picture's outline
    (only square), wrap inside a table cell, and RTF float (see below).
16. ~~**Headers and footers**~~ — **done (Phase 4), one set per document.** Three slots
    each (left/centre/right) with `{page}`, `{pages}`, `{date}`, `{time}` and `{name}`
    fields, and a switch to suppress them on a title page. They render on the page, in
    print and in preview, and export to all three formats — DOCX and RTF emit live field
    codes (`PAGE`/`NUMPAGES`, `\chpgn`) rather than freezing today's numbers in.
    **Not per-section**: the document has no section model yet.
17. ~~**Spell check**~~ — **done (Phase 4).** Red squiggles, right-click suggestions,
    Ignore and Add to Dictionary, and a user dictionary that persists as plain text.
    **It ships no dictionary**: on Windows it borrows the operating system's, through
    the Spell Checking API, which also means it follows the user's installed languages
    and their own custom words. On other platforms it reports itself unavailable rather
    than pretending — the backend sits behind `ISpellCheckProvider` so a Hunspell one
    can be added where the user supplies the `.aff`/`.dic`.
18. ~~**Word count dialog**~~ — **done (Phase 1).** Dialog with
    words/characters/paragraphs/lines/pages, counting the selection when there is one,
    plus a live word count in the status bar. Counting lives in `DocumentStats.cs`.
19. ~~**Live caret position**~~ — **done (Phase 1, finished Phase 4.5).** `Ln n, Col n`
    in the status bar, with selection length when a range is selected. Insert toggles
    overtype, shown as `OVR` in the status bar and as a translucent block caret as wide
    as the character about to be replaced. Overtype never consumes a paragraph break:
    typing at the end of a line inserts rather than silently joining it to the next.
20. ~~**Recent files list**~~ — **done (Phase 4.5).** Ten most recent under File,
    persisted in settings. Move-to-front, case-insensitive de-duplication on the full
    path, missing files hidden, and two files of the same name disambiguated by their
    folder. The rules live in `RecentFiles.cs`, UI-free and tested.
21. ~~**Autosave and crash recovery**~~ — **done (Phase 4.5).** A snapshot every 30
    seconds while the document is dirty, offered back on the next launch with
    Recover / Discard / Keep for Later. Snapshots are ordinary `.swdoc` files plus a
    small metadata sidecar, so a missed prompt is still recoverable by hand. A snapshot
    belonging to a process that is still running is another window, not a crash, and is
    left alone.
22. ~~**Zoom that means something**~~ — **done (Phase 3, finished Phase 4.5).** A real
    scale factor with Fit Width and Fit Page measured against the paper, on the View
    menu and now on a status-bar zoom readout that opens 50–200% presets plus the two
    fit commands.
23. ~~**Go To**~~ — **done (Phase 4.5).** Line or page, with the valid range shown and
    Enter to go. "Line" means a paragraph, matching the status bar's `Ln` readout rather
    than the wrapped visual line.
24. ~~**Persisted preferences**~~ — **done (Phase 1).** Theme, font, size, zoom, emacs
    mode, toolbar/status-bar visibility, window geometry and the Find options persist to
    `%APPDATA%\SharpWriter\settings.json`.
25. ~~**About dialog**~~ — **done (Phase 1).** Version, runtime, Avalonia version and
    settings path.

## Tier 3 — Polish and differentiation

26. ~~**Find/Replace with regular expressions**~~ — **done (Phase 12.1).**
27. ~~**Multi-document support**~~ — **done (Phase 12.2–12.3):** tabs, and Move to New Window.
28. ~~**Document outline / navigation pane**~~ — **done (Phase 13.1–13.2)**, with rearranging.
29. ~~**Footnotes and endnotes**~~ — **done (Phase 11).**
30. ~~**Table of contents**~~ — **done (Phase 13.3–13.4)**, always live, and native in DOCX, RTF, PDF and LaTeX.
31. ~~**Section breaks**~~ — **done (Phases 7–9).**
32. ~~**Columns**~~ — **done (Phases 7–9).**
33. ~~**Format painter**~~ — **done (Phase 17)**, with Ctrl+Shift+C / Ctrl+Shift+V.
34. ~~**Special characters / symbol picker**~~ — **done (Phase 18)**: all of Unicode by name, Alt+X, and code page 437 on the text screen.
35. ~~**Auto-correct and auto-format**~~ — **done (Phase 19)**: as Word has it, with Tools ▸ AutoCorrect to turn it off and on.
36. ~~**Track changes and comments**~~ — **done (Phase 16)**, with replies and resolving, and native in DOCX and RTF.
37. ~~**Document properties**~~ — **done (Phase 20)**: File ▸ Properties, in every format.
38. ~~**Templates**~~ — **done (Phase 21)**: seven built in, your own, and Word's .dotx.
39. ~~**Mail merge**~~ — **done (Phase 22)**: CSV lists, «fields», preview, merge to a document or PDFs, Word's MERGEFIELDs both ways.
40. ~~**Markdown import/export**~~ — **done (Phase 23)**: both ways, GitHub's flavour. **Tier 3 is complete.**

## Tier 4 — Retro character (the thing that makes it #Writer)

41. ~~**Function-key bar**~~ — **done (Phase 5.1).** F1–F10 along the bottom, on four
    layers: holding Shift, Ctrl or Alt swaps the legend to that layer, as a paper
    keyboard template did. Every key works, and a cell can be clicked. Each key keeps a
    theme down its column (F2 files, F3 searching, F5 output), and the conventions every
    Windows program shares stay where they are: F1 Help, F3/Shift+F3 find next/previous,
    F10 menu, Alt+F4 exit. F1 opens a keyboard reference generated from the same tables.
42. ~~**Full keyboard-driven menus**~~ — **done (Phase 5.1).** Every item in every menu
    has its own access key (there were thirteen clashes, including Format and Options both
    on O at the top level). Options became **Tools** and Table **T_able**, as in Word.
    F10 opens the menu bar without Alt — the way in when emacs mode has Alt.
43. ~~**WordStar keybinding set**~~ — **done (Phase 5.1).** Tools > Keyboard chooses
    Standard, Emacs or WordStar; Shift+F7 cycles them. Classic Word is deferred (see the
    decisions under Phase 5).
44. ~~**DOS text-mode rendering**~~ — **done (Phase 5.2).** View > Text Mode (or F6) turns
    the whole window into an 80×25 character screen: the document on a 10-cells-to-the-inch
    grid with a block cursor, menus drawn in boxes from the real ones, a status line and
    function-key legend, and every dialog as a text-mode box — except Print Preview, which
    switches to graphics as Word for DOS's did.
45. ~~**CGA/EGA palette fidelity + CRT effects**~~ — **done (Phase 5.3).** The DOS theme
    shows document colours as the nearest of CGA's sixteen and offers only those in its
    pickers; amber and green show every colour as a brighter or dimmer phosphor. The
    retro themes draw a tube over the window: scanlines, a tight phosphor glow, darkened
    corners, and on the text screen curved glass. View > CRT Effects turns it off.
46. ~~**Typewriter sound effects**~~ — **done (Phase 5.4).** Tools > Typewriter Sounds:
    a strike for each character, a duller thump for the space bar, a backspace tick, the
    carriage return's ratchet, slide and thud, and the margin bell eight characters
    before a line runs out. All synthesised, in variants. Off by default.

---

## Housekeeping

- ~~**README is wrong**~~ — corrected.
- ~~**`.kiro/spec.md` is stale**~~ — rewritten to the current state (Phase 7.1).
- ~~**Dead files**~~ — `SharpWriter/ExportHelper.cs.bak` and `.backup-pretheme/` deleted (Phase 7.1); they were
  untracked, and no longer gitignored by name.
- ~~**Not a git repo**~~ — initialised, with the pre-Phase-1 state as the first commit.
- ~~**No tests**~~ — 656 unit tests and four headless harnesses as of Phase 6.
- ~~**Build prerequisites overstated**~~ — README and `build.bat` now say .NET 8 SDK or newer; it
  builds fine on the installed .NET 10 SDK targeting `net8.0`.

### Bugs found and fixed while building image text wrap (Phase 4.6)

Three of these pre-dated the work and were found by the regression harness built to
protect it — which is the argument for building one before a risky refactor.

- **A justified paragraph's last line was stretched, to past the column edge.**
  Avalonia's `TextLayout` justifies every line including the last, and to a width
  slightly wider than the column it was given (323.3 against a 320 column). Stretching
  the final few words of a paragraph across a full measure is the classic sign of a word
  processor that does not know where the paragraph ends. Justification is now applied per
  line, to every line *but* the last, and never past the column.
- **An image whose display ratio differed from its pixel ratio could not be exported to
  PDF at all.** Forcing both a width and a height on a QuestPDF image is a size conflict
  it refuses to lay out, throwing `DocumentLayoutException` — so any picture resized with
  the aspect lock turned off produced no PDF. Fixed with `FitUnproportionally`.
  This one had shipped in the images commit.
- **A paragraph with an image wrapped narrower than it should when indented.** The
  image-aware layout path subtracted the left and right indents from a width that had
  already had them subtracted. Invisible at zero indent, which is why it survived.
- **The caret could not be put at the start of a wrapped line.** Where a wrap puts the
  same offset at the end of one line and the start of the next, the earlier line was
  winning, so the caret showed trailing off the end of the previous line instead. Caught
  by the harness: hit-test round-trips went from 2 mismatches to 0, and arrow-key
  failures in page view from 5 to 3.
- **Clicking a floated picture did nothing.** It is out of the text flow, so hit-testing
  the text could never find it — and with the anchor unreachable there was no way to
  resize or re-wrap it. A click on a float now selects its anchor.

### Bugs found and fixed while finishing Tier 2 (Phase 4.5)

- **A colour flyout anchored to a hidden toolbar had nowhere to appear.** Both pickers
  hang off their toolbar button so the Format menu can open the same palette instead of
  duplicating it in a dialog — but the toolbar is switchable from the View menu, and with
  it hidden the anchor has no position. It now falls back to the editor.
- **Only `ToggleButton` was styled inside the toolbar.** Every existing toolbar control
  is a toggle, so the first plain `Button` added to it — the colour pickers — would have
  come up as a rounded Fluent button among the flat ones. Styled to match, with the
  checked states left out, since a picker opens a flyout rather than staying pressed.
- **The palette would have come up white on a dark theme.** A flyout's content sits in a
  popup root, where relying on the presenter's own style to paint it is optimistic. The
  palette now binds its background to `SwPopupBackground` itself; verified by rendering
  it under the modern, DOS blue and amber themes.

### Bugs found and fixed while building Phase 4

- **Saving lost any setting whose value happened to be the CLR default.** The document
  writer used `JsonIgnoreCondition.WhenWritingDefault`, which compares against the CLR
  default rather than the property's own initialiser — so `ShowOnFirstPage = false` and,
  worse, `TableFormat.BorderWidth = 0` were omitted and came back at their initialisers.
  Turning a table's borders off did not survive a save. Now `WhenWritingNull`.
- **A fragment inserted at a paragraph boundary lost its first paragraph's formatting**,
  because the destination's format always won. Only tables made it visible.

- **Up/Down arrows stopped working between paragraphs.** They probed a point 1px above
  or below the caret; once the default style gained `SpaceAfter`, that probe landed in
  the gap between two bands, and the nearest-band fallback picked the caret's own band
  back. Navigation now walks visual lines by index instead of geometry, which is also
  immune to page breaks and margins. Shift+Up had been silently selecting nothing.
- **The toolbar outgrew the window**, clipping the list buttons at 900px. It wraps now.
- **The default stylesheet disagreed with `CharacterFormat.Default`** (Consolas 11 vs
  14), so every run in a fresh document looked directly formatted relative to its own
  style and style edits refused to touch it. Normal must equal the format new text is
  created with; there is now a test asserting exactly that.

### Bugs found and fixed while building Phase 3

- **The editor rendered points as pixels.** Font sizes, indents and spacing are stored
  in points — what QuestPDF, DOCX and RTF all consume — but the editor passed them
  straight to Avalonia as `fontRenderingEmSize`, which is DIPs. A 12pt document drew at
  9pt on screen while exporting at 12pt: WYSIWYG was off by 33%. Everything measured now
  goes through `PageSetup.PointsToDips`.
- **The page indicator ignored caret moves**, refreshing only on the text-change
  debounce — so moving to the top of the document still read "Page 2 of 2".

### Bugs found and fixed while building Phase 2

- **DOCX was schema-invalid.** Open XML fixes the order of children inside `w:pPr` and
  `w:rPr`; emitting `jc` before `ind`/`spacing`, or `sz` before `b`, produced a file
  Word reports as corrupt. Confirmed with `OpenXmlValidator` (2 errors before, 0 after)
  — and the export was already wrong this way before Phase 2, just less visibly.
- **Find seeded its search box but typing prepended to it.** `SelectAll()` ran before
  the seeded text had settled, leaving the caret at 0 with nothing selected.

### Bugs found and fixed while building Phase 1

- **No keyboard shortcut ever worked.** Avalonia's `MenuItem.InputGesture` only renders
  the accelerator text; it registers no binding. Every shortcut the menus advertise
  (Ctrl+N/O/S/P/F/H/B/I/U, zoom) was decorative. Now dispatched from `MainWindow.OnKeyDown`
  in the bubble phase, so the TextBox's own bindings and emacs mode still win.
- **A new document claimed unsaved changes.** Avalonia raises `TextChanged` after the
  assigning method returns, so clearing the dirty flag inline did not stick — File ▸ New
  left a `*` in the title and would have prompted to save an empty document on exit.
- **Emacs mark/region never showed a selection**, for the same `CaretIndex` reason as above.
- **Backward search missed a match ending at the last character** — `LastIndexOf` will not
  return a match that runs past its start index. Caught by the tests, not by hand.
- **Save As could leave trailing bytes** when overwriting a longer file via the
  non-local stream path; it now truncates first.

---

## Suggested sequence

**Phase 1 — stop the bleeding. ✅ Done 2026-09-24.** Unsaved-changes guard (5),
Find/Replace (4), caret position (19), word count dialog (18), About dialog (25),
persisted preferences (24), git init.

**Phase 2 — the model. ✅ Done 2026-09-25.** Document model (1), per-selection
formatting (2), paragraph formatting (3), rebuilt undo/redo, formatting-aware
export (11), native format (12).

*Deferred out of Phase 2, and worth knowing about:*
- **No IME support.** The editor handles `OnTextInput`, which covers Western keyboards
  and dead keys, but not composition. CJK input needs `TextInputMethodClientRequested`.
- **Layout is rebuilt for the whole document on every edit.** *Addressed in 9.6: lines are kept between layouts, and only what is near the screen is drawn.* Fine at the scale this
  has been tested; a long document will want incremental layout and virtualised
  rendering of visible paragraphs only.
- ~~**Text colour and highlight** exist in the model and all three exporters but have no
  UI yet~~ — **resolved in Phase 4.5**: a palette flyout on the toolbar and the Format
  menu.

**Phase 3 — the page. ✅ Done 2026-09-26.** Layout model (6), page view (7), real
printing (8), print preview (9), meaningful zoom (22).

*Deferred out of Phase 3:*
- **Printing is Windows-only.** It renders pages with the editor's own layout and hands
  them to `System.Drawing.Printing`, which is Windows-only on .NET 8. Other platforms
  fall back to opening a PDF. A cross-platform path would need CUPS on Unix.
- **Printing rasterises at 300dpi** rather than emitting vectors. The trade was
  deliberate: a second, vector print renderer would be a second chance to disagree with
  what the preview showed. Vector output would go through the PDF exporter.
- ~~**No status-bar zoom control**~~ — **resolved in Phase 4.5**: the readout in the
  status bar opens presets and both fit commands.

**Phase 4 — content. ✅ Done 2026-09-28.** Lists (10) ✅ and styles (13) ✅ done 2026-09-26.
Tables (14) ✅ and headers/footers (16) ✅ done 2026-09-27.
Images (15) ✅ and spell check (17) ✅ done 2026-09-28.

Still open from it as recorded follow-ons: merged table cells, and image text wrap.

*On tables and the model.* A table is **not** a nested block: it is a run of consecutive
paragraphs sharing a table id, each tagged with its row and column. The document stays a
flat paragraph list, so absolute offsets still index `GetText()` — which is why
Find/Replace, word counting and undo all reach inside cells with no new machinery, and a
structural edit is just another fragment replacement. RTF models tables the same way.
The price is no nested tables. Arrangement gained a *flow* pass (a loose paragraph, or a
whole table row) so page breaks can keep rows intact.

*On headers and footers.* They live on the document, not in the paragraph flow —
three slots each, with brace placeholders expanded at render time. Keeping them out of
the flow is what stops Find, word counting and the caret from wandering into them, and
it maps straight onto the field codes DOCX and RTF already use. Like page setup, they
are edited in a dialog and sit outside undo. *Undoable since 9.2.*

*On images and the model.* A picture is a single U+FFFC object-replacement character
whose run carries it — the same convention Word and WPF use. That is the third time the
"make it a character, or a tagged paragraph" trick has kept offsets indexing
`GetText()`: selection, deletion, undo and Find all treat a picture as an ordinary
character with no special handling. Layout needed Avalonia's `ITextSource` path and a
`DrawableTextRun`, used only for paragraphs that actually contain a picture, so the
plain-text path is untouched.

*On spell check and the dictionary.* The dictionary was always the hard part, not the
code. Rather than bundle a word list — megabytes, plus a licensing decision about whose
— the Windows backend borrows the operating system's through the Spell Checking API
(`MsSpellCheckingFacility`). That brings the user's installed languages and their own
custom words for free, and adds no NuGet dependency. The cost is that spell check is
Windows-only for now, like printing. `ISpellCheckProvider` keeps the door open for a
Hunspell backend where the user supplies the dictionary files.

Results are cached per paragraph text, so typing in one paragraph re-checks only that
paragraph, and the check runs on the same debounce as the word count — a keystroke
never waits on a dictionary lookup.

*Still open, and what each needs:*
- ~~**Merged cells**~~ — **done in Phase 4.7.**
- ~~**Image text wrap**~~ — **done in Phase 4.6.**
- ~~**Sections**~~ — **done in Phase 7.3a**, and columns in 7.3b.

**Phase 4.5 — finishing Tier 2. ✅ Done 2026-09-30.** Recent files (20), autosave and
crash recovery (21), Go To (23), the INS/OVR indicator and block caret (19), the
status-bar zoom control (22), and the colour/highlight picker that item 2 had been
waiting on.

**Tier 2 is now complete**, with two limitations recorded against it rather than implied:
merged table cells (14) and image text wrap (15) are still not implemented.
*(Image text wrap was then done in Phase 4.6, and merged cells in Phase 4.7.)*

*On overtype.* The interesting case is the end of a paragraph. Consuming "the character
to the right" there would eat the paragraph break and silently join two paragraphs, so
overtype inserts instead — the one place it deliberately behaves like insert mode.

*On autosave, and a contradiction worth recording.* The store refuses to offer a snapshot
whose owning process is still running, because a second window is not a crash. That check
cannot be exercised by a test: the test writes its snapshot from the very process that is
asking, which the real predicate correctly reports as alive. The liveness predicate is
therefore injectable — the only reason that seam exists.

*On "line".* Go To, the status bar's `Ln` readout and `TextDocument.LineCount` all mean
*paragraph*, not wrapped visual line. Word means the visual line. Ours is the number a
user can also see in the status bar, which matters more than matching Word: the two
readouts agreeing is what makes Go To trustworthy.

*On the colour picker.* Colour had been in the model and all three exporters since
Phase 2 with no way to reach it. The palette is forty swatches over four rows plus a hex
box; `ColorPalette` holds the swatches and the hex handling (so `"f00"`, `"#FF0000"` and
`"ff0000"` all land on `#FF0000`), and stays UI-free so it can be tested. An empty
foreground still means *follow the theme* rather than black, which is what keeps text
readable when the user switches to a phosphor theme — verified by rendering the palette
and toolbar under all three.

**Phase 4.6 — image text wrap. ✅ Done 2026-10-01.** A floated picture, with text
flowing beside it in every paragraph its rectangle crosses (15).

*The architectural decision, and why it was put to the user.* Wrap had been recorded
since Phase 4 as needing "an exclusion rectangle per line, which the current line-based
flow does not do". Two scopes were possible, and they differ by far more than their
output:

- *Anchor-local* — the exclusion applies to the anchor paragraph only. No new dependency
  between layout and arrangement; roughly one phase of work.
- *Document-wide* — the exclusion applies to every paragraph the picture crosses, as
  Word does. This requires a paragraph's absolute Y **before** it can be laid out, but Y
  was only known during arrangement, which ran *after* all layout completed.

Document-wide was chosen, which meant merging layout and arrangement into one
interleaved pass — the riskiest change this editor has had.

*What the merge actually changed.* `ParaLayout` (one `TextLayout` per paragraph) and
`Band` (a contiguous slice of one, drawn clipped) are gone. A paragraph is now formatted
one line at a time with `TextFormatter.FormatLine`, and each line is placed as it is
formatted, so a line can be given the width that is genuinely free where it lands. Lines
carry their own x, width and page. That removed the band/clip trick entirely and made
page-splitting, caret placement and hit-testing simpler rather than harder, because a
line now knows where it is.

*Four things the probes settled before any of it was designed:*
- `FormatLine` accepts a **different width per line** — the whole mechanism. Verified by
  formatting three lines narrow and the rest wide, and checking every character flowed.
- `TextLine.Draw` applies the line's own alignment offset, so the draw origin is the
  column's left edge, not the glyph run's.
- Hit-test distances live in that same space, so caret, selection and hit-testing keep
  one convention.
- A floating picture's anchor is emitted as **U+200B**, not a zero-size drawable run:
  zero advance, natural line metrics, and — unlike U+FFFC — no `.notdef` box. A
  paragraph holding only an anchor is still a normal, clickable line.

*On the anchor.* A floated picture is still exactly one character in the paragraph. That
is the fourth time this project has kept the "make it a character" trick, and it is why
Find, word count, selection, deletion and undo needed no changes at all: only the
character's *layout* moved out of the line.

*Scope limits, stated rather than implied:*
- **Square wrapping only** — not tight/through, which would need the picture's alpha
  outline per line rather than a rectangle.
- **Not inside a table cell** — a cell is already a column, and wrapping within one buys
  little for a lot of geometry. A float there stays inline.
- **A table clears a float** rather than squeezing beside it: a narrowed table would have
  to re-resolve every column width, and rows are placed whole. *Since Phase 27 it goes
  beside it, narrowed, laid out a second time.*
- **PDF wrap is anchor-local**, not document-wide: QuestPDF has no float either, so the
  picture and its paragraph become a two-column row.
- ~~**RTF writes a floated picture inline.**~~ — **floats since Phase 7.2**, checked in Word. At the time, RTF's frame keywords could not be verified
  against a real renderer here, and an unverified frame risks a mangled document; an
  inline picture is a *correct* document that merely lacks the float.

**Phase 4.7 — merged and split table cells. ✅ Done 2026-10-08.** The last Tier 2 gap
(14). **Tiers 1 and 2 are now complete with no recorded exceptions.**

*The model: a span on the cell, and nothing at all where it reaches.* `TableCellRef`
gained `RowSpan` and `ColumnSpan`, defaulting to 1, so every existing `.swdoc` loads
unchanged. A merged cell's paragraphs sit at its top-left position; the positions it
covers hold **no paragraphs**. That is the fifth time the "tagged paragraph or single
character" trick has held: there is no hidden text for the caret, Find or the word count
to wander into, offsets still index `GetText()`, and merge, split and undo are each one
fragment replacement. DOCX's `gridSpan` puts the span on the cell in the same way.

The alternative — a table-wide list of merged rectangles on `TableFormat` — was rejected
because it could disagree with the paragraphs: a rectangle claiming positions that still
held text. With the span on the cell, the only way to disagree is a hand-edited file, and
`TableRegions.FindAll` clips such spans to the grid and to earlier claims, moving any
text under them into the covering cell rather than losing it.

*Structural edits became arithmetic.* The old `Rebuild` took a position-mapping function
per operation, which cannot express "this cell grows". `TableOperations` now decodes a
table into a list of cells, edits rows, columns and spans directly, and encodes it back.
Two primitives carry everything: *open a line* between two others (inserting a row grows
a merged cell it passes through, as in Word) and *divide a line* in two (every cell
covering it grows — including one that ends on it, which is the case that tells the two
apart).

*Split follows Word's rule.* Along each axis the cell's span and the requested count must
divide one into the other. A merged cell three rows tall can split into three rows, but
not two — there is no grid line at the halfway mark. A plain cell can split into any
count, because grid lines are divided for it and its neighbours widen to cover them, so
the rest of the table looks unchanged. Dividing a column makes widths concrete for the
first time, so they are resolved against the page's text column rather than the draft
window, whose width is a viewing choice and must not be frozen into the document.

*Layout places bands, not rows.* A band is the smallest run of rows no merged cell
crosses the edge of. Each row takes its tallest single-row cell; a merged cell that
needs more gets it added to the last row it spans (Word's rule, which leaves the rows
above undisturbed), settled shortest-first. A band is kept on one page for the same
reason a row always was.

*Navigation.* Tab visits each cell once in reading order, skipping covered positions.
Up and Down step clear of a tall cell, then into whichever cell owns that column.
Insert Row Below a tall cell goes below all of it; Delete Row and Delete Column take
every row or column the caret's cell spans.

*Verified against Word itself.* Both the DOCX and the RTF were opened read-only in an
invisible Word through COM, which reported identical tables: eight cells, the header
468pt wide, the tall cell at row 2 column 1, and rows 3-4 starting at column 2. That
settles RTF vertical merges, which — unlike RTF frames in Phase 4.6 — could be checked
here. A horizontal merge is written to RTF as one wider cell, which is how Word writes
it, rather than the `\clmgf`/`\clmrg` pair readers handle unevenly.

*Bugs found and fixed while building it:*
- **A table reshaped down to one paragraph kept its old dimensions.** A one-paragraph
  fragment is inserted the way typed text is, keeping the destination's format — the old
  table's `RowCount`. Deleting a row of a two-row, one-column table left a table claiming
  two rows; toggling the header row or the borders on a one-cell table silently did not
  stick. Pre-dated this work; found by the layout harness when deleting a tall cell's
  rows left only the merged header. Structural fragments are now authoritative.

*Noticed, not fixed:* in PDF the header shading sits inside the cell padding, so it stops
short of the borders — QuestPDF applies `Background` after `Padding`. Cosmetic, and
older than this phase.

**Phase 5 — character. ✅ Done 2026-10-09.** Tier 4, once the foundation holds.

*Decisions taken with the user before starting (2026-10-08):*
- **Text mode (44) is the whole app**, not just the editor: menus, status bar and
  dialogs drawn as character cells, like a real 80×25 screen.
- **The F-key bar (41) shows SharpWriter's own commands**, every one working, with
  the legend switching as Shift, Ctrl or Alt is held — the WordPerfect template idea —
  rather than a reconstruction of a historical program's assignments.
- **WordStar only (43).** A Word-for-DOS set is deferred: it would need historical
  research, and its Esc-driven menu overlaps item 42.
- **Sound (46) is synthesised in code**: no audio files and no licensing question.
  Windows-only playback, like printing and spell check.

*Order:* 5.1 keyboard (41–43), 5.2 text mode (44), 5.3 palette and CRT (45),
5.4 sound (46), each committed and verified on its own.

**Phase 5.1 — keyboard. ✅ Done 2026-10-08.** The function-key bar (41), keyboard menus
(42) and WordStar (43).

*One vocabulary of commands.* The F-key bar and WordStar both need things only the
window can do — save, find, print, bold through the toolbar's path. They share one
`AppCommand` enum, carried out by `MainWindow.Execute`, which calls the same handler
each command's menu item uses, so no route can behave differently from another.

*Key tables are data, and testable.* `FunctionKeyMap` and `WordStarKeys` are UI-free:
the F-key layers are a list, and WordStar is a state machine fed characters rather than
Avalonia key codes, so every binding — prefixes, digits, Esc, unknown pairs — is covered
by unit tests without a UI. `WordStarKeyHandler` translates Avalonia's keys and carries
the commands out.

*WordStar, as built.* The ^E/^S/^D/^X diamond with words, pages and scrolling around it;
^Q quick moves (line and document ends, screen top and bottom, block ends, place
markers); ^G/^H/^T/^Y/^QY deletes; ^V insert, ^N split line, ^U undo, ^L find again;
^K blocks (begin, end, copy, move, delete, hide), ^K0–9 place markers, ^KS/^KD save,
^KX save and exit, ^KQ abandon; ^P print controls as bold/underline/italic/strikeout;
^OC centre and ^OJ justify. Motions resolve through the editor's own `Move`, so ^E
moves exactly as Up does — through wrapped lines, tables and page breaks. ^B (reform)
says why it has nothing to do: paragraphs always reflow.

*Blocks and markers follow the text.* `TextDocument` now raises `Changed` from
`Replace`, which every edit, undo and redo goes through. Block ends and place markers
are adjusted by `TextChange.Track`, so typing above a marked block leaves it on the same
words. A block move is one replacement over the caret-to-block span with the two parts
swapped — one undo step, not a delete and an insert. The block is drawn as a second
highlight under the text (`DocumentEditor.MarkedBlock`), separate from the selection,
because it stays lit while the cursor goes elsewhere.

*The arrow keys were refactored, not copied.* Their motions moved out of the editor's
key handler into a public `TargetOf`/`Move`. The layout harness's baseline — every
offset's round trip and every Down-then-Up — is unchanged, so not one caret position
moved.

*A new harness drives the real window.* `tools/input-harness` sends real key events to
a real `MainWindow` on Avalonia's headless platform: no OS window, so nothing can take
focus or swallow the user's keystrokes. Settings, autosave and the dictionary go to a
throwaway directory through the new `SHARPWRITER_DATA_DIR` override (`AppPaths`), so the
user's own profile is never read or written. 47 checks.

*Bugs found by it and fixed:*
- **Letters in an open menu went to the wrong menu.** In Avalonia 11.1, with a menu open,
  a letter matches the *first registered* access key anywhere under the menu bar — and
  the top-level headers register first, so with View open, H opened Help instead of
  View's T_heme. Read from Avalonia's own `AccessKeyHandler` source rather than guessed.
  `MenuKeyboard` now resolves a letter against the menu actually open, and a letter that
  menu does not use does nothing.
- **F10 did nothing.** Avalonia 11.1 has no F10 handling at all. `MenuKeyboard` opens the
  bar with it, and closes it with a second press.
- **The help window clipped the end of every wrapped line.** A `ScrollViewer`'s `Padding`
  shifts its content without narrowing it. Now a margin on the content.

*Not verified, said plainly:*
- **Menu letters on a real Windows dropdown.** Headless popups are overlays in the
  window; on Windows a dropdown is its own OS window. Avalonia routes a popup's key
  events out through its logical parent, which is what `MenuKeyboard` relies on, but
  that has only been seen headlessly. A manual check: Alt+V, then H, should open
  View > Theme.
- **A lone Alt tap** did not open the menu bar headlessly. Avalonia's source does handle
  it on a real keyboard, so no second handler was added that could cancel it out.

**Phase 5.2a — the editor in text mode. ✅ Done 2026-10-08.** The first third of item 44:
View > Text Mode (and F6) shows the document on a character grid. 5.2b puts it in an
80×25 screen with text-mode menus; 5.2c gives the dialogs text-mode renditions.

*The design: a projection, not a second editor.* In text mode the editor lays out a
`TextModeProjection` of the document — the same characters at the same offsets, with
every format snapped to the grid — instead of the document itself. Only formats change,
never text, so caret, selection, hit-testing, Find, undo and every keymap work on the real
document unchanged; the projection is rebuilt with the layout after each edit. The sixth
time the shape of the model has carried a feature with no new machinery.

*The grid is the document's own units.* 10 cells and 6 lines to the inch — a typewriter's
pitch, and the printers DOS word processors drove — so a cell is 7.2pt × 12pt and a
6.5-inch line is **65 columns**, starting **10 columns in** for a 1-inch margin, exactly as
WordPerfect showed it. A Letter page is 54 lines.

*Every character on an exact cell.* The font is sized to the line and Avalonia's
`letterSpacing` pads each glyph to the cell — probed before it was relied on, which
showed even box-drawing characters landing on even stops. Centred and right-aligned
lines are nudged onto cell edges; indents and list markers are whole cells; vertical
spacing is whole lines (Normal's 6pt after a paragraph is not a blank line; a heading's
14pt before it is).

*Pages reuse the page arrangement.* `ArrangePages` takes a geometry: sheets on a desk, or
the grid — pages of N lines back to back, with one row between them for a
"── Page 2 ──" marker. Splitting paragraphs and keeping table rows whole needed no second
implementation.

*Emphasis is attributes, as a text screen showed it.* `TextModePalette` maps formatting to
the sixteen CGA colours: bold is the intensity bit, italic a colour of its own, a document
colour is held to the nearest of the sixteen (by hue first — by plain RGB distance a dark
green came out grey, which a unit test caught), highlights are backgrounds of the first
eight. The phosphor themes are monochrome monitors: colour ignored, italic as underline,
highlight as reverse video. Each theme carries its palette: Modern is VGA grey on black,
DOS Blue is Word for DOS's grey on blue.

*Tables sit on the grid.* A cell owns the column to its left and the line above; its rule
runs through the middle of them, where a box-drawing character would be, and the table
closes with a line of rule of its own. Column widths are whole cells, at least four.
Pictures are a `[Picture]` label — still one character of the document. Floats are inline;
justified text is ragged; line spacing is single or double. Each is a text screen's limit,
not an oversight.

*Verified:* the layout harness puts the caret at **all 3,472 offsets** of the document that
exercises every layout feature and checks each sits exactly on a cell corner and
hit-tests back to itself; plus line length, margin, 54 lines a page, break rows, tables on
the grid, and the attributes by sampling painted pixels. The graphical baseline is
unchanged. 38 new unit tests cover the palette mapping and the projection; the input
harness edits a document in text mode through the real window.

**Phase 5.2b — the 80×25 screen. ✅ Done 2026-10-08.** The second third of item 44. In
text mode the graphical chrome is put away and the window becomes a screen of character
cells, centred on a black bezel: the menu bar on row 0, 22 rows of document, the status
line on row 23 and the function-key legend on row 24.

*One grid for everything.* `CellBuffer` is a screen's worth of cells — video memory —
that the bar, status line, legend and menus all draw into, and `CellCanvas` paints one.
It is UI-free, so what a menu draws is asserted cell by cell. Box-drawing characters are
painted as lines through the middle of the cell rather than as glyphs, so frames join in
any font; cell edges are snapped to whole device pixels, without which every box was
ruled in anti-aliased hairlines (seen in the first screenshot, fixed, seen again). A
shadow keeps the characters under it and dims their colour, as the hardware did by
rewriting attribute bytes — and where there is only document beneath, it is see-through.

*Sized by the editor's own zoom.* The cells are the editor's, so fitting the screen to
the window is choosing the zoom at which 80×25 cells fit. No transforms and no
reparenting; the graphical zoom is put back on the way out, and zoom commands say why
they do nothing in text mode. Chrome toggled from the menus in text mode (toolbar,
status bar, F-key bar) applies on the way back out rather than appearing in the screen,
and preferences save the graphical window as it will come back.

*The menus are the real menus.* `TextMenu` is built from the real menu tree each time the
bar is activated — labels, access keys, shortcuts, enabled state, ✓ and ● marks — and
choosing an item clicks the real item, so there is no second copy to drift. It is a
UI-free state machine with its layout and drawing: Alt+letter, F10, a lone Alt tap and
the mouse open it; arrows, Enter, Esc (one level at a time) and access letters drive it;
a letter is matched against the menu actually open; submenus open beside their item;
menus are pushed back on screen at the edges, and one longer than the screen (Format, at
25 items) is cut to fit and scrolls, with ▲ and ▼ on its frame.

*Keys are routed as in the graphical window.* While a menu is open it has the keyboard
(tunnelling ahead of the editor, and swallowing the text a letter would type); with the
bar closed, Alt+letter bubbles, so emacs keeps M-f. Avalonia's own Alt handling would
open the hidden graphical menu on an Alt tap, so that is closed again and the document
refocused.

*Bugs found by the harness and fixed:*
- **A click away from an open menu fell through to the document.** Avalonia hit-tests
  only what a control painted, and the overlay is empty there. `CellCanvas` now claims
  its whole rectangle while hit-testable.
- **After a menu closed, the keyboard went nowhere** — which also stopped emacs seeing
  Alt+F. Closing a menu, however it happens, now returns focus to the document.

*Verified:* 26 new unit tests on the cell buffer and the text menu (navigation, letters,
scrolling, layout at the edges, clicks, drawing); the input harness drives the real
window through the screen — chrome away, exactly 80×25 cells, live status line and
legend, F10, Alt+letter, a lone Alt, letters inside menus never typed, clicks on titles
and away, emacs keeping Alt, and the chrome and zoom back on leaving. 67 checks.

**Phase 5.2c — dialogs on the text screen. ✅ Done 2026-10-09.** The last third of item
44, which is now complete. Every dialog in the app has a text-mode rendition: message
boxes (and so the unsaved-changes and recovery prompts), Find and Replace, Go To, Word
Count, About, the keyboard reference, Insert Table, Split Cells, Page Setup, Header and
Footer, Picture, Print, text colour and highlight, the right-click menu, and the file
dialogs for Open, Save As, the three exports and Insert Picture. **Print Preview alone
stays graphical** — a preview is a picture of the page, and Word for DOS switched to a
graphics mode to show one too.

*Each dialog decides for itself.* `ITextScreenHost` is asked by every dialog's own
`ShowAsync`: on a text screen it shows its text rendition, returning the same result
record. So every place in the app that opens a dialog — dozens of `MessageBox` calls
included — gets text mode with no change, and each rendition sits in the same file as
its graphical twin, sharing its defaults, validation and wording (Split Cells' "a cell 3
rows tall cannot be split into 2 rows", Page Setup's margin clamping).

*`TextDialog` is a small UI-free toolkit:* labels (literal ones too, so a file name's
underscore is not an access key), fields that select their text on arrival, checkboxes,
radio groups, scrolling lists, scrolling text, CGA swatches, and buttons, in a
double-ruled box with a shadow. Tab and Shift+Tab move; underlined letters jump — with
Alt from anywhere, alone outside a field; a label's letter lands on the field after it;
Enter is the default button and Esc the cancel one; a button can keep the dialog open
(Find Next finds and stays). Characters arrive as text input, so a field gets exactly
what was typed. The dialog is modal: function keys and the menus wait.

*Find was moved out of its window first.* Its logic became `FindSession`, which the
graphical dialog, the text dialog and F3 on its own now share — so they cannot disagree
about what "Match 3 of 12" means — and it is unit tested against a fake document. On the
text screen Find sits at the bottom, so the match it selects stays in view, and F3
repeats the last search with no dialog, reporting on the status line.

*Files without the system picker.* `FileBrowser` lists a directory as DOS listings did —
`[..]`, `[directories]`, then the files the filter allows — and resolves a typed name as
a file here, a path, or a directory to go into. A chosen path reaches the existing
open/save code as an `IStorageFile` (`LocalStorageFile`), so not a line of that code
changed; nothing is created until it is written, and saving over a file asks first, with
No returning to the listing.

*Bugs found and fixed:*
- **Double rules jogged at every cell.** The gap between a double rule's two lines was
  worked out from each cell's pixel-snapped width, which alternates; seen in a
  screenshot, pinned by printing a rendered box's pixels, and fixed by taking line weight
  and gap from the nominal cell size.
- **Access letters vanished in dialogs on the monochrome themes.** They used the bar's
  hotkey colour, chosen to stand out on a bright bar, on a dark dialog. Dialogs have their
  own now.
- **Find's buttons did not fit its box** (seen in a screenshot); it is wider.
- **F-keys could start a command underneath a modal text dialog.** They wait now.

*Verified:* 36 new unit tests — the dialog toolkit (focus, Tab order, access keys, fields,
radio groups, lists, default and cancel buttons, staying open, drawing), `FindSession`,
`FileBrowser` against real temporary directories, popup menus and swatches. The input
harness drives every rendition through the real window and asserts on its effect — a
table the size asked for, a file saved where typed and opened again, the line length
changed by a margin, a header set, a colour applied, a picture resized in proportion — and
that no graphical window opened along the way. 99 checks.

**Phase 5.3 — palette fidelity and the CRT. ✅ Done 2026-10-09.** Item 45.

*Colours are a property of the display, not the document.* `DisplayColourMap` (UI-free,
unit tested) maps a run's colour as it is drawn: on a CGA theme to the nearest of the
sixteen; on a phosphor theme to the phosphor, scaled by the colour's luminance (Rec. 709)
from 45% to full, so black text stays legible and red is dimmer than green, as on a real
monochrome monitor. Highlights become the nearest CGA colour, or a faint wash of phosphor.
The document keeps its colours — saved, exported and printed exactly as chosen — and
switching back to the modern theme shows them again. On the DOS theme the text-colour and
highlight pickers offer only the CGA sixteen, in two rows of eight. Pictures are not
tinted.

*The tube (`CrtOverlay`)* lies over the window on the DOS, amber and green themes:
- **Scanlines** at a pitch in device pixels — six to a character row on the text screen.
- **Glow**: the picture beneath, blurred tightly and screen-blended back.
- **Vignette**: darker towards the corners.
- **Curvature**, on the text screen only: the 80×25 screen bulges like the face of a tube
  and its corners fall away into black. The graphical views stay flat so that a click
  lands where it appears to.

The glow and curvature work on what is already drawn: Avalonia's Skia surface is
snapshotted and drawn back, warped through a 32×24 mesh of textured triangles.
*Decisions:*
- **A mesh, not a pixel shader.** An SkSL runtime effect was tried first and crashed
  Skia's native code in this SkiaSharp version.
- **Whole frames, and a switch.** Drawn over a partial redraw, the snapshot would include
  pixels already warped, so while the effects are on the overlay asks for a whole-window
  redraw each frame. That costs CPU, which is why View > CRT Effects (remembered in
  preferences) can turn the tube off.
- **No flicker or roll**, out of care for photosensitive users.

*Bugs found and fixed:*
- **The vignette lightened the corners.** `SKColors.Transparent` is transparent *white*,
  so a gradient from it to black passed through translucent greys. It now runs from
  transparent black.
- **The glow washed out dark lettering on bright bars.** Its radius and strength are now
  small; a comparison with glow switched off showed the remaining softness comes from
  resampling the curved glass, not from the glow.
- **A first check that amber showed no red passed for the wrong reason**: anti-aliased
  fringes have no blue either. It now looks for the exact red the document holds.

*Not verified:* whether Windows' GPU renderer lends the overlay a surface to snapshot.
If it does not, the overlay falls back to scanlines and vignette only, without glow or
curvature. `LastPath` reports which path ran, but only the headless CPU renderer has been
observed.

*Verified:* 11 new unit tests for the colour mapping. 10 new input checks against the
real window: the modern theme has no tube; DOS shows CGA red rather than the document's
red, and the document still holds its red; amber shows only amber; the draft view takes
the glow path with striped scanlines; the text screen takes the warp path, with black
corners and a lit bar; the tube covers exactly the 80×25 screen; and switching the
effects off leaves the screen flat. 109 checks.

**Phase 5.4 — typewriter sounds. ✅ Done 2026-10-09.** Item 46, and with it Phase 5 and
Tier 4 are complete.

*Synthesised, not recorded* (`TypewriterSynth`, UI-free and unit tested). A key is a
burst of decaying noise for the crack of the typebar, damped sines for the thump of the
platen and the ring of the metal, and a second, softer click as the typebar falls back.
The space bar has no typebar: a duller thump and the escapement's tick. Backspace is two
light ticks. Return is the line-feed ratchet, the carriage sliding home (filtered noise
with the escapement chattering under it), and the thud as it lands. The bell is a
fundamental at 2,350 Hz with three inharmonic partials, the higher ones dying first. No
recording means nothing to license. Every sound comes in variants (eight for a key), and
`TypewriterBank` never plays the same one twice running — one sample repeated is what
makes synthetic typing grate.

*What makes a sound:* only keys a typewriter has — characters, the space bar (and Tab),
Backspace and Delete, Return — and only when typed. The editor raises `Typed`; WordStar's
^H, ^G and ^M report themselves the same way. Arrow keys, Ctrl commands, paste, undo and
replace-all are silent.

*The margin bell* rings once a line, as the character just typed takes the line within
eight characters of its end — measured from the line's own wrap width, with the typed
character's width standing for a character's, so it works in proportional fonts, in
table cells and on the text screen alike. It rings only at the end of a line, where a
carriage would be; typing in the middle of a paragraph does not ring it.

*Playback (`WaveOutSoundOutput`)* uses Windows' waveOut API through P/Invoke: it is in
every Windows and needs no package, and Avalonia has no audio. Six voices (separate
devices), so a keystroke never cuts off the bell or the carriage return; when every
voice is busy the oldest is taken. Samples are rendered and devices opened on a
background thread, and the device is opened only when sounds are first turned on — with
sounds off, as they are by default, SharpWriter never touches the audio device. Any
failure (no device, no winmm) means silence, never an error. Elsewhere than Windows,
sounds are silent.

*Decisions:*
- **Off by default.** A program that makes noise unasked is a rude one. The setting is
  remembered.
- **Peaks well below full scale** (the bell's lowest, since a sustained tone sounds louder
  than a click of the same peak): these play under whatever else is playing.

*Bugs found and fixed:* the return's first ratchet tooth, jittered in time, could land
before the buffer started — caught by the unit tests' first run as an
`IndexOutOfRangeException`.

*Not verified:* how it sounds. The harness checks which sounds keystrokes produce and
that waveOut opens (in about 100 ms here), and the tests check pitch, length, loudness,
variety and clean endings — but nothing was played aloud while building it. The harness
writes every sound, and a typed line with its bell and return, to `sounds/*.wav` for a
person to listen to. waveOut's latency (often tens of milliseconds) is also unmeasured.

*Verified:* 28 new unit tests — loudness without clipping, silence at the end (no click as
a buffer stops), determinism, distinct variants, lengths, the space bar duller than a key
(fewer zero crossings), the bell's energy at its pitch (Goertzel), the bank never
repeating, and when the margin bell rings. 9 new input checks against the real window:
silent by default; on through the menu; a typed letter, space, Backspace and Return each
make their own sound; motion, Ctrl commands and untyped edits are silent; the bell rings
exactly once, eight characters before the end of a 65-column text-mode line, and at
most once a line in wrapping prose; WordStar's ^H and ^M sound and ^S does not; and
silence again when switched off. 118 checks.

**Phase 6 — importers, then the installer** (requested 2026-10-08; decided 2026-10-09).

The installer is to offer SharpWriter as a way to open `.docx` and `.rtf`, and SharpWriter
cannot read either: Open treats any file that is not `.swdoc` as plain text, so an RTF
shows its control words and a DOCX shows zip bytes. The importers come first.

- **6.1 RTF import** — ✅ done 2026-10-09; see below.
- **6.2 DOCX import** — ✅ done 2026-10-10; see below.
- **6.3 Opening from the command line** — ✅ done 2026-10-10; see below.
- **6.4 the installer** — ✅ done 2026-10-10; see below. Decided beforehand:
  - **Inno Setup.** Chosen over WiX, MSIX and Velopack because it alone does the three
    harder requirements below without workarounds. MSIX and Velopack install per-user
    only, and MSIX deletes the app's AppData on uninstall; WiX can do both scopes and an
    uninstall prompt only awkwardly.
  - **Framework-dependent**: .NET 8 Desktop Runtime is required, not bundled; the
    installer checks for it and offers the download.
  - **Per-user or per-machine is the installer's choice**, asked at install time.
  - **`.swdoc` is registered** as SharpWriter's own, with an icon; **`.docx` and `.rtf`
    are offered** under Open With, without taking over their default program.
  - **Signed** — with a self-signed certificate for now, so the signing step works end
    to end; SmartScreen will still warn until a real certificate replaces it. The
    certificate is a build parameter, never committed.
  - **Uninstall asks** whether to remove settings, autosave and the user dictionary in
    `%APPDATA%\SharpWriter`, and keeps them unless told otherwise.
  - Windows only, since printing and spell check are Windows-only.

**Phase 6.1 — RTF import. ✅ Done 2026-10-09.**

*What is read (`Import/RtfImporter`, UI-free):*
- text in any Windows code page, by document or by font, plus `\u` Unicode with its fallback skipped;
- character formatting, with the group restoring it as the specification says;
- paragraph alignment, indents, spacing and line spacing;
- named styles that SharpWriter also has (Heading 1 and so on);
- lists of both kinds: the old `\pn` form, and Word's `\listtable` with `\ls`/`\ilvl`;
- tables, with column edges gathered from every row into one grid, cells merged across (`\clmgf`/`\clmrg`, or one wider cell as Word writes it) and down (`\clvmgf`/`\clvmrg`), header rows, shading, borders and padding;
- PNG and JPEG pictures, hex or `\bin`, sized from their own headers;
- headers and footers, into their three slots split at the tabs, with `\chpgn` and PAGE/NUMPAGES fields kept as `{page}` and `{pages}`;
- `\titlepg`.

Black is read as "automatic", which is how writers (SharpWriter's own export included) say "follow the theme".

*What is left out quietly*, rather than shown as noise: comments (read since 16.4, with tracked changes), drawing shapes and floating frames, metafile pictures (Word pairs them with a PNG, which is the one kept), hidden text, page and section breaks (as paragraph breaks), and first-page-only headers. Page size and margins are SharpWriter preferences rather than part of the document, so they are not read.

*Whatever the name says, the content decides:* RTF in a file called `.doc`, as Word has long saved it, opens as RTF.

*Opening and saving.* Open reads the file's bytes: a `.swdoc` is native, RTF inside is RTF, anything else is text (in its byte-order mark's encoding, UTF-8 otherwise). Save writes a file back in the format its extension names, so an opened RTF is saved as RTF — after asking, once per document, **"Keep RTF / Save as #Writer / Cancel"**, since what the importer could not read is not in the saved file. Save as #Writer goes to Save As with the same name as `.swdoc`. Save As now offers RTF too. Before this, saving a document opened from an `.rtf` wrote plain text into it.

*Bugs found and fixed:*
- **Nested list levels never reached an RTF file.** The exporter wrote every list paragraph as a single-level list; nested items now carry `\pnlvlN`, and the importer tells a bullet from a number by whether a numbering style is named.
- **Highlights inside table cells were not exported.**
- **Word's header came back empty**: Word writes an empty left-page header before the real one, and the first was kept. The all-pages or right-page variant now wins.
- **A test's `荤` arrived in the file as the character U+8364.** It was the editing tool, not the importer; the test lines are now written with the escape intact.

*Verified:*
- 46 new unit tests (610 in all): hand-written RTF for each feature, broken files (unbalanced braces, truncation, bad hex, absurd numbers, a `\bin` longer than the file) that still open, and **RTF saved by Microsoft Word itself**. That document — styles, both kinds of list with a nested level, a merged table, a picture with its metafile fallback, header, footer, Unicode — was built through Word's object model and saved as a fixture, so the check runs without Word.
- The export harness exports SharpWriter documents to RTF and reads them back: 37 checks, run by run and field by field.
- 9 new input checks against the real window: opening an `.rtf` and a `.doc` that is RTF; the keep-format prompt; Cancel leaving the file untouched; Keep writing RTF with the edits; not asking again; asking afresh for the next document; and Save as #Writer.

*Not verified:* RTF from writers other than SharpWriter and Word (LibreOffice, WordPad's older files, macOS TextEdit). The importer follows the specification and ignores what it does not know, but has only been tried against those two.

**Phase 6.2 — DOCX import. ✅ Done 2026-10-10.**

*Formatting is resolved, not just read* (`Import/DocxImporter`, UI-free, on the Open XML SDK that export already used). In a Word document almost nothing is direct formatting: a run's font is in the theme, its size in the document defaults, a heading's look in its style and the style that is based on, a list item's indent in the numbering part. Each run and paragraph is resolved through Word's chain to what Word would show:
- document defaults (Word's own 10pt when there are none);
- the paragraph style and everything it is based on;
- a character style;
- direct formatting;
- theme fonts from the theme part.

A direct "off" (`<w:b w:val="0"/>`) beats a style's "on".

*What is read:*
- text;
- every character format — highlights named (`w:highlight`) or shaded (`w:shd`, which is how SharpWriter's export writes them);
- alignment, indents and spacing, with exact line spacing turned into a multiple of the text;
- named styles SharpWriter also has;
- lists, taking their kind from their level's number format;
- tables:
  - widths from the grid;
  - `gridSpan` and `vMerge` merges, and rows that start late (`gridBefore`);
  - nested tables flattened into their cell;
  - header row and shading;
  - borders and cell margins from the table or its style;
- pictures, inline or floated: square, tight and through wrapping float to the side the anchor names, while other wrapping sits in the line;
- old VML pictures;
- the header and footer, with PAGE and NUMPAGES fields, simple or complex, kept as `{page}` and `{pages}`;
- `titlePg`.

*Text that is read through, and text that is not:*
- Read through: links, content controls and custom XML.
- Tracked changes show as accepted: insertions are kept and deletions are gone.
- A field shows its result, not its instruction.
- A line break starts a new paragraph with the same formatting, as with RTF.

*Left out quietly:* hidden text, comments (read since 16.4, with tracked changes), text boxes and shapes, pictures in formats nothing here draws (EMF, WMF, TIFF, SVG — Word pairs SVG with a PNG, which is kept), page size and margins, first-page-only headers.

*List indents follow Word's precedence:* a list item's own indent, else its level's, else its style's. That is then stored as what the item sits beyond its level, because the model adds a level's indent where Word replaces it.

*Opening and saving:*
- `.docx` is recognised by content: a zip package with `word/` parts.
- Save writes DOCX back after the same once-per-document question as RTF.
- Save As offers DOCX.
- Open's filter lists Word and RTF documents together.
- **Word 97-2003 `.doc` files and password-protected documents** (both compound files) are refused with that reason. They used to open as a screenful of binary.

*Bugs found and fixed:* **an indented list item was exported to DOCX in the wrong place.** The exporter wrote only the item's own indent, which in Word *replaces* the level's. It now writes the whole indent with the marker's hang. The round trip caught this.

*Verified:*
- 40 new unit tests (650 in all):
  - DOCX packages built by hand to test each rule: inheritance, toggles, character styles, highlights, revisions, fields, links and content controls, breaks, numbering and the indent precedence, merged, late-starting and nested tables, inline and floating pictures for each wrap, unsupported pictures, header and footer fields with and without results, and what is not a Word package;
  - **a .docx saved by Microsoft Word**, made through its object model and kept as a fixture: theme fonts, default sizes and spacing, heading style, lists with a nested level, a merged table with a shaded repeating header, an inline picture and a picture floated right, and a header and footer.
- The export harness's round trip now runs for both formats: 40 RTF and 42 DOCX checks, including the indented list item and the floated picture.
- 3 new input checks (130 in all): a `.docx` opens formatted; saving asks to keep DOCX and writes it with the edit; a Word 97-2003 file is refused with its reason.

*Not verified:* DOCX from writers other than SharpWriter and Word (LibreOffice, Google Docs, Pages). They write the same standard, but none has been tried.

**Phase 6.3 — opening from the command line. ✅ Done 2026-10-10.** `SharpWriter.exe <file>` opens the file. That is how Windows opens a double-clicked document, or one chosen under Open With, so the installer's file associations now have something to point at.

- **Which argument:** `CommandLine` (UI-free, unit tested) takes the first argument that is not a `--switch`, strips stray quotes, and resolves a relative path against the directory SharpWriter was started in.
- **One opening path:** opening goes through the same path as Open Recent, so every format SharpWriter reads works, and a missing or unreadable file gets a message rather than an empty window.
- **Then recovery:** autosave recovery is still offered after the file opens. Recovering only ever replaces a document that is unmodified, so nothing is lost in either order.
- **Separate windows:** each double-click starts its own SharpWriter, as Notepad does. Autosave snapshots are already per session, so two windows cannot overwrite each other's.

*Verified:* 6 new unit tests (656 in all) — no arguments, full and relative paths, switches, quotes, extra files. 3 new input checks (133 in all): a window started with an RTF opens it formatted and unmodified, and one started with a missing file says so over an empty document. The real executable was not launched with an argument, because that opens a window on the desktop. The path from `Main` to the window is Avalonia's own `desktop.Args`.

**Phase 6.4 — the installer. ✅ Done 2026-10-10.** Phase 6 is complete.

`installer\` holds everything; its README covers building, signing, what is installed and uninstalling.

*The pieces:*
- `SharpWriter.iss`, the Inno Setup script;
- `build-installer.ps1`, which publishes the app framework-dependent for win-x64, signs it, and compiles the installer;
- `sign.ps1`, which signs with Windows' own `Set-AuthenticodeSignature`, so no Windows SDK is needed, and fails if the signature did not take;
- `new-test-certificate.ps1`, which makes the self-signed test certificate in `Cert:\CurrentUser\My`;
- `make-icon.ps1`, which drew SharpWriter's first icon: "#W" on DOS blue with an amber cursor bar, drawn separately at each size. The icon is now the executable's, the window's, and `.swdoc`'s.

*How the decisions came out:*
- **Per-user or per-machine:** `PrivilegesRequired=lowest` with the override dialog. Per-user is the default and needs no rights; "for all users" asks for them. Registry entries go under `HKA`, so they follow the choice.
- **.NET required, not bundled:** setup looks for `Microsoft.NETCore.App` 8 or later — the only framework the app uses — in Program Files and under `DOTNET_ROOT`. If it is missing, setup offers the download page and stops. The app now has `RollForward=Major`, so it also runs on a later .NET.
- **File types:**
  - `.swdoc` is registered with its icon and an open command that passes the file (Phase 6.3 made that work);
  - `.docx` and `.rtf` get `OpenWithProgids` entries, leaving the default alone;
  - #Writer is registered under `Applications` with its supported types.
- **Uninstall asks**, default No, before removing `%APPDATA%\SharpWriter`. A silent uninstall keeps it unless given `/REMOVEUSERDATA=yes`.

*Found and fixed in the test install:* uninstalling left empty `.docx` and `.rtf` keys in the user's registry. The uninstaller now removes those keys when nothing else is in them.

*Verified,* with the user's agreement, on this machine:
- **Setup and certificate:** Inno Setup 6 was installed for the user with winget, and the self-signed certificate was created in their store.
- **Build:** the installer builds both signed and unsigned. The executable, the installer and the uninstaller each carry the certificate's signature, reported as `UnknownError` (an untrusted root), as a self-signed one should be.
- **Install:** a silent per-user install into a scratch folder with `/NOICONS` installed 43 files. It registered `.swdoc` (open command and icon), the Open With entries and the `Applications` entry, plus a per-user uninstall entry. Word stayed the default for `.docx` and `.rtf`, and no Start-menu entry was made.
- **Uninstall:** a silent uninstall removed the folder, every registry entry (after the fix above) and the uninstall entry. It left `%APPDATA%\SharpWriter` exactly as it was.

*Not verified:*
- **The installed app running:** that would put a window on the desktop. The published output is the same build the harnesses exercise, with the native libraries present and the runtime configuration as intended.
- **Interactive pages:** the wizard's pages and the uninstall question were not clicked through (a silent run takes the defaults).
- **Setups the test machine lacks:** the missing-.NET path (it has .NET 8 and 10); a per-machine install, which needs administrator rights.
- **Code signing for real:** that needs a real certificate.

**Phase 7 — what was deferred** (started 2026-10-10). The order chosen with the user:
- **7.1 housekeeping** — ✅ done 2026-10-10; see below.
- **7.2 floated pictures in RTF export** — ✅ done 2026-10-10; see below.
- **7.3 sections** — 7.3a (sections, page setup and headers per section) ✅ done
  2026-10-10, and 7.3b (newspaper columns) ✅ done 2026-10-11; see below.
- **7.4 splitting a band of table rows taller than a page** — ✅ done 2026-10-11; see below.
  **Phase 7 is complete.**

**Phase 8 — four smaller deferred items** (started 2026-10-11), in this order:
- **8.1 repeating header rows** on each page a table continues onto — ✅ done 2026-10-11; see below.
- **8.2 restarting page numbers per section**, set in the Header and Footer dialog — ✅ done 2026-10-11; see below.
- **8.3 column breaks and page breaks** (Insert > Column Break; Insert > Page Break,
  Ctrl+Enter — page breaks were added because they share the mechanism, and DOCX/RTF
  page breaks were being lost on import), and **a line between columns** — ✅ done 2026-10-11; see below.
- **8.4 tight and through picture wrapping, and floating pictures inside table cells** — ✅ done 2026-10-11; see below.
  **Phase 8 is complete.**

Still deferred after those, in no order: IME composition; a Word-for-DOS keymap; Hunspell spell check off Windows;
PDF picture placement (QuestPDF's limits); incremental layout for long documents; nested
tables; printing off Windows, and vector printing.

**Phase 7.1 — housekeeping. ✅ Done 2026-10-10.**
- `SharpWriter/ExportHelper.cs.bak` and `.backup-pretheme/` deleted. Both were untracked
  leftovers from before the theme work, and `.gitignore` no longer names the folder.
- `.kiro/spec.md` and `project.json`, written by another tool for the first prototype,
  described AvaloniaEdit and a "future" list that has all been built. They now summarise
  the current app and point here.
- README: the "No DOCX import" limitation became what importing leaves out.
- `build.bat`: asks for the .NET 8 SDK *or newer*, and points to the installer.
- Here: Phase 5 is marked done, and the housekeeping list is brought up to date.

**Phase 7.2 — floated pictures in RTF. ✅ Done 2026-10-10.**

*Export.* A floated picture is written the way Word writes one: a drawing shape (`\shp`).
- Its `\*\shpinst` gives the size (`\shpleft`…`\shpbottom`), positioning against the column and the anchor paragraph, and square wrapping on both sides (`\shpwr2\shpwrk0`).
- Its properties (`\sp{\sn …}{\sv …}`) give the alignment (`posh` 1 left, 3 right), the gap on the text side (`dxWrapDist…`, 9pt), and the picture itself (`pib`, the same `\pict` an inline picture gets).
- A `\shprslt` repeats the picture inline for readers that do not know shapes, so those still show it, just not floated.

An inline picture is unchanged.

*Import.* The RTF importer had skipped `\*\shpinst` as an unknown destination, so a floated picture — Word's or now SharpWriter's — vanished on reopening. It now reads a shape:
- its wrap and side (`\shpwr`, `\shpwrk`), its bounds, and its properties;
- the picture inside `pib`.

Wrapping square, tight or through floats the picture to the side the shape names, from its wrap side or else its alignment; any other wrapping puts the picture in the line. The shape's bounds give its size. A shape with no picture — a text box, a line — is left out, and the `\shprslt` fallback is never read as a second picture.

*Verified:*
- **Word reads the export.** Word, through COM and hidden, opened the export harness's RTFs.
  - Floated left and right: one floating picture shape and no inline picture each, square-wrapped on both sides, aligned left or right in the column, at the exported size, with the 9pt gap on the text side.
  - Not floated: one inline picture.
- **Word's own floating RTF.** The RTF fixture was regenerated from the same document as the DOCX fixture, so it now holds Word's own floating picture (plus the shaded header row). It reads as a float on the right, with exactly two pictures, not four.
- 9 new unit tests (665 in all): each wrap and side, shape size, the fallback not doubled, a text box left out.
- 4 new export checks (131 in all): the shape and its side in the RTF of each float, and the RTF round trip now includes a float.

*Not verified:* LibreOffice and WordPad reading the shape, and its fallback.

*A Word quirk met on the way:* Save As from hidden Word, on a document it had opened read-only, spun without finishing. Opening and inspecting worked; the regenerated fixture was saved from a new document instead.

**Phase 7.3a — sections. ✅ Done 2026-10-10.** A document can now have more than one kind of page: each section has its own paper, orientation, margins, header and footer.

*Decided with the user first:*
- **Page setup belongs to the document**, per section, as in Word. It was a preference shared by every document. The preference is now only the page *new* documents start with, changed when Page Setup's "Make this the default for new documents" is ticked. Until now, any change to page setup quietly became everyone's default.
- **Two kinds of break**: next page, and continuous.
- **Columns are 7.3b**, with a QuestPDF upgrade for columns in PDF.

*The model* (`Model/Section.cs`).
- **Where a break lives.** A section ends at a paragraph mark, as in Word: `ParagraphFormat.SectionEnd` holds the properties of the section that mark ends — page, header, footer, links, and how the next section begins. The last section's are the document's own (`TextDocument.FinalSection`); `Header`, `Footer` and the new `PageSetup` on the document are that section's. So a break is no extra character, and offsets still index `GetText()`.
- **Edits and undo.** `Replace` gives every rebuilt paragraph the section end of the mark it ends with. Deleting a break's mark deletes the break; undo's fragment brings it back with its properties. Enter inside a break's paragraph leaves the break at its end. New marks — typed, pasted text, Enter — never carry one.
- **Where a break cannot go.** A break cannot end inside a table, or on the last paragraph.
- **Header and footer links.** A header or footer can be "the same as the previous section's" (`HeaderLinked`/`FooterLinked`), Word's Link to Previous. `Sections()` follows the links.
- **The file.** `.swdoc` saves the last section's page and links; earlier sections ride on their marks. An older file opens with the default page.

*The editor.*
- **Page view.** Each section has its own sheet. A next-page break starts a new sheet of the new section's size; a page nothing has been put on yet is reused, so no blank page appears. A continuous break carries on down the same page when the sheets agree. Sheets of different sizes stack down one desk, centred on the widest. Each paragraph wraps to its own section's column, tables included. Each page shows the header and footer of the section that began it, and "not on the first page" means each section's first page.
- **Text mode.** Each section keeps its own line length, and a page that begins a section says so in its break row.
- **Draft view.** Draft view has no pages, so a break is drawn as Word draws it: a dotted double rule across the column, labelled "Section Break (Next Page)" or "(Continuous)".

*The window.*
- **Insert > Section Break** gives Next Page and Continuous; it ends the section at the caret, as one undo step.
- **Page Setup** applies to *This section* or the *Whole document* when there is more than one section.
- **Header and Footer** edits the caret's section, says which ("Section 2 of 3"), and from the second section on offers "Same as previous section" for each part.
- **The status bar** counts sections once there are several ("Sec 2/3").
- Page setup changes now mark the document modified, since they are saved with it.

*Printing and preview.* Each sheet prints at its own section's size and orientation. Print preview shows the document's own pages. Both used to take one page setup and apply it to a second editor sharing the same document — which, with sections, would have overwritten a section's page.

*Export and import.*
- **DOCX.** Each section ends in a paragraph whose `w:pPr` carries its `w:sectPr` — size, margins, `w:type` continuous, `w:titlePg`, header and footer references — and the last section's is the body's. A linked header writes no reference (Word's inheritance). An unlinked empty one points at an empty part, so it is not inherited.
- **RTF.** `\paperw`… gives the document's page. Each section opens with `\sectd`, its `\sbk…`, `\pgwsxn`…, `\titlepg` and its header and footer groups. A section's last paragraph mark is `\sect` in place of `\par`, as Word writes it.
- **PDF.** One QuestPDF page block per run of sections that can share pages. A continuous break into a different page or furniture starts a new page there, since QuestPDF cannot change them part way down.
- **Tables.** Tables in all three formats are sized to their own section's column, not a fixed default page.
- **Importers.** Both read all of it back, matching paper sizes to the standard names and keeping a size that is not standard as its own. A section with no header or footer of its own is linked, as both formats mean it.

*Bugs found and fixed:*
- **PDF export always showed the header on the first page**, ignoring "not on the first page". It now uses QuestPDF's `SkipOnce`.
- **The input harness left an empty folder in %TEMP% on every run**, its last delete defeated by a handle still open; it now collects and tries again.
- **A race in the new input check:** it reopened a document before its asynchronous save had finished, and was made to wait for the file.

*Verified:*
- 23 new unit tests (688 in all):
  - the model's rules: finding sections, links, breaks surviving and dying with their marks, undo, Enter, pasting, the file;
  - each importer on hand-built RTF and DOCX;
  - **a three-section document built and saved by Microsoft Word**, as DOCX and as RTF, kept as fixtures. It imports with every page, link and first-page setting.
- **Word reads SharpWriter's sections back.** Word (COM, hidden, with permission) opened SharpWriter's three-section DOCX and RTF and reported, for each section:
  - the page size, orientation and left margin that were written;
  - the continuous start;
  - the header and footer links;
  - "different first page".
- 14 new layout checks, with the layout baseline unchanged: page sizes per section, next-page and continuous breaks (and a continuous one onto a different page), headers per section, links, first pages, the draft rule, text-mode line lengths, inserting and undoing a break, print sizes per page.
- 9 new input checks against the real window: the menu, the status bar, Page Setup for one section and for all, making a default, the linked header, saving and reopening, a new document on the default page.
- 13 new export checks: three-section round trips through RTF and DOCX, Open XML validation, and PDF page sizes per section.
- Pictures of page view and draft view with sections, and of both dialogs, were looked at.

*Not verified:*
- **Printing to a real printer.** Each page now takes its section's paper by name, and drivers may differ.
- **Interactive dialogs.** The graphical dialogs were rendered, not clicked through; the text-mode ones were driven.

*Known limits:*
- Page numbering runs on through the whole document; there is no restart per section. *Fixed in 8.2.*
- Odd- and even-page breaks were left out, by decision. *Done in Phase 27.*
- Text mode shows a continuous break only by the change of line length.
- A section's page setup and header changes sit outside undo, as page setup always has. *Fixed in 9.2.*

**Phase 7.3b — newspaper columns. ✅ Done 2026-10-11.** Item 7.3 is complete.

*Columns are part of the page setup*: `PageSetup.Columns` and `ColumnSpacing`, half an inch by default. That puts them where they already have everything they need:
- per section, edited in Page Setup with "This section / Whole document";
- saved in `.swdoc`;
- handed to layout and to every exporter.

`Sanitized` holds columns to between one and nine, and no narrower than half an inch.

*The editor.*
- **How text flows.** Text fills a *slot*: one column of the current section, from where the section starts on the page to the foot of the text area. It fills one slot after another, then moves to the next page. A table row, a float and its anchor each move to the next column whole, as they did to the next page.
- **Single column unchanged.** With one column the slot is the whole text area, exactly as before — the layout baseline did not move.
- **Continuous breaks.** Into or out of columns, a continuous break starts the next section below the previous one's text on the same page. A multi-column section's columns are first *balanced*, as Word does. Every column is one width, so lines are moved rather than re-wrapped: the shortest height that lets them fill the columns in order is found by halving. A page holding a table or float in that section is left unbalanced, since those cannot simply be moved.
- **Floats.** A floating picture now narrows only the column it is in.
- **Views.** Text mode lays columns on whole cells, with at least one cell between them. Draft view shows no columns, as Word's does not.
- **Page Setup** gains Columns and Spacing, in both renditions, and the area readout says "in 2 columns of 3 in". The graphical thumbnail shows the gaps.

*Export and import.*
- **DOCX** writes `w:cols` with the count and space.
- **RTF** writes `\cols`/`\colsx`, per section.
- **Importers.** Both read columns back — RTF taking its default half-inch gap where `\colsx` is missing, and `\sectd` resetting them.
- **PDF.** Columns use QuestPDF's `MultiColumn`. Sections that differ only in columns now share a PDF page: a one-column introduction, a two-column body and a one-column ending sit on one page, the body balanced (`BalanceHeight`) when another section follows — as in the editor.

*QuestPDF, upgraded from 2024.3 to 2026.9.1* (for `MultiColumn`, as agreed). Its one breaking change: since 2026.9 it ignores system fonts and stops on a missing font. A word processor needs both, so the exporter turns system fonts on and lets a missing font fall back (`UseSystemFonts`, `ThrowOnMissingFontFamilies = false`). Every PDF check passes on the new version, and a page was rendered and looked at.

*The licence, unchanged and worth knowing.* The exporter has always declared QuestPDF's Community licence, which is free only for organisations under $1M annual revenue.

*Verified:*
- 8 new unit tests (696 in all): column widths, the clamping, the file, both importers.
- 12 new layout checks, with the baseline unchanged:
  - text running down the first column and then the second, every line inside its column;
  - the second column full before the next page;
  - three columns;
  - a continuous break keeping three sections on one page, the columns starting below the introduction and balanced to within a line, the ending below them at full width;
  - draft view at full width;
  - text-mode columns on whole cells;
  - a float narrowing only its own column;
  - a table at the column's width.
- 1 new input check (143 in all): columns set through the text-mode Page Setup for the caret's section only, saved and reopened.
- 1 new export check (141 in all), plus columns in both section round trips: one, two and one column sharing a single PDF page.
- **Word reads the columns.** Word (COM, hidden, with permission) opened SharpWriter's three-section DOCX and RTF and reported two columns with a 27pt gap in the second section, and one elsewhere.
- Looked at: the balanced page and text-mode columns from the layout harness, the PDF page rendered by Windows' own PDF renderer, and the Page Setup dialog.

*Found on the way:* the new input check first typed a digit as text without its key going down. The text screen's guard against a letter arriving twice after an Alt key swallowed it — correctly, since a real keyboard always sends the key first. The check now sends a real key.

*Not verified:* printing columns on a real printer (they print as the page view lays them out).

*Known limits:*
- Columns are equal widths, with no line between them and no column break. *Line and column break added in 8.3; unequal widths in 9.4b.*
- The last page of a document, or of a section ending in a next-page break, is not balanced; Word does not balance there either.

**Phase 7.4 — rows taller than a page. ✅ Done 2026-10-11.** The last item of Phase 7's agreed order; Phase 7 is complete.

Rows are still placed whole wherever they fit: a row, or the band of rows a merged cell ties together, that fits on a page moves to the next one rather than being cut. Before, a band taller than a *whole* page ran off its bottom. Now it runs on across pages, as Word lets a row do.

*How* (`SplitTableBand`).
- **Cutting.** The band is laid out down one strip from the cell lines already formatted for it. Cuts fall where each page's room ends: the first after what is left of the current page (it starts there if a line fits), then every full page.
- **No line is cut.** A line that would cross a cut starts the next piece, below the cell's top padding, and its row grows to hold it. Rows are settled top to bottom, each from the final position of those above, so the rows below move down with it.
- **Cell boxes.** A cell crossing a cut is drawn as a box on each page, borders and all, as Word draws it.
- **Placing the pieces.** The pieces go into successive slots through the same step as everything else, so columns are respected too.
- **Text order.** The lines are added in the band's own order, not piece by piece. Finding the line for an offset scans `_lines` in order, and the first attempt, adding them piece by piece, left the caret unable to reach the later pages (the checks below caught it).

*PDF* needed nothing new: QuestPDF already runs a tall cell on across pages, and a check now proves it does (24 pages, looked at). DOCX and RTF leave it to the reader, which splits rows by default.

*A comment corrected:* `TableFormat.HeaderRow` claimed the header row repeats on each page a table spans. Word does repeat it, from the DOCX and RTF marks, but SharpWriter's page view and PDF never have; the comment and the README now say so.

*Verified:*
- 15 new layout checks, with the baseline unchanged. For a single tall row and for rows tied by a tall merged cell:
  - the cell runs on across pages;
  - no line falls outside its page;
  - every character is on some page, in order;
  - a box on each page;
  - the text after the table follows the last piece;
  - the caret reaches the later pages.

  Also: the short cells beside a merged tall one stay at the top; a row that fits is still kept whole; and the same on the text screen. A picture was looked at.
- 1 new export check: a cell of 900 sentences exports to a 24-page PDF.

*Known limits:*
- Header rows are not repeated on the pages a table continues onto (Word repeats them from the exported files). *Fixed in 8.1.*
- A band starting partway down a page within a multi-column section that began partway down the page assumes later columns are full height.

**Phase 8.1 — repeating header rows. ✅ Done 2026-10-11.**

A table's header row is now repeated at the top of each page it continues onto, and of each column in a multi-column section. This works in page view, on the text screen, in print and print preview, and in PDF. Word already repeated it from the DOCX and RTF marks.

*How.*
- **Placement.** Where a band of rows starts a fresh page or column partway through a table, `ArrangePages` first places row 0 there again (`RepeatedHeader`, `PlaceTableBand(…, repeat: true)`), then the band below it.
  - A row taller than a page gets the header above each later piece. Its cuts allow for it: every page after the first has the header's height less room.
- **The copies are drawn only.** Their lines go to a separate `_repeatedLines` list, which is drawn and printed but never hit-tested or searched for the caret.
  - The header's text still lives once, in row 0, and `_lines` stays in text order.
  - A click on a repeated header lands on the nearest real line.
  - Repeated copies never show the selection, which is of row 0 itself.
  - The cell boxes carry a `Repeat` flag.
- **When it is not repeated.**
  - If a merged cell ties row 0 to the rows below, repeating it would cut that cell.
  - If it is taller than half the page, it would crowd out everything else. Word repeats it regardless, and can end up with pages of nothing but header.
  - Draft view has no pages, so nothing repeats there.
- **PDF.** Row 0 goes in QuestPDF's `table.Header`, which QuestPDF repeats itself, on the same terms. The body's rows are renumbered beneath it.

*Fixed along the way:* PDF header shading filled only the area inside the cell padding, leaving a white frame. It now fills the whole cell, as on screen.

*Verified:*
- **24 new layout checks**, with the baseline unchanged.
  - In page view and on the text screen:
    - the header is repeated, both cells, at the top of each later page, and not on the first;
    - the repeated text is the header's;
    - the header's own text is placed once;
    - later rows start below the copy;
    - no line falls off its page;
    - a click on a copy lands somewhere real;
    - the caret in the header goes to the first page.
  - Nothing is repeated without a header row, or when a merged cell ties the header to row 1.
  - A row taller than a page has the header above each later piece, and still places every character in order.
  - In two columns, the header heads the second column too.
  - A picture was looked at.
- **1 new export check:** an 80-row table with a header row exports to 4 PDF pages. Page 2 was rendered with Windows' PDF renderer and looked at: the header is there, shaded.

*Known limits:*
- Only row 0 can be a header row. Word allows several consecutive rows. *Fixed in 9.4a.*
- On a page where a float pushes the table down from the top, the header is not repeated.

**Phase 8.2 — restarting page numbers per section. ✅ Done 2026-10-11.**

A section can now restart its page numbers at any number from 0 to 32767, as Word allows, or carry on from the section before.

*Where it is set.* The Header and Footer dialog has a new "Page numbers" row. It offers "Continue from previous section" or "Start at [n]", for the section the caret is in, next to the {page} field the numbers feed. The first section's first choice reads "Begin at 1", since there is nothing to continue from. The text screen's version has the same row.

*How.*
- **The model.** `SectionFormat.PageNumberStart` holds the start number; null means carry on. It is saved with the section in the .swdoc file.
- **The count.** `PageNumbering.Number` gives each page its number. It counts on from the page before, except that a restarting section sets the number of the first page that belongs to it.
- **Continuous breaks.** A section that begins partway down a shared page restarts on its first page of its own, because the page number belongs to the page.
- **{pages}** is still the whole document's page count, as Word's NUMPAGES is.
- **DOCX** writes `w:pgNumType w:start` and reads it back. The page-number format attribute is ignored.
- **RTF** writes `\pgnrestart\pgnstarts N` and reads them back. `\pgnstarts` without `\pgnrestart` carries on, as in Word.
- **PDF.**
  - The content of each stretch of numbering is marked as a named QuestPDF section, and {page} counts within it (`PageNumberWithinSection`, offset by the start).
  - A continuous break into a restarting section starts a new PDF page, as one into a different page or header already did, because the count has to begin on a page of its own.
  - A document with no restarts writes plain page numbers, as before.

*Verified:*
- **8 new unit tests** (`PageNumberingTests`): the count, including a first section starting at 5, a restart at 0, and a section with no page of its own; the file round trip on both kinds of section, with nothing written when unset; RTF and DOCX import.
- **7 new layout checks**, with the baseline unchanged. The footers read 1–6 without restarts; 1 2 1 2 3 4 with the second section restarting; 10 11 12 13 0 1. A continuous section restarts on its own first page, not the one it shares. A restart set through the editor renumbers the pages, and continuing again puts the old numbers back. {pages} counts every page.
- **Export.** The DOCX and RTF section round trips now carry restarts (1, then 7), and the DOCX still validates. An 8-page, 4-section PDF was rendered with Windows' PDF renderer and its footers read: 1 2 1 2 3 4 20 21, which shows a stretch of numbering carrying across two QuestPDF page sets.
- **Dialogs.** The input harness ticks Start at in the text-screen dialog on the second section, then saves and reopens the file: the restart is on that section only, and is kept. The chrome harness rendered the graphical dialog and checked its states.
- **Checked in Word 2026-10-13** (see "Checked in Word" after 9.7c). Word reads the DOCX and RTF section round trips as restarting at 1 and at 7.

*Known limits:*
- Numbers only. There are no roman numerals or letters, and Word's number format is dropped on import. *Fixed in 9.3.*
- Section properties are outside undo, like page setup. *Fixed in 9.2.*

**Phase 8.3 — page and column breaks, and a line between columns. ✅ Done 2026-10-11.**

*Page and column breaks.*
- **Inserting.** Insert > Page Break (Ctrl+Enter) and Insert > Column Break (Ctrl+Shift+Enter), as in Word. Page breaks were added alongside column breaks with the user's agreement: they share the mechanism, and DOCX and RTF page breaks were being lost on import.
- **Where they go.** A page break moves what follows to the top of the next page, past any columns left on this one. A column break moves it to the next column, or to the next page from the last column. In one column, a column break is a page break, as in Word.
- **The model.** A break is `ParagraphFormat.BreakBefore` (None, Page or Column) on the paragraph that starts after it. Like a section break, it is no character, so offsets still index `GetText()`.
  - It belongs to the paragraph's *start*, where a section break belongs to its mark. `TextDocument.Replace` keeps the break of the paragraph an edit starts in, unless a fragment is setting whole paragraphs' formats.
  - New paragraphs made by Enter, typing or pasting never carry one.
  - So Enter at the start of a paragraph after a break leaves the break above both, and joining the paragraphs across a break removes it. Undo puts everything back.
- **Removing one.** Backspace at the start of the paragraph after a break, or Delete at the end of the one before, removes the break and nothing else, as deleting Word's break character does. It is one undo step.
- **Inserting splits the paragraph.** Inserting a break mid-paragraph splits the paragraph there.
- **Tables.** A break cannot be inserted in a table, and imported ones in table cells are dropped.
- **Draft view** marks each break as Word does: a dotted rule labelled "Page Break" or "Column Break". Section breaks keep their double rule. The text screen starts a new text page.
- **DOCX** writes Word's break character, `w:br w:type="page"` or `"column"`, at the start of the paragraph. It reads that anywhere in a paragraph: mid-paragraph it splits the paragraph there. It also reads `w:pageBreakBefore`.
- **RTF** writes `\page` or `\column` at the start of the paragraph. It reads them anywhere, splitting the paragraph as DOCX import does, and also reads `\pagebb`.
- **PDF.**
  - A page break is a QuestPDF page break.
  - Inside a multi-column block, a page break ends the block and starts a new one on the next page.
  - A column break is a page break inside the block, which QuestPDF takes as its next column.
  - A break at the very top of a section's first page breaks nothing.

*A line between columns.*
- **Setting it.** Page Setup has "Line between columns" (`PageSetup.LineBetween`), per section, on both the graphical and the text-screen dialog.
- **Where it is drawn.** A rule runs down the middle of each gap on each page, from the top of the section's text there to its foot. As in Word, it is drawn only beside a column that has text.
- **How it is drawn.** It is drawn on screen, printed, and drawn on the text screen in its rule colour.
- **DOCX** uses `w:cols w:sep`, **RTF** `\linebetcol`, and **PDF** QuestPDF's column spacer with a vertical line. All are written and read back.

*Fixed along the way: undoing a paragraph-format change to a single paragraph did nothing.* This affected alignment, line spacing, indents, lists, styles and Clear Formatting, with the caret in one paragraph.
- **The cause.** Replacing a whole paragraph keeps the destination's own format, so the editor's rewind and the undo entry both kept the new format. Undo only worked across two or more paragraphs.
- **The fix.** `ApplyParagraphFormat` and `ApplyStyle` now use fragments that claim authority over the format (`DocumentFragment.AsAuthoritative`). `UndoStack.Apply` makes the inverse of such an edit authoritative too. That also mends undo after structural table edits that replace a single paragraph.
- **Found while** working out how a break could be removed as one undo step.

*Saved files* write `BreakBefore` and `LineBetween` only when set, so a document without them reads exactly as before.

*Verified:*
- **12 new unit tests** (`BreakTests`, and two in `ParagraphFormatSpanTests`): 716 pass.
  - Enter at either end of a broken paragraph; joining across a break; deleting from its start; undo; pasting.
  - A break removed and restored through undo; the file round trip.
  - RTF and DOCX import, including breaks mid-paragraph, at the start, from `\pagebb` and `w:pageBreakBefore`, and dropped in a table cell.
  - Single-paragraph format undo and redo.
- **23 new layout checks**, with the baseline unchanged.
  - Page breaks, with no blank page from a break at the top. Column breaks within a page, from the last column, and in one column. A page break in columns.
  - Inserting through the editor; Backspace and Delete removing a break; undo; no break in a table.
  - Draft view's marks; the text screen's page.
  - The line: one per page with a filled second column, in the middle of the gap, from the text's top to its foot. None beside an empty column, none when not asked for, and drawn on the text screen. Its pixels were checked on screen and in print, and a picture was looked at.
- **3 new export checks.** The DOCX and RTF section round trips keep the breaks and the line, and the DOCX validates. A 5-page breaks PDF was rendered and looked at: the column break in the second column, the line between, the page break on page 2.
- **4 new input checks** through real keys: Ctrl+Enter, Backspace after it, Ctrl+Shift+Enter, and Alt+C in the text-screen Page Setup. The line also survives save and reopen.
- **Checked in Word 2026-10-13.** In both DOCX and RTF, Word finds the page break and the column break, and the line between columns.

*Known limits:*
- A page break at the very start of a document makes no blank first page, where Word's break character would. *Fixed in Phase 27.*
- Word's text-wrapping breaks (`w:br` with no type, or `\line`) still start a new paragraph, as before. *Fixed in 9.1.*
- QuestPDF draws the line between columns the full height of the column block on each page, not just beside text.

**Phase 8.4 — tight and through wrapping, and floating pictures in table cells. ✅ Done 2026-10-11.** The last of Phase 8; Phase 8 is complete.

*Tight and through wrapping.*
- **Setting it.** A floated picture now has a wrap style (`ImageContent.WrapStyle`): Square, as before; Tight; or Through. It is chosen in the picture dialog (graphical and text screen) or from Insert > Picture Wrapping, and changing it is one undo step with the rest of the dialog's changes.
- **The outline** (`ImageOutline`) is read once per picture from its transparency: on each row of pixels, where the opaque part begins and ends. It is cached on the picture's bytes, which every resized or re-wrapped copy shares. A picture with no transparency has no outline and wraps square, as in Word.
- **Wrapping.**
  - Beside a tight picture each line comes in as far as the outline over the line's height, keeping the usual gutter.
  - Across a band where the picture is transparent all the way, the text runs the full width.
  - The picture itself sits exactly where square wrapping puts it.
- **The real line height.** A line's free span was always worked out from a nominal 1-DIP probe, before the line exists. An outline can widen within a line, so the span is asked for again over the formed line's real height, and the line is re-formatted narrower if it must (`FormatToFit`). Square pictures give the same answer both times, so square layouts are unchanged: the baseline matches. The first attempt left text overlapping the lower part of a widening outline, which the checks caught.
- **Through** wraps exactly as Tight. With one run of text per line beside a picture at the column's edge, the outline is the same, so the choice is kept for Word rather than drawn differently.
- **DOCX** writes `wp:wrapTight` or `wp:wrapThrough` with a `wp:wrapPolygon`, which Word requires. The polygon follows the outline (24 bands; the rectangle when there is none) in Word's 21600-unit square. It reads all three wrap elements.
- **RTF** writes `\shpwr4` or `\shpwr5` with a `pWrapPolygonVertices` property, and reads both.
- **PDF** stays square: QuestPDF floats only beside the anchor paragraph, in a row.

*Floating pictures in table cells.*
- **The bug this fixed.** The old comment said a floated picture in a cell "stays inline". In fact its anchor was laid out as a zero-width character, so the picture was not drawn at all.
- **Laying out the cell.** A cell with a floated picture is now laid out whole, up front, as the page lays out the body. Each picture goes against the cell's side at the top of its anchor paragraph, and each line is narrowed to what the pictures leave, square or tight (`LayOutCellWithFloats`). Lines record how far a picture moved them (`FormattedLine.XOffset`).
- **Placement.** The cell is at least as tall as its lowest picture. The pictures are placed with their cell, on the page or in a split band's piece, and are clickable and printed like any float.
- **Containment.** They narrow only their own cell's lines: the body's wrapping and a table's clearing of floats ignore them. Cells without pictures are formatted exactly as before.
- **DOCX and RTF** already wrote a floated picture in a cell as a float (`layoutInCell`). Both now keep it floated, side and style, in its cell, both ways.

*Verified:*
- **8 new unit tests** (`WrapStyleTests`): 724 pass. They cover the file round trip, with Square left unwritten; the outline flag; and RTF `\shpwr` 2/4/5 and DOCX square/tight/through on import.
- **32 new layout checks**, with the baseline unchanged. Pictures with real transparency were drawn for them with SkiaSharp.
  - **Tight, either side.** For a triangle floated either side, square keeps clear of the rectangle; tight comes over 50 DIPs closer where the picture is narrow and steps back out as it widens; no line reaches the opaque part, gutter kept; and the picture sits where square puts it.
  - **Through and the edge cases.** Through matches tight. Text runs the full width across a transparent band. A picture with no transparency wraps tight exactly as square. A round picture in page view curves the text.
  - **In cells**, left and right, in draft and page view: the picture is drawn inside its cell; the lines beside it keep clear, and below it take the full width; the other cell and the text after the table are untouched. A cell grows to hold a taller picture, and tight works in a cell.
  - Pictures of both were looked at.
- **12 new export checks.**
  - For tight and through: the DOCX validates, with `wp:wrapTight` or `wp:wrapThrough` and a 50-point polygon; the RTF has `\shpwr4` or `\shpwr5` with its polygon; and both read back with the same side and style.
  - A tight float in a cell survives DOCX and RTF, still in its cell.
- **2 new input checks.** The text-screen picture dialog floats a picture and makes it tight in one go, and one undo takes both back.
- The chrome harness rendered the graphical dialog.
- **Checked in Word 2026-10-13.** In both DOCX and RTF, Word reads tight and through as such, and the float in a cell as in its table. The RTF's wrap side was found loose and fixed then.

*Known limits:*
- In PDF, wrapping is square, and pictures in table cells are left out (as inline ones there always were).
- A cell's floated picture that crosses a page cut in a row taller than a page is drawn across the cut, on the piece where its top falls. *Fixed in Phase 27.*
- In text mode pictures are labels in the line, floated or not, as before.

**Phase 9 — more deferred items** (chosen by the user 2026-10-12), in this order: small and self-contained first; incremental layout once the features it must preserve exist and are covered by the harness; nested tables last, as the largest change to the model.
- **9.1 line breaks within a paragraph:** Shift+Enter, and Word's `w:br` and RTF `\line` on import — ✅ done 2026-10-12; see below.
- **9.2 undo for page setup and section properties**, including headers and footers — ✅ done 2026-10-12; see below.
- **9.3 page-number formats:** roman numerals and letters, per section — ✅ done 2026-10-12; see below.
- **9.4 tables and columns:** several repeating header rows (9.4a — ✅ done 2026-10-12; see below), and unequal column widths (9.4b — ✅ done 2026-10-12; see below).
- **9.5 PDF pictures:** pictures in table cells, and floats placed better — ✅ done 2026-10-12; see below.
- **9.6 incremental layout** for long documents — ✅ done 2026-10-13; see below.
- **9.7 nested tables.** The design goes to the user before building. *The user chose full nesting (2026-10-13), split into 9.7a (model, editor, layout, editing; ✅ done 2026-10-13, see below), 9.7b (DOCX; ✅ done 2026-10-13, see below) and 9.7c (RTF, PDF; ✅ done 2026-10-13, see below). **Phase 9 is complete.***
**Phase 9.1 — line breaks within a paragraph. ✅ Done 2026-10-12.**

Shift+Enter now breaks the line without ending the paragraph, as in Word: a list item stays one item with one bullet, and the paragraph keeps one set of spacing. Before, there was no way to type one, and Word's line breaks (`w:br`, RTF `\line`) became new paragraphs on import, so imported addresses and verse gained paragraph spacing and extra bullets.

*How.*
- **The model.** A line break is one character in the paragraph's text: `TextDocument.LineBreak`, Unicode's LINE SEPARATOR (U+2028). So offsets still index `GetText()`, and Find, undo, selection and deletion need nothing new. Backspace removes it like any character.
- **Layout.** A probe showed Avalonia's formatter ends a line at U+2028, and at Word's vertical tab, drawing nothing for either. The editor builds on that rather than splitting lines itself.
- **The caret** never sits after a break: that offset is the next line's start. End, and a click past the end of the line, stop just before the break (`EndsInLineBreak`).
- **Justification.** A justified line ending in a break is not stretched, as a paragraph's last line is not (`LineCursor.AtLineBreak`). This follows LibreOffice and Word's compatibility option; Word's default does stretch such lines.
- **Word count.** The count treats a line break as a word separator and a new line, not a new paragraph. Before, "one⏎two" counted as one word.
- **Clipboard.** Copying gives other programs a newline for each break. Pasting Word's plain text turns its vertical tab (`\v`) into a line break.
- **DOCX** writes `w:br` between the pieces of a run, and reads `w:br` with no type, and `w:cr`, as a line break. Page and column breaks keep their own handling.
- **RTF** writes and reads `\line`. **PDF** gives QuestPDF a newline. In a header or footer a line break reads as a space, as before.

*Verified:*
- **6 new unit tests**, plus 3 updated that had asserted the old split into paragraphs: 730 pass.
- **15 new layout checks**, with the baseline unchanged.
  - In draft, page view and the text screen: the break ends the line but not the paragraph; End and a click past the line stop before it; and the caret sits on the right line either side.
  - A list item's second line sits under its text.
  - A justified line before a break is not stretched.
  - The word count.
  - A picture was looked at.
- **2 new input checks** through real keys: Shift+Enter, and Backspace removing it.
- **Export round trips.** A line break added to the formatted document survives DOCX and RTF, and the DOCX validates.

*Known limits:*
- A line break in a header or footer slot is not possible; the slots are single lines.
**Phase 9.2 — undo for page setup and section properties. ✅ Done 2026-10-12.**

Page Setup, the Header and Footer dialog (headers, footers, "same as previous", page-number restarts) and every other change to a section's own properties are now undoable, with Ctrl+Z and Ctrl+Y, in turn with typing. Before, they bypassed the undo stack altogether, so a wrong page size or a lost header could only be put right by hand.

*Why a new kind of undo entry.* Section properties are not text. Each section but the last keeps its properties on the paragraph mark that ends it (`ParagraphFormat.SectionEnd`), and the last keeps them on the document (`TextDocument.FinalSection`). `TextDocument.Replace` deliberately keeps a destination's `SectionEnd`, so no text fragment could carry such a change; that is why these changes had always sat outside undo.

*How.*
- **The model.** `TextDocument.SectionFormats()` reads every section's properties in order, and `SetSectionFormats` sets them all at once.
- **The undo stack.** `UndoStack.ApplySections` records a section edit: every section's properties before and after (`DocumentEdit.SectionsBefore`/`SectionsAfter`).
  - Undo and redo swap the whole list back or forward.
  - Typing never coalesces into a section edit, and a section edit drops anything that could have been redone, as a text edit does.
  - The section count always matches when an entry is replayed, because inserting or deleting a section break is itself a text edit on the same stack.
- **The editor.** `SetSectionFormat` and `ApplyPageSetup` (this section or the whole document) both go through `ApplySectionFormats`. Undo and redo of a section edit raise `PageSetupChanged`, so the status bar's section and page size follow.
- **"Modified".** The document is marked modified through the same hook as typing, so an undone page change still counts.
- **Not covered.** "Make this the default" in Page Setup is a preference for new documents, not a change to this one, so it is not undone.

*Verified:*
- **4 new unit tests** (`SectionUndoTests`): 734 pass.
  - Page setup undone and redone.
  - A middle section's header and page-number restart undone without touching the others or the text.
  - Typing, a page change and more typing undone in turn, with no coalescing.
  - A section edit dropping what could be redone.
- **6 new layout checks** through the editor, with the baseline unchanged.
  - A page-number restart undone and redone, the footers renumbering.
  - A header change undone.
  - Whole-document page setup undone, every sheet at once.
  - Typing then a page change, undone page first.
- **2 new input checks** through real keys: Page Setup turned to landscape in the text-screen dialog, Ctrl+Z turns it back, and Ctrl+Y redoes it.
**Phase 9.3 — page-number formats. ✅ Done 2026-10-12.**

Each section can now write its page numbers as 1, 2, 3; i, ii, iii; I, II, III; a, b, c; or A, B, C. That is what a preface numbered in roman before a body numbered from 1 needs, and what an appendix lettered A, B needs.

*How.*
- **The model.** `SectionFormat.PageNumberFormat` holds the format, saved with the section only when it is not plain figures. `PageNumbering.Format` writes a number in it:
  - Roman numerals, with more M's past 3999.
  - Letters as Word letters them: A…Z, then AA, BB, one letter repeated rather than a base-26 count.
  - Zero stays a figure, since neither form has one.
- **Which format applies.** A page's number takes its own section's format, after restarts are applied. `{pages}` stays in figures, as Word's NUMPAGES does.
- **Where it is set.** In the Header and Footer dialog, next to the restart: "Written as" (graphical), or five choices in a row on the text screen. Changing it is undoable, since 9.2.
- **DOCX** writes `w:pgNumType w:fmt` (lowerRoman, upperRoman, lowerLetter, upperLetter) and reads it; formats SharpWriter has no form for stay figures. **RTF** writes and reads `\pgnlcrm`, `\pgnucrm`, `\pgnlcltr`, `\pgnucltr` and `\pgndec`.
- **PDF** passes QuestPDF's count through the same formatter, by the section path 8.2 built for restarts, which is now also used whenever a format is set.

*Verified:*
- **12 new unit tests**, 746 passing:
  - figures; roman, up to MCMXCIV and past 3999; letters up to BBB; and zero;
  - the field showing the written number;
  - the file round trip, with figures not written;
  - RTF import, and the DOCX import test extended to `w:fmt`.
- **2 new layout checks**, with the baseline unchanged: a roman preface, a body from 1 and a lettered appendix read "i ii 1 2 A B", and `{pages}` stays in figures.
- **Export.** The DOCX and RTF section round trips carry a roman section, and the DOCX validates. The 8-page numbering PDF was rendered and its footers read "i ii 1 2 3 4 T U".
- **Dialogs.**
  - One new input check: the text-screen Header and Footer dialog, its format chosen with the arrow keys.
  - The graphical dialog was rendered and looked at.
**Phase 9.4a — several header rows. ✅ Done 2026-10-12.**

A table's header can now be any number of rows from the top, not just the first. All of them are shaded, repeated together at the top of each page or column the table continues onto, marked for Word, and repeated in PDF.

*How.*
- **The model.** `TableFormat.HeaderRows` is a count, with `IsHeaderRow(row)` to test a row.
- **Files.** The old `HeaderRow` flag stays as a compatibility property. Files from before 9.4 that say only `"HeaderRow": true` load with one header row, and new files still write the flag for older versions to read. Setting it false clears the count.
- **Setting it.** Table > Header Row now marks the rows from the top down to the caret's row, as Word's "Repeat as header row" marks the rows selected; the same rows again turn it off. With the caret in the first row it behaves as the old toggle. The menu shows "✓ Header Rows (n)" when there are several.
- **Repeating.** The editor repeats the whole header block (`HeaderBlock`) when it ends on a band boundary. If a merged cell ties its last row to the body, none of it repeats; nor does a header taller than half the page, as before. The PDF puts the same rows in QuestPDF's header and renumbers the body beneath them.
- **Import.** DOCX (`w:tblHeader`) and RTF (`\trhdr`) count marked rows from the top, as Word does; a marked row after an unmarked one is not a header. Both exports mark every header row.

*Fixed along the way:* changing a table's format (header rows, borders, distributing columns) used to throw the caret to the end of the table, so the next command acted on the wrong row. The selection now stays where it was. The input check for Header Rows caught it.

*Verified:*
- **5 new unit tests** (`HeaderRowsTests`): 751 pass. They cover the compatibility flag; which rows are header rows; a pre-9.4 file loading with one; and RTF and DOCX counting marked rows from the top.
- **3 new layout checks**, with the baseline unchanged: two header rows repeat together (four cells at the top of each later page) with the second row's text, and a header tied by a merge to the body is not repeated.
- **2 new export checks**: two header rows survive DOCX and RTF. The header-rows PDF was rendered and looked at: both rows repeat on page 2, shaded.
- **1 new input check**: Header Rows with the caret in row 2 makes two, and again none.
**Phase 9.4b — unequal newspaper columns. ✅ Done 2026-10-12.** Phase 9.4 is complete.

A section's columns can now differ in width. Page Setup offers Word's two-column presets: a narrow column on the left, or on the right. Unequal widths read from a Word file are kept as they are.

*How.*
- **The model.**
  - `PageSetup.ColumnShares` holds each column's relative share of the width left after the gaps. Shares, not points, so the columns follow the page when its size or margins change, as Word's presets do.
  - `ColumnShares` is a small record with value equality, so page setups that divide the width alike compare equal, which a bare list would not.
  - `ColumnWidths()` and `ColumnLefts()` give the points. `ColumnWidth` is now the narrowest.
  - `Sanitized` drops shares that don't match the column count or would leave a column under half an inch.
  - Shares are saved only when set.
- **The editor.**
  - `ColumnLayout` gives each column's left edge and width, replacing the single width and step. Equal columns keep exactly their old arithmetic, so the baseline matches.
  - Each slot formats its lines to its own column's width. The column rules sit in the middle of each actual gap.
  - On the text screen the widths are whole cells in the same proportion.
- **Tables** are formatted before they are placed, so in unequal columns they are sized to the narrower column, which fits either.
- **Balancing.** Columns before a continuous break are not balanced when unequal: a line wrapped for one column cannot simply move to the other.
- **DOCX** writes `w:cols w:equalWidth="0"` with a `w:col` (width, and the gap after it) for each column. It reads that, `w:num` or not.
  - The validator caught an empty `w:space` on the last column at first: assigning null still writes the attribute.
- **RTF** writes and reads `\colnoN\colwN\colsrN`.
- **The dialogs.** Page Setup has "Widths": Equal, Narrow left or Narrow right, plus "As the file had them" when a file brought other unequal widths. It is on both the graphical dialog (beside Line between columns) and the text-screen one. A file's widths in points still read as the preset they match (`SameProportions`).
- **PDF** stays equal-width: QuestPDF's multi-column layout has no unequal form.

*Verified:*
- **8 new unit tests** (`UnequalColumnsTests`): 759 pass.
  - The arithmetic for a narrow-left page, and equal columns unchanged.
  - Shares dropped when they don't fit; value equality; matching by proportion.
  - The file; RTF and DOCX import.
- **9 new layout checks**, with the baseline unchanged.
  - For narrow left and narrow right: each column's lines start at its own edge and wrap to its own width, none runs past its column, and the line runs down the middle of the gap.
  - The text screen in the same proportion.
  - A table no wider than the narrower column.
  - No balancing across a continuous break.
  - A picture was looked at.
- **Export.** The DOCX and RTF section round trips carry the widths, and the DOCX validates.
- **Dialogs.** One new input check sets two columns, the left narrow, in the text-screen Page Setup. One existing check that counted the dialog's choice groups was updated for the new one. Both dialogs were looked at.

*Known limits:*
- PDF columns are equal.
- Only Word's two-column presets can be chosen, not arbitrary widths.
- One gap width serves all columns; a file's per-column gaps take the first.
**Phase 9.5 — PDF pictures. ✅ Done 2026-10-12.** Taken in two parts: (a) pictures in table cells and in the line, and (b) floats placed better.

PDF export now keeps every picture, where the page view puts it. Before, pictures inside table cells were dropped altogether. An inline picture moved above its paragraph, and a float wrapped only its own paragraph.

*How.*
- **A probe first.** Reflection over QuestPDF 2026.9 found `TextDescriptor.Element(...)`, which places an element inside a line of text, an option the code's old comments said didn't exist.
- **Inline pictures** go into their line with it, on the baseline, scaled down only if wider than the text.
- **One paragraph writer.** The body and table cells now share it (`WritePdfParagraphs` / `WritePdfParagraph`): spacing, indents, list markers, inline pictures and floats. So a cell gets everything the body has, within its own width.
- **9.5b: floats.**
  - A paragraph with a floated picture becomes a row: the picture on its side, and beside it its own paragraph and the ones after it. Paragraphs join while the text beside the picture is estimated shorter than the picture; a table, a break or another float ends the run.
  - The estimate (`EstimatePdfHeight`) measures each run's text with its own font through SkiaSharp, wraps it with 8% slack, and adds line height, spacing and inline pictures. It only has to decide how many paragraphs sit beside the picture, so near is enough.
  - A picture leaves at least an inch for the text beside it. In a column too narrow for that, it stands alone above its paragraph.

*Verified:*
- **2 new export checks.**
  - A PDF with an inline picture mid-sentence, a float followed by six short paragraphs, and a table cell holding a floated and an inline picture is written.
  - It holds 8 image objects, where the cell's pictures were missing before.
- The page was rendered and looked at:
  - the inline picture sits in its sentence;
  - the float takes its own paragraph and three more beside it, to its foot, and the rest run full width;
  - the cell shows both its pictures.
- **No regressions.** All other export checks still pass, including the earlier float, header-row, numbering and breaks PDFs.

*Known limits:*
- The wrap in PDF is square, even for a tight-wrapped picture.
- How much text goes beside a picture is estimated, so it can end a line or so early or late.
- A float's row is never split by a page or column break the way the editor's wrap is.
**Phase 9.6 — incremental layout for long documents. ✅ Done 2026-10-13.**

Typing in a long document is now quick. In a 385-page document, a keystroke used to cost about a quarter of a second in every view, every line was formatted again, and every frame drew all 15,000 lines. Now a keystroke costs 10–20 ms of layout, and a frame draws only what is near the screen.

*Measured first.* `dotnet run --project tools/layout-harness -c Release -- bench` lays out 3,000 paragraphs in each view, then types in the middle and times each stage. It showed that almost all of a layout's time was arrangement, and almost all of that was formatting lines with Avalonia's `TextFormatter`. Sections, the text-mode projection and paragraph info were each about a millisecond.

| 3,000 paragraphs | before | after |
|---|---|---|
| Page view (385 pages), keystroke layout | ≈ 240 ms | ≈ 15 ms |
| Draft view, keystroke layout | ≈ 170 ms | ≈ 9 ms |
| Text screen (278 pages), keystroke layout | ≈ 240 ms | ≈ 11–20 ms |
| A real keystroke in the headless window, with its frame (2,000 paragraphs) | 100–150 ms (draft) | mostly 7–45 ms, every view |

*How.*
- **Kept lines** (`CachedParagraph`, `LayoutPlan`, `LineCursor.Format`).
  - Each paragraph's plan and formatted lines are kept between layouts, keyed by the paragraph object and by each line's start and width.
  - Paragraphs are immutable, and an edit replaces the ones it touches, so the same object means the same text.
  - A line asked for from the same place at the same width is the same line. That holds where a float narrows lines, in cells, and when a line is moved to the next column.
  - Paragraphs a layout no longer uses are dropped after it.
- **What else a line depends on** (the zoom, the view, the foreground brush, the display colours and phosphor, the text screen's palette, font and cell) is a stamp checked at each layout. Any change clears the cache, so a forgotten setter can't leave stale lines.
- **Justification** stretches a kept line only once (`JustifyOnce`).
- **The text screen** projects every paragraph afresh, which would defeat a cache keyed on paragraph objects. So its projection is kept too, for paragraphs outside tables, keyed on the source paragraph and its line length. Table paragraphs share one projected table format, so they are still projected afresh together.
- **The draft view's page estimate** for the status bar formatted the whole document again on every keystroke. It now goes through the same cache; that was most of a draft keystroke's time.
- **Drawing only what is near the screen.**
  - Lines, pages, table cells, floats, column rules, section marks, spelling squiggles and text-screen page breaks are drawn only within a screen of the viewport.
  - A scroll repaints.
  - Without a scroller, as in print, preview and the harnesses, everything is drawn as before.

*Verified:*
- **The layout baseline matches exactly.**
- **3 new layout checks.** In page view, draft and the text screen, ten edits and changes are each followed by a comparison with a fresh editor laid out from a copy of the document. They must match exactly: every line's place, width, height and justification, every float, cell and page, and every line's text colour. The ten:
  - typing in a justified paragraph, beside a float, and in a table cell;
  - deleting a paragraph mark;
  - centring, and undoing it;
  - zooming in, and a new foreground colour;
  - two columns;
  - a typed line break.
- **The check was itself tested.** With zoom and colour removed from the stamp, it failed: on zooming in page and draft views, and on the new colour on the text screen, whose cell size had masked the zoom. Text colours were added to the comparison for that reason.
- **4 new input checks** in the real window, headless. A 2,000-paragraph document is scrolled half way, a little further and near the end, in each view, and the screen still shows text. A missed repaint would show blank, and a picture of it was looked at. Keystroke times are reported alongside.
- The benchmark is reported, not judged, since machines differ.

*Known limits:*
- The first layout of a long document is still whole: about 0.9 s for 385 pages in page view.
- Arrangement still places every line on each edit (a few milliseconds).
- Text-mode table paragraphs are projected afresh each time.
**Phase 9.7a — nested tables: the model, the editor and layout. ✅ Done 2026-10-13.**

A table can now sit inside a table cell, to any depth. With the caret in a cell, Insert Table nests the new table there. Every table command acts on the innermost table at the caret: rows, columns, merging, splitting, header rows, borders and delete. Tab moves through its cells.

*The model stays flat.*
- **Tagging.** A paragraph's `Table`/`Cell` are still its *outermost* table and cell, and the new `ParagraphFormat.Nested` lists the tables inside that cell, outermost first (`TableLevel`: a table and a cell).
- **Why this way round.** All the existing body-level code goes on working: the body's tables are what they were, and a nested table's paragraphs are simply among its outer cell's. Offsets, Find, the word count and undo need nothing new.
- **Helpers.** `TableDepth`, `TableLevels()`, `TableLevelAt(depth)` and `WithTableLevels(...)` read and write the tagging at any depth. `Nested` is saved only when set.
- **Regions.** A `TableRegion` knows its `Depth` and the `Outer` levels it sits in. `TableRegions.FindNested` finds every table at every depth, and `InnermostAt` the deepest holding a paragraph. `TextDocument.TableAt` (the caret's table) is now the innermost, and `AllTables()` lists them all; `Tables()` is still the body's.
- **Operations.**
  - `TableOperations` reshape a table at its own depth: `Encode` writes its level under the outer ones and keeps each paragraph's deeper levels. So reshaping either table never disturbs the other: an outer reshape carries the nested tables along, and an inner one leaves the outer table as it was.
  - `NestIn` moves a built table into a cell.
  - Deleting a nested table, or all its rows, leaves a plain paragraph in the cell it was in.
  - Table ids are unique across all depths.

*Layout.*
- **A cell's contents** are its own paragraphs and the tables nested directly in it (`CellItems`).
  - A nested table is placed whole, at the cell's content width, and a cell is as tall as everything in it.
  - Widths are worked out table by table from the outside in (`CellContentWidth`).
- **Cell formatting** visits every table at every depth, each cell's own paragraphs. A cell holding a nested table formats its paragraphs plainly: floats wrap only in cells without one. Per-cell results are keyed by depth too, since a cell beginning with a nested table shares its first paragraph with the inner cell.
- **In a row taller than a page,** a nested table is kept whole, like a line: one that would cross a cut starts the next piece.
- **The text screen** snaps a nested table's columns to whole character cells within its outer cell.

*Fixed along the way:* Delete Table replaced a table with a paragraph that kept the table's tagging, unless the fragment claimed authority over it. It is now an authoritative plain paragraph, and unit tests and the baseline confirm nothing relied on the old behaviour.

*Verified:*
- **9 new unit tests** (`NestedTableTests`), 768 passing:
  - nesting one level down, and three deep;
  - the caret's table being the innermost;
  - reshaping the inner table, and the outer, each leaving the other intact;
  - reformatting one level only;
  - deleting an inner table's rows;
  - ids, and the file round trip.
- **23 new layout checks**, with the baseline unchanged.
  - In page view, draft and the text screen: eight cells drawn; the inner table inside the outer cell; each inner cell's text in its own cell; the outer cell's own text below the inner table; the neighbouring cell at the top of the row; the text after the tables below them all; and Tab moving through the inner cells.
  - Three deep, drawn inside its holder.
  - A nested table in a row taller than a page, every line on a page.
  - A picture was looked at.
- **2 new input checks** in the real window: Insert Table with the caret in a cell nests it, Tab moves through it while typing, and undo takes it back out.

*Not yet* (9.7b, 9.7c):
- DOCX and RTF import still flatten nested tables.
- DOCX, RTF and PDF export write a nested table's text into its outer cell rather than as a table.
**Phase 9.7b — nested tables in DOCX. ✅ Done 2026-10-13.**

- **Import.**
  - A `w:tbl` inside a `w:tc` now nests instead of being flattened into the cell's text.
  - `DocxImporter.ReadTable` returns a table's paragraphs, each with this table's level put above the levels it already has. So a table read inside a cell already carries its own level when the table around it adds the outer one, at any depth.
  - The body-level path adds the leading paragraph a table at the very start needs, as before.
- **Export.**
  - `BuildDocxTable` writes a table nested in a cell as a `w:tbl` inside the `w:tc`, recursively, at the cell's width less its padding.
  - A `w:tc` must end with a paragraph, so one follows a nested table that would otherwise be last.

*Verified:*
- **1 new unit test.** A hand-written DOCX with a table in a cell, and one in a cell of that, reads as three depths, every paragraph at its own.
- **4 new export checks.**
  - The nested DOCX validates.
  - It is written three deep as `w:tbl` inside `w:tc`.
  - It reads back with the same tables at the same depths, every paragraph with its text and depth.
- 769 unit tests pass.
- **Checked in Word 2026-10-13**: Word reads `nested.docx` as 2×2, then 2×2, then 1×2.
**Phase 9.7c — nested tables in RTF and PDF. ✅ Done 2026-10-13.** Nested tables are complete, and with them Phase 9.

- **RTF export** writes a nested table as Word does:
  - its paragraphs marked `\itapN` with their level;
  - its cells ended by `\nestcell`;
  - each row's definition after its cells, in `{\*\nesttableprops ...\nestrow}`;
  - an empty `{\nonesttables\par}` for readers that know no nesting.

  A cell that holds a nested table ends on a paragraph of its own level. Body-level tables are written as before, apart from each cell paragraph now restating `\pard\intbl`.
- **RTF import.**
  - One table builder per nesting level, in place of the single set of table state. `\itapN` places a paragraph's level, `\nestcell` ends a cell at it, and `{\*\nesttableprops}` (formerly skipped) defines the nested row that `\nestrow` ends.
  - The `\nonesttables` fallback text is skipped.
  - When a nested table ends, its paragraphs join the cell around it, which adds its own level above, as DOCX import does since 9.7b.
  - A cell ending after a nested table keeps its closing paragraph even when empty; the round-trip check found the case.
- **PDF** draws a table nested in a cell as a table, at any depth (`WritePdfTable` recurses through the cell's contents).

*Verified:*
- **1 new unit test**: hand-written RTF in Word's nested form reads at the right depths, with the `\nonesttables` text left out. 770 unit tests pass, including Word's own RTF fixtures.
- **5 new export checks.** The RTF has `\itap2` and `\itap3`, `\nestcell` and `\nesttableprops` rows, and its braces balance. It reads back three deep with every paragraph's text and depth unchanged. A three-deep PDF is written; it was rendered and looked at.
- Opened in Word afterwards, the RTF did not nest as written. Fixed under "Checked in Word" below.

**Checked in Word — Phases 8 and 9. ✅ Done 2026-10-13.** With the user's approval, Word (through COM, invisible, every file opened read-only) read each exported DOCX and RTF. A scratch script reported sections, columns, breaks, page numbering, tables at every depth, and floats.

- **Right first time, in both DOCX and RTF:**
  - Sections: 3 sections, numbering restarting at 1 and at 7, lower-roman on the first.
  - Columns: unequal columns (236 and 471 points) with the line between.
  - Breaks: a column break and a page break, besides the 2 section breaks; a line break (Word's character 11).
  - Header rows: the first 2 rows repeat.
  - Floats: tight and through wrapping; a float in a table cell.
  - Nested tables in DOCX: three deep.
- **RTF nested tables were wrong.** Word read the three-deep table as 4×2, then 1×1, and lost the third level. Word's own RTF of the same document showed what it needs:
  - **Every run restates its level.** A run's `\plain\intbl` now adds `\itapN` when nested. This was the cause: a bare `\intbl` puts Word back in the body's table, so every run of nested text closed the nesting.
  - **The row's definition goes in a paragraph of its level.** A nested row now ends with `\pard\intbl\itapN{{\*\nesttableprops ...\nestrow}{\nonesttables\par }}`.
  - **Each nested cell has its own fallback paragraph.** `\nestcell` is followed by `{\nonesttables\par }`.
  - **The top row's definition is restated.** It is written again after a nested table, and before `\row`.

  Word now reads `nested.rtf` as 2×2, then 2×2, then 1×2, as it reads the DOCX. Our importer reads both our RTF and Word's own RTF of the document three deep.
- **RTF float wrap side.** `\shpwrk0` (both sides) became `\shpwrk2` for a left float and `\shpwrk1` for a right one, so that Word wraps text on the open side only, as the DOCX does. The importer already read these.
- **Verified:**
  - 1 new unit test: three-deep RTF in Word's exact form. 771 unit tests pass.
  - 1 new export check: nested runs restate their level, and rows end in a paragraph of their level. The float checks now expect the explicit side.
- **Known:** Word lays out `header-rows` as 4 pages from DOCX but 3 from RTF. Both repeat the header rows; the difference is in Word's row heights, not ours.

**Print options. ✅ Done 2026-10-13.** The user, testing the installer, found that the Print dialog offered only the printer, a range and copies, with no duplex, scale and the like. Both the graphical dialog and the text-screen one now offer:

- **Properties…**, which opens the printer driver's own dialog (`DocumentProperties` in winspool) for whatever else the printer has: trays, quality, finishing. Its settings (a DEVMODE) belong to that printer, and are dropped if the printer is changed. They are applied first; the dialog's own options go over them, and each section's paper and orientation over both.
- **Which pages:** every page in the range, or odd or even only, for printing on both sides by hand.
- **Collate**, with copies.
- **Two-sided:** one side, or flipping on the long or short edge. It is offered only when the driver says the printer can.
- **Colour or greyscale.** Greyscale is drawn grey by us (a luminance colour matrix), so it holds whatever the driver does with its colour flag. Colour is offered only when the printer supports it.
- **Pages per sheet:** 1, 2, 4 or 6. Two or six turn the sheet, so pages sit side by side as Word lays them. The printable area is divided into a grid, and each page fits its cell with a thin frame round it.
- **Scale:** actual size (centred on the paper, so a page the size of the paper lands exactly on it); fit to the printable area, keeping the shape; or a percentage from 10 to 400, centred. With several pages to a sheet, scale doesn't apply, and is disabled.
- **The summary** gives pages and sheets: "11 of 12 pages, on 3 sheets".
- When the printer is chosen, and after Properties, the dialog reads the printer's current duplex, colour and collation as its starting point.

How:
- `PrintLayout` (new, UI- and printer-free) decides which pages print, groups them into sheets, chooses each sheet's orientation and grid, and places each page in hundredths of an inch.
- `DocumentPrinter.Print` now prints sheets rather than pages. The printable area comes from the hard margins and the graphics' visible bounds, which follow the sheet's orientation where `PrintableArea` does not.
- `TextRadioGroup` gained `Enabled`, so options the printer lacks show dimmed on the text screen.

*Verified:*
- **10 new unit tests** (`PrintLayoutTests`): odd and even pages; grouping; when the sheet turns; actual size on its own paper and on other paper; fitting; a clamped percentage; two side by side; four across then down; a disabled radio group refusing the user. 781 unit tests pass.
- **9 new input checks.** Real prints through Microsoft Print to PDF, to a file only, never a printer:
  - every page;
  - even pages only;
  - two to a sheet;
  - four to a sheet in greyscale;
  - one page at 50%;
  - fit to the printable area.

  Each has the right number of sheets, and the PDFs were rendered and looked at. The PDF printer reports itself one-sided and in colour. The text-screen dialog has the options, and Esc cancels it.
- **Chrome harness:** the graphical dialog rendered as it opens, and with four to a sheet (scale disabled, summary "11 of 12 pages, on 3 sheets").
- **Not verified here:** Properties opens a real driver window, so it cannot be driven headlessly. Duplex and trays need a real printer. Both are for the user to try.

*Known limits:*
- Duplex follows Windows' naming of the binding edge (long edge = `DMDUP_VERTICAL`). It is set once for the job, from the first sheet; a document mixing orientations may flip some sheets unexpectedly on some drivers.
- With several pages to a sheet, each sheet takes its paper from the section of its first page.
- Printing is still rasterised at 300dpi.

**Dark mode. ✅ Done 2026-10-13.** Asked for by the user. Their choices: a dark page with the colours adjusted for display, a toggle for a white page, and a "Match Windows" choice.

- **Modern Dark** (`modern-dark` in `ThemeCatalog`) has dark chrome, dialogs, desk and page, with Modern's VGA palette on the text screen.
- **The document's colours are turned for the dark page as they are drawn** (`DisplayColours.Dark`, alongside CGA and monochrome). Lightness is inverted in HSL, keeping hue and saturation, so black reads white, navy reads sky blue, and pure red is unchanged.
  - The same applies to table shading, borders and the line between columns. So a light grey heading row becomes dark grey under light text, and black borders show.
  - A highlight keeps its own colour, as a highlighter pen would. Text over a light one keeps its paper colour (automatic = black) so it can be read.
  - Pictures are untouched.
  - The document never changes. Printing, print preview, PDF, DOCX and RTF all keep the colours as given.
- **White Page in Dark Mode** (View > Theme) keeps the chrome and desk dark but shows the page white, in the document's own colours (`ThemeCatalog.WithWhitePage`). It is offered only on the dark page, and remembered (`Preferences.WhitePageInDark`).
- **Match Windows** is a theme choice that resolves to Modern or Modern Dark by Windows' setting (`ThemeCatalog.Resolve`). It switches live when Windows changes (`PlatformSettings.ColorValuesChanged`). The choice is what is saved, so it keeps following.
- Shift+F6 cycles Modern, Modern Dark, DOS Blue, Amber, Green.

*Verified:*
- **10 new unit tests.**
  - Lightness turned over: black, white, mid grey, red, and Word's dark heading blue staying blue.
  - Shading and borders.
  - Highlights, and text on them.
  - Match Windows resolving each way.
  - The white page keeping the dark chrome.
  - Preferences remembering the choice and the toggle.

  791 unit tests pass.
- **8 new input checks**, by the pixels of the real window:
  - the page is dark, and navy text shows as the lightened blue with no paper navy left;
  - a yellow highlight stays yellow, with black text on it;
  - the document keeps its navy;
  - the white page shows white, in the document's own navy, with the chrome still dark;
  - Match Windows is saved as the choice and resolves to a palette;
  - another theme replaces the choice;
  - the white-page item is offered only on the dark page.

  Screenshots of page view on both pages were looked at. The layout harness is unchanged.
- **Not verified here:** live switching with Windows' own setting, since the headless platform has none. It is for the user to try.

*Known limits:*
- Inverting lightness makes a colour chosen to be light on white (pale yellow text, say) dark on the dark page. That is consistent, but it is not always what was meant.
- Text in a mid-tone shaded cell (lightness near half) stays light on a mid tone, which is readable but not crisp.

**Experimental themes (beta). ✅ Done 2026-10-13.** Asked for by the user, labelled beta, under View > Theme > Experimental (Beta). They are left out of Shift+F6's cycle, which goes back to Modern from any of them.

- **Classic Mac:** one bit, black on white; menus and highlights inverted; a grey desktop.
- **NeXT Greyscale:** four greys; light grey chrome; a black title bar, as on the key window; a dark grey workspace.
- **Atari ST:** GEM in medium resolution: white, red, green and black; white windows on the green desk; menus inverted black. It has the CRT.
- **Amiga Workbench:** 1.3's blue, white, black and orange; white on blue, with orange for the accent and for bold on the text screen. It has the CRT.

How:
- A new kind of screen, `DisplayColours.Limited`, with the machine's colours in `ThemePalette.ScreenColours`. Every document colour is drawn as the nearest the machine has, by the "redmean" weighting of RGB distance (`DisplayColourMap.NearestOf`). This applies to text, highlights, borders and shading.
- Text never comes out the colour of what is behind it, whether the page or the highlight as shown; it takes the next nearest. So on the Mac a yellow highlight is black and the text on it white: reverse video.
- The colour picker offers only the machine's colours, as DOS Blue offers its sixteen.
- The text screen uses the monochrome-monitor rules: black on white for the Mac, NeXT and Atari (TOS on the mono monitor), and white on blue with bold in orange for the Amiga (the CLI).
- **Found by looking at the screenshots:** Avalonia's `Color.ToString()` names the colours it knows ("White") rather than giving hex. So the page read as black, and on the Mac red text was drawn white on the white page. Colours are now formatted by hand, and the harness checks the highlight too.

*Verified:*
- **5 new unit tests:** nearest colours; never the colour behind, including the Mac's reverse video; an avoided colour given with alpha; every experimental theme labelled "(Beta)", limited, and with its page and text among its own colours. 796 unit tests pass.
- **10 new input checks:** for each theme, chosen through its menu item, the page drawn in its colour, a document red shown as the machine's (black, dark grey, ST red, Amiga orange) with no true red left, and the yellow highlight shown as one of the machine's colours other than the page's. The Experimental menu is marked while one is on, and Shift+F6 leaves it.
- The page view and the text screen of each were screenshotted and looked at.

*Known limits (why beta):*
- **Fonts are stand-ins.** Chicago, Helvetica, GEM's system font and Topaz are not on Windows, and are not bundled because of licences. Microsoft Sans Serif, Arial and Lucida Console are used instead.
- **Toolbar icons keep their colours**, and pictures are untouched.
- **No dithered patterns**: the Mac desktop and GEM title bars are flat.
- The window frame is still #Writer's own, not each machine's (no NeXT resize bar, no Amiga depth gadgets).

**Phase 10 — mathematics and LaTeX** (asked for by the user 2026-10-13). Their choices:
- Equations are written as LaTeX with a live preview, rather than in a visual structure editor.
- DOCX carries real Word equations (OMML), both ways, with a picture fallback for anything exotic.
- LaTeX import covers the common subset, keeping what it cannot place as visible LaTeX.

Order:
- 10.1: equations in the document.
- 10.2: equations in PDF, DOCX (OMML) and RTF.
- 10.3: .tex export, then import.

**Phase 10.1 — equations in the document. ✅ Done 2026-10-14.**

- **Model.**
  - `EquationContent` holds the LaTeX (math mode, without delimiters) and `Display`.
  - A run carries a picture or an equation (`Run.Equation`, `Run.ForEquation`, `IsObject`). Like a picture, an equation is one object-replacement character, so offsets, selection, undo, Find and copy need nothing new. Object runs are never merged or split.
  - `TextDocument.EquationAt` and `Equations()`; .swdoc saves the equation on its run.
  - `EquationContent.StripDelimiters` takes off `$…$`, `$$…$$`, `\(…\)` and `\[…\]` pasted with the source.
- **Typesetting.**
  - `EquationRenderer` (Avalonia-free) runs CSharpMath 0.5.1 on SkiaSharp, which applies TeX's own rules in Latin Modern Math. It measures (width, ascent, descent, cached) at the run's font size, draws onto a Skia canvas with the baseline where asked, and makes PNGs.
  - In a line, `EquationTextRun` is a drawable run: it is as wide as the equation typesets, with its ascent above the baseline and its descent below, so it sits in the line like a word. It draws straight onto Skia through a custom draw operation, so it is sharp at any zoom, in print and in preview.
  - It is drawn at the run's size and colour, so formatting an equation red or 24pt works as for text. Display style gets space above and below, as LaTeX's display skips do.
  - LaTeX that will not typeset still takes its place, shown as its source in red.
- **Writing and editing.**
  - **Insert > Equation** (Alt+=, as in Word) opens the dialog: LaTeX in, a typeset preview as it is typed, and the parser's message when it will not typeset (OK is then off).
  - "On its own line" picks display style.
  - A palette of 28 structures (fraction, roots, scripts, sums, integrals, limits, growing brackets, binomial, three kinds of matrix, cases, aligned lines, accents, functions, `\text`) and 72 symbols inserts LaTeX at the caret. A space is added after a command where needed. Every entry was checked to typeset.
  - A display equation takes a centred paragraph of its own, splitting the one it lands in, as one undo step.
  - Double-click an equation (or Insert > Equation with one selected) to edit it in place, as one undo step. Switching it to or from display moves it.
- **The text screen.** An equation shows as its LaTeX between dollars (`$x^2$`, `$$…$$` for display), shortened past 30 characters, one cell a character. The dialog has a text-screen rendition: the field, the display box, the palette as a list (Enter adds an entry's LaTeX), and "Typesets." or the reason it does not.
- **Clipboard.** Copying to another program gives an equation's LaTeX between dollars. Pasting within #Writer keeps it an equation.
- **Exports, until 10.2.** PDF, DOCX and RTF draw each equation as a picture at its size and colour (`ExportHelper.EquationsAsPictures`), with its LaTeX as alt text. The document itself is unchanged.

*Verified:*
- **12 new unit tests** (`EquationTests`):
  - delimiters;
  - one character, with the offsets holding;
  - never merged or split;
  - a picture or an equation, not both;
  - delete and restore;
  - the file round trip;
  - the text-screen label.

  808 unit tests pass.
- **13 new layout checks:**
  - width as typeset, and a fraction making its line taller;
  - the caret stepping over it in one move;
  - the current equation;
  - dark pixels where it sits, on screen and on a printed sheet;
  - a display equation splitting its paragraph into a centred one, with one undo, and making no empty paragraph at a paragraph's end;
  - replacement in place, and its undo;
  - broken LaTeX taking room as its source;
  - the text-screen label being as wide as typing it.

  A page of samples was rendered and looked at; that is how display spacing was found to be needed.
- **8 new input checks:**
  - Alt+= on the text screen opens the dialog, which says the LaTeX typesets;
  - Enter inserts it at the caret;
  - broken LaTeX gives its reason, with OK off, and Esc leaves the document alone;
  - in the window, a double-click opens the equation in the graphical dialog with its LaTeX;
  - OK replaces it, and one Ctrl+Z takes it back.
- **5 new export checks:** the PDF is written, the DOCX validates, and no object-replacement character reaches DOCX or RTF. Exporting leaves the document's equations alone. The PDF was rendered and looked at.
- **Chrome harness:** the dialog with its preview, and with broken LaTeX. Looking at it found a preview cropped by `Stretch="None"`, and a combining arrow (v⃗) the UI font cannot draw.

*Known limits:*
- **CSharpMath 0.5.1 measures a matrix cell that starts with a minus too narrow**, so the closing bracket crowds it (`\begin{pmatrix} d & -b \end{pmatrix}`). Neither `{-}` nor `{-b}` helps, and `\mathord` is not supported. `\overrightarrow` and `\boxed` are not supported either.
- Pasting "$x^2$" from another program comes in as text, not an equation. 10.3's LaTeX reader can do that.
- ~~Until 10.2, exported equations are pictures~~: done in 10.2.

**Phase 10.2 — equations in PDF, DOCX and RTF. ✅ Done 2026-10-14.**

- **PDF: vector maths.**
  - CSharpMath draws each glyph as its outline, so recording the drawing through SkiaSharp's SVG canvas gives SVG that is all paths (`EquationRenderer.ToSvg`), which QuestPDF places as vector graphics. No font needs to be on the reader's machine, and no picture is embedded.
  - An inline equation is placed above the baseline, as QuestPDF places elements, then moved down by its descent, so the maths' baseline is the text's.
  - A display equation alone in its paragraph is a block of its own, aligned as the paragraph is, with the editor's display spacing (`EquationRenderer.DisplaySpace`, shared by both).
  - The float-placement height estimate counts equations.
- **DOCX: real Word equations, both ways.**
  - `OmmlWriter` parses the LaTeX with CSharpMath, the same parser the editor typesets with, and maps its atoms onto OMML one for one:
    - fraction → m:f (no rule: \binom in brackets);
    - root → m:rad;
    - \left \right → m:d;
    - a matrix in its brackets → m:d around m:m (pmatrix, bmatrix, vmatrix, cases...);
    - aligned → m:eqArr, with "&" as its alignment point, which is Word's;
    - a sum, product or integral → m:nary, with the operand that follows up to the next relation or binary operator, and limits under or beside;
    - \sin, \lim, \operatorname → m:func, with \lim's limit underneath (m:limLow);
    - accents → m:acc; over/underline → m:bar;
    - styles → m:sty/m:scr/m:nor (\mathrm, \mathbf, \mathbb, \mathcal, \text...).

    Runs are in Cambria Math at the run's size and colour.
  - An inline equation is m:oMath in its sentence. A display one alone in its paragraph is m:oMathPara, aligned. Anything without a counterpart is written as a picture of itself, with its LaTeX as alt text.
  - `Import/OmmlReader` (UI-free, no CSharpMath) is the reverse. It reads each structure as LaTeX (brackets around a lone matrix as the environment they name), Word's defaults included (m:nary with no character is an integral, m:d with none is parentheses, m:acc with none a hat). Characters with commands are spelled as commands from `Model/MathSymbols` (shared table: Greek, operators, relations, arrows, large operators, functions, accents).
  - `DocxImporter` reads m:oMath in a paragraph as an inline equation, and m:oMathPara as display equations centred by their own justification.
- **RTF.** Each equation is a picture of itself, which any reader shows, preceded by an ignorable `{\*\swequation[\swdisplay] latex}` group. #Writer's importer reads that back as the equation and drops the picture after it. Word's own RTF maths (`{\mmath}`) is not written.

*Verified:*
- **19 new export checks:**
  - the PDF has no image objects (vector);
  - the DOCX validates, the inline equation is m:oMath in its sentence and the display one m:oMathPara with its fraction and root, and no pictures were needed;
  - **36 kinds of equation** — every palette structure and more — are all valid Word equations, none falling back to a picture;
  - all 36 come back from OMML as the same equation (LaTeX → OMML → LaTeX → OMML is identical);
  - read back from the file, both equations are in place with the same maths, the display one centred;
  - RTF holds each equation's LaTeX before its picture, and reads back as equations with no pictures left.
- **9 new unit tests** (`OmmlReaderTests`):
  - scripts and symbols, fractions and roots;
  - Word's default integral, brackets and the matrices they name (cases included);
  - functions, limits and accents;
  - styles and \text;
  - aligned lines;
  - **six equations Word built itself** from its linear format (a fixture of Word's document.xml with the personal document properties removed) reading as the expected LaTeX, all display and centred.

  816 unit tests pass.
- **Checked in Word** (with the user's approval, invisible, files opened read-only):
  - `equations.docx` opens with 2 equations, inline then display;
  - the gallery opens with 36 display equations and no pictures;
  - the RTF shows its 2 pictures.

  Word's own rendering of the gallery was taken as a metafile (`Range.EnhMetaFileBits`) and looked at: every structure is drawn as intended, the aligned lines lined up on their "=".
  - **Found on the way:** on this machine Word's PDF export and Save both stop at a prompt (probably a sensitivity label), so a script must not use them. Word's own XML was read from the open document (`WordOpenXML`) instead. The first fixture run also found that Word puts m:ctrlPr beside a delimiter's content, which hid "cases"; it is now ignored.

*Known limits:*
- RTF equations are pictures to every reader but #Writer: Word does not see them as equations.
- A big inline equation's descent can reach into the next PDF line, because QuestPDF reserves room only above the baseline for an element.
- An OMML fraction with no rule, outside brackets, reads as `{a \atop b}`. CSharpMath has no `\genfrac` (checked), nor `\substack`.

**Phase 10.3 — LaTeX documents, out and in. ✅ Done 2026-10-15.** With it, Phase 10 is complete.

- **Export** (File > Export as LaTeX; also Save to a .tex, after the keep-the-format question). `LatexWriter`, UI-free, writes a complete .tex that is meant to be read and edited, with each picture as a file beside it (`name-figure-N.png`):
  - **Preamble.**
    - iftex picks fontspec under XeLaTeX/LuaLaTeX, or T1 + textcomp under pdfLaTeX, so it compiles with any of them.
    - Geometry gives the paper, orientation and margins.
    - amsmath, amssymb, anyfontsize and ragged2e are always loaded; the others (graphicx, wrapfig, xcolor with table, ulem, multicol, multirow, array, setspace, fancyhdr, lastpage) only when the document uses them.
    - The body size is the commonest Normal size (`\renewcommand{\normalsize}`); `\parindent` is 0 and `\parskip` the commonest paragraph spacing.
  - **Structure.**
    - The Title style as the first paragraph is `\title` + `\maketitle`.
    - Heading 1 to 3 are `\section*` to `\subsubsection*`; Quote is the quote environment.
    - Lists are itemize/enumerate, nested; a level skipped on the way down gets an empty `\item[]`, which LaTeX needs.
  - **Text.**
    - The ten special characters are escaped; a tab is `\quad`, a line break `\\`, a no-break space `~`.
    - **Only formatting that differs from the paragraph's style is written:** a heading's bold is `\section`'s, and #Writer's Consolas body is the document's font, not `\texttt` everywhere. That means `\textbf`, `\textit`, `\uline`, `\sout`, `\textcolor[HTML]`, `\colorbox[HTML]`, `\texttt` for another monospace face, and `\fontsize` away from the body size.
    - Alignment is `\centering`, `\RaggedLeft` or `\justifying` in a group (the document is `\RaggedRight`). Indents are `\leftskip`/`\rightskip`, line spacing `\setstretch`, and a first-line indent `\hspace*`.
  - **Objects.**
    - Equations are `$…$` inline and `\[ … \]` alone, exactly as written.
    - Pictures are `\includegraphics` at their size; floats are wrapfigure on their side.
    - Tables are tabular with p{} columns at their widths:
      - rules where they have borders;
      - `\multicolumn` across, and `\multirow` down, with `\cline` around a merge carried through a row;
      - `\rowcolor` for shaded header rows;
      - a table nested in a cell written in place.
  - **Pages.**
    - Page and column breaks are `\newpage` and `\columnbreak`.
    - Each later section that changes margins is `\newgeometry`. A section that changes paper or orientation gets a comment saying LaTeX keeps one paper size per document.
    - Columns are multicols, with `\columnsep` and `\columnseprule`.
    - Numbering is `\pagenumbering` whenever its style changes (back to arabic too) and `\setcounter{page}`.
    - Headers and footers are fancyhdr's three slots, with {page} as `\thepage`, {pages} as `\pageref{LastPage}` and {date} as `\today`. A first page without them is `\thispagestyle{firstpage}`.
- **Import** (Open a .tex or .ltx). `Import/LatexImporter`, UI-free, reads the common subset, as the user chose:
  - **Preamble:** the class size, geometry, the body size #Writer writes, `\parskip`, `\title`/`\author`/`\date`, and fancyhdr's slots with their fields.
  - **Body:**
    - comments; blank lines as paragraphs; TeX's quotes, dashes and `~`; escapes and text accents (`\'e`, `\"o`, `\c{c}`...);
    - `\section` (starred or not) to Heading 1 to 3, `\maketitle`, abstract;
    - formatting by command and by declaration, scoped to its group (`{\bfseries …}`), with sizes `\tiny` to `\Huge` relative to the body;
    - alignment environments and declarations;
    - itemize, enumerate and description, nested, `\item[label]` in bold; quote; verbatim/lstlisting as monospace lines;
    - `$…$`, `$$…$$`, `\(…\)`, `\[…\]`, and the equation, align, gather and multline environments (align as aligned, gather as gathered), without `\label`/`\tag`/`\nonumber`;
    - tabular, tabularx and longtable, with merged cells, shaded header rows, borders, column widths and nesting;
    - figure/table environments' contents; `\includegraphics` from beside the .tex (PNG, JPEG, GIF, BMP: `ImageHeader` reads their sizes), and wrapfigure as a float;
    - `\newpage`, `\columnbreak`;
    - `\newgeometry`, multicols, `\pagenumbering`, `\setcounter{page}` and fancyhdr in the body as sections;
    - `\today` and common text symbols.
  - **What it cannot place stays visible as LaTeX:** an unknown command with its arguments (`\cite{euler}`), an unknown environment's `\begin`/`\end` around its read content, or a picture file not found. `\label` alone is dropped, as it says nothing to a reader.
- **Maths CSharpMath lacks** (`Model/MathLatex`). About 40 everyday amsmath commands that CSharpMath does not know were found by testing, among them `\tfrac`, `\dfrac`, `\lvert`, `\boldsymbol`, `\overset`, `\underbrace`, `\pmod`, `\big(`, `\textbf` in maths, `\substack`, `\boxed`, `\cancel`, smallmatrix and gathered. Each is rewritten to an equal or close equivalent CSharpMath has, for typesetting and Word's equations only; the equation keeps what was written, so .tex export returns it unchanged. An aligned line with no `&` gets one, as CSharpMath wants two columns.
- **Tectonic for checking.** No TeX was installed. With the user's agreement, Tectonic 0.17.0 (MIT, self-contained) was downloaded into the session scratchpad only, nothing installed system-wide. The export harness compiles each .tex with it when `SHARPWRITER_TECTONIC` names it.

*Verified:*
- **Export harness, 59 new checks (57 LaTeX, 2 translation):**
  - four documents are written: maths, formatted, sections, merged;
  - each has balanced environments and braces, and **compiles with Tectonic (XeLaTeX)**; the PDFs were rendered and looked at;
  - title and headings, maths delimiters, escapes, nested lists and quote, nested tabular;
  - formatting, pictures as files, sections/columns/numbering/fields, multicolumn/multirow/rowcolor;
  - then each .tex is **read back and compared with the document it came from**: text, styles, lists, equations, tables and cells with their spans, pictures with sizes and wraps, formatting, alignment, and sections with margins, columns, numbering and headers. All are the same;
  - and the 40 translated commands all typeset and all become Word equations.
- **24 new unit tests:**
  - `LatexImporterTests` (9) read a paper as people write it: title, author, abstract, numbered sections, `\emph`, `\cite`, a footnote, accents, quotes, dashes, an equation with a `\label`, align, nested lists, a ruled tabular, a figure whose file is missing, an unknown theorem environment, `\\`, `\newpage`, and the class size; also a fragment, and lengths;
  - `MathLatexTests` (14) cover the rewrites.

  843 unit tests pass.
- **1 new input check:** a .tex with a picture beside it opens through the window's own Open path, with its title, heading, two equations and the picture at its size. The screenshot was looked at, and is how `\tfrac` was found.
- **Found on the way:**
  - a level skipped in a nested list made LaTeX that does not compile;
  - T1 under XeTeX lost "—" and "€", so the exporter now uses iftex;
  - `\multirow`'s placeholder cell shifted a row on import;
  - multicols at a section's start re-ended the previous section;
  - numbering never went back to arabic;
  - the harness's PNG was only a header, which TeX rightly refused.

*Known limits:*
- LaTeX keeps one paper size and orientation for a whole document; a section's own paper is written as a comment.
- CJK text needs xeCJK and a CJK font, which the export does not set up.
- wrapfigure inside multicols is not something LaTeX allows.
- Import does not cover: `\newcommand` macros (their uses are kept as visible LaTeX), bibliographies, cross-references, sections with the same page but different headers, and `\pagenumbering`'s own restart at 1.

**Phase 11 — footnotes and endnotes** (asked for by the user 2026-10-15). Their choices: footnotes and endnotes both; in PDF, notes gathered at the end of each section, since QuestPDF paginates by itself. Order:
- 11.1: notes in the document.
- 11.2: footnotes at the foot of their page and endnotes at the end, in page view, print and preview.
- 11.3: DOCX, RTF and LaTeX both ways, and PDF.

**Phase 11.1 — notes in the document. ✅ Done 2026-10-15.**

- **Model.**
  - `NoteContent` is the note's kind (footnote or endnote) and its own paragraphs, with their formatting. A run carries it (`Run.Note`, `Run.ForNote`, `IsNote`); the reference is one object-replacement character, so offsets, selection, undo, Find and copy need nothing new.
  - `TextDocument.NoteAt` and `Notes()`.
  - .swdoc saves a note's paragraphs on its run, through the same paragraph serialisation as the body (now shared, `ToDto`/`FromDto`).
- **Numbering** (`NoteNumbering`): by where notes stand, footnotes 1, 2, 3 and endnotes i, ii, iii, apart, as Word's defaults. Numbers are never stored, so inserting, deleting or moving a note renumbers the rest. The editor numbers notes at each layout, and the numbering is part of the line cache's stamp, so a reference with a stale number is never kept.
- **The reference** (`NoteReferenceRun`) is the number at 0.65 of the text's size, raised 0.38 of it, in the run's colour. On the text screen it is `[1]`, one cell a character.
- **Writing and editing.**
  - Insert > Footnote (Ctrl+Alt+F) and Insert > Endnote (Ctrl+Alt+D), as in Word, ask for the note's text first, then put the reference at the caret. A new note's text starts at 0.8 of the size around it.
  - The dialog (`NoteWindow`) edits the note in a #Writer editor of its own, in the main editor's colours, with B/I/U buttons and Ctrl+B/I/U; Ctrl+Enter is OK. It is titled with the note's number ("Footnote 3").
  - Double-click a reference to edit its note; the edit replaces it in place, as one undo step.
  - On the text screen, the dialog is the note's text as one line. Its formatting is kept unless the text is changed.
- **Clipboard:** a note copies to other programs as its text in brackets.
- **Exports, until 11.3:** references were left out. 11.3 writes them.

*Verified:*
- **8 new unit tests** (`NoteTests`):
  - one character carrying its note;
  - numbering apart, by order;
  - renumbering after a deletion;
  - never merged, formatting kept;
  - one object per run;
  - `SameAs`;
  - the file round trip with formatting;
  - order.

  851 unit tests pass.
- **10 new layout checks:**
  - the reference's size;
  - its number;
  - the caret stepping over it;
  - the current note;
  - footnotes and endnotes numbered apart;
  - an insertion before renumbering, and undo restoring;
  - replacing in place keeping the number;
  - the text-screen label.
- **7 new input checks:**
  - Ctrl+Alt+F and Ctrl+Alt+D on the text screen;
  - Enter inserting the note at a smaller size, and Esc leaving the document alone;
  - a double-click in the window opening "Footnote 1" in its own editor;
  - italic given there kept on OK, and undone by one Ctrl+Z.
- **Chrome harness:** the dialog, with formatting in the note, was rendered and looked at.

**Phase 11.2 — notes on the page. ✅ Done 2026-10-15.**

- **Footnotes at the foot of their page.**
  - In `ArrangePages`, each line's footnotes are laid out as it is placed (`LayOutNote`: the number raised, a space, then the note's own formatted runs, wrapped to the page's text width).
  - A line goes on only if it fits **with** its footnotes: the page's text area shrinks by the room its notes take, plus a rule's space for the first. So a reference and its note always share a page; a line that would not fit with its notes moves to the next page.
  - Table bands do the same with the footnotes in their cells, nested ones included.
  - The notes stack in order up from the foot, under a short rule a third of the width.
- **Endnotes at the end:** after the last line of text, under the same rule, the full width of the page, on to new pages as they need. A note is not split.
- **Drawn the same everywhere on paper:** page view, print, and print preview, which uses the editor (`DrawNotes` from both `DrawPages` and `RenderPageForPrint`).
- **The note's number is raised.** Avalonia's text layout does not raise a run within it, so the number's room is kept by an invisible copy and the number is drawn raised over it.
- **Clicking a note's text** selects its reference; a double-click opens the note.
- Draft view and the text screen show references only, as Word's draft view does.

*Verified:*
- **8 new layout checks** on 24 paragraphs with 8 footnotes and 2 endnotes:
  - all placed;
  - every footnote on its reference's page, at the foot, below that page's text, stacked without overlapping;
  - the last line of text lands later than without notes (the room is really taken);
  - endnotes after the last line, in order;
  - none in draft or text mode;
  - printed at the foot of the sheet, with ink checked.

  Page view, a printed footnote page and the endnote page were rendered and looked at; that is how the unraised number was found.

*Known limits:*
- In a multi-column section, notes span the page; a column already filled is not shortened afterwards for a footnote from a later column.
- A footnote does not continue onto the next page; a long one makes its line move on instead.
- In a table band taller than a page, its footnotes are drawn at the foot without room being kept for them.

**Phase 11.3 — notes in files. ✅ Done 2026-10-16. Phase 11 is complete.**

- **DOCX, both ways.**
  - Out: `footnotes.xml` and `endnotes.xml` (`DocxNotes`), each with Word's two separator notes (ids -1 and 0) and the notes from 1. A note starts with Word's own reference mark, raised, and a space, then its paragraphs with their formatting. The body's reference is a raised run with `w:footnoteReference` or `w:endnoteReference`.
  - In: a reference reads its note's paragraphs from the notes part; the reference mark and the space after it are not the note's text.
- **RTF, both ways.**
  - Out: `{\super\chftn}{\footnote …}` at the reference, the note's paragraphs inside the group, `\ftnalt` for an endnote; the header says endnotes at the document's end, numbered i, ii, iii (`\fet2\aenddoc\aftnnrlc`).
  - In: `{\footnote}` is read as a note instead of being skipped, its paragraphs kept apart from the body's; `\ftnalt` makes it an endnote. A note inside a note is skipped.
- **LaTeX, both ways.**
  - Out: `\footnote{…}` and `\endnote{…}` (the `endnotes` package, numbered in roman, with `\theendnotes` before `\end{document}`). A note's paragraphs are joined with `\par`; its size is left to the class.
  - In: `\footnote` and `\endnote` become notes, their argument read as paragraphs at footnote size; `\theendnotes` is dropped.
- **PDF**, as the user chose: references raised, each run of pages' footnotes gathered at its end under a short rule, and the endnotes after the last, under another. QuestPDF paginates by itself, so it cannot say which page a reference lands on.

*Verified:*
- **3 new unit tests** (RTF: a group inside a note, `\plain` inside a note, and Word's own shape of note); two older tests changed from "footnotes dropped" to "footnotes held". 854 unit tests pass.
- **14 new export checks** (`tools/export-harness/Notes.cs`): two sections, four footnotes (one of two paragraphs with bold and italic, one in a table cell) and two endnotes.
  - DOCX validates; its notes parts, separators and references are right; it reads back the same.
  - RTF has its groups, `\ftnalt` and `\chftn`; it reads back the same.
  - LaTeX has `\footnote`, `\endnote` and `\theendnotes`; it compiles with Tectonic and reads back the same.
  - "The same" means each note's kind, its text, its bold and italic, and the text just before its reference.
  - The PDF was rendered and looked at: footnotes 1–3 at the end of the first section's page, 4 at the end of the second, then i and ii.
- **What the checks found:** the RTF importer read nothing at all from a document whose notes held a group or `\plain`. A group inside the note inherited the "closing me ends the note" flag, and `\plain` dropped it.

*Known limits:*
- PDF footnotes are gathered at the end of each run of pages rather than at the foot of each page.
- Word's note separators and continuation notices are written as Word's defaults and not read back; nor are custom note marks (`w:customMarkFollows`), or numbering options other than the defaults.
- LaTeX: `\footnotemark`/`\footnotetext` pairs are kept as visible LaTeX.

**Phase 12 — regular expressions, then several documents** (asked for by the user 2026-10-16). Their choices: in Find, regular expressions (not Word's special characters, highlighting every match, or searching in notes); for documents, tabs in one window *and* Move to New Window. Order:
- 12.1: regular expressions in Find and Replace.
- 12.2: tabs, one document each.
- 12.3: a tab moved out into a window of its own.

**Phase 12.1 — regular expressions. ✅ Done 2026-10-16.**

- **Use regular expressions**, a box in Find and Replace ("Regex" on the text screen), remembered with the other options.
- **`SearchQuery`** makes a term ready to search with, plain or a pattern, and gives each match's start and length. `FindSession` and both dialogs use it; plain text searches as before.
- **Patterns** are .NET's, over the document's text:
  - a paragraph mark is `\n`, so `^` and `$` are a paragraph's start and end and `.` stays inside one;
  - `\n` in a pattern finds a paragraph mark, and replacing it joins paragraphs;
  - matches are taken left to right, without overlapping;
  - an empty match is not a match, since there is nothing to select.
- **Match case and Whole word** still apply. Whole word means no letter, digit or underscore either side, as for plain text.
- **The replacement** can use `$1`, `${name}`, `$0` and `$$`, as .NET has them. `\t` is a tab, `\n` a new paragraph formatted like the one it is in, and `\\` a backslash.
- **Each replacement keeps the formatting it replaces.** Replace All is one undo step: the session works out every span and its text, and the editor applies them (`ReplaceSpans`).
- **A broken pattern** is said in the dialog as it is typed ("Pattern error: Not enough )'s (at character 10).") instead of searching.
- **A runaway pattern** is stopped after 2 seconds with a message, instead of hanging the window.
- **A selection seeds Find** escaped, so it still finds itself.

*Verified:*
- **23 new unit tests** (`RegexSearchTests`) cover:
  - lengths, plain text, case, whole word (including accented words), `^`/`$`, paragraph marks, and empty matches;
  - four broken patterns, groups (named and numbered), and replacement escapes;
  - a runaway pattern;
  - Find Next and Previous, Replace with groups, Replace All as one edit, a broken pattern doing nothing, and an escaped seed.

  877 unit tests pass.
- **7 layout checks** in the real editor:
  - dates turned round, each keeping its bold or italic;
  - `^` per paragraph, with a footnote after the match left in place;
  - one undo per Replace All;
  - `\n` splitting a centred paragraph into centred ones, and joining them again;
  - Find Next walking whole matches and wrapping.
- **9 input checks** (the real dialogs, headless):
  - the text screen's Regex box, its count, a whole match selected, and a broken pattern said;
  - the window's box, a live error, the count, Replace All with groups, undo, and the choice remembered.

  Both dialogs were captured and looked at.

*Known limits:*
- Search covers the body only, not notes' own text.
- The match count and Find Previous search the whole document each time. That is fine for books, but not instant for very long ones.
- Not Word's wildcards or `^p`-style codes.

**Phase 12.2 — several documents, in tabs. ✅ Done 2026-10-16.**

- **A tab a document** (`DocumentTab`): its own editor and scroller, file path, unsaved flag, keep-format answer, crash snapshot, undo history, and Emacs and WordStar keymaps. The window shows the front one; everywhere else "the editor" means the front tab's, so menus, toolbar, dialogs, Find and the function keys act on whichever is in front.
- **New and Open:**
  - File > New (Ctrl+N, the toolbar's New, and a "+" on the strip) opens a new document, Document2, Document3 and so on, in a tab of its own. It no longer asks about the one in front.
  - Opening a file (Open, Recent Files, the file Windows starts SharpWriter with) puts it in the front tab if that is new, empty and untouched, and in a new tab otherwise.
  - A file already open is brought forward instead of being opened twice.
- **The tab strip**, under the toolbar, appears once there are two documents. Each tab has the document's name (the full path as its tip), a dot while unsaved, and a close button. Click to bring a tab forward; the middle button closes it.
- **Keys:** Ctrl+Tab and Ctrl+Shift+Tab step through the documents, round the end, in every view and keymap. Ctrl+W closes the front one; in Emacs mode Ctrl+W stays kill-region.
- **The Window menu:** Next Document, Previous Document, Close Document, then every document by number (`_1`–`_9`), the front one ticked and an unsaved one starred. It is also the text screen's way to them.
- **The text screen** has no strip. Its status line says "Doc 2/3" once there are several, as Word for DOS numbered its windows.
- **Closing:**
  - A document with unsaved changes is brought forward and asked about first.
  - Closing the last one leaves a new, empty document.
  - Closing the window asks about each unsaved document in turn, and Cancel on any keeps the window open.
- **The look is shared.** View, zoom, theme, colours, margin guides and the text screen's palette carry to the document that comes forward (`DocumentEditor.CopyViewFrom`), so a theme or zoom chosen with one document in front holds for all.
- **Autosave and recovery:** each document is snapshotted on its own. After a crash, Recover brings every unsaved document back, each in a tab, instead of only the newest.
- **Found while building it:**
  - a new document could be undone once, taking its page setup back to before the defaults were applied;
  - on the text screen, a document opened from the Open dialog did not get the keyboard, because the dialog closing gave focus back to the document that had been in front.

  Both are fixed.

*Verified:*
- **27 new input checks** on the real window, headless:
  - one document showing no strip, and Ctrl+N opening a second named the next Document, with the first's text, view and zoom;
  - typing, undo and Replace All touching only the front document;
  - Ctrl+Tab and Ctrl+Shift+Tab;
  - the Window menu's list and choosing from it, and a theme holding across documents;
  - opening into a new tab, into an untouched one, and an open file brought forward;
  - Ctrl+W on a saved document, the prompt and Don't Save on an unsaved one, and the last close leaving an empty document;
  - on the text screen, "Doc 2/2", Ctrl+Tab, the Window menu and choosing by number, and the strip back after.
- **Older checks moved to the new behaviour:**
  - the unsaved prompt is now reached by Ctrl+W;
  - a file reopened while open is brought forward, so "asks afresh" closes it first;
  - a startup file goes in the first document, not beside it.
- The strip and the text screen's Window menu were captured and looked at. All suites pass: 877 unit tests, and the layout, export, input and chrome harnesses.

*Known limits:*
- Tabs cannot be reordered by dragging.
- Recovery after a crash is offered by the first window only.

**Phase 12.3 — Move to New Window. ✅ Done 2026-10-16. Phase 12 is complete.**

- **Move to New Window** is in the Window menu and on a tab's right-click menu (with Close). It takes the document out of the window into a new one of its own, whole: its editor, undo history, unsaved changes and crash snapshot all go with it (`MainWindow.MoveTabToNewWindow`, the `MainWindow(DocumentTab)` constructor, and `Wire`/`Unwire` moving the window's hooks).
- **The new window** opens a little below and to the right of the old one, at its size, with its settings saved first so both look alike. It does not offer crash recovery; only the window the app starts with does.
- **The only document cannot be moved**, since that would leave its window empty; the item is greyed.
- **Each window's Window menu lists the other windows' documents** after its own, numbered on, with "(window 2)" after each. Choosing one brings that window forward with that document in front.
- **Closing a window** asks about its own unsaved documents only. The app ends when the last window closes.
- **Recent files** are merged as a window saves its settings, so a list another window added to is not lost.

*Verified:*
- **11 new input checks:**
  - the document in a window of its own, with its unsaved changes and its undo history;
  - the old window left with one document and no strip;
  - moving the only document not offered;
  - each Window menu listing the other window's documents;
  - typing in the new window touching only its document;
  - closing it asking first, and Don't Save leaving the first window, whose menu then drops it.
- The new window was captured and looked at. All suites pass.

*Known limits:*
- A document cannot be moved back into an existing window. Tabs cannot be dragged between windows.
- Settings changed in one window reach another only when it next opens; the last window closed saves its own.

**The user manual and the tour video** (asked for 2026-10-16 and 17, before further features).

- **The manual:** `docs/SharpWriter-User-Manual.pdf`, built by `tools/manual`. It is shipped beside the program and opened by **Help ▸ User Manual**.
- **The tour:** `docs/SharpWriter-Tour.mp4`, about three minutes, captioned, with the app's own typewriter sounds. It is built by `tools/video` (see tools/README.md) and not committed, since it is 24 MB.
- **Three typing bugs found while filming, all fixed and checked in the layout harness (`Checks.Styles.cs`):**
  - Choosing a style for an empty paragraph, then typing, gave text in the old lettering, not the style's. A Title chosen first came out in body text.
  - After Enter at the end of a heading, the new paragraph was Normal, but its text was still in the heading's lettering.
  - Tab in an empty list item, then typing, gave the bare default font (Consolas 14). An empty paragraph with no runs now takes the format of the text before it when that is in the same style, and its style's lettering otherwise (`TextDocument.CharacterFormatAt`).
- **New documents** now carry styles in the chosen font, so Normal text after a heading is in it, not in the style sheet's own default.

**Phase 13 — navigation pane and table of contents** (asked for by the user 2026-10-17). Their choices:
- a navigation pane that jumps, follows the caret, **and rearranges** (drag a section; promote and demote);
- a table of contents that is **always live**;
- **native** in each format: Word's TOC field in DOCX and RTF both ways, links in PDF, `\tableofcontents` in LaTeX.

Order:
- 13.1: outline and pane.
- 13.2: rearranging.
- 13.3: the contents in the document.
- 13.4: the contents in files.

**Phase 13.1–13.2 — the navigation pane, and rearranging by outline. ✅ Done 2026-10-18.**

- **The outline** (`Model/DocumentOutline`):
  - Each heading with its level (from the style's outline level: Title and Heading 1 are 1, Heading 2 is 2, Heading 3 is 3) and the section it heads, down to the next heading at its level or above.
  - Headings in tables are left out, since a section cannot start in a cell.
  - The rearranging is model operations, with no UI:
    - `MoveSection`: a section, whole, to before another heading or to the end. The document's final empty paragraph stays last.
    - `PlaceAbove` / `PlaceBelow`: one step past a neighbour at the same level.
    - `ChangeLevel`: a heading and every heading under it, up or down a level. Text is restyled, keeping its direct formatting. Refused past Heading 1 or 3, and for a Title.
- **The pane** (`NavigationPane`; View ▸ Navigation Pane), down the left with a handle to widen it:
  - A folding outline. Click a heading to go to it; it scrolls to near the top.
  - The heading the caret is under is highlighted, following the caret as it moves.
  - Drag a heading to move its section, with a drop line showing where it will land.
  - Right-click for Promote, Demote, Move Up and Move Down.
  - With the pane focused, arrows, Enter and Alt+Shift+arrows work.
  - Its visibility and width are remembered.
- **Alt+Shift+arrows in the document**, with the caret in a heading, promote, demote or move it, as in Word. Elsewhere, the status bar says why nothing happened.
- **Each rearrangement is one undo step** (`DocumentEditor.RearrangeParagraphs`).
- **On the text screen** the pane gives way to a Navigation box: the indented headings, with Go To, Up, Down, Promote and Demote. The box stays open between moves.

*Verified:*
- **11 new unit tests** (`OutlineTests`): levels and sections, the caret's heading, display text, table headings left out, moving whole sections, the final paragraph kept last, moves into a section refused, stepping, demoting with sub-headings, the limits, and a Title.
- **14 new input checks** on the real window:
  - the outline shown, and a click going to a heading;
  - the highlight following the caret;
  - a drag moving a section, and one undo putting it back;
  - Alt+Shift+Right, Left and Up, and the refusal message;
  - folding hiding only the folded heading's sub-headings;
  - on the text screen, the pane hidden, the Navigation box listing the headings, Enter going to one, and the pane back afterwards;
  - and closing the pane.
- **Found by the checks:** folding hid nothing, because a test in the pane's rebuild was the wrong way round. A fold arrow drawn without a background also took clicks only on its ink.

**Phase 13.3 — the table of contents in the document. ✅ Done 2026-10-18.**

- **One object character** (`TocContent` on a run: title and depth), in a paragraph of its own. Its entries are never stored; they are the document's headings, read afresh at every layout, so it is always live. Being one character, it never moves the text after it as headings come and go, so undo, offsets and selection stay sound. `.swdoc` keeps the title and depth.
- **Laid out row by row** (`DocumentEditor.Contents.cs`):
  - Its line is one row tall (`ContentsTextRun`, drawing nothing) and holds the caret.
  - The layout then places its rows after it: the title, then a row per heading. Each moves on to the next column or page when the slot is full, as lines do, in page view, draft view and on the text screen.
  - The editor draws every row from that placement: indented by level, the text cut short with an ellipsis if need be, dot leaders, and the page number right-aligned. Numbers come from where each heading landed, in its section's numbering format.
  - The text screen draws the same in whole cells. Draft view has no pages, so no numbers.
  - Printing and preview draw the rows too.
- **Using it:**
  - Insert ▸ Table of Contents puts one at the caret, splitting the paragraph if need be (one undo step). Inside a table it is refused, with a reason.
  - Ctrl+click an entry to go to its heading; a plain click selects the whole table of contents.
  - Copying it to another program gives its title and its entries with their page numbers.
  - The document's Title is not listed, as Word leaves it out.

*Verified:*
- **1 new unit test:** one character, through `.swdoc` and back. 889 pass.
- **11 new layout checks:**
  - the rows, with each number equal to the page its heading is on;
  - the rows stacked below its line, with the text after them;
  - live as a heading is renamed and another added;
  - Ctrl+click and a plain click;
  - 70 headings running over three pages, none past a page's foot;
  - draft view without numbers;
  - the text screen a cell a row, with numbers;
  - inserting in a paragraph of its own, then one undo.
- **3 new input checks** on the real window: the menu, the status message, and a real Ctrl+click. Page view and the text screen were captured and looked at.

**Phase 13.4 — the table of contents in files. ✅ Done 2026-10-19. Phase 13 is complete** (version 0.6.0).

- **Styles in Word and RTF files** (`ExportHelper.Contents.cs`). DOCX and RTF had written headings as direct formatting only, so Word saw no headings. The manual had said otherwise; it now says what is true.
  - **DOCX** has a styles part: each paragraph style under Word's id and name (`Heading1`, "heading 1") with its spacing, alignment, font and outline level. The Title has no outline level, so Word does not list it either.
  - Each paragraph names its style (`w:pStyle`, first in `w:pPr`).
  - **RTF** has a `{\stylesheet}` with the same, and each paragraph writes `\sN`, plus `\outlinelevelN` for a heading.
  - Bold or italic that the style has and a run lacks is written as off (`w:b w:val="0"`, `\b0`). Spacing and indents that the style has and a paragraph lacks are written as zero. Otherwise the style would supply them.
  - The importers already read styles by name, so headings now come back as headings from RTF too.
- **DOCX:** Word's own table of contents.
  - A content control in the "Table of Contents" gallery holds the title in the TOC Heading style, then the field `TOC \o "1-N" \h \z \u`.
  - Its result is an entry a paragraph, in styles TOC1–3 (indent, right tab with dot leader). Each entry is a hyperlink to a `_TocN` bookmark on its heading, with a tab and a `PAGEREF` field.
  - Page numbers are the editor's own (`DocumentEditor.HeadingPageNumbers`, passed by Save and Export). `w:updateFields` asks Word to recompute them on opening.
  - With no headings it says "No table of contents entries found.", as Word does.
- **RTF:** the same field, `{\field{\*\fldinst {TOC ...}}{\fldrslt ...}}`, with its entries (right tab, dot leader, page) as the result. The title is marked `{\*\swtoctitle}` so #Writer reads it back as the title. The headings are bookmarked.
- **PDF:** each listed heading is a QuestPDF section. Each entry is a row linked to it (`SectionLink`), with the page QuestPDF put it on (`BeginPageNumberOfSection`). This is the absolute page: under restarted or roman numbering it is the PDF page, not the printed number.
- **LaTeX:** `\renewcommand{\contentsname}{…}`, `\setcounter{tocdepth}{N}` and `\tableofcontents`. Headings are `\section*` and the like, which are not listed by themselves, so each listed one gets `\addcontentsline`. Text that is not bold in a bold heading is `\textmd{}` (and `\textup{}` for italic), which the importer now reads too.
- **Reading back:**
  - DOCX: a "Table of Contents" content control, or a bare TOC field (skipped to its end, counting nested fields), becomes a `TocContent`. Its title comes from the control's first paragraph outside the field, and its depth from `\o`.
  - RTF: a TOC field in the body becomes one, with the `\swtoctitle` paragraph as its title.
  - LaTeX: `\tableofcontents` becomes one, with `\contentsname` and `tocdepth`. `\addcontentsline` is dropped.

*Verified:*
- **23 new export checks** (`tools/export-harness/Contents.cs`):
  - DOCX: schema-valid. Styles part, heading `pStyle`s, the content control and field, three links to three bookmarks with the editor's pages, the title, `updateFields`, and the explicit not-bold.
  - Reading back gives the same title, depth, headings, styles and boldness from DOCX, RTF and LaTeX.
  - A bare TOC field reads back too.
  - RTF: style sheet, field, bookmarks, and balanced braces.
  - LaTeX compiles (Tectonic).
  - PDF: three links.
  - An empty table of contents in DOCX and PDF.
- The PDF was rendered and looked at. 287 export checks, 889 unit tests, and the layout, input and chrome harnesses all pass.
- **Opened in Word on 2026-10-21** (see 'Word check of Phases 11-15' below).

**Phase 14: adventure writing mode, D&D 5e** (asked for by the user on 2026-10-19). A second system, DCC, comes later, so nothing here may assume 5e is the only one. The user's choices:
- **SRD 5.2** (the 2024 rules, CC-BY-4.0), with the credit the licence requires.
- **All four parts:** adventure styles, stat blocks, the SRD library and the encounter helper.
- **A stat block is one live object,** edited in a dialog. Modifiers are worked out from the scores, and it exports natively.
- **Per document:** File ▸ New Adventure. The file remembers it is an adventure and gets the Adventure menu and module-style pages.
- **SRD content from the official SRD 5.2.1 PDF,** downloaded (the user agreed) and extracted into bundled JSON by a checked-in tool.

Order:
- 14.1: adventure documents and styles. ✅ Done 2026-10-20 (below).
- 14.2: stat blocks. ✅ Done 2026-10-20 (below).
- 14.3: the SRD library. ✅ Done 2026-10-20 (below).
- 14.4: the encounter helper. ✅ Done 2026-10-20 (below). **Phase 14 is complete** (version 0.7.0).

**Phase 14.1: adventure documents and paragraph boxes. ✅ Done 2026-10-20.**

- **Paragraph boxes** (`Model/ParagraphBox`, on `ParagraphFormat.Box`): shading, and rules on all four sides, the left alone, or top and bottom.
  - Neighbours with an equal box share one, as Word joins identical borders.
  - Within a box, paragraphs are `Gap` (4pt) apart and their own spacing is set aside. At its ends the layout leaves room for its `Padding` (5pt) (`SpaceBeforeOf`/`SpaceAfterOf` in `DocumentEditor.Boxes.cs`, used by page view, draft view and column balancing).
  - Across the column it stands `Inset` (6pt) outside the text's indents.
  - It is drawn under the text, broken where a column or page breaks, on screen, in print and on the text screen (rules only, in the screen's rule colour).
- **Adventures** (`Model/Adventure.cs`):
  - `TextDocument.Adventure` (`AdventureSettings`: the system's id) is kept in `.swdoc`.
  - `AdventureSystem` is the system: its name, its SRD credit, its body text, its styles and its page. `Dnd5e` (SRD 5.2) is the only one; DCC will be another instance.
  - The 5e look: Palatino body text, headings in the books' dark red, two columns. New styles: Read-Aloud (shaded tan, red rule on the left), Area (a level-3 heading followed by Read-Aloud), Sidebar and Sidebar Heading (shaded green, ruled above and below), and DM Note (a bar in the margin).
  - `NewDocument` gives a skeleton: the title and its line in a one-column opening section, then the columns after a continuous break.
  - `Restyle` makes an existing document an adventure by delta (`StyleSheet.RestampParagraph`, the paragraph counterpart of `Restamp`), so what the user set stays.
- **Undo** can now carry the document's state: `UndoStack.ApplyWithState` and `DocumentState` (styles and adventure). Making a document an adventure, or ordinary again, is one undo step (`DocumentEditor.RestyleDocument`).
- **The window** (`MainWindow.Adventure.cs`):
  - File ▸ New Adventure; Format ▸ Make This an Adventure (shown only for an ordinary document).
  - The Adventure menu, shown only for an adventure: the styles, and Make an Ordinary Document.
  - The style box now lists the document's own styles.
  - The text screen's menu bar leaves out hidden menus and is rebuilt when it is drawn, so Adventure comes and goes there too.
- **Files** (`ExportHelper.Boxes.cs`):
  - DOCX: `w:pBdr`/`w:shd` on paragraphs and styles; the system as a document variable (`SharpWriter.Adventure`).
  - RTF: `\brdrl` and the like, `\cbpat`, in paragraphs and the style sheet; `{\*\docvar}`.
  - PDF: each run of boxed paragraphs in one bordered, shaded container.
  - LaTeX: `tcolorbox` (breakable), with `\swstyle{…}` marking styles LaTeX has no structure for and `\providecommand{\swadventure}{…}`. Both are ignored by LaTeX and read back by #Writer.
  - All four importers (`.swdoc`, DOCX, RTF, LaTeX) read the adventure back with its system's styles, and DOCX and RTF read boxes from borders and shading.

*Verified:*
- **19 layout checks** (`Checks.Adventure.cs`): the new adventure and its sections; box bounds, padding and gap; one box per run; a box split across columns; draft view and the text screen; restyling by delta; undo and redo of the style sheet; `.swdoc`.
- **14 export checks** (`tools/export-harness/Adventure.cs`): DOCX valid, with the variable and the borders on paragraphs and styles; RTF; LaTeX compiled with Tectonic; every format read back identical (style, text, box); an ordinary document stays ordinary. The PDF was rendered and looked at.
- **10 input checks** on the real window: the menus, New Adventure, Adventure ▸ Sidebar, Make an Ordinary Document and undo, Make This an Adventure and undo, and the text screen's menu bar.
- All suites pass: 889 unit tests, 302 export checks, and the layout, input and chrome harnesses.

**Phase 14.2: stat blocks. ✅ Done 2026-10-20.**

- **The model** (`Model/StatBlock.cs`), UI-free:
  - `StatBlockContent` holds a creature: name, size, type, alignment, AC, an initiative override, HP and hit dice, speed, the six scores, save proficiencies, skills and the other properties, the challenge rating, and five sections of `StatEntry` (traits, actions, bonus actions, reactions, legendary actions, plus the legendary intro).
  - What follows from the numbers is worked out, never stored: modifiers, saves (adding the proficiency bonus when proficient), initiative, and XP and PB from the CR.
  - `Lines()` is the 2024 layout as `StatLine`s (name, subtitle, rules, properties, the ability header and rows, section headings, entries with bold-italic names). Every view and format draws from it.
  - Equality is by content (JSON), so lists compare by what is in them. `ToJson`/`ToBase64` carry it whole in files.
  - `ParseEntries`/`EntriesText`: an entry a line, "Name. Text".
- **In the document:**
  - One object character (`Run.StatBlock`), kept in `.swdoc`.
  - Laid out like the table of contents (`DocumentEditor.StatBlocks.cs`): its line is a thin top row, and its rows are placed after it, each going on to the next column or page as one fills.
  - Drawn shaded, with an accent bar at the top and foot, wrapped text with bold and italic spans, and the abilities on fixed stops sized from the column.
  - The text screen draws it in whole cells.
  - A click selects it; a double-click edits it. `InsertStatBlock` puts one in a paragraph of its own, and `ReplaceStatBlock` changes one in place; each is one undo step.
- **The dialog** (`StatBlockWindow`): the fields on the left and a live preview (a #Writer editor) on the right. It starts from a goblin warrior. On the text screen, every field a line, with a section's entries joined by " // ".
- **The window:** Adventure ▸ Insert Stat Block and Edit Stat Block, and a double-click on a block.
- **Files** (`ExportHelper.StatBlocks.cs`; LaTeX in `LatexWriter`): each sets the lines as the editor does, and keeps the creature whole for reading back.
  - DOCX: shaded, ruled paragraphs on tab stops, in a content control tagged `SharpWriter.StatBlock.N`, which names the document variable holding its JSON.
  - RTF: `{\*\swstatblock base64}`, then the paragraphs, then `{\*\swstatblockend}`.
  - LaTeX: a `swstatblock` tcolorbox whose argument is the base64, with the abilities in a `tabular*`.
  - PDF: a shaded, barred container.
  - The DOCX, RTF and LaTeX importers each read the stat block back whole and skip what shows it.

*Verified:*
- **20 layout checks** (`Checks.StatBlocks.cs`): modifiers, signs, XP and PB at several CRs, saves, initiative, the lines, entry parsing, equality and JSON; rows stacked, wrapped, and running on into the next column; draft view and the text screen; current, replace and undo, insert, `.swdoc`.
- **13 export checks** (`tools/export-harness/StatBlocks.cs`, a goblin and a legendary dragon): DOCX valid, with a control and variable for each and the right numbers shown; RTF; LaTeX compiled with Tectonic; each format read back to the same JSON; the PDF rendered and looked at.
- **8 input checks** on the real window: the dialog and its preview, OK, a real double-click to edit, OK and undo, and the text-screen dialog.
- The editor, dialog, text screen and PDF were captured and looked at. Fixes from looking: the ability columns are set on fixed stops sized to the column, after names ran into scores and MOD and SAVE ran together.
- All suites pass: 889 unit tests, 315 export checks, and the layout, input and chrome harnesses.

**Phase 14.3: the SRD library. ✅ Done 2026-10-20.**

- **The source.** Wizards' SRD 5.2.1 PDF (CC-BY-4.0), downloaded with the user's agreement into the session scratchpad. It is not kept in the repository.
- **The extractor** (`tools/srd`, on PdfPig, Apache-2.0; a build tool, not shipped) reads the PDF by its fonts:
  - Monsters (pages 258–364, the animals included): from a 15-point GillSans name. Then the Optima italic size, type and alignment; AC with initiative, HP, speed; the ability rows' 18 numbers; the bold-labelled properties; and the sections, each entry starting at its bold-italic name. A save above the modifier marks a proficiency. Initiative is kept only where it is not the Dexterity modifier.
  - Spells, magic items and glossary conditions: from a 12-point GillSans heading, the italic line under it as the summary, then paragraphs. A paragraph starts at a first-line indent, at GillSans (a spell's labelled properties, a table's row, a sub-heading), or at the body again after GillSans. Bold and italic are kept as spans.
  - Words hyphenated at a line's end are joined again.
  - It checks itself: every modifier against its score, every save against modifier plus PB, every CR known, an action for each monster. The two notes it reports are real, not misreadings: the Shrieker Fungus has no actions, and the Young White Dragon's Int save in the PDF is not modifier plus PB.
  - Output: `SharpWriter/Assets/srd-5.2.1.json` (1.1 MB, an Avalonia resource): 330 monsters, 339 spells, 258 magic items, 15 conditions, and the credit.
- **The model** (`Model/SrdLibrary.cs`):
  - `SrdEntry` is a monster as `StatBlockContent`, or paragraphs of `StatSpan`s, with a summary.
  - `Search` finds names that start with the query, then names that contain it, then text that does, every word required, optionally by kind.
  - `ToParagraphs` gives a Heading 3, the italic summary and the paragraphs.
  - `CreditParagraph` and `IsCredited` handle the credit.
- **Stat blocks gained** a lair XP ("XP 5,900, or 7,200 in lair"). They also now set the 2024 labels in italic inside entries ("Melee Attack Roll:", "Hit:", "Constitution Saving Throw:", "Failure:", "Trigger:" and the like) by pattern (`StatBlockContent.WithLabels`), in the user's own blocks as well.
- **The library** (`SrdLibraryWindow`; Adventure ▸ SRD Library):
  - A search with kind buttons, the matches, and the chosen entry previewed by a #Writer editor as it will go in.
  - Insert, Enter or a double-click puts a monster in as a stat block to edit, and anything else as paragraphs (`DocumentEditor.InsertParagraphs`).
  - The first insertion adds the credit paragraph at the end of the document (`AppendParagraph`), once.
  - On the text screen: a search line, the kinds, a list, and a pane with the entry's text (`TextPane.Lines` is now settable).
  - `SrdData` loads the bundled library once.
- **Known limit:** a table inside an entry (a magic item's charges, say) comes in as lines of plain text, a row each, not as a table.

*Verified:*
- **12 new unit tests** (`SrdLibraryTests`): the exact counts; unique names; the fifteen conditions; the Aboleth field by field; joined hyphenations; the Goblin Warrior agreeing with `StatBlockContent.Sample`; every monster with a known CR, something to do, scores 1–30, and a file round trip; Fireball's bold labels and paragraphs; an item's rarity; search order, kinds and multiple words; insertion paragraphs; the credit. 901 pass.
- **5 input checks** on the real window: the library lists all 942 entries, a search finds and previews the Aboleth, Insert puts it in with the credit once, and on the text screen typing "fireball" and Enter puts the spell in with no second credit.
- The library window, the text-screen library and the manual's shot were looked at. Layout, export (315), input and chrome harnesses pass.

**Phase 14.4: the encounter builder. ✅ Done 2026-10-20. Phase 14 is complete** (version 0.7.0).

- **The rules** (`Model/Encounter.cs`, UI-free). The XP Budget per Character table (Low, Moderate, High, levels 1–20) is taken from SRD 5.2.1 page 202, read from the PDF, not from memory.
  - The party's budget is each character's added up, and groups of different levels are allowed (`PartyGroup`).
  - The encounter is its monsters' XP added up, with no multipliers, as the 2024 rules have it. A monster in its lair counts its lair XP.
  - `Rate` gives the lowest budget the total fits in (Low, Moderate, High), or Beyond High.
  - `Summary` writes the DM note, with English plurals ("Wolves", "Goblin Bosses", "Swarm of Rats" left alone).
- **The party is kept** with the adventure (`AdventureSettings.Party`, in `.swdoc`; equality by content).
- **The builder** (`EncounterWindow`; Adventure ▸ Encounter Builder):
  - The party in two lines (a second level for mixed parties).
  - A search over the document's stat blocks (first) and the SRD's monsters. Add, +1, −1 and In Its Lair.
  - The verdict, total, budgets and a bar towards High, all live.
  - Insert Encounter puts a DM note summing it up at the caret. Unless unticked, it also adds the stat blocks of monsters the document lacks, with the SRD's credit once if any are the SRD's.
  - On the text screen: the party fields, a search, the matches (Enter adds one, `*` marks the document's own), the encounter (Enter takes one away), the budgets and the verdict.

*Verified:*
- **22 new unit tests** (`EncounterTests`):
  - the table at six levels, and levels beyond it;
  - the SRD's three worked examples: four 1st-level characters' Low budget of 200, with the Bugbear Warrior, two Giant Wasps and six Giant Rats each Low; five 3rd-level characters' Moderate budget of 1,125; six 15th-level characters' High budget of 46,800;
  - a mixed party; the rating at every boundary; lair XP; the summary word for word; plurals and ordinals; the party through `.swdoc`.
  - 923 pass.
- **6 input checks** on the real window: the document's stat blocks offered first; budgets and a Low rating for 600 XP against four 3rd-level characters; Moderate with one more Goblin Boss; Insert putting in the DM note and both stat blocks, with the credit still once; the party kept; and the text-screen builder opening with the party as it was left.
- **Found by the checks:** "2 Goblin Boss". Names ending in "ss" now take "es".
- The builder and its text-screen version were captured and looked at.

**Phase 15: DCC RPG adventures** (asked for by the user on 2026-10-20, as the second system after 5e). Goodman Games publishes no SRD, and the rulebook's OGL designation reserves DCC's distinctive mechanics, spell names and proper nouns as product identity. Its full terms could not be confirmed. The user's choices:
- **No bundled DCC content** (no monsters, no spells) until the licence is settled.
- **DCC's own stat block:** the one-paragraph style of Goodman's modules ("Goblin (3): Init +1; Atk spear +1 melee (1d8); AC 10; HD 1d6; hp 4 each; MV 20'; Act 1d20; SV Fort +0, Ref +1, Will -1; AL C."), a live object edited in a dialog.
- **No encounter builder for DCC**, which has no XP budgets. The menu item is hidden for it.

Order:
- 15.1: DCC adventures: the look, styles (Judge Note), skeleton, choosing the system, and an Adventure menu that adapts to it.
- 15.2: DCC stat blocks, in every format.

**Phase 15.1: DCC adventures. ✅ Done 2026-10-21.**

- **`AdventureSystem.Dcc`** ("DCC RPG", id `dcc-rpg`) is the second system. What differs between systems is now each system's own:
  - `NoteStyle` ("DM Note" / "Judge Note") and `StyleNames`;
  - `HasEncounterBudgets`;
  - `StatBlocks` (`StatBlockKind.Box` / `Line`);
  - the `Skeleton`'s wording;
  - `Credit` (empty for DCC, which bundles nothing).
- **DCC's look:** black and white. Book Antiqua body text and Georgia headings in black; two columns. Read-aloud text is grey and ruled all round, sidebars grey and ruled above and below, and the judge's notes italic with a black bar. Areas are keyed as the modules key them ("Area 1-1—The Entrance"), and the skeleton is a Level 0 funnel for 15–20 0-level characters.
- **Choosing the system:** File ▸ New Adventure and Format ▸ Make This an Adventure are submenus, a system each.
- **The Adventure menu adapts** (`UpdateAdventureMenu`) as the system in front changes, tab by tab: the note style's name, the SRD library only where there is one, the encounter builder only where the rules have budgets, and (until 15.2) the stat block items only for box-style systems.

*Verified:* 5 layout checks (the DCC document, its look, its skeleton, its properties, `.swdoc`) and 5 input checks (Make This an Adventure ▸ DCC RPG and its menu; Judge Note applied; the menu following tabs between a 5e and a DCC adventure; File ▸ New Adventure ▸ DCC RPG). The page was looked at. All suites pass.

**Phase 15.2: DCC stat lines. ✅ Done 2026-10-21. Phase 15 is complete** (version 0.8.0).

- **One content type, two kinds.** `StatBlockContent.Kind` is `Box` (5e) or `Line` (DCC). A line uses Name, Initiative, ArmorClass, HitDice, Speed (MV) and Alignment (AL), plus DCC's own fields: Appearing, Attacks, HitPointsText, ActionDice, Special, Fort, Ref and Will. So the editor's rows, undo, `.swdoc` and every exporter and importer carry DCC lines with no new object type.
  - `Lines()` gives one entry: the name and number in bold, then "Init …; Atk …; AC …; HD …; hp …; MV …; Act …; SP …; SV Fort …, Ref …, Will …; AL …."
  - SP is left out when empty. Signs use a plain hyphen, as the modules print them (`DccSigned`).
- **In the document:** a plain paragraph, with no shading, bars or inset. Its top and foot rows are only a little room (nothing on the text screen). It is selected with a ring.
- **The dialog** (`DccStatWindow`) has its fields in the order the line reads, AL as L/N/C, and a live preview. Its text-screen version has every field. It starts from a sample goblin.
- **The menu:** in a line-style system, Insert and Edit Stat Block become **Insert Stat Line** and **Edit Stat Line**. `StatDialog` opens the right dialog for the kind, on insert and on double-click.
- **Files:**
  - DOCX: one paragraph in the content control, with the whole creature in the document variable as before.
  - RTF: one paragraph between `\swstatblock` and `\swstatblockend`.
  - PDF: one paragraph.
  - LaTeX: a `swdccstat` environment that does nothing but carry the base64; the importer reads it.

*Verified:* 5 layout checks (the line word for word; its optional parts; laid out as a wrapped paragraph between thin rows; the text screen; `.swdoc`). The export sample gained a DCC line with characters to escape: DOCX valid, RTF, LaTeX compiled with Tectonic, and every format read back to the same JSON (315 checks). 5 input checks (the menu, DCC's dialog and preview, OK, a real double-click to edit). The dialog and the page were looked at. 923 unit tests and the layout, input and chrome harnesses pass.

**Word check of Phases 11–15** (2026-10-21, with the user's approval). Word, invisible, opened read-only and never saved, each file in its own job with a time limit. The export harness's notes, contents, adventure and stat block files, DOCX and RTF:
- **Notes:** all four footnotes (the two-paragraph one, the one in a table cell) and both endnotes, in both formats.
- **Table of contents:** Word reads it as its own (levels 1–2, hyperlinked), with the right entries and pages, before and after Word updates it.
- **Adventures:** the document variable; the styles by name; every box's fill and rules; Area at outline level 3; the boxes joined as in #Writer.
- **Stat blocks:** each a content control tagged with its variable, the DCC line included. Drawn as #Writer draws them.
- **Fixed: the RTF Title had an outline level,** so updating Word's table of contents listed it. The RTF writer now leaves it out, as the DOCX writer and the style sheet already did.
- **Changed: a heading's bookmark now starts after a page break before its text,** where Word puts its own. A rendering of page 1 alone showed 'Error! Bookmark not defined.' for that entry, but the whole document showed it right. That was the partial rendering, not the file.
- Two new export checks keep both. 317 export checks pass.

**Phase 16: track changes and comments** (asked for by the user on 2026-10-21; Tier 3, item 36). The user's choices, taking the recommendations for all four:
- **Markup:** changes are shown inline and coloured by author. An insertion is underlined, a deletion struck through, and a bar marks changed lines in the margin. The views are All Markup, Final and Original.
- **Comments:** a pane down the right of the page, with a Comments box on the text screen.
- **Formats:** DOCX and RTF carry changes and comments both ways, natively (`w:ins`/`w:del`/`comments.xml`; `\revised`/`\deleted`/`\annotation`). PDF and LaTeX get the final text (every change accepted) with no comments.
- **Author:** a User Name preference, defaulting to the Windows account name. Each author gets a colour.

The plan:
- **16.1:** the model.
- **16.2:** tracked editing, the markup and the Review menu.
- **16.3:** the comments pane.
- **16.4:** the formats.
- **16.5:** the User Name preference, docs and version 0.9.0.

**Phase 16.1: the model. ✅ Done 2026-10-21.**

- **A deletion stays in the text.** A tracked change is a format: `CharacterFormat.Revision` (Insert or Delete, author and time to the minute) on runs, and `ParagraphFormat.MarkRevision` on a paragraph mark. So deleted text is still text, offsets still index `GetText()`, and undo, copy, `.swdoc` and every other path carry changes with no new machinery.
- **`Revisions.TrackedReplace`** turns any edit into its tracked form, as one authoritative span replacement:
  - the new text goes in after the range, marked Insert;
  - in the range, your own insertions are taken out, anyone else's text (or their insertions) is marked Delete, and text already deleted is left alone;
  - paragraph marks follow the same rules, so a tracked Enter is an inserted mark, and deleting one marks it rather than joining the paragraphs.
- **Accept and Reject** work on a range (one change, or all). Accepting a deletion removes the text; accepting a deleted mark joins the paragraphs. A join never crosses table cells or nesting levels. Rejecting does the reverse.
- **`Revisions.Resolved`** is a copy with every change accepted (or rejected) and no comments, for PDF and LaTeX.
- **`Revisions.Changes`** lists the changes in order (start, length, revision, whether it is a mark), for Next/Previous and the formats; **`Authors`** lists who made them.
- **Comments:**
  - `TextDocument.Comments` holds each comment (id, author, time, text, the comment it replies to, whether it is done).
  - The text a comment is on carries its id in `CharacterFormat.Comments`, as a list, so comments can overlap.
  - `AddComment`, `DeleteComment` (with its replies), `RangeOf` and `Thread` (top-level comments in text order, each followed by its replies) work on both together.
  - The comments are part of `DocumentState`, so one undo step takes back a comment and its mark in the text.
- **`.swdoc`** keeps the comment list; changes and marks travel in the formats already.

*Verified:* 13 unit tests:
- typing over a word;
- deleting your own insertion and someone else's;
- deleting twice;
- a tracked Enter and a deleted mark;
- accept and reject, of everything and of one change;
- the change list and its authors;
- table cells never joined;
- the resolved document;
- overlapping comments, found and removed with their replies;
- a `.swdoc` round trip;
- undoing a comment.

936 unit tests pass.

**Phase 16.2: tracked editing, the markup and the Review menu. ✅ Done 2026-10-21.**

- **Editing while tracking.** `TextDocument.TrackChanges` is kept with the document, as Word keeps it, and `.swdoc` saves it. While it is on, every edit through `ReplaceSelection` is made in its tracked form (`DocumentEditor.EditFor`), and so is Replace All.
  - Typing at the caret takes a short way: its text is marked inserted, stamped to the minute. So it runs on as one change and one undo step.
  - Anything else goes through `Revisions.TrackedReplace`: typing over a selection, Delete, Backspace, Enter, pasting.
  - Backspace leaves the caret before the character it marked, so pressing it again walks back through the text.
  - With tracking off, new text is plain even when typed beside a change. Otherwise the caret's format would mark it deleted.
- **The markup** (`DocumentEditor.Revisions.cs`):
  - each author's text in their colour, from an eight-colour palette given out in order of appearance and never reassigned, so no drawn line goes stale;
  - insertions underlined and deletions struck through;
  - a bar in the left margin beside every changed line, including the last line of a paragraph whose mark changed.
  - On a dark or few-colour screen the colour goes through the same mapping as any text colour. On the text screen it is the nearest bright CGA colour.
- **The views** (Review ▸ Show): All Markup, Final and Original, for the whole window. Final and Original leave text out without moving an offset. A `HiddenTextRun` stands for all the hidden characters at once and takes no room; zero-width characters would each get a sliver of a text-screen cell from the letter spacing.
- **The Review menu**, between Tools and Table:
  - Track Changes (Ctrl+Shift+E, with TRK in the status bar);
  - Next and Previous Change, which say in the status line what the change is, whose, and when;
  - Accept and Reject Change: the selection's changes, or the one at the caret, after which the next change is selected;
  - Accept and Reject All Changes;
  - Show.
  - Each accept or reject is one undo step. The text screen has the same menu.

*Not tracked yet:* formatting changes; edits made some other way than typing, pasting or Replace All, such as table operations, inserting objects and paragraph formats. *Known limits:*
- the caret steps through hidden text one unseen character at a time;
- in the Final view, a deleted paragraph mark still ends its line.

*Verified:* 23 layout checks:
- typing over a selection, Backspace, Delete of your own insertion, Enter, Replace All, untracked typing beside a change;
- Next, Previous, Accept, Reject, Accept All, and undo of each;
- the three views measured against plain copies of the final and original text, on the page and on the text screen;
- the author's colour, the bar and a second author's colour, in pixels;
- `.swdoc`.

10 input checks with real keys and menu clicks (Ctrl+Shift+E and TRK, typing and Backspace, Show ▸ Final, Next, Accept, Reject All, undo, Accept All, the text screen's menu). The page, the Final view, the text screen and its menu were looked at.

**Phase 16.3: comments. ✅ Done 2026-10-22.**

- **In the editor** (`DocumentEditor.Comments.cs`): `AddComment`, `ReplyToComment`, `EditComment`, `SetCommentDone`, `DeleteComment`, `SelectComment`, `CommentAtCaret`. Each is one undo step that restores the comment's words and its mark in the text together.
  - A new comment goes on the selection, or on the word at the caret when nothing is selected. Where there is no word, it asks for a selection.
  - A reply to a reply joins the comment's thread.
  - Resolving resolves the replies too.
  - Deleting a comment takes its replies and its mark. Deleting a reply leaves the rest.
- **Commented text is shaded pale yellow** while its comment is open; a resolved comment leaves its text plain. The shading goes through the screen's colour mapping; on the text screen it is CGA brown. Which comments are resolved is part of the layout's stamp, as resolving changes no paragraph.
- **The comments pane** (`CommentsPane`), down the right of the window with a handle to widen it:
  - each comment in the order its text comes, with its replies under it and a stripe in its author's colour (the same colour as their tracked changes);
  - the text it is on, quoted; its author and time;
  - Reply, Edit, Resolve (Reopen) and Delete.
  - A click selects the comment's text. The comment the caret is in is highlighted as the caret moves.
  - A new comment, a reply or an edit is written in a box in the pane. Ctrl+Enter or Post posts it, Esc cancels.
  - The pane opens by itself for New Comment and when a file with comments is opened. Its width is kept in the preferences.
- **The Review menu** gains New Comment (Ctrl+Alt+M), Comments Pane, Resolve Comment and Delete Comment. The last two act on the comment at the caret.
- **On the text screen** the pane is hidden. Comments Pane opens a Comments box: the threads as a list, and Go, New, Reply, Edit, Resolve, Delete. New Comment asks for the words in a box of its own.

*Verified:* 15 layout checks:
- on the word at the caret, and on a selection;
- replies, including a reply to a reply;
- editing, and its undo;
- the shading, and resolving one comment, in pixels;
- deleting a reply or a comment, and its undo;
- the comment moving along with the text;
- no comment where there is no word.

13 input checks with real keys, clicks and the pane's own buttons:
- Ctrl+Alt+M, typing, Ctrl+Enter;
- Reply and Post;
- a click on a comment, Resolve, Ctrl+Z;
- the text screen's box and New Comment;
- the pane back in a graphical view, and closed.

The pane, the new-comment box, the page's shading, the text screen and its box were looked at. The box first had too many buttons for its width, so it was widened to 78 columns.

**Phase 16.4: changes and comments in files. ✅ Done 2026-10-22.** (`ExportHelper.Revisions.cs`; the importers.)

- **DOCX, both ways**, as Word writes them:
  - Changed runs go in `w:ins` or `w:del`, by author and time, with deleted text as `w:delText`. A changed paragraph mark is `w:ins` or `w:del` in its paragraph's `w:pPr/w:rPr`. Moves read as a deletion and an insertion.
  - A comment is `w:commentRangeStart`/`End` around its text, with a reference after it. Ranges run across paragraphs and overlap freely, and a reply's range is its comment's.
  - The words go in `comments.xml`, a paragraph a line. Which comment a reply answers, and which are resolved, go in `commentsExtended.xml`, by each comment's last paragraph's `w14:paraId`. That id is declared ignorable for older readers, as Word declares it.
  - `w:trackRevisions` goes in the settings when changes are tracked.
  - A note is written in the middle of a body paragraph, so the body's comments are set aside while it is written. Changes and comments inside notes are not carried.
- **RTF, both ways**:
  - A changed run is `\revised` or `\deleted` with `\revauthN` (from `\revtbl`) and a packed time.
  - A paragraph mark takes whatever is in force at `\par`, so an unchanged mark after changed text is reset with `\revised0\deleted0`. Table cells' marks too.
  - Comments are written as Word writes them: `\atrfstart`/`\atrfend` around the text, then `\atnid`, `\atnauthor`, `\chatn` and `{\*\annotation}` with `\atnref` and `\atndate`, replies after their comment. #Writer adds `{\*\swcomment id parent done}`, which other readers skip, for replies and resolved comments.
  - `\revisions` when changes are tracked.
  - The reader gives annotations a destination of their own, which takes only text and `\par`. A `\pard` inside one would otherwise reset the body paragraph around it.
- **Word's packed time (DTTM)**: `Revisions.ToDttm` and `FromDttm`. A late weekday sets the top bit, which a signed reader sees as negative, so the reader takes it unsigned.
- **PDF, LaTeX and plain text get the final text**: `Revisions.Resolved`, every change accepted and no comments. Saving as .txt used to write the editor's text, deleted words included.
- **Fixed in the model:** a tracked Enter in a paragraph whose mark was already changed lost that change. The split paragraph's tail keeps it now. Found by the export sample.
- **Changed:** the DOCX reader used to drop deletions and keep insertions as plain text. It keeps both as changes now; its old test became `RevisionsAreKeptAsTrackedChanges`, which also checks that accepting gives the old text.

*Verified:* an export sample with:
- changes by two authors (one with "ë", an apostrophe and braces in the name), a deleted and an inserted paragraph mark, and an insertion in a table cell;
- comments that overlap and one that crosses a paragraph, a reply, a resolved comment, and words with quotes, braces, a backslash and two lines.

19 export checks:
- DOCX valid Open XML, its elements and parts, read back;
- RTF's control words, comments and groups, read back;
- LaTeX's final text, compiled with Tectonic and read back;
- PDF;
- the final text's paragraphs;
- `.swdoc`;
- the document unchanged by exporting.

Read back means every change and comment, where it was, by whom and when, compared character by character. 336 export checks and 938 unit tests pass, two of them new (packed times; the split mark). So do the layout, input and chrome harnesses.

*Still to check:* the files in Word itself, which needs the user's approval. Done 2026-10-22; see "Word check of Phase 16" below.

**Phase 16.5: the user's name, the manual, 0.9.0. ✅ Done 2026-10-22. Phase 16 is complete** (version 0.9.0).

- **Tools ▸ User Name** (`UserNameWindow`, with a text-screen box): the name changes and comments are marked with, in every document, from then on. `Preferences.UserName` keeps it; left empty, it is the Windows account's name, which the dialog shows. Before, the editor always used the Windows name.
- **The manual** has a chapter "Tracked changes and comments", with a screenshot of two people's changes and their comments in the pane. It also covers the new shortcuts, two rows in the formats table, the limits, and the "What #Writer can do" list.
  - The shot first showed the page cut off by the pane. Fit Width ran before the window had laid out around the newly opened pane, so it measured the old width. The shot now waits for a layout pass. A person cannot click fast enough to see this.
- **README, tools/README and HANDOFF** updated.

*Verified:* 4 input checks for User Name: its dialog shows the Windows name, OK marks every document's changes with the new name, the text-screen box carries the name, and emptying it brings back the Windows name. The dialog, the text-screen box and the manual's screenshot were looked at; the text-screen box was given a row more room for its buttons. All suites pass.

**Word check of Phase 16** (2026-10-22, with the user's approval). Word, invisible, opened read-only and never saved, each file in its own job with a time limit; Accept All was run in memory only. The export harness's `review.docx` and `review.rtf`:
- **DOCX was right first time.** Word saw all 7 changes with their authors and times (the deleted and the inserted paragraph mark among them), all 4 comments with the reply under its comment and the resolved one Done, and tracking on. Word's Accept All gave the same paragraphs as `Revisions.Resolved`.
- **RTF would not open at all** ("The operation is canceled"). Three things were wrong, found by opening cut-down copies:
  - **A reply shared its comment's range and `\atnref`.** That alone is what stopped Word. A reply now has a range of its own (the same text) and `{\*\atnparent -n}`, which Word counts back through the annotations to its comment's (-1 is the one before; a second reply is -2, checked). The importer reads `\atnparent`, so Word's own replies come in as replies.
  - **`\revised0` and `\deleted0` turned changes on, not off.** They are flags, not toggles, so Word ignores the 0: every paragraph mark after a change showed as inserted and deleted by "Unknown" in 1899. A changed run is now a group of its own, and a changed mark is `{\revised… \par}`, as Word writes them; the change ends when the group does.
  - **Word split a `\revtbl` name at an escaped brace,** and lost the space after a `\u` character's fallback, so "Zoë O'Brien {editor}" became two authors and Rory's changes went to "editor". Names in `\revtbl`, `\atnauthor` and `\atnid` are now written with `\'xx` for braces, backslashes, semicolons and Latin-1.
- After the fixes Word reads the RTF exactly as it reads the DOCX: the same 7 changes, 4 comments, the reply linked, tracking on, and the same text after Accept All. Only "resolved" does not show, since RTF has no way to say it; #Writer's own `{\*\swcomment}` keeps it.
- Word's picture of the page, from both files, shows the paragraph after a deleted mark twice. That is Word's metafile rendering of a range with a deleted mark, not the files: Word's own paragraphs and Accept All are right.

*Verified:* a new unit test reads replies as Word writes them (`\atnparent`, its long keys, hex-escaped names), so 939 pass. Export checks updated for the reply ranges, and a new one that no `\revised0` or `\deleted0` is written and names are hex-escaped; all pass, LaTeX compiled with Tectonic.

**Phase 17: the format painter. ✅ Done 2026-10-23** (version 0.10.0; Tier 3, item 33). The user asked to move on to the next feature after the Word check; this was the next on the list, and it follows Word with no choices needing the user.

- **The brush** on the toolbar, after Paste, and **Format ▸ Format Painter**. A click picks up the formatting at the caret or selection and arms the painter: the pointer is an I-beam with a brush, `FMT` shows in the status bar (and on the text screen's status line, which has no pointer), and the brush stays down. The next mouse selection is painted: a drag paints what it covers, a plain click the word clicked. Then it is put down.
- **A double-click on the brush keeps it armed** for any number of selections, until Esc, the brush again, or the menu item. While armed every click counts as a single one, so a quick click on the next word paints it, not selects it.
- **Ctrl+Shift+C / Ctrl+Shift+V** (**Format ▸ Copy Formatting / Paste Formatting**), as in Word. What is copied is the window's, so it pastes into any open document; with no selection it paints the word at the caret. The editor's Ctrl+C and Ctrl+V now leave the Shift forms to the window.
- **What is picked up** (`Model/FormatPainter.cs`): the first character's lettering, every character property but its tracked change and comments. The paragraph's formatting too when the pick-up was a bare caret, took in a paragraph mark, or covered a whole paragraph (a triple-click): alignment, spacing, indents, line spacing, style, list and box. It is painted on every paragraph the target touches.
- **What is never painted:** a character's tracked change and comment ids, and a paragraph's place: its table and cell, section end, page or column break, and its mark's change. A paragraph in a table takes no box. Painting is not tracked (formatting changes are not, yet) and is one undo step (`DocumentEditor.Painter.cs`, authoritative fragments as `ApplyStyle` uses).

*Verified:* 6 unit tests (what a caret, a selection, a selection over a mark and a whole paragraph pick up; a change and comments kept; a paragraph's place kept, no box in a cell). 12 input checks with real clicks and keys: the brush armed with `FMT`, the brush down, the cursor and the menu's tick; a drag painting a word and its paragraph; the brush put down; one Ctrl+Z; a double-click keeping it for two clicked words with the paragraph left alone; Esc; Ctrl+Shift+C / V over a tracked insertion with a comment, which stay; no text pasted; the text screen's menu, `FMT` and Esc. The armed window and the text screen were looked at. 945 unit tests and every harness pass.

**Phase 18: the symbol picker** (asked for by the user on 2026-10-23; Tier 3, item 34). The user's choices, taking the recommendations for all three:
- **Characters:** all of Unicode, grouped by block and searchable by name, from Unicode's own data (downloaded once from unicode.org with the user's agreement; the Unicode License V3 is permissive and asks only that its notice go with the data).
- **Quick access:** Insert ▸ Symbol lists the 20 last used, then More Symbols...; and Word's Alt+X turns a typed hex code into its character, and back.
- **Text screen:** a box of the 256 characters of DOS code page 437, as Word for DOS offered, with a field for any code.

The plan:
- **18.1:** the data and the model.
- **18.2:** the dialog, the menu, Alt+X and the text-screen box.
- **18.3:** docs and version 0.11.0.

**Phase 18.1: the data and the model. ✅ Done 2026-10-23.**

- **`tools/unicode`** makes `SharpWriter/Assets/unicode-names.txt.gz` (318 KB, an Avalonia resource) from the Unicode Character Database 18.0.0: `UnicodeData.txt`, `Blocks.txt` and `ReadMe.txt`, which stay in the session scratchpad, not the repository. Its lines are blocks (`@2190 21FF Arrows`), characters with category, name and Unicode 1.0 name (`2190 Sm LEFTWARDS ARROW|LEFT ARROW`), and ranges named by code (`4E00..9FFF Lo CJK UNIFIED IDEOGRAPH-`). 52,404 characters including the Hangul syllables, named by the standard's algorithm; 16 ranges; 353 blocks. Controls, surrogates and the supplementary private use planes are left out. The tool reads its output back as the app does and checks five names.
- **`Model/UnicodeCatalog.cs`:** a character's name, category and block; a block's assigned characters; and search by a code (`U+2192`, `2192`, `0x2192`), by the character itself, or by words each beginning a word of the name or the old name. Ranked: the code or character, then an exact name, then a name starting with the words, then shortest names. `TitleCase` shows names as "Rightwards Arrow", keeping CJK and codes.
- **`Model/Cp437.cs`:** code page 437's 256 glyphs, the low 32 as a DOS screen drew them (☺ ♥ → ▼), FF as the no-break space. **`AltX`** in the same file: up to six hex digits before the caret, with an optional `U+`, become their character; otherwise the character before the caret (a surrogate pair whole) becomes `U+XXXX`; a selection converts either way. Codes that cannot be typed (controls, surrogates) are not converted, so a lone "a" becomes `U+0061`, as in Word.
- **`Model/RecentSymbols.cs`** and `Preferences.RecentSymbols`: newest first, each once, 20 at most, starting with Word's 20 (€ £ ¥ © ® ™ ± ≠ ≤ ≥ ÷ × ∞ µ α β π Ω ∑ ☺).
- **`THIRD-PARTY-NOTICES.txt`**, installed beside the program: the Unicode License V3 in full, and the SRD's CC-BY credit, which was only in the README.

*Verified:* 14 unit tests: parsing, blocks and ranges; search by code, character and words, best first; the real catalogue finding "euro", "right arrow", "em dash", "copyright" and "grinning face" first; Alt+X both ways, with U+, beyond the BMP, a surrogate pair, a selection, a round trip, and nothing at a paragraph start; code page 437; the recent list. A rank overflow (no match on the old name wrapping round to the best rank) was found by them and fixed. 959 unit tests pass.

**Phase 18.2: the dialog, the menu, Alt+X and the text screen. ✅ Done 2026-10-23.**

- **Insert ▸ Symbol** (`MenuSymbol`, built in `MainWindow.Symbols.cs`): the 20 recent, each with its name (`_1  €   Euro Sign`; keys 1–9, 0, then A–J), then **More Symbols...**. Rebuilt when one is used, so the text screen's menu, drawn from the real one, matches. The names are read in the background at start-up (`SymbolData`, like `SrdData`); until then an item shows its code.
- **The dialog** (`SymbolWindow`): Font (the text's first, then the app's fonts and Windows' symbol fonts: Segoe UI Symbol and Emoji, Wingdings, Webdings, Symbol); Subset (every block with characters); Search, which shows its best 512 in the grid; the grid; Recently used; and the selected one large, with its name, code and block, and "type 2192 then Alt+X". A character the font lacks is drawn dim and noted ("Not in Consolas: shown, and printed, from another font that has it"). Insert (or Enter, or a double-click) puts it in and leaves the dialog open for the next, as Word's does. It opens on the last symbol used, in its block.
- **`SymbolGrid`**, the grid control: sixteen to a row in a ScrollViewer, drawing only the rows in view (a CJK block is 20,000 cells), each glyph clipped to its cell; arrows, Home/End (with Ctrl, the whole list) and the page keys.
- **Fonts:** a symbol chosen in another font is inserted in it (`DocumentEditor.InsertSymbol`). The recently used keep no font, so they are shown and inserted in the text's, and a private-use character (a Wingdings picture, say) is not added to them: it means nothing outside its font.
- **Alt+X** (`DocumentEditor.ConvertCode`, the window's key handler): the code before the caret becomes its character and back, through `ReplaceSelection`, so each is one undo step and tracked when tracking is on. With nothing to convert, the status bar says how it works. In emacs mode Alt+X is M-x, so it does not reach this.
- **The text screen:** a 54×23 box with code page 437 as a 16×16 grid (`TextCharGrid`, beside `TextSwatches`), the selected one described ("11 = U+25C4 Black Left-Pointing Pointer"), and a field for any code. Arrows, Enter or a second click insert; Insert with a code typed inserts that.

*Verified:* 14 input checks with real keys and clicks: the menu's 20 named items and keys; one clicked, inserted and moved first; Alt+X both ways and one undo step each; More Symbols opening at the last used in its block; "em dash" typed and found first, named, with its code; Enter inserting with the dialog left open and the recent updated; a Wingdings character inserted in Wingdings and not kept among the recent; Esc; the text screen's box, arrows and Enter, and a typed code. The dialog (searching, and in Wingdings) and the text-screen box were looked at: wide glyphs spilled into the next cells, and the recent row was redrawn in the chosen font, both fixed. Layout, export (with Tectonic), chrome and input harnesses and 959 unit tests pass.

**Phase 18.3: docs and 0.11.0. ✅ Done 2026-10-26. Phase 18 is complete** (version 0.11.0).

- **The manual:** "Symbols and special characters" in Typing and editing, with a screenshot of the picker searching for arrows; Alt+X in the shortcuts; a note in the Emacs keymap that Alt+X is Meta there; the "What #Writer can do" list.
- **Search ranking, changed after looking at that screenshot:** "arrow" first showed ARROWHEAD-SHAPED POINTER, then ARROW POINTING UPWARDS THEN NORTH WEST. A name with each word whole now outranks one where a word only begins one, and within a rank the basic plane (which fonts have) comes before the rest, then shorter names. "arrow" now begins Upwards Arrow, with the four plain arrows among the first eight (a unit test says so).
- README, tools/README (the new `tools/unicode`, the input checks), HANDOFF updated.

**Phase 19: AutoCorrect** (asked for by the user on 2026-10-26, "make sure it has a setting to turn it off and on"; Tier 3, item 35). As Word does it:
- **The setting:** Tools ▸ AutoCorrect turns all of it on or off; Tools ▸ AutoCorrect Options has a box for each kind and the replacement list, which can be edited. Both kept in the preferences.
- **The kinds:** curly quotes; `--` to an em dash and a spaced hyphen to an en dash; the list (symbols such as `(c)`, `->`, `...`, and common slips); ½ ¼ ¾; the first word of a sentence capitalised; TWo INitial CApitals; lists begun by typing `1. ` or `* `.
- **Undo:** each correction is an undo step of its own, so Ctrl+Z straight after one gives back exactly what was typed.

The plan:
- **19.1:** the rules.
- **19.2:** the editor, the menu and dialog, the text screen.
- **19.3:** docs and version 0.12.0.

**Phase 19.1: the rules. ✅ Done 2026-10-26.**

- **`Model/AutoCorrect.cs`:** `AutoCorrectOptions` (`Enabled` and a switch per kind, and the `Entries`), `AutoCorrectEntry`, and `AutoCorrect.AfterTyping`, worked out from the paragraph's text up to the caret just after a character is typed. It returns one `Correction` (start, length, replacement) or none. Enter is passed as `\n` after the text: it ends a word too.
  - **Quotes:** opening after a space, a bracket, a dash or another opening quote; closing (and the apostrophe) otherwise.
  - **A word ends** at a space, punctuation, a quote or Enter. The word just finished may then be dashed (`word--word` to an em dash; ` - ` or ` -- ` before a word to an en dash), replaced from the list (a lower-case entry for a capitalised word keeps the capital: "Teh" is "The"; a symbol's entry ending a word, as `...` does, because each dot ended a word), a fraction, have two initial capitals put right (`THis`, not `CDs`), and be capitalised as a sentence's first word (after the paragraph's start, an opening quote or bracket, or `.`, `!` or `?` and a space, but not after an abbreviation such as `e.g.` or an initial).
  - **`ListStart`:** `1. ` or `1) ` at a paragraph's start begins a numbered list, `* `, `- ` or `• ` a bulleted one. (#Writer numbers 1, 2, 3 only, so `a. ` is left.)
  - **The starting list:** Word's symbols (`(c)` `(r)` `(tm)` `(e)` `...` arrows `:)`) and about 45 common slips (`teh`, `recieve`, `dont`, `i`).

*Verified:* 24 unit tests, each typing a paragraph a character at a time as the editor will: quotes in three settings; dashes, with a hyphenated word left alone; the list, fractions and a capitalised slip; capitals, with an abbreviation, an initial, Enter, two capitals and `CDs`; each kind off by itself, all off, and a list of one's own; and how lists begin. They found three things, fixed: `...` never seen whole; a word after an opening quote not counted as a sentence's start; and its capital not made. 983 unit tests pass.

**Phase 19.2: the editor, the menu and dialog, the text screen. ✅ Done 2026-10-26.**

- **The editor** (`DocumentEditor.AutoCorrect.cs`): after each single typed character (not a paste or an input method's string), and at Enter, the paragraph up to the caret goes to the rules. A correction breaks the run of typing, is made through `EditFor` (so tracked when changes are), records the caret where the typist's really was, and breaks the run again: Ctrl+Z straight after gives back exactly what was typed, with the caret after it. A list begun by typing is one authoritative replacement of the paragraph, so one Ctrl+Z gives back the `1. ` and a plain paragraph. The status bar says what was done ("AutoCorrect: teh → The (Ctrl+Z to undo it)"). An editor's own setting starts off: the window turns it on, and editors that harnesses and tools make type exactly what they are given.
- **Tools ▸ AutoCorrect** turns it all off and on (ticked when on); **Tools ▸ AutoCorrect Options...** (`AutoCorrectWindow`) has "Correct as you type", a box for each kind (greyed while it is off, and kept), and the list with Replace and With boxes, Add (or change), Delete and Starting List. On the text screen it is a 72×23 box with the same, and Save Entry and Delete.
- **`Preferences.AutoCorrect`** keeps it all, the list included; a settings file from before, or a damaged one, gets the starting options.

*Verified:* 14 input checks typing key by key: on to begin with, and ticked; `teh` at a sentence's start put right and capitalised, with the status bar's note and the caret after the space; Ctrl+Z giving back what was typed; quotes, an en dash after a closing quote, a symbol, a fraction and `...` in one line; `1. ` making a list item and one Ctrl+Z giving it back; the menu off (nothing corrected) and on; the dialog with every kind and the starting list, quotes turned off and `sw` added, then used; the settings saved and read back from disk; the text-screen box, its first box turning it all off. They found two faults, fixed: undoing a correction left the caret before the space that made it, so the next word was corrected again; and an en dash was not made after a closing quote. The dialog and the box were looked at: the list's rows made shorter, and its columns lined up on the text screen. Layout, export (with Tectonic), chrome and input harnesses and 984 unit tests pass.

**Phase 19.3: docs and 0.12.0. ✅ Done 2026-10-26. Phase 19 is complete** (version 0.12.0).

- **The manual:** "AutoCorrect" in Typing and editing: a table of what is typed and what comes of it, Ctrl+Z straight after, turning it off and on (the menu, and each kind in the options), the replacement list, and a screenshot of AutoCorrect Options; the "What #Writer can do" list. A key inside bold text was not drawn as a key, so the sentence was reworded.
- README, tools/README and HANDOFF updated.

**Phase 20: document properties. ✅ Done 2026-10-26** (version 0.13.0; Tier 3, item 37). The user asked on 2026-10-26 for the rest of Tier 3 in order: 37 document properties, 38 templates, 39 mail merge, 40 Markdown. These follow Word, with no choices needing the user.

- **The model:** `Model/DocumentProperties.cs` — title, subject, author, keywords, description, created, modified, last modified by — as `TextDocument.Properties`. Not part of undo, as in Word. `Saved(author, now)` is what a save does: created if never before, modified now, saved by the user, and the author filled in when empty. Kept in .swdoc (only when there are some) and by `Revisions.Resolved`, which PDF and LaTeX export.
- **File ▸ Properties...** (`PropertiesWindow`): the five fields and the dates, with a 66×17 text-screen box. OK marks the document changed. Every save (`WriteDocumentAsync`) stamps the properties.
- **The formats** (`ExportHelper.Properties.cs`):
  - DOCX: the package's core properties (`docProps/core.xml`), and read back.
  - RTF: `{\info}` with `\title`, `\subject`, `\author`, `\operator`, `\keywords`, `\doccomm`, `\creatim` and `\revtim`, after the style sheet as Word writes it; read back by the importer, which used to skip `\info`. RTF keeps times to the minute and a description on one line.
  - PDF: QuestPDF's metadata, with #Writer as the creator and the file's name as the title when there is none.
  - LaTeX: `hyperref` (with `hidelinks`, so nothing looks different) and `\hypersetup{pdftitle, pdfauthor, pdfsubject, pdfkeywords}`, only when there are properties; read back, with a non-empty `\author` as the author when hyperref names none. LaTeX has nowhere for a description.

*Verified:* 5 unit tests: the save's stamp, .swdoc, the final text keeping them, RTF's `\info` as Word writes it (escaped name, times), and LaTeX's `\hypersetup` with `\author`. 11 export checks: DOCX valid with every core property and read back the same; RTF's group escaped and read back; the PDF's info dictionary (the check looks in compressed streams too, and for UTF-16 without its leading mark, which only starts a whole string); LaTeX's hyperref escaped, compiled with Tectonic, read back; nothing written when there are none. 5 input checks: the dialog empty and "not saved yet"; OK setting them and marking the document changed; a save stamping and naming the author; the file keeping them; the text-screen box. The dialog and box were looked at: the box's dates wrapped mid-time, so each has a line.

**Phase 21: templates. ✅ Done 2026-10-26** (version 0.14.0; Tier 3, item 38). As Word does them:

- **`Model/Templates.cs`:** `DocumentTemplate` (a name, what it is for, how to make one on a page, and a file for the user's own) and seven built in, each built from styled paragraphs in fonts of its own: Blank Document (File ▸ New, in the user's font), Letter (Georgia), Memo, Report (a live table of contents, headings in Segoe UI), Essay (Times New Roman, double-spaced, first lines indented, "[Surname] {page}" in the header), Résumé and Meeting Notes (a numbered agenda and a table of actions). Their text to replace is in [brackets]; `FirstPlaceholder` finds the first. `FromTemplate` is what a document made from a template file keeps: everything but its author and dates.
- **`TemplateStore`:** the user's templates in `%APPDATA%\SharpWriter\templates` (`AppPaths.Templates`): `.swdot` (the .swdoc format by another name) and Word's `.dotx`, read with the DOCX importer. A template's first page as a picture, from a throwaway editor laid out as printing does (drawn at 72 dpi and scaled down: smaller, the text's anti-aliasing tinted it orange).
- **File ▸ New from Template...** (`TemplatesWindow`): #Writer's and Yours, the selected one's first page and what it is for; Create or a double-click makes an untitled document in a tab of its own with the first placeholder selected. Delete Template (only the user's own) asks first, through a message box, then shows the gallery again. On the text screen, a list with each one's description beside it.
- **File ▸ Save as Template...** asks a name (`NameWindow`, a small reusable prompt with a text-screen box), the document's title offered; one of the same name is replaced.
- **Opening a template** (`.swdot` or `.dotx`, by File ▸ Open, the recent list or the command line) starts a new document from it, as in Word. The Open dialog has a Templates filter.

*Verified:* 10 unit tests: every built-in template makes a document that saves and opens again and has a placeholder; Blank in the user's font, the others in theirs; the report's contents and headings, the essay's header and spacing, the meeting's table and agenda; what a template file's document keeps; placeholders found (not across paragraphs); file names. 11 input checks: the gallery with its page and description; Letter created untitled in its own tab with "[Your name]" selected and typed over; Save as Template naming it and keeping it; the gallery listing it under Yours with Delete; Delete asking, deleting and showing the gallery again; a .swdot opened as an untitled document without its history and its placeholder selected; the text-screen gallery, and arrows and Enter making the Report. The gallery and the text screen were looked at.

**Phase 22: mail merge** (Tier 3, item 39; the user asked what mail merge was, then for the rest of Tier 3 in order). As Word does it, with these choices of #Writer's own:
- **A field is text:** `«FirstName»`, as Word shows one, so it edits, copies and undoes as text does. Only names that are columns of the document's recipient list count as fields, so guillemets used as quotation marks (`«Bonjour»`) are left alone. The document keeps its list's path and column names (`MailMergeSettings`), and DOCX and RTF write exactly those as real MERGEFIELDs.
- **The recipients** are a CSV file, as Excel saves one.
- **Tools ▸ Mail Merge** is one dialog: recipients, fields to insert, a preview of each recipient's page, and the merge: to one new document (a page each) or to one PDF per recipient, named by a field.

The plan:
- **22.1:** the model.
- **22.2:** the dialog and the editor.
- **22.3:** DOCX and RTF fields both ways, docs and 0.15.0.

**Phase 22.1: the model. ✅ Done 2026-10-26.**

- **`Model/MailMerge.cs`:** `MailMergeSettings` (the list's file and its columns; `IsField`, ignoring case) as `TextDocument.MailMerge`, kept in .swdoc and by `Revisions.Resolved`; `MergeData` (columns and rows; `Record(row)` as name → value).
- **`ReadCsv`:** RFC 4180 as Excel writes it: quoted values holding the separator, doubled quotes and line breaks; the separator whichever of comma, semicolon or tab the first line has most of; a byte-order mark dropped; empty rows skipped; values trimmed unless quoted; a column without a name called "Column 3".
- **`FieldsIn` and `Missing`:** the fields a document uses (headers and footers too), and those the list has no column for.
- **`Fill`:** one recipient's copy: the final text (changes accepted, comments gone, not tracking), each field replaced by its value in the field's own formatting, a value on several lines kept in its paragraph as line breaks, and headers and footers filled; the copy is no longer a merge document.
- **`MergeAll`:** every recipient's copy (or those chosen) in one document, each from a new page; each copy's tables given ids of their own, so no two copies' tables are taken for one.

*Verified:* 7 unit tests: the CSV's quotes, doubled quotes, line breaks, separators, BOM, blank rows and nameless column; semicolons; only the list's columns being fields; a copy's values in the field's formatting, a word in guillemets left, the footer filled; a value on several lines; a merge of two with page breaks, distinct table ids and no comments; .swdoc keeping the settings.

**Phase 22.2: the dialog. ✅ Done 2026-10-27.**

- **Tools ▸ Mail Merge...** (`MailMergeWindow`, driven by `MainWindow.MailMerge.cs`):
  1. **Recipients:** the list's file and a summary ("2 recipients. Columns: FirstName, Town, Amount."), or why it cannot be read (moved, say); Choose List... and Detach.
  2. **Fields:** the list's columns; Insert (or a double-click) puts `«Name»` in at the caret and the dialog stays open.
  3. **Preview:** each recipient's first page, ‹ Previous and Next ›, drawn as the template gallery draws one.
  4. **Merge:** what a merge will make ("2 copies…", or fields the list has no column for, or no fields yet); Merge to New Document; Merge to PDF Files..., each named by a chosen field or by number ("Letter - Ada.pdf", "Letter 1.pdf"), two of the same name kept apart, in the folder of a file name chosen with the ordinary save dialog (so it works on the text screen too).
  - Choosing, detaching and merging close the dialog with what to do (`MergeAction`); the window does it and opens the dialog again where that makes sense. Choosing a list or detaching it is a change to save.
- **The text screen:** a 76×22 box with the fields and the recipients as lists, the selected recipient's copy as text beside them, a field to name PDFs by, and Insert, Choose List, Detach, Merge, PDFs.

*Verified:* 12 input checks: the dialog with no list; a list attached (directly: a file picker cannot be driven headless) with its columns as fields and a change to save; the dialog's list, summary and fields; Insert at the caret with the dialog left open and its note updated; the preview and Next; Merge to New Document making an untitled document of two copies, the second from a new page; PDF names by a field and apart; the text-screen box, its copy following the recipient; Detach leaving the «fields» as text. The dialog and box were looked at: ◄ ► drew as specks, so the buttons say Previous and Next, and the merge note did not change when a field was inserted.

**Phase 22.3: Word's fields both ways, docs and 0.15.0. ✅ Done 2026-10-27. Phase 22 is complete** (version 0.15.0).

- **DOCX:** a field of the document's list is written as `w:fldSimple` with ` MERGEFIELD Name ` (a name with a space in quotes), its result a run of `«Name»` in the field's formatting (`DocxTextRun`, now shared by every text run). Read back from `w:fldSimple` and from complex fields (`w:fldChar`/`w:instrText`) as `«Name»` whatever result Word last showed (a recipient's value, after Word's Preview Results), the names becoming the document's fields. Not inside tracked text, whose runs the review markup wraps.
- **RTF:** `{\field{\*\fldinst MERGEFIELD Name}{\fldrslt «Name»}}` in the run's formatting (`RtfRunText`, for both run writers); read back as `«Name»`.
- **`MailMerge.FieldNameOf`** parses an instruction for both importers (switches such as `\* MERGEFORMAT` ignored).
- A document read from Word has its fields but no list; Tools ▸ Mail Merge says so and Choose List attaches one.
- **The manual:** a chapter "Mail merge": the list, making one step by step, what is a field, the merge's two kinds, and Word; with a screenshot of the dialog with a list attached.

*Verified:* 7 export checks: DOCX valid, the list's names as MERGEFIELDs (a spaced one quoted), «Bonjour» left as text, the field's run bold; read back with its fields; a document as Word leaves it after previewing (a complex field showing "Ada", a simple one showing "London") read as «FirstName» and «Town»; RTF's fields, quoted, «Bonjour» as text; read back with bold kept; no fields written without a list. All suites pass.

**Phase 23: Markdown, both ways** (Tier 3, item 40; the last of the user's "rest of that tier list in order"). CommonMark with GitHub's tables, strikethrough and footnotes, maths in dollars, and YAML front matter for the properties. Markdown has nowhere for fonts, colours, alignment, spacing or the page, so those are not kept.

**Phase 23.1–23.2: the writer and the reader. ✅ Done 2026-10-27.**

- **`Model/MarkdownWriter.cs`** (`Write(document, picturesFolder)` → the text and the pictures to save beside it):
  - The final text (changes accepted, no comments). Front matter: title, author, subject, keywords, description, date.
  - Headings `#`–`###`; a Title paragraph is `#` and the headings one deeper, so a reader tells them apart. Quote style as `>`.
  - Lists `-` and `1.`, nested four spaces a level; a line break `\` and a new line (indented to carry on in a list or quote).
  - Bold, italic, strikethrough, `<u>` underline; neighbouring runs of one look joined, spaces kept outside the markers (CommonMark wants them there). Text in the code font (`CodeFont`, Courier New — not the editor's Consolas, or every word would be code) as `` `code` ``, a paragraph all in it as a fenced block.
  - Tables as pipe tables, the first row the header, a cell's paragraphs joined with `<br>`, merged cells' covered places empty.
  - Pictures saved beside the file (`<name>-images/picture-1.png`) and linked; equations `$…$` and `$$…$$`; notes `[^1]` with their text at the end; stat blocks as their lines; a table of contents as links to the headings, by GitHub's anchors.
  - Escapes: `\ * _ \` [ ] < > | $ ~ #` everywhere, and a line that would start a list.
- **`Import/MarkdownImporter.cs`** (`Read(text, directory, page, body)`):
  - Blocks: ATX and setext headings (a lone `#` over `##` headings is the Title, as #Writer writes it; deeper than ### is Heading 3), paragraphs with hard breaks (two spaces or `\`), `>` quotes, nested `-`/`*`/`+`/`1.` lists by indentation with lines that carry on an item, fenced and indented code in the code font, `$$` maths, pipe tables (a header row, escaped pipes, short rows), footnote definitions, thematic breaks dropped, front matter.
  - Inlines: CommonMark's delimiter matching, simplified (`*`, `_` not inside words, `~~`); code spans; `$…$` maths but not money (`$5 and $6`); links as their text; pictures read from beside the file (PNG, JPEG, GIF, BMP), or `[their description]`; footnote references as notes; `<u>`, `<br>`, autolinks; other HTML tags dropped; backslash escapes.

*Verified:* 15 unit tests: the title's shift; emphasis with spaces and joined runs; lists, quotes, breaks and escapes; a table, maths, a note and front matter; a table of contents and a picture; six inline cases (emphasis of each kind, `_` inside words, unclosed markers, escapes with code and links and HTML, money against maths); the blocks; tables, footnotes, front matter and a title; pictures from beside the file or named; and a document written and read back the same, its Markdown the same the second time. They found that the code font was the editor's own, fixed; and a test that said `2*3*4` is not emphasis, which CommonMark says it is.

**Phase 23.3: Markdown in the app, docs and 0.16.0. ✅ Done 2026-10-27. Phase 23, and with it Tier 3, is complete** (version 0.16.0).

- **Open** reads `.md`, `.markdown`, `.mdown`, `.mkd` (`DocumentKind.Markdown`), pictures from beside the file; **Save As** and **Save** write it (`MainWindow.WriteMarkdown`: the text, and its pictures in `<name>-images`), asking once whether to keep Markdown, with its own explanation of what Markdown cannot keep. **File ▸ Export as Markdown...** writes a copy.
- **The project's own Markdown as a test:** README, FEATURES (1,958 paragraphs), HANDOFF and the manual's source (117 headings, 35 tables) each read, written and read again to the same text, and written again the same. This found two faults in the writer, fixed:
  - Emphasis was wrapped round each run, so bold over a word of code and a full stop became three bolds, the last of which CommonMark cannot read. Emphasis is now written as changes between runs: a marker stays open over the runs that share it, and closes innermost first.
  - Code lost its spaces (`` `; ` ``), trimmed as text is; code now keeps them, padded where CommonMark would strip one.
  - And one in the reader: an indented item with no list above it came back at the top level; its indent now gives its depth, four spaces a level, as #Writer writes it.
  - A pipe in code in a table cell is escaped too, as GitHub needs.
- **The manual:** Markdown in the formats table, a "Markdown" section (what is kept, code, what is not), the keep-format prompt naming Markdown, a Markdown column (and rows for document properties and mail merge fields) in "File formats at a glance".

*Verified:* 7 export checks (the four real files; a document with a picture, table, note, equation and list written beside its picture and read back; tracked changes as the final text). 4 input checks: the project's README opened, its Title, Features heading, lists and code read, and looked at in page view; Save to .md asking with Markdown's explanation, then writing a file that reads back the same; the Export menu item. All suites pass.

**Word check of Phases 17–23** (2026-10-27, with the user's approval; invisible, read-only, never saved, each file in its own job with a time limit). Phases 17–19 and 21 write nothing new into Word's files, and Phase 16's were checked and fixed on 2026-10-22, so the files are the export harness's for properties and mail merge:
- **`properties.docx` and `properties.rtf`:** Word's built-in properties are all as written: title (with braces and a backslash), subject, author (Zoë O'Brien), keywords, the description (two lines in Word's file, one in RTF's), last saved by, and both dates.
- **`merge.docx` and `merge.rtf`:** Word finds two merge fields (type 59), `MERGEFIELD FirstName` and `MERGEFIELD "Home Town"`, each showing «Name»; «Bonjour» is text, not a field. Word does not call them a mail merge document until recipients are chosen in its Mailings, as with any document whose list is not attached.
- **`merge-previewed.docx`**, the harness's stand-in for a document as Word leaves it after previewing: Word reads it as two merge fields showing "Ada" and "London", so it is a fair stand-in, and #Writer reads it as «FirstName» and «Town».
- The harness's "nothing written" checks wrote over `properties.rtf` and `merge.docx`, so the first look was at the wrong files; they now write `properties-none.*` and `merge-none.docx`.

**Phase 24: vector printing. ✅ Done 2026-10-28** (version 0.17.0; a deferred feature, asked for by the user after they asked what it was). Pages had gone to the printer as a 300dpi picture each; now they go as the page itself.

- **How** (`DocumentPrinter.Vector.cs`): the editor lays the document out at 72 to the inch (one unit a point). Each page is recorded into a Skia picture through `DrawingContextHelper.RenderAsync`, and played back onto each sheet of an XPS document (`SKDocument.CreateXps`), placed, scaled and framed by `PrintLayout` as before. Recording first matters: Avalonia draws a visual from the canvas's origin, ignoring the canvas's own transform, so placing has to be the picture's. The XPS goes through Windows' XPS print API (`StartXpsPrintJob`, its job and streams called through their function tables by slot, so nothing depends on interface identifiers), with an output file for drivers that write one.
- **Settings:** built exactly as for pictures (`PrinterSettings`/`PageSettings` over the Properties dialog's DEVMODE: copies, collation, duplex, colour, the document's paper and orientation), then turned into Windows' job print ticket from that DEVMODE (`PTConvertDevModeToPrintTicket`). Without a ticket the job fails (0x80040003), which the spike showed.
- **Greyscale:** Skia's XPS writer drops colour filters, so the XPS itself is greyed: every `Fill`, `Stroke` and `Color` in its pages' XML made its grey, and its pictures re-encoded in grey. Text stays text.
- **Dot leaders** in a table of contents are now drawn as dots; drawn as a dashed line of near-zero dashes, printing to XPS dropped them.
- **Pictures still**, as before (`PrintImages`): a document whose sections differ in paper or orientation (one print ticket cannot change them mid-job), a printer that will not start an XPS job or make a ticket, or when asked: the Print dialog's **Print each page as an image** (`PrintJob.AsImage`; "As an image" on the text screen).

*Verified:* a spike first (Skia's PDF and XPS of a page with real fonts and no pictures; an XPS job to Microsoft Print to PDF). 4 new input checks, all to Microsoft Print to PDF, never a real printer: the six existing prints (every page, even pages, two and four to a sheet in greyscale, 50%, fit) each with fonts and no pictures; the Report template in its own fonts, dot leaders and all; "as an image" giving pictures and no fonts; and a document with a landscape section printed as pictures, every page. The text-screen Print box now has two check boxes. The sheets were looked at: two- and four-up placed and framed, greyscale grey (it had come out red until the XPS was greyed), 50% centred. All suites pass.

**Phase 25: PDF export without QuestPDF. ✅ Done 2026-10-29** (version 0.18.0; asked for by the user: "let's see if we can replace the PDF lib with the restrictive license"). QuestPDF's Community licence is free only under $1M annual revenue; the app no longer uses it.

- **How** (`PdfExporter.cs`): vector printing's way, into a PDF. The editor lays the final text out (every change accepted, no comments) at 72 to the inch; each page is recorded as a Skia picture (`DocumentPrinter.Record`, shared with printing) and played into `SKDocument.CreatePdf`. SkiaSharp is MIT-licensed and already came with Avalonia. The PDF is the page view, as Print Preview shows it: sections, columns (unequal ones too), floats wrapped as on screen, footnotes at the foot of their own page and endnotes where the editor puts them, header rows repeated, page numbers as printed, equations as vector maths.
- **Links and bookmarks:** each heading is a named destination where its first line starts (`DocumentEditor.HeadingPlaces`); each table of contents entry links to its heading (`ContentsLinks`). The headings are also the PDF's bookmarks, nested by level as the navigation pane shows them, and the PDF opens with them showing. QuestPDF's PDF had the links but no bookmarks.
- **Metadata:** the document's properties in the information dictionary, #Writer the creator and producer, the file's name the title when there is none.
- **Fonts cut down** (`Pdf/`): SkiaSharp's build of Skia embeds every TrueType font whole (a 16-page README came to 2.2 MB). `PdfFile` reads Skia's PDF back as its objects and writes it again with a fresh cross-reference table; `PdfFonts` reads which glyphs each font shows off the pages' text (Skia names each font after its object and writes glyphs by number, Identity-H) and `TrueTypeSubset` empties every other glyph's outline, keeping glyph numbers (so widths, text and ToUnicode stay as they are), the glyphs composites are built from, and only the tables a PDF's TrueType font needs; the font is named as a subset (`ABCDEF+`). The README came to 210 KB (QuestPDF's: 145 KB). A font it cannot cut (CFF outlines, a collection) stays whole.
- **An editor bug it showed:** a line holding an inline picture taller than its text left no room for the text's descenders, so the next line rode up over them, on screen and in print. QuestPDF's own layout had hidden it. A picture now stands on the baseline with the font's descent below it (`ImageTextRun`).
- **The export harness** now builds against the app and runs Avalonia headless, since a PDF needs the editor. Its picture check counts pictures drawn (Skia stores one picture once, however often it is drawn).
- **Still on QuestPDF:** the manual builder (`tools/manual`), which lays the manual out itself. It is a build tool and is not installed; see the open items.

*Verified:* a spike first (a README through Skia's PDF: the editor's layout exactly, real fonts, no pictures; then 2.2 MB, which subsetting answered). 9 new unit tests (`PdfTests`): a subset keeps the glyphs asked for at their numbers and empties the rest, its checksums add up, a composite keeps its parts, CFF and collections are left alone; a PDF reads and writes back the same with its cross-references right; text strings plain or UTF-16; a font cut to the glyphs its text shows, named as a subset, and cut only once. 17 new export checks (`PdfExport`), on the contents sample: two pages, a destination at every heading, a link from each entry and only those, each to a destination that is there, the last chapter's on page 2; a bookmark a heading, counted, nested, titles escaped; every font a subset with the tables it needs and its ToUnicode map; 75 KB; the metadata. Pages rendered with Windows' own PDF renderer (`Windows.Data.Pdf`) and looked at: the README, pictures inline, floated and in a cell, notes, equations, header rows on page 2, "Page U of 8". All suites pass.

**Phase 26: hyperlinks. ✅ Done 2026-10-30** (version 0.19.0; chosen by the user from the roadmap, "hyperlinks, then the small gaps section"). Until now links in Word files opened as plain text and nothing could make one.

- **The model:** a link is `CharacterFormat.Link`, the address, as comments are kept: neighbouring characters with the same address are one link, so it survives editing, undo, copy and paste without anything new. The editor shows it underlined and in Word's link blue (`#0563C1`) unless its text has a colour of its own; on the text screen, underlined. The look is the editor's, not stored, so text typed after a link is plain. `Model/Hyperlinks.cs` holds the rules: a link at an offset, the format typing takes (inside a link, part of it; at either edge, not), an address made whole (`www.` gets `https://`, an e-mail address `mailto:`), HYPERLINK field instructions both ways, and which addresses are followed.
- **Making and changing one** (`HyperlinkWindow`, `DocumentEditor.Links.cs`, `MainWindow.Links.cs`): Insert ▸ Hyperlink (Ctrl+K) asks for the text to display and the address, as Word does; on a link it edits it, text and address, with Remove Link. Each is one undo step; text unchanged keeps its formatting. The right-click menu on a link: Edit, Open, Copy (its address), Remove. A text-screen box too.
- **Following one:** Ctrl+click, in the text or in a note; pointing at one shows a hand and says where it goes in the status bar. **Only http, https and mailto are followed** (`Hyperlinks.CanFollow`): a link to a file or another program's scheme is kept and saved, but Ctrl+click only says where it goes, since a document from someone else must not be able to run anything. The window opens addresses through a seam (`MainWindow.OpenAddress`) the harness replaces, so no test starts a browser.
- **AutoCorrect** makes a typed web or e-mail address a link when a space, tab or Enter finishes it (Word's "Internet and network paths with hyperlinks"), as an undo step of its own; trailing punctuation and an unbalanced bracket are left out. A switch in AutoCorrect Options, on by default.
- **The format painter** neither picks up a link nor paints over one.
- **Files**, both ways:
  - DOCX: `w:hyperlink` with an external relationship in the part the text is in (the footnotes part for a note's link), its runs in Word's Hyperlink character style, which is written; read back from `w:hyperlink`, `w:fldSimple` HYPERLINK and complex HYPERLINK fields, without the style's blue (the editor's to show). A link to a bookmark only (`w:anchor`, `\l`) opens as text.
  - RTF: `{\field{\*\fldinst {HYPERLINK "…"}}{\fldrslt …}}`, the result in the link blue and underlined (RTF has only direct formatting), which reading takes off again.
  - Markdown: `[text](address)`, or `<address>` when the text is the address and it has a scheme; reading takes those, `<ada@example.org>`, and bare `https://…`/`www.…` addresses as GitHub does.
  - LaTeX: `\href{…}{…}` with hyperref in the link blue (`#`, `%`, `&`, `_`, `~` escaped); reading takes `\href` and `\url`.
  - PDF: a link area over each line of each link, from the editor's layout (`DocumentEditor.LinkAreas`), notes' links included; the plain and bold runs of one link on one line are one area.
  - .swdoc keeps it as part of the format.
- **Found on the way:** links in notes were drawn plain; Markdown wrote `<FEATURES.md>`, which CommonMark does not read as a link (now only for an address with a scheme).

*Verified:* 47 new unit tests (`HyperlinkTests`): addresses made whole, followed or not, HYPERLINK instructions, a link's extent, typing at its edges, AutoCorrect's addresses and non-addresses and its switches, the format painter, the RTF look taken off, and links through .swdoc, RTF, Markdown both ways and LaTeX. 22 export checks (`Hyperlinks.cs`): five links (one with a bold word, a mail link, one in a cell, one in a footnote, one with characters to escape) through DOCX (validated; each a `w:hyperlink` to its external relationship, the note's in the footnotes part, the style defined), Word's field forms, RTF, Markdown, LaTeX (compiled with Tectonic, each address a link in its PDF), .swdoc and PDF, each read back the same. 15 input checks on the real window: Ctrl+K on a selection, the address made whole, typing after a link, pointing, a plain click and Ctrl+click (to the seam), the right-click menu, editing and Ctrl+Z, Remove Link, a file link not followed, AutoCorrect and its undo, the text-screen box. The screenshots were looked at. All suites pass.

**Phase 27: the small gaps. ✅ Done 2026-10-30** (version 0.20.0; the user's "then the small gaps section", after hyperlinks). The open items' "smaller gaps in finished features", all five:

- **A page break before everything** now leaves a blank first page, as Word's break character does (it had made none). Word's own "page break before" paragraph setting does nothing on a document's first paragraph, so the DOCX and RTF readers take `w:pageBreakBefore` and `\pagebb` there as nothing; a `w:br` page break or `\page` at the start is the break. LaTeX writes `\null\newpage` (a bare `\newpage` there is dropped by LaTeX, and by the reader).
- **Odd- and even-page section breaks** (left out in 7.3a): `SectionStart.OddPage` and `EvenPage`, from Insert ▸ Section Break ▸ Odd Page / Even Page. A section starting on the wrong kind of page leaves that page blank — no text, no header or footer, numbered as the section before's (`PageBox.Blank`) — and starts on the next; the page's number decides, restarts and all, as in Word. Draft view labels the break. DOCX `w:type` oddPage/evenPage, RTF `\sbkodd`/`\sbkeven`, LaTeX `\swoddpage`/`\swevenpage` (defined in the preamble when used: a `\clearpage`, then a blank page if the number is the wrong kind), all read back.
- **A table beside a floated picture**, as Word sets one, where it had always gone below: a table whose first band meets a picture goes beside it, as it is when it fits, or narrowed to the room there when that is at least an inch and a third of the column; else below, as before (`BesideFloats`). Narrowing means laying its cells out again at that width, so the layout runs a second time with such tables narrowed (`_tableBeside`; a third settles one that a narrowed table above moved). Its later bands in that column keep its place. In page and draft views, and so in print and PDF. A picture in another column no longer pushes a table down (the old clearing ignored columns).
- **A row taller than a page, starting partway down a page of columns,** took every later piece to be a whole page tall, so the pieces in that page's later columns ran past its foot. Each piece now has its own room (`SplitTableBand` takes the room of each piece): the rest of the slot, then the section's later columns on the page, as tall as the section is there, then whole pages.
- **A floated picture in a row cut across pages** was put on the piece its top fell on, and could be drawn across the cut. It now goes where its place in the cell's content falls after the cuts above it, and one that would cross a cut, and fits a page, starts the next piece, with the cell's content after it, as a line over a cut does; the row grows to hold it.

*Verified:* 17 new layout checks (`Checks.SmallGaps.cs`): the blank first page and a later break as before; an odd-page start after one page (page 2 blank, no footer, numbered as the section before's), an even-page start straight on, an even-page start after two pages (page 3 blank), an odd-page start that restarts at 1 needing none, draft view's mark; a tall row below an opening in two columns, every piece within its page and using the second column; a picture in a cut row at fifteen positions, never across the cut; a table beside a picture, narrowed, its cells' text within, in page and draft views, and below a picture too wide. One older check changed with the rule (a break before the first paragraph). 15 new export checks (`SmallGaps.cs`): DOCX validated with oddPage/evenPage and the leading `w:br`, read back; Word's `pageBreakBefore` and RTF's `\pagebb` on a first paragraph read as nothing; RTF `\sbkodd`/`\sbkeven`; LaTeX written, compiled with Tectonic to the same pages as the editor's PDF (4, and 3 where a blank page is needed), read back; .swdoc. 4 input checks (the menu, Odd Page inserted, page 3 in page view, undo). Pages rendered and looked at: the table beside a picture, the picture moved past a cut, the tall row in two columns. The layout baseline was rebased: every difference was a line holding an inline picture 4.8 px taller (Phase 25's descender fix, not rebased then) and what lay below it. All suites pass.

**Checked in Word, 2026-10-30** (approved by the user): Phases 26 and 27. In links.docx and links.rtf Word finds all four body links and the footnote's, each to its address (a `%20` shown as a space, as Word shows one); the link text in Word's Hyperlink style and theme colour in DOCX, `#0563C1` and underlined in RTF, a bold word still bold. Word's own HYPERLINK fields read as before. In gaps.docx and gaps.rtf Word finds three sections starting new-page, odd and even, on pages 2, 3 and 4 of four, after the page-break character at the start, as #Writer lays them out. (A "mixed" reading of a whole link's range was the hidden field marks at its ends; each letter was checked.)

**Phase 28: adventure templates; the manual and the tour. ✅ Done 2026-10-30** (version 0.21.0; asked for by the user: "create template for the 5e and DCC adventures, then update the manual and the video").

- **5e Adventure** and **DCC Adventure** in File ▸ New from Template (`AdventureSystem.Template`): a whole module's outline, not just New Adventure's skeleton — the opening across the page, then the system's two columns. 5e: introduction, background, synopsis, hooks, a sidebar on running it, a part with general features, two keyed areas with boxed text and a DM note, a stat block in the 2024 layout, treasure and the conclusion. DCC: introduction with a judge's note, background, the player start (boxed), a level with two keyed areas ("Area 1-1—"), a stat line, a sidebar, treasure, concluding the adventure, appendix. One page each. Every word is a [placeholder] or a heading: no reference text from either game, so DCC still bundles none.
- **The manual:** the templates in its table and in Writing Adventures, with a picture of each; earlier this session, hyperlinks, odd- and even-page breaks, tables beside pictures and the file-formats table. The second comment author in its screenshots is now a made-up name.
- **The tour video** (5½ minutes, from 4½): new scenes for the format painter, symbols and Alt+X, AutoCorrect (a link made as typed), hyperlinks (Ctrl+K, pointing), tracked changes and comments, mail merge, and templates. Changes and comments are marked "A. Gardener", never the account's name; following a link opens no browser (`MainWindow.OpenAddress`). The spelling scene's slip is now one AutoCorrect does not know ("plnat"), since AutoCorrect had put "recieve" right before it could be underlined.

*Verified:* 2 new unit tests (`TemplateTests`): each template an adventure in its system, two sections (one column, then two, continuous), its first placeholder the title, the system's body font, two areas, boxed text, the system's note, a sidebar, a creature in the system's form, and nothing but placeholders and headings. Both rendered to PDF and looked at; the new scenes' frames looked at. All suites pass.

**Phase 29: links to places in the document. ✅ Done 2026-10-30** (version 0.22.0; the first of the user's "3 smaller ideas": places, cross-references, rich copy and paste).

- **The address** of a place is `#` and a heading's text (`#Part 1: The Road`): `Hyperlinks.Target` finds the first heading whose text slugs the same (GitHub's slug: lower case, spaces to hyphens, punctuation dropped), so it follows the heading wherever it moves, and needs no stored anchor that copying or splitting a paragraph could duplicate. A renamed or deleted heading leaves the link going nowhere, and Ctrl+click says so, as a Word link to a deleted bookmark does.
- **The dialog** offers the document's headings (**Or a heading**, a list on the text screen); choosing one fills in the address, and the text when there is none. Ctrl+click goes there; pointing says which heading, "in this document"; the status bar names it once made.
- **Files, both ways:** DOCX `w:hyperlink w:anchor` to a bookmark on the heading (`_Toc` for those a table of contents lists, `_Ref1…` for the rest, `HeadingBookmarks`); RTF `HYPERLINK \l` and `\bkmkstart`; Markdown `[text](#slug)`; LaTeX `\hyperlink{slug}` and a `\hypertarget` before the heading; PDF a link to the heading's destination. Reading takes a bookmark's name to the text of the paragraph it marks, and an anchor's slug to its heading (`ResolvePlaces`); a link whose place is no heading keeps its text. The RTF reader now reads bookmarks, which it used to skip.
- **Checked in Word** (standing approval since 2026-10-30): in places.docx and places.rtf Word finds both links, each to its `_Ref` bookmark, each bookmark on the right Heading 1.

*Verified:* 7 new unit tests (slugs, finding a place however written, resolving read links by bookmark and slug, Markdown both ways, RTF and LaTeX read), one changed (`HYPERLINK \l` is now a place, not nothing). 12 export checks (`Hyperlinks.Places`): DOCX validated with each link's bookmark on its heading, RTF, Markdown, LaTeX (compiled), PDF destinations, .swdoc, each read back. 5 input checks (the headings offered, the address filled, the status, pointing, Ctrl+click going there and opening nothing). All suites pass.

**Phase 30: cross-references. ✅ Done 2026-10-31** (version 0.23.0; the second of the user's "3 smaller ideas").

- **Insert ▸ Cross-reference…**, as Word's: a heading of the document, and what of it to show — its words, the number of the page it is on, or "above"/"below" as it stands before or after. The dialog lists the headings, says what the reference will show there, and inserts it at the caret (a box with a list and three choices on the text screen). One undo step.
- **One character** (`Run.ForCrossRef`, `CrossRefContent`), like a note's or an equation's, so the model's offsets hold; what it shows is worked out at every layout and drawn in the line (`CrossRefTextRun`), in the lettering where it was put and never as a link. It finds its heading by name as a link to a place does (`Hyperlinks.Target`), so it follows the heading as it moves; renaming or deleting the heading leaves Word's "Error! Reference source not found." A page reference takes the layout's page for its heading, in the heading's section's number format; since its own width can move the heading, the layout runs again until the pages it shows stop changing (`_refPages`). Ctrl+click goes to the heading; pointing names it. Copy, and saving as plain text, give what it shows.
- **Files, both ways:** DOCX and RTF Word's own fields — `REF _Ref1 \h`, `PAGEREF _Ref1 \h`, `REF _Ref1 \p \h` — to a bookmark on the heading, their results what #Writer shows (a tracked one is its words: a field cannot sit in `w:ins`); read back from simple or complex fields, the bookmark taken to its heading. A REF to a bookmark that is no heading (a figure's, say) keeps the words the file showed (`LastShown`). Markdown: a link to the heading's anchor, showing its words, or "above"/"below" (there are no pages in Markdown, so a page reference shows the words too). LaTeX: `\hyperlink` for the words and the way, `\pageref` to a `\label` after the heading for the page, which LaTeX works out as it sets the pages; `\pageref` is read back. PDF: a link to the heading's destination. .swdoc keeps it whole.
- **Checked in Word** (standing approval): in crossrefs.docx and crossrefs.rtf all eight fields agree — the REF results with Word's own update, the PAGEREF with the page Word lays the heading on, each bookmark on the right Heading 1. (A hidden Word's PAGEREF update says 1 always, even in documents it makes itself, so that is not the check.)

*Verified:* 17 new unit tests (`CrossRefTests`: what each kind shows, the error and a read result; one character, not a link; reading REF and PAGEREF and refusing other fields; .swdoc; a bookmark resolved to its heading; DOCX simple and complex fields and a REF to a figure; RTF fields in their result's lettering; Markdown; LaTeX both ways; plain text). 18 export checks (`CrossRefs.cs`): laid out with the heading on page 2, DOCX validated with each field, its result and its bookmark, RTF, Markdown, LaTeX compiled with Tectonic to two pages and no undefined reference, PDF links, plain text, .swdoc, each read back. 11 input checks (the menu, the headings offered, the preview "2", inserting with the status, the page shown, copying, the page following the heading when it moves on, pointing, Ctrl+click, undo, the text-screen box). Shots of the dialog, the page and the text-screen box looked at. All suites pass.

**Phase 31: rich copy and paste. ✅ Done 2026-10-31** (version 0.24.0; the last of the user's "3 smaller ideas").

- **Copying to other programs** offers, beside the plain text, RTF ("Rich Text Format", the RTF writer's own output as `ExportHelper.RtfText`, its last paragraph's mark left off as Word's clipboard does, so a paste of part of a paragraph starts no new line) and HTML ("HTML Format", Windows' CF_HTML with its byte-offset header; `Model/HtmlWriter.cs`: each run's lettering as inline style, headings h1–h3, nested ul/ol, tables with spans and the header shaded, pictures inline as data, links). A cross-reference goes as the words it shows, its heading perhaps left behind. Avalonia writes a `byte[]` to the clipboard as it is, so both go as bytes.
- **Pasting from other programs** takes their RTF when they offer it (`Import/ClipboardImport.FromRtf`): read as an RTF file is, tracked changes taken as they stand, comment marks and section breaks left behind, a cross-reference to a heading neither the paste nor the document has turned into its words. Whether the RTF ended inside a paragraph (`RtfImporter.ReadForPaste`) decides whether the paste brings a last paragraph mark. #Writer's own copies still paste from the editor's own fragment, exactly; plain text as before.
- **Edit ▸ Paste Text Only** (Ctrl+Alt+V, Word's Paste Special key; Ctrl+Shift+V is already Paste Formatting): the words only, in the formatting at the caret.
- The editor reaches the RTF writer and reader through two seams the window fills (`DocumentEditor.RtfWriter`/`RtfReader`), since the layout harness links the editor without them. Clipboard reads accept a clipboard that answers with the whole data object, as Avalonia's headless one does (it also keeps text apart from data objects; read from its source for 11.1).
- **Checked in Word** (standing approval): the exact RTF and HTML a copy offers, opened read-only — the heading as Heading 1, the bulleted item, the table, the picture, the link, the footnote (RTF), each word's font, size, bold, italic, underline and colour as written. Pasting Word's own RTF (the Word-made fixture) keeps its paragraphs, bold and table.

*Verified:* 12 unit tests (`RichClipboardTests`: HTML headings, lettering, escaping, links and nested lists; tables with header cells; CF_HTML offsets in UTF-8; RTF part of a paragraph, whole paragraphs, changes and comments, cross-references, Word's fixture, not RTF). 8 export checks (`RichClipboard.cs`: a copy's RTF read back as a paste with every run's lettering, the picture whole, ending in its paragraph; a whole paragraph with its mark; the HTML and its CF_HTML). 7 input checks (Ctrl+C offering three formats, the RTF and HTML, #Writer's own paste, another program's RTF in the line, undo, Ctrl+Alt+V, the menu). All suites pass.

**Phase 32: a dice roller. ✅ Done 2026-10-31** (version 0.25.0; asked for by the user: "a dice roller, with the ability to roll any die/dice that might come up in DCC or 5e"; they took all three suggestions: a roller window, every die with DCC's chain and 5e's advantage, rolling a roll written in the text).

- **Rolls as the books write them** (`Model/Dice.cs`): `NdS`, `d%`, numbers, `+` and `−` between; keep and drop (`4d6dl1`, `2d20kh1`, `kl`, `dh`, `k`); `adv`/`dis` (or the whole words) as 2d20 keeping the higher or the lower, with a modifier (`adv+5`). Up to 1000 dice of up to 10000 sides; a roll that is not one says why. A result keeps each die, kept or dropped, its total, its range, and a natural 20 or 1 on a lone d20 (5e's critical, DCC's crit and fumble).
- **DCC's dice chain**, d3 d4 d5 d6 d7 d8 d10 d12 d14 d16 d20 d24 d30: `Dice.Step` moves each die of a roll along it, staying at its ends; dice off it (d2, d100) stay.
- **Tools ▸ Dice Roller** (`DiceWindow`): the roll typed, a button for each die d2–d100 with how many and a plus, Advantage, Disadvantage, 4d6 drop lowest, a step down or up the chain; the total large, each die, the range and a natural; the session's rolls, latest first (double-click to roll again). **Insert** puts "13 (d24+2)" at the caret, as a stat block writes hit points, and leaves the roller open. On the text screen, a box whose Roll shows the result and stays open.
- **A roll written in the text** — "7 (2d6)", "1d8 + 2", "d20" — rolls where it is: Ctrl+click it (a link's Ctrl+click still follows the link), or right-click for **Roll 2d6**; the status bar says what came up, and it joins the roller's history (`DocumentEditor.Dice.cs`, `Dice.ExpressionAt`, never inside a word).
- **The dice** are .NET's `Random.Shared` (xoshiro256**, seeded from the system at start; `Next(1, sides + 1)` is unbiased). *The user's choice, 2026-10-31: keep it, not a cryptographic generator.* `Dice.Throw` is the seam tests and the manual's shot load.
- No Word check: nothing new reaches a file; Insert puts in ordinary text.

*Verified:* 45 unit tests (`DiceTests`: reading 14 forms and refusing 8; totals and the breakdown; dropping, keeping, ties, advantage and disadvantage; naturals; every offered die within its sides over 200 rolls; the chain's steps and ends; the range; rolls found in stat-block text and words left alone). 13 input checks (the menu; a typed roll; the die buttons; d7 with a count and minus; advantage with its natural 20; up the chain; the history; Insert; Ctrl+click in the text; the right-click Roll; the text-screen box and Roll staying open). The roller rendered and looked at, the text-screen box too. All suites pass.

**The manual builder without QuestPDF. ✅ Done 2026-10-31** (asked for by the user: "let's move the manual builder … limit it to manual only. If it touches anything else, ask me." Nothing else had to change: the app, its tests and harnesses are as they were.)

- **The manual is a #Writer document** (`tools/manual/ManualDocument.cs`), exported by #Writer's own `PdfExporter`; `ManualPdf.cs` and the QuestPDF package are gone, so nothing in the repository uses QuestPDF. The Markdown dialect, the screenshots and the tables made from the app are unchanged.
- **Made of #Writer's own parts:** a section a chapter, its running header naming it and its footer the page; a live table of contents, two levels, its page numbers the layout's and each line a link; numbered headings in the house blues (styles restyled from the default sheet); an `@ref` as two cross-references (Phase 30), the heading's words and its page, so both are links and the page is always right; callouts as paragraphs boxed with a bar down the left, code as a shaded box, keys and inline code as highlighted text; tables with a coloured, repeating header row; the equation reference as #Writer equations; figures, and galleries, in borderless tables with their captions, so a picture and its caption are never parted.
- **Keep with next, done by the tool:** the model has none, so `KeepHeadingsWithText` lays the manual out, finds the first section or topic heading too near a page's foot (`HeadingPlaces`), gives it a page break before, and lays out again until none is (12 on the current text).
- **The result:** 87 pages, 162 links (contents and cross-references), 133 bookmarks, "#Writer" as its creator. 4.4 MB against QuestPDF's 2.4 MB: the screenshots go in as they are (QuestPDF recompressed them as JPEG). Built in about 15 seconds.

*Verified:* built with and without new screenshots, no problems reported; the cover, contents, chapter openings, a figure page, a Note, a gallery, the menu reference and the equation reference rendered and looked at; links, bookmarks and pages counted in the PDF.
**Phase 33: keep with next and keep lines together. ✅ Done 2026-10-31** (version 0.26.0; the user's pick from the list: "let's do 6 then 1" — this, then a long document's first layout).

- **The model:** `ParagraphFormat.KeepWithNext` and `KeepTogether`, Word's paragraph settings. Heading 1–3 have both from their styles, as Word's built-in headings do, and so do the adventure systems' headings and area keys; restyling carries them as it does spacing (`RestampParagraph`). .swdoc keeps them; older files read as off.
- **The layout** (`DocumentEditor.Keep.cs`, called from `ArrangePages` before a paragraph is placed): `KeepNeed` measures what must share a page or column — the paragraph whole, and with keep with next each paragraph after it in the chain (whole if it keeps too, else its first line), or the first band of a table it meets, as far as a page break, a table or another section — and when that is more than is left but fits an empty page, the paragraph starts the next page or column. More than a page is placed as it comes, as Word does. The lines measured are the ones the layout then places (the line cache), so it costs almost nothing. Page view, the text screen's pages, print and PDF all follow; draft view has no pages.
- **The menu:** Format ▸ Line and Page Breaks ▸ Keep with Next, Keep Lines Together, ticked for the caret's paragraph, one undo step each. ("Page break before" is Insert ▸ Page Break already, and Word's `pageBreakBefore` is read as it.)
- **Files:** DOCX `w:keepNext`/`w:keepLines` in the paragraph (said to be off, `w:val="false"`, where the style has them on) and in the styles, in the schema's place; read from both, the paragraph's own winning. RTF `\keepn`/`\keep` in the paragraphs and the style sheet; read, `\keepn0` as off, reset by `\pard`. The clipboard's HTML says `break-after:avoid`/`break-inside:avoid`. LaTeX and Markdown have no such settings; LaTeX keeps its headings with their text itself.
- **Checked in Word** (standing approval): in keep.docx and keep.rtf Word reads each setting as written — the kept heading's both, the loose heading's keep with next off, the body paragraph's keep lines together — and by its own pagination puts the kept heading on the page with its text.
- Not done: Word's widow and orphan control (a lone first or last line of a paragraph), which would change every document's pages; a candidate of its own.

*Verified:* 8 unit tests (`KeepTests`: the styles, the adventures', restyling, .swdoc, DOCX from style and paragraph and turned off, RTF and `\keepn0`, HTML). 11 layout checks (`Checks.Keep.cs`: each case first finds where the page breaks badly without the settings — a heading at a page's foot, two headings, a paragraph split, a heading before a table, a heading at the foot of a column — then sees it mended; more than a page kept; draft view); the layout baseline unchanged. 10 export checks (`Keep.cs`: DOCX validated, its style and paragraphs, RTF, each read back, the PDF's pages, .swdoc). 6 input checks (the menu, ticks from a heading's style, turning each on, undo). All suites pass.

**Phase 34: a long document's first layout. ✅ Done 2026-10-31** (version 0.27.0; the second of the user's "6 then 1").

- **Measured first** (the layout harness's `-- bench`, 3,000 paragraphs, 385 pages, page view): the first layout in a fresh process took about 0.9 s, after an edit 20 ms. Cold stage by stage, nearly all of it is arranging the pages, and nearly all of that is formatting 15,000 lines; once warm, the first layout of another such document is about 0.3 s, so some 0.6 s was the JIT compiling the layout and text code on first use. Avalonia was read at 11.1 to be sure lines are not re-shaped (the previous line's `TextLineBreak` is passed on, and is).
- **Lines formatted ahead on every core** (`DocumentEditor.Prefetch.cs`): before the pages are arranged, each plain paragraph with no lines yet is formatted at its nominal width — the width it has when nothing floats beside it — in parallel, into the line cache the arrangement reads. Plans are made on the UI thread; each paragraph's cache is written by one thread. Avalonia's formatter keeps its pools and bidi state per thread and its Skia typeface writes nothing after construction (both read at 11.1). Paragraphs with pictures, equations, notes, cross-references, contents, stat blocks or tracked changes are left to the UI thread, as are cells and the text screen; a line that comes out at another width after all is formatted then, so the layout is exactly the same. Only when 64 paragraphs or more need it: opening, zooming, changing view — not typing. Should it fail, it is only a head start.
- **The app compiled ahead** (ReadyToRun, in `installer\build-installer.ps1`'s publish): no waiting for the JIT. The installer is larger for it, 23 MB from 15 MB.
- **The result**, the first layout in a fresh process, three runs each: 0.89 s before; 0.375 s with lines formatted ahead; 0.30 s compiled ahead; **0.17 s with both** — five times faster.
- **Not done:** the garbage collector. Garbage collection costs about half of a first layout even on one thread, and limits the parallel formatting; server GC halved it (one thread 0.14 s, ahead 0.07 s) but doubled the working set, and server GC with .NET 8's DATAS kept the working set but committed more. Changing how the app manages memory everywhere is a larger trade than this; the numbers are here for the user to decide.

*Verified:* 2 layout checks (`Checks.Prefetch.cs`): a long mixed document — headings, emphasis, lists, 1.5 spacing, justified text, hanging indents, a floated picture, a table, a two-column section — laid out with and without lines formatted ahead, every line the same in page view (1,097 lines) and draft view (444). The benchmark now times the first layout in a fresh process, and with `one-thread` the old way. All suites pass; layout matches the baseline.

**Columns in draft view: a hint. ✅ Done 2026-10-31** (version 0.27.1). The user found the 5e and DCC templates "not two columns": their #Writer opens in draft view, which runs columns as one, as Word's does — the templates are right (the opening across the page, then two columns, in page view, print and PDF). *The user's choice, of four (switching view for templates, switching for any document, a hint, or columns in draft view): a hint.* When the view is draft and the document has a section of more than one column, the status bar adds "It is in two columns: draft view runs them as one; View ▸ Page Layout shows them" on starting a template or New Adventure, opening a file, and switching to draft view (`WithColumnsHint`). The manual's Columns section says the same.

*Verified:* 4 input checks (the 5e template started in draft view, the hint; in page layout, none; switching to draft with it open, the hint; a one-column document, none). All suites pass.

**Phase 35: real Word documents, beside Word. Part 1 ✅ 2026-11-01** (version 0.28.0; asked for by the user: "randomly generate word docs, or download them, and make sure they present correctly when opened in sharpwriter").

- **The corpus:** Apache POI's 130 test documents (`test-data/document`: real-world bug reports, fuzzer cases, protected files), downloaded to the scratchpad, never committed; and 30 made by Word itself from a seeded generator — headings, lists, tables with merged cells and shaded headers, pictures, footnotes, page and section breaks, columns, links, lettering, headers and page numbers — saved new, no existing file touched.
- **The tool** (`tools/corpus-harness`): #Writer's reading of each file as a JSON line (opened or why not; the words; tables and their sizes, pictures, notes, sections, links, list items, headings, pages); `run-word-facts.ps1`, the same from an invisible Word, read-only, restarting past a hang; `compare.ps1`, the differences.
- **Found and fixed:**
  - **A crash:** a document nested 15,005 deep (POI's `deep-table-cell.docx`) overflowed the stack inside the Open XML library — uncatchable, closing the app with every open document. Each XML part is now streamed first and one deeper than 512 refused with a message (`DocxImporter.MostDepth`).
  - **Tables over 200 rows were cut to 200**, silently: the Insert Table dialog's limit, used by the reader. A file's table now comes in whole, up to Word's own limits (32,767 rows, 63 columns). A 284-row table and three of 371, 480 and 948 rows had lost their ends.
  - **Content controls around table rows and cells** (cover pages, forms) lost their text: rows and cells are now read through `w:sdt` and `w:customXml` (`RowsOf`, `CellsOf`).
  - **Smart tags** (old Word's) lost their words: the library no longer knows them, nor the runs inside; those runs are made runs again from their XML.
  - **Spaces at a run's ends** without `xml:space="preserve"` are dropped, as Word drops them.
  - **Headings by outline level** — a paragraph's own, or its style's however far back, as custom ("Section Heading") and translated ("Titre 2") heading styles have — are headings in #Writer too, filed under Heading 1–3 with their own look; a style #Writer knows keeps its name.
- **The result:** both sets open where Word opens them, and #Writer refuses only what Word refuses (protected, truncated and fuzzed files). The generated 30: every one's text the same as Word's, all counts the same, but one page count (gen04, 4 pages to Word's 2). POI: 105 of 108 with the same text; 87 with no difference at all.
- **Found, not yet done** (the user to choose): text boxes and shapes (their text is lost — Word's own text count leaves it out too, so only the shape count shows it); pictures in formats #Writer cannot draw (EMF, WMF and the like), embedded objects' preview pictures, charts; lists inside table cells (dropped on purpose by all three readers: the editor draws no markers in cells); and page counts a few files apart.

*Verified:* 6 unit tests (`DocxCorpusTests`: rows and cells in content controls, smart tags, spaces, a 350-row table, headings by outline level, the deep document refused). Two export checks' expectations had hand-built XML that Word itself would read differently, and were corrected (`xml:space="preserve"`). All suites pass.

**Phase 35, part 2 ✅ 2026-11-02: text boxes, pictures Windows can read, embedded objects, charts.**

- **Text boxes and shapes' text** (DrawingML `wps:txbx` and VML `v:textbox`, in `mc:AlternateContent` or alone) come in as boxed paragraphs after the paragraph that anchors them, ruled grey and inset 6 pt; a box after a box has a gap, or the two would join. A shape's fill shades its box; light text on no fill the model can draw is made dark, so white words on a blue shape do not vanish.
- **Pictures in formats Skia cannot draw** — EMF, WMF, TIFF — are drawn by Windows (GDI+) into PNG on reading, at 2 px a point and at most 2,400 px (`PictureConversion`, set as `DocxImporter.ConvertPicture` when the app starts). Elsewhere they are a placeholder, as before.
- **Embedded objects** (a spreadsheet, a document) show the picture Word shows of them, and **VML pictures** (`v:imagedata`, old Word's) come in as pictures.
- **Charts** are a placeholder paragraph, "[Chart: name]": #Writer cannot draw one, and says so where it was.

*Verified:* 4 unit tests (a text box read once; a VML box; white on a fill; a chart's placeholder). Word's facts now count text boxes' words and pictures by kind; both sets compared again.

**Phase 35, part 3 ✅ 2026-11-02: lists in table cells.** Bullets and numbers in a cell were dropped by the Word, RTF and LaTeX readers; they are kept, numbered per cell as Word numbers them (`ListNumbering.PlaceOf`), and written to RTF (with their `\pntext`), Markdown ("1. Dig<br>2. Sow") and LaTeX (each marker boxed before its item). *Verified:* 2 unit tests, 8 export checks (`CellLists.cs`), 2 input checks.

**Phase 35, part 4 ✅ 2026-11-03: pages beside Word's** (version 0.29.0). Word's own pages drawn as pictures (`word-pages.ps1`: each page's EMF from Word's object model, read-only) and #Writer's PDF pages beside them (`side-by-side.ps1`), looked at for the generated documents and the POI files whose page counts differed most. What that found, all fixed:

- **Line spacing on a picture's line.** "1.15 lines" multiplied the whole line, picture and all, so a 336 pt picture took 50 pt more than in Word; the multiple is now of the paragraph's text lines only (`NaturalLineHeight`).
- **Contextual spacing** ("Don't add space between paragraphs of the same style", which Word's List Paragraph has): the space between such neighbours is left out on reading.
- **A paragraph that is only a page break** (Ctrl+Enter makes one): Word keeps it on the page the break ends and starts the next page with what follows; #Writer started it with an empty line.
- **An empty paragraph holding only a section break** takes no room in Word; it is no longer read as a line and its spacing.
- **Footnotes in columns** stand at the foot of their reference's column, in its width, as Word sets them. Page-wide, they ran under the other column's text.
- **A table row moved on to the next column or page** kept the last column's left edge, so it was drawn over that column's text.
- **Justification.** Avalonia 11.1's inter-word justification gives every space of a line to its first run (its queue of spaces is emptied in that run); a line whose words change look put all its stretch after the first word. #Writer has its own, run by run (`TextJustification.InterWord`).
- **Aptos**, Word's font since 2023, is not a Windows font: Office keeps it in its cloud-font cache. A family the system lacks is now looked for there, read in place, read-only, and used (`CloudFonts`); without it Segoe UI stood in, a tenth taller a line. Where there is no Office nothing changes.
- **"At least" line spacing** was read as exact: a document of `w:lineRule="atLeast"` at 1.15 pt had every line on top of the last. DOCX and RTF (`\sl` positive) now never go below the line's own height.
- **Room above and below a cell's text.** Word's tables have none unless they say (`w:tblCellMar` top and bottom); #Writer padded all round, every row 11 pt taller. `TableFormat.CellPaddingVertical` holds it: Word's files read as Word has them, #Writer's own tables keep their padding, and both now write it to DOCX (`w:top`, `w:bottom`), RTF (`\trpaddt`, `\trpaddb`) and HTML. A file #Writer wrote before 0.29 (no `docProps/app.xml`, no top margin) reads as it always did.
- **An empty paragraph's height** is its mark's lettering in Word (`w:pPr/w:rPr`): read into `ParagraphFormat.MarkFormat`, used for the empty line, and written back.
- **The result:** the generated 30, every page count the same as Word's (gen04 was 4 to 2); POI, 102 of 108 (from 98), 96 with no difference at all (from 94). Bug51170 (5 to Word's 7) and IllustrativeCases (6 to 4) now match.
- **Found, not done:** widow and orphan control (done since, in Phase 36); headers and footers holding tables and pictures (a report generator's banner; #Writer's are text); the six page counts still apart (a footnote-heavy form, two very long documents a few percent off, a chart document, and the report).

*Also fixed on the way:* Markdown writing put a line after a line break that looked like a list item ("2. Sow") at the start of a line unescaped, so it came back a list item; FEATURES.md's own text lost its "2." on the way round.

*Verified:* 10 unit tests (contextual spacing; a page break alone; a section mark alone; the two together; "at least" spacing, DOCX and RTF; a Word table's cell padding, DOCX and RTF; Markdown line breaks); 7 export checks (`CellPadding.cs`: #Writer's padding kept, Word's none kept, through DOCX and RTF; an empty paragraph's mark lettering through DOCX); Word check: Word reads #Writer's padding as 4 pt all round and a Word-like table's as 5.4 pt at the sides and none above and below, in DOCX and RTF, and the empty paragraph's mark as Arial 20; 3 layout checks (a table running on into the next column; footnotes in columns; a Word table's shorter rows). The layout baseline was rebased for the justification: only the selection's pixel counts moved. All suites pass.

**Phase 36: widow and orphan control ✅ 2026-11-04** (version 0.30.0; found in Phase 35, the user's choice: "add it as phase 36, on by default").

- **The model:** `ParagraphFormat.WidowControl`, on unless turned off, as in Word; a .swdoc from before reads as on. Restyling carries it as it does the keep settings.
- **The layout** (`DocumentEditor.Widows.cs`): before a paragraph's lines are placed, and again at the top of each page or column it runs on to, they are measured ahead (as keeping does) and counted into the room there (`LinesForSlot`). A lone first line at the foot takes the paragraph over whole; a lone last line at the head of the next takes the line before it along; so a paragraph of two or three lines is never split. Keep with next now keeps a heading with the next paragraph's first two lines, or all of one of three lines or fewer, which goes over only whole.
- **Format ▸ Line and Page Breaks ▸ Widow/Orphan Control**, ticked for the caret's paragraph, one undo step.
- **Files:** DOCX `w:widowControl`, on when absent as Word reads it, written where a paragraph differs from its style and always in the styles; RTF `\widctlpar`/`\nowidctlpar` (RTF's default is off, so it is said on every paragraph; a document's `\widowctrl` turns it on for those that say nothing); HTML `widows:1;orphans:1` when off (CSS's default is two, as Word's).
- **Against Word:** gen13's first column now ends where Word's does, its list item gone over whole. Its third page is a wrapping difference, not this: #Writer sets one long justified paragraph in 18 lines to Word's 17, and the widow moved with its line takes the table's second row to a third page. The POI page counts are unchanged.

*Verified:* 6 unit tests (`WidowTests`: on by default and in every style; .swdoc old and new; restyling; DOCX by paragraph and style; RTF by paragraph and document; HTML); 8 layout checks (`Checks.Widows.cs`: a paragraph slid down a page a line at a time finds a lone first and last line with the control off, and with it on every split leaves two lines each side and every line placed; three lines never split; a heading never left without its three-line paragraph; the same in two columns); 6 export checks (`Widows.cs`: valid DOCX, said only where off, DOCX and RTF read back); 3 input checks (the menu's tick, turning it off, Ctrl+Z). Word check: Word reads #Writer's DOCX and RTF as on, off, on. The layout baseline was rebased: the sample's first page break leaves a line fewer on page 1, so its last paragraph splits two and two onto a third page. The two-column check now allows a column to end two lines short of the foot, room a widow or orphan moved over. All suites pass.

**Phase 37: Pathfinder adventures ✅ 2026-11-05** (version 0.31.0; asked by the user: "the same support we have for 5e and DCC, I want that for pathfinder and pathfinder 2, complete with any SRD contained within". Their choices: second edition both before and after the remaster, as two systems; everything open; the community Foundry VTT data as the source, downloaded to the scratchpad only).

- **Three systems** (`AdventureSystem.Pathfinder1`, `Pathfinder2Legacy`, `Pathfinder2Remaster`): Paizo's module look (dark-red headings, parchment boxed text, sidebars, the **GM Note** style), two columns, a skeleton, and a template each (File ▸ New from Template). In File ▸ New Adventure and Format ▸ Make This an Adventure.
- **Stat blocks** (`StatBlockKind.Pathfinder1`, `Pathfinder2`): the name; first edition's CR and XP (worked out from the CR, by its table), or second edition's level and traits; then a body of lines as the book sets them (`StatBlockContent.Body`: lines with bold labels, headings, rules, abilities). Every format draws them through `Lines()` as it does 5e's, and DOCX, RTF and LaTeX carry them whole. Action symbols are ◆ ◆◆ ◆◆◆ ◇ ⤾, letters every font has. Written in `PathfinderStatWindow`: name, CR or level and traits, and the body as text (`**bold**`, `# heading`, `---`, `> ability`) beside the block, live; on the text screen a list of lines, each edited in a field.
- **Encounters** (`EncounterRules`, 5e's builder unchanged within it): first edition's budgets are the XP of the CRs an Easy to Epic encounter has around the party's average level (one more for six or more characters, one fewer for three or fewer); second edition's are Trivial 40 to Extreme 160 for four, 10–40 more or less a character, each creature worth 10 to 160 by its level against the party's. The window and the note it inserts follow the system; In Its Lair is 5e's only.
- **The Reference Library** (`SrdData`, the three libraries gzipped, 5.3 MB): first edition 2,126 creatures, 1,899 spells, 935 items, 36 conditions; legacy second edition 1,303, 980, 2,952, 42; remastered 1,364, 912, 3,193, 43. Made by `tools/pathfinder` from the pf1 and pf2e systems and the PF1 Statblock Library: only Paizo's rulebooks (no Adventure Path, Society, setting or third-party book), only records whose licence field says OGL or ORC, no lore, no art. The repository's own terms say much of its PF2 content is used under a private agreement between Paizo and Foundry, which is why nothing but open game mechanics is taken. Two first-edition books are left out because no copyright notice for them could be found (Bestiary 6, NPC Guide).
- **The licences:** each library carries its credit and the text a document using it must carry, which #Writer puts at the end of the document the first time anything from it goes in (`SrdLibrary.CreditParagraphs`): for OGL content the licence's whole text and section 15's notices for the books used (from the Archives of Nethys licence pages and the libraries' own OGL files); for ORC content its notice and each book's attribution. THIRD-PARTY-NOTICES.txt has all three, and Paizo's Community Use Policy notice for the name.
- **Found and fixed on the way:** stat-block credits were one paragraph; the OGL's needs dozens, so `AppendParagraphs` adds them as one undo step.

*Verified:* 23 unit tests (`PathfinderTests`: each system's styles, note and budgets; each template; first edition's XP table; both editions' budgets, creature XP and ratings; the encounter note; the body text's round trip; the blocks' lines and JSON; each built library's kinds, licences and lack of lore); 24 export checks (`Pathfinder.cs`: each template valid in DOCX and back, through RTF and LaTeX — compiled — whole, Markdown, PDF; a library spell and creature with the licence through DOCX); 4 input checks (each system's menu; back to DCC's); the stat-block dialog's picture; the PDFs looked at. Word check: Word opens every template and library document in DOCX and RTF, with the stat block, the action symbols, the GM Note style and the licence text. All suites pass.

**Phase 38: version history ✅ 2026-11-05** (version 0.32.0; asked by the user: "document revision control, so each document carries the history with it". Their choices: a version each save; kept in .swdoc only; view, compare, restore and delete).

- **The model** (`Model/DocumentHistory.cs`): `TextDocument.History`, a list of `DocumentVersion` (number, when, author, comment, snapshot), and `HistoryPictures`. A snapshot is the document's JSON without its history, gzipped, its pictures named by hash and kept once in `HistoryPictures`, so a picture shown in fifty versions is stored once. `Record` adds one unless the document is the same as the newest version and no comment is given.
- **Saving:** every save as .swdoc records a version first (`RecordVersion`, both save paths), by the user's name. Autosave keeps the history but records none; a template drops it, as does mail merge's copy. Other formats write the current text only.
- **File ▸ Version History** (`VersionsWindow`, and its text-screen form): the versions newest first. **View** opens one in a read-only tab; **Compare with Current** opens a read-only tab of tracked changes, paragraphs matched by their text and changed ones word by word (`DocumentHistory.Compare`; formatting-only changes not shown); **Restore** is one undo step, its styles and page included (`DocumentState.FinalSection`); **Delete** takes versions out at the next save, dropping pictures no version shows; **Save Now** saves with a comment.
- **Read-only documents:** `TextDocument.ReadOnlyReason`. Every edit goes through the undo stack, which refuses them while it is set (`UndoStack.Refused`), and the status bar says why.

*Verified:* 7 unit tests (`DocumentHistoryTests`: recording and not recording; .swdoc round trip; a picture kept once; read-only refusal of all three edit paths; deleting and pruning; comparing; restoring as one undo step with the page); 4 export checks (`History.cs`: DOCX, RTF and Markdown carry none of it, .swdoc all); 7 input checks (saving twice and once unchanged; the window; Compare's tab, read-only; View; Restore and its undo; Delete). Word check: not applicable (the history is .swdoc's alone; that DOCX carries none is the export check). All suites pass.

**Phase 39: character formatting ✅ 2026-11-07** (version 0.33.0; the first of the ordinary word-processor gaps the user asked for on 2026-11-06).

- **The model** (`CharacterFormat`): `Position` (superscript, subscript or on the line), `SmallCaps`, `AllCaps`, `UnderlineStyle` (single, words only, double, thick, dotted, dashed, wavy) and `UnderlineColour`. Capitals are a way of showing the text, never a change to it: `Shown` maps one character to one, so every offset still has its character, and Find, spelling and the exports see the text as typed. A style edit re-stamps all five by delta (`StyleSheet.Restamp`).
- **Drawing:** Avalonia 11.1 takes a run's `BaselineAlignment` and ignores it (checked: superscript ink lands where baseline ink does), so the editor draws such lines itself. `DocumentEditor.DrawLine` walks a line's runs as `TextLine.Draw` does (pixel-identical on a plain line, checked against it) and raises superscript by 0.33 of the text's size, lowers subscript by 0.14, both at 0.65 of the size. It also draws the wavy underline, which a `TextDecoration` cannot. What it needs rides on the runs as `DrawnRunProperties`, which survive the formatter's shaping and splitting. Lines without any of it are still Avalonia's own drawing. Small capitals are shaped as capitals at 0.8 of the size, and "words only" leaves the spaces out (`ParagraphTextSource.Lettered`). The other underline styles are `TextDecoration`s with their own stroke, offset and dashes. Screen, print and PDF share the one drawing; the text screen shows the letters and one underline. A footnote reference ignores a position a file gave it, since it is raised already.
- **Format ▸ Text:** Font… (Ctrl+D), Superscript (Ctrl+Shift+=), Subscript (Ctrl+=), Small Caps (Ctrl+Shift+K), All Caps (Ctrl+Shift+A), Double Underline (Ctrl+Shift+D), all Word's keys and ticked at the caret, and Change Case (Sentence case., lowercase, UPPERCASE, Capitalize Each Word, tOGGLE cASE). x² and x₂ on the toolbar. *Zoom In moved from Ctrl+= to Ctrl with the keypad's +*, because Ctrl+= is subscript in Word (my call; easy to swap back). Ctrl+Shift+A no longer selects all (the editor took Ctrl+A with Shift too).
- **The Font dialog** (`FontWindow`, and a text-screen form): the computer's fonts, size, bold and italic, colour, underline style and colour, the effects, and a preview drawn by a small editor. It shows the format at the start of the selection, and OK changes only the settings the user changed (`Lettering.Apply`).
- **Change Case** (`Lettering.ChangeCase`, `TextDocument.ReplaceLetters`, `DocumentEditor.ChangeCase`): on the selection, or the caret's word. It is one undo step, and every run keeps its formatting. A letter whose other case is longer (ß) stays as it is, so lengths never change.
- **Formats:** DOCX `w:vertAlign`, `w:smallCaps`, `w:caps`, `w:u` with its style and `w:color`, both ways. RTF `\super \sub \nosupersub \scaps \caps \uldb \ulth \uld \uldash \ulwave \ulw \ulc`, both ways, and the underline colours in the colour table. LaTeX `\textsuperscript \textsubscript \textsc \MakeUppercase` and ulem's `\uuline \uwave \dotuline \dashuline`, both ways. Markdown `<sup>`/`<sub>`, both ways. Clipboard HTML `<sup>`, `<sub>`, `font-variant`, `text-transform` and `text-decoration-style/color`.

*Verified:* 17 unit tests (`LetteringTests`: position toggling, capitals shown, the Font dialog's merge, Change Case's five kinds and sentence starts, ReplaceLetters keeping runs, restamping, .swdoc both ways and an older file, RTF, Markdown and LaTeX both ways, clipboard HTML), 1,242 in all. 12 layout checks (`Checks.Lettering.cs`, by ink between the caret's places: superscript smaller, raised; subscript lowered; in print; a small capital between a capital and a lower-case letter on the baseline; all caps the capital itself; underline colour, double, thick, wavy, words only; Change Case one undo, the caret's word), plus a picture; the layout baseline unchanged. 3 export checks (`Lettering.cs`: DOCX valid and read back, RTF read back, PDF). 10 input checks (each key, the toolbar's x² and x₂, zoom on the keypad, Change Case from the menu with one undo, Ctrl+D's dialog and its OK). **Word** read #Writer's DOCX and RTF with every setting as written: superscript and subscript, small and all caps, single, double, thick, dotted, dash, wavy and words underlines, and a red underline under blue text.

*Not done, on purpose:* **character spacing** (Avalonia 11.1 spaces letters only for a whole paragraph, and stretching glyphs after the line is broken would wrap lines wrongly) and **hidden text**, which waits for Show Formatting Marks (item 5), as Word shows hidden text only with them.

**The manual's cover** (asked by the user, 2026-11-07: "a cover for the manual that looks like 90's word processor software"): `tools/manual/Cover.cs` draws it with Skia, as the front of a software box. It has a dusk gradient with a perspective grid, Memphis confetti, a magenta swoosh, "#Writer" in chrome lettering with an extruded shadow, "THE WORD PROCESSOR" on a black bar, a "NEW! VERSION" starburst, a floppy disk, the real window in a bevelled frame with a hard shadow, and a black band of features along the foot. It is the size of the page, on a cover section with no margins, and the version and month are filled in at each build. `--look` saves the first three pages as pictures, as the PDF draws them.

**Phase 40: tab stops, first-line indents and the ruler ✅ 2026-11-08** (version 0.34.0; the roadmap's item 2).

- **Found on the way: first-line indents were never laid out.** `ParagraphFormat.FirstLineIndent` was kept, imported and exported, but the editor ignored it, so a Word document's indented or hanging first lines showed flush. Avalonia 11.1 ignores `TextParagraphProperties.Indent` too (probed), so every line loop now places the first line itself (`FirstLineLead`: in the draft, page and cell loops and `FormatFixed`). A list ignores it, since its marker sits there, and a hanging indent stops at the margin. The layout baseline moved for its one indented paragraph, by exactly the 18pt indent.
- **The model** (`Model/TabStops.cs`): `TabStop` (position from the left margin as in Word, `TabAlignment` left/centre/right/decimal, `TabLeader` none/dots/dashes/line); `TabStops`, sorted, one to a place, compared by value, kept in .swdoc as a plain list. `ParagraphFormat.Tabs` (null for none). `TabStops.Next` is Word's rule: the paragraph's own stops; past the last, the half-inch defaults; before one of its own, no defaults. A hanging indent is a stop of its own on the first line. `Model/Measurement.cs` parses lengths as typed (inches, `cm`, `mm`, `pt`).
- **Layout:** Avalonia gives a tab four spaces and knows no stops (probed), so `ParagraphTextSource` hands it a `TabTextRun` of its own, as wide as it takes to reach the stop. The width is measured from the line's start, which `LineCursor` now tells the source, by formatting the stretch before the tab without wrapping. For right, centre and decimal stops it also takes off the text after the tab, up to the next tab, line break or decimal point. A tab's leader is drawn in its run, its dots on a grid from the line's start. A paragraph with a tab is always formatted from its line's start, never from a break's left-over runs, which would carry a tab's width over from another line. On the text screen a tab ends on a cell. Compared against Word on the same file: every position within 0.4pt.
- **The ruler** (`Ruler.cs`, View ▸ Ruler, on by default, never on the text screen). It shows inches from the caret's column's margin (`DocumentEditor.RulerFrame`: page, section column or table cell), the margins shaded, the indent markers, the stops and the default stops. A click sets a stop of the kind the left-end box shows (click it to cycle the four kinds). Drag a stop to move it, or down off the ruler to clear it, and double-click one for the Tabs dialog. Drag the top triangle for the first line, the bottom one for the other lines (the first staying put), its box for both, and the right triangle for the right indent. Positions snap to 1/16", or anywhere with Alt; each drag is one undo step. Draft view's left padding grew from 14 to 26 DIPs so the margin's markers clear the ruler's box (draft lines are 12 DIPs narrower; the baseline rebased for it).
- **Format ▸ Paragraph ▸ Tabs** (`TabsWindow`, and a text-screen form): a position as typed, alignment, leader, Set, Clear, Clear All, as Word's. OK puts the stops on every paragraph the selection touches. The submenu that was "Line and Page Breaks" is now **Format ▸ Paragraph** (still on A), with Tabs on B since Keep Lines Together has T; the Paragraph dialog (item 3) will join it.
- **Formats:** DOCX `w:tabs` both ways, with Word's inheritance (a style's stops, less those a paragraph clears with `val="clear"`, plus its own). RTF `\tx`, `\tqc`, `\tqr`, `\tqdec`, `\tldot`, `\tlhyph`, `\tlul` both ways, body and cells, reset by `\pard`. LaTeX, Markdown and HTML keep a tab as they did, since none of them has stops.

*Verified:* 26 unit tests (`TabStopsTests`: order and places, value equality, the default stops, Word's rules either side of a stop, the hanging stop, the first-line lead, lengths as typed, .swdoc, RTF, DOCX with a style's stops cleared and added, restamping). 18 layout checks (`Checks.Tabs.cs`: each kind of stop by the caret, the defaults, text past a stop, first-line and hanging indents and a list, a tab on a wrapped line, page view, a dot leader in print, the text screen's cells, undo). The baseline rebased twice, as above. 10 export checks (`Tabs.cs`: DOCX valid and both formats read back; seven positions against Word's own layout of the same file, all within 0.4pt; PDF). 10 input checks (the ruler shown; the kind box; a click setting a stop; dragging it; dragging it off; Ctrl+Z; the first-line triangle; the Tabs dialog's Set and OK; View ▸ Ruler; none on the text screen). **Word** read the DOCX and RTF with every stop and indent as written.

**Phase 41: the Paragraph dialog, line spacing rules, and borders and shading ✅ 2026-11-09** (version 0.35.0; the roadmap's item 3).

- **Line spacing by Word's rules** (`ParagraphFormat.LineRule`, `LinePoints`): a multiple as before, or *at least* or *exactly* a height. Until now the importers turned both of those into a multiple of the first run's size, so a document of exact 18pt lines with mixed sizes came out uneven. Layout: `DocumentEditor.SpacedLineHeight`, one rule for the layout and the page estimate. Exactly is that height even below the text's own (as in Word); at least is never less than the text's; on the text screen, whole rows. DOCX `w:spacing/@w:lineRule` exact and atLeast, and RTF `\sl` (positive at least, negative exactly) with `\slmult0`, both ways; three older tests that pinned the old conversion now pin the rules.
- **Borders on any side, in a style** (`BoxEdges` is now flags, any of top, left, bottom and right, its old names reading as they did; `ParagraphBox.Style` is single, double, dotted or dashed; `Has(side)`). Drawn side by side, a double as two rules a width apart, dotted and dashed as broken pens; the text screen draws single rules. DOCX `w:pBdr` each side with its `w:val` and RTF `\brdrs \brdrdb \brdrdot \brdrdash` per side, both ways; LaTeX tcolorbox's `toprule`/`leftrule`/`bottomrule`/`rightrule`. The adventure styles are unchanged.
- **Format ▸ Paragraph ▸ Paragraph…** (`ParagraphWindow`, and a text-screen form): alignment; left and right indents and a first-line or hanging one; space before and after, and line spacing (Single, 1.5 lines, Double, At least, Exactly, Multiple) with its amount; widow/orphan control, keep with next, keep lines together and page break before; Tabs…; a preview between two grey paragraphs. Indents are inches and spacing points unless the user writes a unit (`Measurement.ParsePoints`). OK changes only what was changed, on every paragraph the selection touches (`Model/ParagraphLook.cs`).
- **Format ▸ Paragraph ▸ Borders and Shading…** (`BordersWindow`, and a text-screen form): None, Box or Custom with the four sides; style, width (¼ to 6 pt) and colour; shading; a preview of two paragraphs sharing a box. None takes the box away.
- **Found on the way: #Writer's DOCX had no document defaults**, so Word applied its own (1.08 lines, 8pt after), and every paragraph that said nothing of its spacing opened in Word looser than #Writer laid it. The styles part now states `w:docDefaults` (single, no space before or after). The Word check shows plain paragraphs as Single 12pt, where they were Multiple 13.9pt.

*Verified:* 16 unit tests (`ParagraphDialogTests`: old edge names; sides and style in .swdoc; line rules in .swdoc and restamped; the dialog's merge; the six line choices; spacing units; RTF and DOCX reading rules and sides), 1,287 in all. 9 layout checks (`Checks.Spacing.cs`: exactly, below the text's own, at least above and below, a multiple; a top alone, a right and bottom, double, dotted and dashed by ink), plus `shots/spacing-borders.png`; the baseline unchanged. 4 export checks (`Spacing.cs`: DOCX valid, DOCX and RTF read back, PDF). 9 input checks through the menu (both dialogs: indents, a hanging indent, exact spacing on two paragraphs leaving each one's own spacing after, one undo; sides making Custom, double above and below, None removing it). **Word** read the DOCX and RTF with every rule, side, style, width and shading as written.

**Phase 42: styles of your own ✅ 2026-11-11** (version 0.36.0; the roadmap's item 4).

- **Built in: Heading 4 to Heading 9**, Word's sizes, the odd ones italic, keep with next, body text after. The outline goes nine deep (`DocumentOutline.DeepestLevel`), so the navigation pane promotes and demotes through all nine, when the document has the style.
- **The model** (`StyleSheet`): `Redefine` (a style changed and perhaps renamed; its paragraphs re-stamped by delta, lettering *and* paragraph formatting; styles that led to it follow the new name), `Delete` (its paragraphs become Normal by the same delta; built-ins cannot), `FromFormatting` (a style from a paragraph's look, without what belongs to one place: link, tracked change, comment, list, table, break, section), `NameProblem`, `IsBuiltIn`, `Without`, `Describe` (the style in words).
- **Found on the way:** `TextDocument.UpdateStyle` re-stamped a style's lettering by delta but overwrote its paragraphs' formatting, so a paragraph indented by hand lost its indent when its style changed. It is by delta now too (`RestampParagraph`).
- **Format ▸ Style ▸ Styles…** (`StylesWindow`, an `IStyleHost` the window is, and a text-screen form): the styles, each described with its use count, and Apply, New, Modify, Delete (own styles only) and Update to Match. **New Style from Selection** and **Update Style to Match Selection** are on the menu too. `StyleWindow` edits one: name (a built-in keeps its own), next paragraph, outline level 0 to 9, and Font, Paragraph and Borders through Phases 39 to 41's dialogs, with a preview. Every change is one undo step, the sheet and the paragraphs together (`RestyleDocument` with a `DocumentState`). A new style is applied to the paragraphs it was made from, in the same step.
- **Headings by outline level, not by name:** Markdown (`#` to `######`, and its table of contents), HTML (`h1` to `h6`) and the outline treat any style with an outline level as a heading. Markdown leaves out a heading's own italic, as it did its bold. LaTeX writes the built-in Heading 1 to 9 as `\section*` … `\subparagraph*`, and any other style, an adventure's Area or one of the user's own, as a paragraph marked `\swstyle{Name}` that reads back by name (as before). LaTeX reads `\paragraph` and `\subparagraph` as Heading 4 and 5, and Markdown `####` to `######` as Heading 4 to 6.
- **Files:** DOCX now carries more of a style: colour, underline, capitals, strikethrough, position, first-line or hanging indent, line spacing and tab stops. The DOCX reader keeps a paragraph's own Word style as a #Writer style (its lettering and paragraph as Word resolves them, its outline level, its next style), where it used to fall back to Normal with the look as direct formatting. Word's table of contents styles stay Normal. The RTF reader keeps a style of the file's own by name, made from the first paragraph that uses it.
- **Not done:** "based on" (a style built on another, following it); a style's own outline level and small caps through RTF (Word shows both, but #Writer's RTF reader reads them only from the paragraph); character styles.

*Verified:* 9 unit tests (`StylesOfYourOwnTests`: Heading 4 to 9; names; redefining by delta both ways; renaming with its paragraphs and the styles leading to it; deleting; a style from formatting; a heading style of one's own in the outline, Markdown, HTML and LaTeX; deeper headings from Markdown and LaTeX; UpdateStyle keeping an indent). Five older tests changed with the rules: the outline now nine deep, and a Word style or an RTF style of the file's own kept by its name. 1,296 in all. 4 export checks (`OwnStyles.cs`: DOCX valid; DOCX back by name, level and lettering, and the next style; RTF back by name and lettering). 14 input checks through the menu (New Style from Selection with a name refused and one taken; the style box listing and applying it; the Styles dialog with Heading 9; Delete only for one's own; Modify renaming and giving an outline level; one undo; Delete leaving Normal; Update to Match). The layout baseline unchanged. **Word** read the DOCX and RTF with every style by its name, the outline levels, the lettering and the next style.

**Phase 43: formatting marks and hidden text ✅ 2026-11-11** (version 0.37.0; the roadmap's item 5, and the hidden text left from Phase 39).

- **View ▸ Formatting Marks** (Ctrl+Shift+8, Word's Ctrl+*; ¶ on the toolbar; remembered; every open document): `DocumentEditor.ShowMarks` and `DrawMarks` draw ¶ after each paragraph's last character, · in each space, → across each tab (a visible one even when the tab is narrow), ↵ at each line break and ° in each non-breaking space, at half strength over the text. Nothing moves. The marks are never printed or exported, because printing and the PDF lay the document out in editors of their own, which have them off. The text screen draws them too. The line cache's stamp includes them.
- **Hidden text** (`CharacterFormat.Hidden`; Ctrl+Shift+H as in Word, Format ▸ Text ▸ Hidden, Hidden in the Font dialog): with the marks off it takes no room, through the zero-width run the Final and Original markup views use (`LeftOut` now covers both); with them on it shows, underlined with dots. Never in a print or a PDF. DOCX `w:vanish` and RTF `\v` both ways. **Both readers used to drop Word's hidden text; they keep it now, as hidden**, and two tests that pinned the dropping were changed. Markdown, HTML (and so the clipboard's HTML) and LaTeX leave it out. Restamping, the Font dialog's merge and the format painter carry it.
- **Found on the way: a save with nothing changed still recorded a version** (Phase 38) whenever it came a second or more after the last, because the snapshot held the document's last-saved time, which every save stamps. The snapshot now leaves that time and the last author out; a version has its own. The input harness caught it once its run took longer.

*Verified:* 4 unit tests (`HiddenTextTests` ×3 and `DocumentHistoryTests.A_save_that_only_stamps_its_time_is_not_a_new_version`), 1,300 in all. 7 layout checks (`Checks.Marks.cs`: no room for hidden text with the marks off, its room with them on, the marks' ink, an empty paragraph's ¶, off again, no room in print, the text screen), plus `shots/formatting-marks.png`; the baseline unchanged. 4 export checks (`HiddenText.cs`: DOCX valid, DOCX and RTF back hidden where they were, Markdown leaving it out). 6 input checks (unticked at first; Ctrl+Shift+H hiding with the status bar saying how to see it; no room; Ctrl+Shift+8 ticking the menu and the toolbar's ¶ and showing it; a new document taking the setting; the toolbar's ¶ turning them off). **Word** read #Writer's DOCX and RTF with exactly the hidden text hidden.

**Phase 44: captions and a table of figures ✅ 2026-11-14** (version 0.38.0; the first of the roadmap's longer list).

- **Insert ▸ Caption** (`CaptionWindow`, `MainWindow.Captions.cs`): a label (Figure, Table, Equation, or a new one of the user's, offered first next time), above or below the caret's paragraph, numbered 1, a, A, i or I, and its words, with the number it will have shown beside them. In a table the caption goes outside it, above by default, as Word puts a table's. The caption is a paragraph in the new built-in **Caption** style (italic, 85% of the body's size; added to an older document's sheet in the same undo step), holding the label, the number and ": " and the words. One undo takes it out. A text-screen rendition, as every dialog has.
- **The number counts itself** (`SequenceContent` on a run, `Run.ForSequence`, one U+FFFC like a cross-reference; `Model/Captions.cs`): `Captions.Numbers` counts each label from 1 through the body in order, cells and all, so adding, deleting or moving a caption renumbers the rest. The editor draws it through `CrossRefTextRun` in the caption's lettering, and the line cache's stamp includes `Captions.Signature`.
- **Insert ▸ Table of Figures** ▸ Figures / Tables / Equations / Other Label: a `TocContent` with `Caption` set, listing that label's captions as one level, with dot leaders, page numbers and Ctrl+click links, live, as a table of contents is. Not in a table.
- **Formats:** DOCX and RTF write Word's own fields (`SEQ Figure \* ARABIC`, `TOC \h \z \c "Figure"`), the captions bookmarked for the list's links, and both readers take simple and complex SEQ fields and a `\c` TOC back. A label of several words is one word to Word. .swdoc keeps them. PDF, plain text, Markdown, HTML and LaTeX write the numbers as shown; Markdown and LaTeX write a table of figures as its list of captions (LaTeX's `\listoffigures` lists only floats).
- **Found on the way:** the dialog's number counted to the end of the caret's paragraph even for a caption placed above it, so on a paragraph holding a caption it was one too high. The count now knows the position.

*Verified:* 12 unit tests, 1,312 in all (`CaptionsTests`: counting per label and style; renumbering; SEQ fields both ways; a label of several words; labels in use; .swdoc; plain text, Markdown, HTML and LaTeX; a table of figures in Markdown and LaTeX; RTF and DOCX reading, simple and complex fields). 8 layout checks (`Checks.Captions.cs`: each label counting itself, the number's room, the list of three figures and their pages, deleting renumbering with the list following, undo, print), the baseline unchanged. 5 export checks (`CaptionsExport.cs`: DOCX valid, Word's four SEQ fields, DOCX and RTF read back, PDF). 7 input checks through the menu (the dialog's number; below and above; renumbering; one undo; the number above a caption; Table of Figures ▸ Figures). **Word** read #Writer's DOCX and RTF with Figure 1, Table I, Figure 2 and Figure 3, the paragraphs in Word's Caption style, and its own update of every field gave the same numbers and the same three-entry table of figures.

**Phase 45: an index ✅ 2026-11-14** (version 0.39.0; the user chose it next from the longer list).

The user's choices: the core (Mark Index Entry, Alt+Shift+X, main entry and subentry; marks hidden until formatting marks show them; Insert ▸ Index, live and sorted, with page numbers; Word's XE and INDEX fields in DOCX and RTF both ways) **with Mark All and cross-references ("See Fruit")**; not bold/italic page numbers, page ranges or a concordance file. **Word's default look:** two columns, subentries indented, page numbers after a comma, no letter headings; the Index dialog offers columns, letter headings and right-aligned numbers with dot leaders.

What Word does, read from an index it built itself (2026-11-14): `XE "Apples:Green"` and `XE "Pears" \t "See Fruit"` are complex fields with no result, right after the marked word; `INDEX \c "2"` has its result in paragraphs styled Index 1 and Index 2, as "Apples, 1", "Pears. See Fruit"; a page appears once however often it is marked; the sort ignores case, digits first; with `\h "A"` each group has its letter as a heading ("3" for "3D printing"); `\e` with a tab right-aligns the numbers. Its two columns are two continuous section breaks inside the field's result: one on the paragraph where the field begins, closing the section before, and one before the field ends, two columns. RTF writes a mark as `{\xe {Apples\:Green}{\txe See Fruit}}`.

- **Marks** (`IndexMarkContent` on a one-character run, `Run.ForIndexMark`, always hidden text; `Model/Indexing.cs`): Word's entry string, its levels apart by colons, a colon in the words `\:`, and an optional cross-reference. `LeftOut` leaves a mark out of the layout unless formatting marks are on; then it shows as Word's field, `{XE "Apples:Green"}`, underlined with dots.
- **Insert ▸ Mark Index Entry** (Alt+Shift+X; `MarkIndexWindow`, `MainWindow.Index.cs`): the main entry from the selection, a subentry, the current page or a cross-reference ("See " to begin with, as Word's). Mark puts the mark after the selection; **Mark All** marks the first whole-word, case-matched use of the selected words in each paragraph that has no such mark yet, all of them in one undo step (`RestyleDocument`). Marking turns formatting marks on, as Word does, and says so. A text-screen rendition.
- **The index** (`IndexContent` on a run, in its own paragraph; `DocumentEditor.Index.cs`): `Indexing.Build` makes its lines afresh at every layout, Word's order (case ignored, digits first, then exact), each entry once with its subentries under it. Its rows go below its thin line in its columns: while what is left will not fit the slot balanced, each column is filled down and the next slot taken; the last part is balanced (`BalancedIndexHeight`). Entries wrap with a hanging indent; right-aligned numbers take one line, trimmed, with dot leaders. The page numbers are the marks' from the last layout (`_indexPages`, found by halves in `_lines`); when this layout moves one, it runs again, as cross-references do. Ctrl+click goes to the first mark; a click selects. With nothing marked, a note says how. Draft view: no numbers. The text screen sets it in cells.
- **Insert ▸ Index** (`IndexWindow`): columns 1 to 4 (2 to begin with), letter headings, right-aligned numbers; with the caret on an index it changes that one. Not in a table. A text-screen rendition.
- **DOCX:** marks are complex XE fields with no result; the index an INDEX field whose result is an entry a paragraph in Word's Index 1–3 and Index Heading styles (written into styles.xml), with the editor's pages (`ExportHelper.ExportToDocx(..., indexPages)`). In columns, as Word: the paragraph the field begins in closes the section so far, a continuous N-column `sectPr` closes the index, and the rest of the section goes on continuous, with no headers of its own and no restart (`ContinuedSection`, `ColumnsSection`). The reader takes complex and simple XE, an INDEX field as one index paragraph, and folds Word's two column breaks back into one section with the properties of the one that opened the field (`AddBreak`, `_indexHead`); Word's Index styles are not kept as the file's own.
- **RTF:** marks as Word's `\xe`/`\txe` groups (an `XE` field is read too); the index an INDEX field, in columns between `\sect`s as Word writes it, and its section words again after the field. The reader ignores section words after an index set in columns until the next paragraph ends (`_indexSectionHold`), as they are the columns'.
- **Elsewhere:** .swdoc keeps both. PDF and print are the editor's own layout. LaTeX: each mark a `\label`, each entry its marks' `\pageref`s through `\swidxpage` (refcount; a page listed once), in `multicols`; LaTeX cannot run makeindex under Tectonic. Markdown: a nested list, no pages. Plain text and HTML leave marks out; the clipboard has the index as its lines.
- **Found on the way:** the input harness's caret check and a test's page arithmetic were wrong, not the code; `DocumentEditor.InsertContents` now shares `InsertAlone` with the index.

*Verified:* 14 unit tests (`IndexTests`: Word's order and grouping; display with pages, cross-references, right-aligned and none; letter headings; levels and escaped colons; XE both ways ×4; INDEX both ways; a mark hidden and one character, .swdoc; marks never in plain text, Markdown or HTML; Markdown and LaTeX indexes; Word's RTF and DOCX read as one section, the page restart kept), 1,326 in all. 21 layout checks (`Checks.Index.cs`: Word's six entries in order with their pages; levels; two balanced columns; a mark taking no room, and 97 DIPs with formatting marks; text pushed a page on and the index following, and undo; letter headings and right-aligned numbers; draft view without numbers; 160 entries over pages, each page down one column then the other, full pages even and the last balanced; the note of none; the text screen; print), the baseline unchanged. 16 export checks (`IndexExport.cs`, two looks: DOCX valid; seven XE fields and the INDEX; the entries as the editor shows them, pages from a restart at 5; Word's three sections in two columns, or none; DOCX and RTF read back as one section; RTF's `\xe`; PDF). 13 input checks (Alt+Shift+X with the selection as the main entry; Mark after the word; formatting marks on and said; one undo; Mark All in three paragraphs and one undo; no Mark All with nothing selected; a cross-reference; Insert ▸ Index with Word's look; the index and the status bar; on an index, changing it). **Word** opened #Writer's DOCX and RTF, both looks: each mark on the page we gave it, three sections with the index's in two columns, the header and page numbering kept, the entries in Word's Index styles; and its own update of the INDEX field gave exactly the text #Writer wrote, every entry, page and heading.

**Phase 46: multilevel lists ✅ 2026-11-15** (version 0.40.0; the user chose it 2026-11-14).

The user's choices: the core (list definitions: each level's number style 1, a, A, i, I, a bullet or none, its pattern such as `%1.%2.`, indent and start; a gallery of Word's built-in schemes; Format ▸ Multilevel List with Define New; Word's numbering kept in DOCX and RTF both ways) **with all four extras**: Restart Numbering, Continue Numbering and Set Numbering Value; numbered headings (list levels linked to Heading 1–9, the numbers shown in the contents, the navigation pane and cross-references); named list styles; any symbol or font for a bullet. **Defaults keep today's look:** bullets • ◦ ▪ and numbers 1. a. i., so every existing document looks as it does now.

The plan, a commit each: 46.1 definitions in the model, the count, the editor and .swdoc; 46.2 the gallery, Define New, restart/continue/set value and bullet symbols; 46.3 numbered headings; 46.4 named list styles; 46.5 DOCX, RTF and the other formats, and the Word check.

**46.1 ✅ definitions in the model** (`Model/ListDefinitions.cs`). `ListDefinition` (an id, a name for a list style, nine `ListLevelFormat`s: number style, pattern with `%1`–`%9`, bullet font, start, number position and alignment, text position, legal numbering, a linked style for 46.3), kept in the `StyleSheet` (`Lists`, `List(id)`, `WithList`), so undo, versions and .swdoc carry them; the built-in ones (`ListLibrary`: #Writer's own 1. a. i. and • ◦ ▪, Word's 1. a. i., 1. 1.1. 1.1.1., Article I. / Section 1.01, • o ▪ and ➢ ▪ •) are never stored. A paragraph names its definition (`ParagraphFormat.ListId`), may restart (`ListStartAt`), and carries its level's text position (`ListTextAt`, stamped by `ListNumbering.Stamp`) so its indent is known without the definition. `ListNumbering.Compute` counts items of a definition as Word does (per definition, on across other paragraphs, deeper levels starting again, the pattern filled in, legal numbers in decimal) and plain items exactly as before; markers carry their font and place (`ListMarker`). The editor draws a definition's marker at its level's number position (left, centre or right), on cell edges on the text screen; Tab restamps from the definition; Enter leaves a restart on its item; Bullets/Numbering make plain items again. `DocumentEditor.ApplyListDefinition` is one undo step; `ListMarkersLaid()` says where markers went. *Verified:* 9 unit tests (`ListDefinitionTests`), 1,335 in all; 10 layout checks (`Checks.ListDefinitions.cs`), the baseline unchanged (plain lists exactly as they were); all other suites pass. Formats still write plain numbering until 46.5.

**46.2 ✅ the gallery, Define New, restart, continue and set value.** Format ▸ _Numbering is a submenu now (the Format menu had no access key left for more): _Numbered List (the old item), _Multilevel List…, _Restart Numbering, _Continue Numbering, Set Numbering _Value…. **A list is a definition of its own:** applying a scheme apart from a list makes a copy with a fresh id (`word-1.1.1~2`), so two lists of one scheme count apart, as Word's numbering instances do; applied right after a list of the same scheme it joins it; with the caret on a list, the whole list takes the scheme. `ListGalleryWindow` shows #Writer's and Word's schemes (and the caret's own list, and named list styles from 46.4), each as its first three levels; `ListDefineWindow` edits all nine levels (number style, format with `%1`–`%9`, start, number position and alignment, text indent in inches, cm, mm or pt, legal numbering; for a bullet, Symbol… opens the Symbol dialog for any symbol in any font) with a live preview, and refuses a format without its own level's number. Restart and Set Value put `ListStartAt` on the item; Continue takes a restart away, or joins the list to the numbered list before it in that one's scheme (dropping the emptied definition). A plain list restarted or continued first becomes a list of #Writer's default scheme, looking the same. Text-screen renditions of both dialogs. **Found on the way: a number wider than its room overlapped the text;** now, as Word's tab after the number does, the first line goes on to the next half-inch stop and the number stays (`ParaInfo.ListLead`, added in every line loop). And Word's own 1. 1.1. 1.1.1. indents (each number a quarter inch in, hanging 18 to 72pt) replaced a guess. *Verified:* 16 layout checks in all for 46.2 (lists apart count apart, Continue, Restart, Continue taking a restart away, Set Value 7, one undo, a scheme for a whole list, joining, plain lists continued and restarted in place, not on an item, the wide number pushed), the baseline unchanged; 13 input checks through the menus and dialogs (the gallery's seven schemes, OK, Tab, the whole-list hint, Define New on the list's scheme, a format without its number refused, the list taking Part A:, Restart, Continue, Set Value 5, one undo, a command off a list); the menu access-key check caught the first menu layout.

**46.3 ✅ numbered headings.** Word's design: a heading scheme's levels are linked to Heading 1–9 (`ListLevelFormat.LinkedStyle`), and applying one puts each level's list on its style's paragraph format (`ParagraphFormat.ListFromStyle`), so every paragraph in the style is an item, from its style, and a new heading numbers itself. One heading list a document: a new heading scheme takes the old one's place. The gallery has Word's three (1 / 1.1 / 1.1.1, Chapter 1, I. / A. / 1.) and **None**, which takes the caret's list away, from its styles too. **Applying a style now keeps a list of the paragraph's own whole** (`StyleSheet.ApplyTo`: before, it kept only the kind and level, so a style applied to an item of a definition made it a plain item, a slip from 46.1), and takes away a list that came from the old style. Enter at a numbered heading's end gives its next style unnumbered; Enter on an empty one does not leave the list; Tab at its start demotes it to the style linked to the next level, and promote/demote carry the new style's list. **Numbers shown:** `OutlineEntry.Number`/`Shown`, in the contents (editor, DOCX and RTF entries), the navigation pane and the PDF's bookmarks; a cross-reference can be to a heading's number (`CrossRefKind.Number`, "Heading number" in the dialog, Word's `REF \r`; \n and \w read as it too; 0 for a heading with none, as Word shows). *Verified:* 6 unit tests (`NumberedHeadingTests`) and 3 changed cases in `CrossRefTests` (a `REF \r` was pinned as not a reference; it is a number reference now), 1,344 in all; 10 layout checks (numbered, styles carrying the list, the contents' numbers, a new heading numbering itself, Enter after a heading, Tab demoting, a number cross-reference, another scheme in its place, None, undo), the baseline unchanged.

**46.4 ✅ named list styles.** As Word's: Define New has "Save as a list style named"; the style is kept in the document (`liststyle:Name`), offered first in the gallery, and each use of it is a list of its own (`liststyle:Name~1`), counting from 1 unless it follows straight on from a list of it; saving a definition under the style's name changes every list of it at once. Delete List Style in the gallery takes it out; its lists keep their numbering. With the caret on a list, any scheme (named or not) is the whole list's. **Found on the way:** a paragraph applied a just-changed list style next to a list of it did not join that list, because the join compared against the sheet before the change. *Verified:* 1 unit test (1,345 in all); 6 layout checks (two uses, two lists; kept once by name; the style changed and both lists with it, the paragraph joining; one undo; deleted, numbering kept; undo); all suites pass.

**46.5a ✅ DOCX both ways** (`ExportHelper.Lists.cs`). Each list is an abstract numbering of its nine levels (number format, `lvlText` = the pattern, start, `lvlJc`, `ind` left = text position and hanging = the room before it, `isLgl`, the bullet's font, `pStyle` for a linked heading) and a numbering instance; a restart or set value a new instance with `startOverride`, which Word counts on from; a numbered heading's list is the `numPr` on its style (paragraphs counting on write none, and a paragraph in a numbered style that is not an item writes `numId 0`); a list style is Word's numbering style (`w:style type="numbering"`) with `styleLink`, its lists `numStyleLink` to it. #Writer's plain lists are written as one list a run of items (a run ending at other text or a new cell), so Word restarts them where #Writer does; before, every plain list shared one instance and Word would have run them on. The old two-definition writer is gone. The reader makes each abstract numbering a definition (following `numStyleLink` to the list style's levels and keeping the style by its name), instances of one counting on as Word's do, `startOverride` a restart on its first item, a style's `numPr` a numbered heading (`ListFromStyle`, the model's style carrying the list), and Word's Symbol and Wingdings bullets • and ▪. **Two tests changed**: an item's indent is now its level's text position rather than indent beyond #Writer's 24pt (the same on the page), and a list over two table cells from Word reads 1. 2. 3., as **Word itself numbered it** when asked (it read 1. 2. 1. while Word's lists came in as #Writer's plain ones). *Verified:* 6 export checks (`ListsExport.cs`: the sample of every kind numbering as meant; DOCX valid; the numbering style linked from its two lists; Heading 2's style carrying the list; read back with every marker the same; the list style and the headings' list back on their styles). **Word** opened it and numbered every paragraph exactly as #Writer does (1 / 1. 2. 3. / 1. after text / 1. 1.1. 1.1.1. / a restart and a set value of 5 / Article I. Section 1.01 / Clause 1. 2. then 1. / the Wingdings arrow and •), with the same indents, Clauses as a list style and Heading 1 linked to the list.
**46.5b ✅ RTF both ways, and the other formats.** RTF writes Word's list tables (`\listtable`: each `\list` its nine `\listlevel`s, `\levelnfc`, `\leveljc`, `\levelstartat`, `\levellegal`, `\leveltext` with the levels' numbers as placeholder bytes and their places in `\levelnumbers`, the bullet's `\f`, `\fi`/`\li`, and `\listname`; `\listoverridetable`, a restart an `\ls` whose `\lfolevel` overrides the start, the levels above given empty `\lfolevel`s as Word reads them by place), `\ls`/`\ilvl` on each item and on a numbered heading's style, and `\listtext` for readers that know no list tables; the legacy `\pntext`/`\pn` writer is gone. The reader reads all of it (its own list class is `RtfList` now, the model's `ListDefinition` being another), a style's `\ls` making numbered headings, `\listname` a list style. **Markdown, HTML and LaTeX:** a numbered heading is a heading with its number in front (before, being a list item, it would have been written as one); LaTeX gives a definition's item its exact marker (`\item[1.1.]`), Markdown and HTML keep a plain number as the list's (`5.`, `value="5"`) and write any other marker as words. *Verified:* 1 unit test (1,346 in all); 6 more export checks (RTF's list tables and override, read back with every marker the same and the list style and headings' list on their styles; Markdown's numbered headings and legal numbers; LaTeX's markers and heading numbers; Tectonic was not on this machine, so the LaTeX was not compiled). **Word** opened the RTF and numbered every paragraph exactly as #Writer does, with the same indents and Heading 1 linked to its list; it sees the list style there as a list (Word's RTF list styles take `\liststylename` and style-sheet entries #Writer does not write; #Writer reads its own back as a list style). Manual: a Multilevel lists section, with numbered headings, and three shots.

**Phases 47 onward: the rest of the longer list** (the user, 2026-11-15: "do them all"). In this order, a phase each, each finished as the others (tests, harness checks, the Word check, docs, version, installer): 47 odd and even headers; 48 drop caps; 49 sorting; 50 Paste Special; 51 split window; 52 date fields; 53 watermarks and page borders; 54 line numbers; 55 hyphenation; 56 OpenDocument (.odt); 57 real HTML export; 58 citations; 59 thesaurus; 60 envelopes and labels. Where there is a choice, Word's behaviour. **The user's choices:** downloads approved for hyphenation patterns (TeX's, open licences), thesaurus data (WordNet or Moby) and Tectonic (for the harness only); citations in **Word's full set** of styles (APA, MLA, Chicago, IEEE, Harvard, ISO 690, Turabian, GB7714).
**Phase 47: odd and even headers ✅ 2026-11-15** (version 0.41.0). As Word's: **Different first page** and **Different odd and even pages** in the Header and Footer dialog (replacing "Show on first page", whose unticked state is a different first page left empty), a **Pages** box choosing which kind's header and footer the slots edit (each kind's text kept as you switch). `SectionFormat.OddEven` (the document's, set on every section in one undo step by `SetSectionFormat(index, format, oddEven)`), `EvenHeader`/`EvenFooter`, `DifferentFirst`, `FirstHeader`/`FirstFooter`; `SectionRegion` resolves them through Same as previous section and picks a page's by `HeaderOn`/`FooterOn` (its first page's when the first differs; an even page's, by the number as printed, restarts included; else the header; an even page with no even header bare, as Word's). Old files' "not on the first page" reads as before. DOCX: `first` and `even` header and footer references, `titlePg`, `evenAndOddHeaders` in the settings, both ways (a first page with something of its own reads as a different first page, a bare one as the old switch). RTF: `\facingp`, `\headerr`/`\headerl`/`\headerf` and the footers, `\titlepg`, both ways. LaTeX: each fancyhdr slot `\ifodd\value{page}` odd else even (no `twoside`, which would change the margins), and the first page's own style. .swdoc keeps all of it (the last section's are their own fields there). Text screen: the switches, and the first and even slots as more rows. `DocumentEditor.FurnitureLaid()` says what each page's header and footer show. *Verified:* 6 unit tests (1,352 in all); 8 export checks (`OddEvenExport.cs`: laid out page by page, the title page its own and the rest odd and even, footers likewise; DOCX valid with its three references, titlePg and the setting; DOCX and RTF read back the same; RTF's controls; LaTeX's parity); 6 input checks through the dialog (the switches, the Pages box's three kinds, each kind's text kept aside, OK, one undo), and the text-screen dialog's check count changed for the two switches; the layout baseline unchanged. **Word** opened the DOCX and RTF with odd and even and different first page on and each kind's header and footer as written.
**Phase 48: drop caps ✅ 2026-11-15** (version 0.42.0). **Insert ▸ Drop Capita_l** (none of "Drop Cap"'s letters was free as an access key in the Insert menu) and `DropCapWindow`, as Word's Drop Cap: None, Dropped or In margin, font, lines to drop (1 to 10), distance from text. `ParagraphFormat.DropCap` (`DropCapKind`, lines, distance, font); the text stays as it is. In the editor (`DocumentEditor.DropCaps.cs`) the first letter is a run of its own, hidden from the line (a paragraph merges runs of one format, so it is given hidden text's, a lesson learned here), and drawn large after the line's clip: sized from the first line's capitals to the last dropped line's baseline by each font's capital height (a capital H's glyph; Avalonia 11.1's metrics have no cap height), its baseline on that line's; Dropped, the dropped lines start further in by its width and distance (`DropLead`, by a line count in each of the four line loops), In margin it stands left of them. Enter leaves it on its own paragraph. **Word's own form, read from a drop cap Word made:** the letter alone in a frame paragraph before its paragraph (`w:framePr w:dropCap="drop|margin" w:lines w:hSpace`, an exact line height, the letter lowered; RTF `\dropcapt1|2\dropcapli\dxfrtext`), the paragraph after it without the letter; written so and read back as one paragraph. LaTeX `lettrine` (`lhang=1` in the margin), HTML a floated letter, Markdown the text. `LinesLaid()` and `DropCapsLaid()` say where lines and letters went. *Verified:* 4 unit tests (1,356 in all; Word's DOCX and RTF frames read); 11 layout checks (the letter large, three lines beside it and the fourth back, the letter on the margin, no room in the line, in the margin, two lines, Enter, taken off, undo, print), the baseline unchanged; 6 export checks (DOCX valid, Word's frames, read back; RTF's frames, read back; PDF); 5 input checks through the menu and dialog. **Word** opened the DOCX and RTF with each drop cap as written: dropped, 3 lines, 4pt from the text, Georgia; in the margin, 2 lines, Times New Roman; none between.

**Phase 49: sorting ✅ 2026-11-15** (version 0.43.0). **Table ▸ _Sort** and `SortWindow`, as Word's Sort: up to three keys (a column; for paragraphs the whole paragraph or a field split at tabs, commas or a character of your own), each Text, Number or Date, ascending or descending; My list has a header row (ticked for a table with header rows, the columns then named by their headings); Case sensitive. `Model/Sorting.cs` (`SortKey`, `SortOptions`, a stable `Order`, `FieldsOf`, `SortParagraphs`), `TableOperations.SortRows` (refused for a table with cells merged down rows), `DocumentEditor.Sort.cs` (a table through `ReshapeTable`, paragraphs through one replace: one undo). **Word's order, probed with Range.Sort:** text ignores capitals and keeps ties in order (`Apple | apple | apricot | banana | Banana | cherry`; descending reversed, ties still in order); digits by character before letters (`10 | 9 | a10 | a9 | B1 | b2`); numbers by the first number, those with none first ascending and last descending (`no number | also none | -3 debts | 2.5 figs | 9 plums | 10 pears | 1,200 seeds`); dates by the first date, non-dates first (`not a date | 25 December 2022 | 1/2/2023 | 2024-01-15 | 3 March 2024`). *Verified:* 7 unit tests (1,363 in all), every order the one Word gave; 6 input checks through the menu and dialog (paragraphs, undo, a table by a numeric column descending under its header). The Word check is the probe itself: sorting is in the text, and the files are unchanged in form.

**Phase 50: Paste Special ✅ 2026-11-15** (version 0.44.0). **Edit ▸ Paste _Special...** on **Ctrl+Alt+V**, Word's key: Paste Text Only (which had it since Phase 31) keeps its menu item without a key. `PasteSpecialWindow`, as Word's: the source (#Writer, or another program), the forms the clipboard holds in Word's order and under Word's names, the chosen one's Result in Word's words: **#Writer Formatted Text** (our own copy; Word lists its own as a Word Document Object), **Formatted Text (RTF)**, **Unformatted Text**, **Picture (PNG)** or **Device Independent Bitmap**. Word's Paste link and Display as icon are left out (#Writer embeds no other program's objects); HTML is not offered (#Writer has no HTML reader; it is still put on the clipboard on copy). `DocumentEditor.PasteSpecial.cs`: `PasteChoicesAsync`, `PasteAsAsync(PasteKind)`; plain Paste now walks the same list, so **a picture pastes with Ctrl+V** when that is all the clipboard holds (a screenshot), as Word's does. Pictures: PNG as given (registered as `PNG` or `image/png`), else Windows' CF_DIBV5/CF_DIB (Avalonia 11.1 names them `Unknown_Format_17`/`_8`) made a .bmp by putting a file header in front, decoded and kept as PNG. *Verified:* 13 input checks (the menu and key; the forms for #Writer's own copy, another program's RTF, a PNG, a Windows bitmap; each pasted as chosen; status; undo; nothing to paste); the Phase 31 checks moved off Ctrl+Alt+V; all suites pass. No Word check: nothing written to files changes, and a check through the real clipboard would overwrite the user's clipboard. **Not checked on the real Windows clipboard** (headless only): the format names are Avalonia 11.1's as read from its code.

**Phase 51: split window ✅ 2026-11-15** (version 0.45.0). **View ▸ Sp_lit Window** on **Ctrl+Alt+S**, as Word's View ▸ Split: two panes, one above the other, half and half to start, a bar between to drag (a `GridSplitter`). Each pane is a `DocumentEditor` of its own (own caret, scroll, view and zoom: draft above and page layout below, as Word allows) sharing the `TextDocument` and its `UndoStack` (`DocumentEditor.Split.cs`: `ViewSameDocumentAs`, `StopViewingTwin`); an edit in either is in both, and undo takes back the last edit whichever pane made it. The pane not worked in follows: `TextDocument.Changed` keeps its caret on the same words (`TextChange.Track`), the shared stack's `Changed` and the other's `PageSetupChanged` lay it out again, and a document put in the tab is taken up. `DocumentTab` now shows a `Frame` (a grid of one pane or two) and its `Editor`/`Scroller` are the **active pane**, the one last given the keyboard, so every menu, toolbar button, dialog and the ruler and status bar act on it (`ActivePaneChanged`); `FirstEditor`/`SecondEditor`/`Editors`. The window wires each pane's editor (`WireEditor`), settings for the document (marks, markup view, author, AutoCorrect, spelling) go to both, the theme is copied across (`CopyLookFrom` keeps the pane's view and zoom), Emacs and WordStar keys work in the second pane too. Removing the split keeps the pane worked in, its caret, view and place, as Word does. Text Mode (one 80×25 screen) takes the split away and refuses it. Not saved in the file, as in Word. *Verified:* 17 input checks (the menu and key; one document and one undo; the lower pane's caret; working in the lower pane; typing there shown above with the upper caret moved; undo across panes; a view each and the menu following; a long paragraph laid out in the other pane; marks in both; a new document in both; removing it keeps the lower pane's caret and view; typing on; text mode); all suites pass. No Word check: nothing in any file changes.

**Phase 52: date fields ✅ 2026-11-15** (version 0.46.0). **Insert ▸ Date and T_ime** and `DateTimeWindow`, as Word's Date and Time: Word's 17 formats for English (United States), each shown as the date looks in it, and **Update automatically** for a field rather than the text (off to begin with; the last choices kept, as Word keeps them). Beside Word's dialog, **Date:** Today, When the document was created or When it was last saved (Word's CREATEDATE and SAVEDATE, which Word puts in from its Field dialog). **Alt+Shift+D** and **Alt+Shift+T**: `DATE \@ "M/d/yyyy"` and `TIME \@ "h:mm am/pm"`. `Model/DateFields.cs`: `DateFieldContent(Kind, Picture)` (an object run, `Run.ForDateField`), Word's date-time picture engine (`Format`), `Shown` (the clock for DATE and TIME, the document's properties to the minute for the others), `FromField`. The editor works the date out as it lays the field out (`ParagraphTextSource` `dates`), and Update Fields (`UpdateDateFields`, run before Print and Print Preview, as Word updates its fields as it prints) lays them out anew. DOCX `w:fldSimple`, RTF `\field`, both ways (complex DOCX fields too; the result Word cached is let go, its lettering kept); written with `\* MERGEFORMAT`, since **Word updates a date field as it opens a file** and keeps the result's lettering only with that switch (found here: bold was lost without it). Plain text, Markdown, HTML, LaTeX and PDF: the date as it is when written. `.swdoc` keeps the field. **Word's rules, probed** (2:23:14 PM, Sunday 15 November 2026): its 17 formats as listed; `am/pm` and `AM/PM` both give `PM`; a lone `y` or `Y` is the two-digit year, `D` is `d`; `'text'` literal, other letters as they are; an unmatched quote is the result "Error! Picture string contains unmatched quotes."; no picture: DATE `11/15/2026`, TIME `2:23 PM`, CREATEDATE `11/15/2026 2:23:00 PM` (to the minute), SAVEDATE and PRINTDATE never saved `0/0/0000 0:00:00 AM`; Insert Date and Time writes `DATE \@ "dddd, MMMM d, yyyy"` with no other switch. Not done: PRINTDATE (#Writer keeps no print date), Word's other field types, a key for Update Field (F9 is Insert Table here). **Fixed on the way:** at the end of a line that ends in an object drawn in it (a date field, a cross-reference, a caption's number), the caret was drawn before the object: Avalonia 11.1 answers the object's start for the place after it, so `XOnLine` takes the line's width there. *Verified:* 31 unit tests (1,394 in all): 26 pictures as Word showed them, the defaults, field instructions, `.swdoc`, DOCX simple and complex, RTF, plain text, Markdown and HTML; 6 export checks (DOCX valid, Word's four fields each with its date and MERGEFORMAT, read back bold kept; RTF the same; PDF); 12 input checks (the dialog's list, as text, undo, as a field, updated a day later, the dialog remembering, the created date, Alt+Shift+D and Alt+Shift+T, the caret after a field). **Word** opened the DOCX and RTF with the four fields as written, updated them itself on opening (the time then), CREATEDATE `3 March 2024` and SAVEDATE `2025-06-07` from the files' properties, the bold date still bold.

**Phase 53: watermarks and page borders ✅ 2026-11-15** (version 0.47.0). **Insert ▸ Watermar_k** and `WatermarkWindow`, as Word's Printed Watermark: No watermark; Picture watermark (Select Picture, Scale Auto/50–500%, Washout); Text watermark (Word's ten words or your own, font, size Auto/36–144, colour, Semitransparent, Diagonal or Horizontal). **File ▸ Page _Borders** and `PageBordersWindow`, as Word's Page Border tab: None, Box or Custom (Top, Bottom, Left, Right), style (single, double, dotted, dashed), colour, Word's widths (¼–6 pt), Apply to (whole document, this section, its first page only, all but its first), margins and Measure from (edge of page, Word's 24 points; or text). `Model/PageBackground.cs` (`Watermark`, `PageBorder`, on `SectionFormat`; a watermark goes on every section, as Word's goes in every section's headers), `DocumentEditor.PageBackground.cs` (drawn in page layout, print and PDF; not in draft view, as Word's; adding one turns to page layout, as Word does). **Word's sizes, read from its Built-In Building Blocks' watermarks:** the words' box is 3 over the letters tall (spaces left out, an M or W counted twice: ASAP 3/4, DRAFT 3/5, SAMPLE 3/7, DO NOT COPY 3/9, CONFIDENTIAL 3/12), the letters stretched to fill it, line height and all; Auto straight across is the text area's width, corner to corner its width and height together 1.41 times that width (all twelve of Word's within half a point). A page border measured from the text goes round the header and footer (Word's default), at Word's half inch. **DOCX** as Word writes them: the watermark a VML `v:shape` (`PowerPlusWaterMarkObject` with Word's `_x0000_t136` text path; `WordPictureWatermark` with `v:imagedata` and Word's washout `gain`/`blacklevel`) in a paragraph of its own in each of the section's headers, behind the text, centred on the margins; `w:pgBorders` (widths in eighths of a point, spaces in points, `w:offsetFrom="page"`, `w:display`). **RTF** as Word's: a `\shp` in the headers (shape 136 with `gtextUNICODE`, `gtextFont`, BGR `fillColor`, `fillOpacity` 32768, rotation 315 × 65536; shape 75 with `pib`, washout `pictureContrast` 19661 and `pictureBrightness` 22938), `\pgbrdropt` (32 from the page's edge, 1 the first page only, 2 all but the first) and `\pgbrdrt`/`l`/`b`/`r` in twips. Both read back, Word's own as well (a header's watermark is not header text; Auto recognised by its size). LaTeX: `draftwatermark` (not compiled here: no TeX); page borders are not written to LaTeX, HTML or Markdown. `.swdoc` keeps both. **Fixed on the way:** an opacity pushed round a turned drawing left the turn on everything drawn after it on screen (Avalonia 11.1), so the watermark's see-through is in its brush. *Verified:* 17 unit tests (1,411 in all): Word's twelve gallery sizes, a sized and a picture watermark, the border's bounds both ways and its pages, Word's own DOCX watermark and border XML, Word's own RTF border, `.swdoc`; 14 export checks (two documents, words and a picture: DOCX valid, Word's shape in the header, `w:pgBorders`, read back; RTF `\pgbrdr` and `\shp`, read back; PDF); 16 input checks (both dialogs from their menus, Word's defaults, Box and Custom, drawn on the page and where, undo, taking a watermark off, a picture watermark, draft view). **Word** opened all four files (DOCX and RTF, words and picture): the borders exactly as written (from the text, first page only, distances, double 1.5 pt red; from the page's edge, dotted top and bottom), the watermarks Word's own kind (a text effect, CONFIDENTIAL in Calibri, silver, half transparent, turned 315°, centred, 527.9 × 132 against Word's 527.85 × 131.95; a picture washed out to Word's brightness 0.85 and contrast 0.15), and drew the page as #Writer does.

**Phase 54: line numbers ✅ 2026-11-15** (version 0.48.0). **Format ▸ Paragraph ▸ _Line Numbers...** and `LineNumbersWindow`, as Word's Line Numbers: Add line numbering, Start at, From text (Auto, a quarter inch), Count by, Restart each page, each section, or Continuous; Apply to the whole document or this section. **Format ▸ Paragraph ▸ S_uppress Line Numbers** and **Suppress line numbers** in the Paragraph dialog, as Word's. `Model/LineNumbering.cs` (`LineNumbering` on `SectionFormat`, `Number` for the counting), `ParagraphFormat.SuppressLineNumbers`, `DocumentEditor.LineNumbers.cs` (each counted line's number right-aligned a distance left of its column, on its baseline, in the Normal style's lettering as Word's Line Number style; page layout and print, not draft view, as Word's; adding them turns to page layout). **Word's rules:** every body line counted, blank ones too; not a table's, nor a suppressed paragraph's (neither numbered nor counted), nor headers, footers or notes; Count by shows the multiples, all lines counted. **DOCX** as Word writes it: `w:lnNumType` (`w:countBy`; `w:start` one less than the first number, none for 1; `w:distance` in twips, none for Auto; `w:restart` `newSection` or `continuous`, none for each page), `w:suppressLineNumbers` after the numbering in the paragraph's properties; **RTF** `\linemod`, `\linex`, `\linestarts`, `\lineppage`/`\linerestart`/`\linecont`, `\noline`. Both read back, Word's own too. Not written to LaTeX, HTML or Markdown. **Word's COM** names the restarts 0 continuous, 1 each section, 2 each page. *Verified:* 6 unit tests (1,417 in all): the restarts, count by, Word's limits, Word's own DOCX and RTF, `.swdoc`; 14 export checks (two documents, every line from 1 and by 5 from 3 at half an inch continuous: DOCX valid, Word's `w:lnNumType`, `w:suppressLineNumbers`, read back; RTF, read back; PDF); 11 input checks (the dialog from its menu with Word's defaults, numbers on and every line counted, Suppress Line Numbers and its tick, the numbers a quarter inch left of the text exactly, count by 2, undo, draft view, off). **Word** opened all four files with their numbering as written (on; from 1 by 1, Auto, each page; from 3 by 5, half an inch, continuous), and drew the page numbered as #Writer does: 1 to 7 down the same lines, the blank line 3, the suppressed paragraph and the table unnumbered.

**Phase 55: hyphenation ✅ 2026-11-15** (version 0.49.0). **Tools ▸ _Hyphenation...** and `HyphenationWindow`, as Word's Hyphenation options: Automatically hyphenate document (off to begin with, as Word's), Hyphenate words in CAPS (on), Hyphenation zone (Word's quarter inch), Limit consecutive hyphens to (No limit). **Don't hyphenate** in the Paragraph dialog. **Ctrl+-** an optional hyphen (U+00AD) and **Ctrl+Shift+-** a non-breaking hyphen (U+2011), Word's keys; so **Zoom Out moved to Ctrl and the keypad's -** (as Zoom In went to the keypad's + in Phase 39). `Model/Hyphenation.cs`: `HyphenationSettings` (the document's, as Word's; kept in `.swdoc`, not an undo step, like tracking changes) and `Hyphenator`, Frank Liang's method with **TeX's American English patterns** (hyph-en-us from hyph-utf8, Gerard D.C. Kuiken's, downloaded with the user's say-so; all-permissive licence, its notice kept in `Assets/hyph-en-us.txt` and THIRD-PARTY-NOTICES.txt; embedded in the program) and TeX's minimums, 2 letters before a break and 3 after: hy-phen-ation, su-per-cal-ifrag-ilis-tic-ex-pi-ali-do-cious as the TeXbook has them (and de-mo-c-rat, the patterns' own known slip). `DocumentEditor.Hyphenation.cs`: in `LineCursor.Format`, a line that would leave more than the zone at its end takes the longest part of the next word that fits with a hyphen (formatted through a `Cut` source ending there); the hyphen is drawn, never in the text (`DrawHyphen`), at the column's edge when justified (`JustifyWidth`); a word with an optional hyphen breaks only there, and a line ending at one shows it, hyphenation on or off; the selection's re-formatting cuts at the same place; a line after a hyphen starts afresh in the word. **DOCX** as Word writes it: `w:autoHyphenation`, `w:consecutiveHyphenLimit`, `w:hyphenationZone` (twips), `w:doNotHyphenateCaps` in the settings, `w:suppressAutoHyphens`, `w:softHyphen`, `w:noBreakHyphen`; **RTF** `\hyphauto`, `\hyphcaps`, `\hyphhotz`, `\hyphconsec`, `\hyphpar0`, `\-` (read now, dropped before), `\_`; LaTeX `\-` both ways and `\mbox{-}` (TeX hyphenates in its own way). Not done: Word's Manual hyphenation (word by word, asking), languages other than English. *Verified:* 19 unit tests (1,436 in all): TeX's breaks and its exceptions, the minimums, Word's own settings XML, both hyphens in DOCX, RTF and LaTeX, `.swdoc`; 10 layout checks (off, on, every break the patterns', the text unchanged, the next line inside the word, the zone, capitals, Don't hyphenate, the limit, an optional hyphen shown and hidden); 8 export checks (DOCX valid with Word's settings, `w:suppressAutoHyphens`, both hyphens, read back; RTF, read back; LaTeX; PDF); 11 input checks (the dialog with Word's defaults, on, status, marked changed, Don't hyphenate and undo, Ctrl+-, Ctrl+Shift+-, zoom out on the keypad). **Word** opened the DOCX and RTF with every setting as written (automatic, no capitals, the zone to Word's whole points, a limit of 2; the second paragraph not hyphenated; the optional and non-breaking hyphens Word's own), and **broke the paragraph at the same places #Writer does**: neces-sitated, incom-prehensibly, every line the same.

**Phase 56: OpenDocument Text (.odt) ✅ 2026-11-15** (version 0.50.0). Open, Save (and Save As, with the keep-this-format question as for Word's and RTF) and **File ▸ Export as OpenDo_cument...**; `.odt` under Open With from the installer. **Writing** (`ExportHelper.Odt.cs`, as LibreOffice writes it): the package (`mimetype` first and stored, the manifest, `content.xml`, `styles.xml`, `meta.xml`, `Pictures/`); the style sheet as named styles (Normal is ODF's Standard; Heading 1 is Heading_20_1 with its outline level and display name), the default style with the hyphenation, line numbering, and for each section a page layout and master page (size, orientation, margins with ODF's header inside the top margin at Word's half inch, columns, page border; header and footer, the even pages' and the first page's, with `text:page-number` and `text:page-count`; an empty one where the section before had one, or Word takes it as the same); each paragraph's and run's formatting as automatic styles (alignment, indents, spacing, line rules, keep, widows, breaks, boxes, tabs, drop caps, line numbers suppressed, hyphenation; every lettering property, hidden text as `text:display="none"`); headings as `text:h`; lists nested as ODF nests them, with a list style per definition (number forms, prefixes and suffixes, levels shown, indents); tables as `table:table` with header rows, spans and covered cells, tables in cells to any depth; pictures as frames, in the line or floated; notes, links, comments (`office:annotation` and its end), captions' numbers (`text:sequence`), index entries (`text:alphabetical-index-mark` with its keys), date fields (`text:date`, `text:time`, `text:creation-date`, `text:modification-date` with **ODF data styles converted from Word's pictures**, `Model/OdfDates.cs`, both ways); equations as pictures with their LaTeX in #Writer's own `sw:` attributes; a table of contents, stat block or index as its words; tracked changes accepted, comments kept (`Revisions.Resolved` can now keep them, and keeps the document's hyphenation, which it lost before). **Reading** (`Import/OdtImporter.cs`): ODF's style chains resolved (default style, parents, automatic), the named styles into the style sheet, ODF's white space as ODF reads it (LoadOptions.PreserveWhitespace: a space alone between spans is a space), lists to their level with their definitions, tables with spans and tables in cells, frames, notes, fields, annotations, sections from master pages (the break beside a master page, and the first paragraph's, are not extra breaks), headers and footers to #Writer's slots and fields, line numbering, properties; tracked deletions left out. Not done: ODF's own formulas (MathML objects), text boxes and shapes (their words only), ODF's table of contents and index as fields (their words). *Verified:* 12 unit tests (1,448 in all), most against **Word's own .odt** (Fixtures/word-saved.odt): headings, lettering, lists, links, notes, fields (Word's date style read as `d MMMM yyyy`), comments, hidden text, the table's merged cell and inner table, sections and their headers and footers, properties, ODF white space, and date pictures to data styles and back; 6 export checks (the package, its parts, ODF's elements, the master pages, a document of everything read back exactly, known by its bytes); 5 input checks (the menu, opening an .odt, its tab, saving it back as an .odt, its kind). **Word** opened #Writer's .odt with everything in place (Heading 1; bullets and numbers at their levels; the table with its repeating header row, merged cell and inner table; both notes; the comment on its words; both pictures; the link; the index entry as XE; the date field as `DATE \@ "d MMMM yyyy"`; two sections, portrait and landscape, headers and footers with live page fields), and the .odt Word then saved read back in #Writer the same.

**Phase 57: real HTML export ✅ 2026-11-15** (version 0.51.0). **File ▸ Export as Web Pa_ge...** (Word's "filtered": the page alone) and **Save As** a `.html` (Web Page in the dialog; the page and, unseen in it, the document as #Writer saves it, in a `<script type="application/x-sharpwriter">`, as Word's web pages keep theirs, so #Writer opens it again whole; the keep-this-format question as for the others). Before, a `.html` was saved as plain text. `HtmlWriter.Page` beside the clipboard's `Body` (unchanged, its tests too): **HTML5** with `lang`, UTF-8, the viewport, the title (the document's, else the file's), author, description, keywords and dates in meta; **a style sheet** (`@page` with the paper and margins for printing, the text as wide as the page's, columns, each style a class `s-heading-1` with its lettering and layout), each paragraph and run saying **only how it differs from its style** (emphasis as `<b>` `<i>` `<u>` `<s>` `<sup>` `<sub>`, the rest as style); headings `h1`–`h6` with **ids** (`Hyperlinks.Slug`, made unique) that the table of contents (`<nav role="doc-toc">`) and links to headings go to; lists nested; tables with header cells, spans and **tables in cells** (the writer now finds every depth, the clipboard's too); pictures as data, floated as on the page, with their words as `alt`; **footnotes and endnotes** linked both ways (`doc-noteref`, `doc-backlink`; endnotes in roman, as Word's) in sections at the end; **equations drawn as SVG** (`EquationRenderer.ToSvg`: glyph outlines, no font needed, on the text's baseline, labelled with their LaTeX); stat blocks and indexes as boxes and lines; page breaks, boxes, keep, widows and hyphenation as CSS; hidden text, index marks and comments left out; tracked changes as they stand. A page from another program still opens as its text: #Writer reads no one else's HTML. *Verified:* 5 unit tests (1,453 in all: the head and style sheet, unique ids and differences only, notes both ways, an equation without a drawing, the kept document even with `</script>` in its text); 12 export checks (the head, the style sheet, **every element closed in order**, the contents and a link to a heading's id, differences only, nested lists, notes, the SVG equation and the picture's words, the table and the table in it, what is left out, filtered, kept whole); 5 input checks (the menu, saved as .html and opened again whole, another program's page as text). **A browser** (Edge, headless, a scratch profile) drew the page as the document looks. **Word** opened it with h1 as Heading 1, the lists at their levels, the table in a table, the internal links to the heading's id, the notes linked both ways, and each style a style.

**Phase 58: citations and a bibliography ✅ 2026-11-15** (version 0.52.0). Word's References tab as **Insert ▸ Citations and Biblio_graphy**: **_Insert Citation...** (the Sources dialog: the style, the document's sources with **New**, **Edit** and **Delete**, the pages to cite, a preview of what it will show), **_Edit Citation...** (the pages of the citation just before the caret), **_Manage Sources...** (the same dialog without citing; what is changed is kept however it closes, as in Word's Source Manager), **_Style ▸** (the nine, ticked) and **_Bibliography** (a "Bibliography" heading, Heading 1, and the bibliography after it, as Word's building block). **Create Source** asks what Word's does, kind by kind (book, book section, journal article, article in a periodical, conference proceedings, report, web site; `SourceFields`): names as Word writes them, "Last, First Middle" with a semicolon between people, or a corporate author; a tag made as Word makes it (Smi19), kept unique. **Word's styles, every one but GOST and SIST02**: APA Sixth, Chicago Sixteenth, GB7714 2005, Harvard - Anglia 2008, IEEE 2006, ISO 690 First Element and Date, ISO 690 Numerical Reference, MLA Seventh and Turabian Sixth (`Model/Citations.cs`). Every rule comes from what Word showed for the same sources (three probes, kept as the tests' fixtures): **how many authors** before "et al." in the text and in the list (APA cites five, lists seven, then six, ". . ." and the last; Chicago lists all and cites three; MLA cites three and lists three; Harvard cites two and lists four; GB7714 and ISO 690 cite one and list three; IEEE lists all as "A. One ... and G. Seven"); a source with **no date** (APA's "(n.d.)", Chicago's and Harvard's "n.d.", MLA's and Turabian's at the end, the rest none) or **no author** (by its title; Harvard's "Anon."); two works of **one author and year** told apart by title (APA, Chicago, Turabian; MLA by author alone); a **repeated author** as "—." (Chicago, Turabian, MLA, GB7714, ISO 690); GB7714 and ISO 690 citing an article by its title; the **order** (by author, or title when there is none; the numbered styles by first citation); and each kind's order of details, its italics and its punctuation, down to Word's space inside an italic title ("*Soil and Water. *2."), its non-breaking space before GB7714's colon and its "[Online] Available at:" without a space before "[Accessed". **A citation** is one character, as a cross-reference is, showing what its source makes of it in the document's style now; one whose source is gone shows Word's "Invalid source specified." **The bibliography** is one character in its own paragraph, as the index is, its entries made afresh from the sources at every layout and set below it, an entry a row with **Word's half-inch hanging indent** and its italics, a numbered style's number in the hang, each entry whole on its page; with no sources, Word's "There are no sources in the current document." The sources and style are the document's, saved with it and not undone, as Word's are not; citing and the bibliography are undone as any insertion. **DOCX** as Word writes it: the sources a **customXml part** of `b:Sources` with its `StyleName` and Word's `RefOrder`, its properties naming the bibliography schema; each citation Word's **`CITATION Tag \l 1033 \p 23`** field in its citation content control (`w:citation`); the bibliography Word's **`BIBLIOGRAPHY`** field, begun in its first entry's paragraph and ended after the last, an entry a paragraph in Word's Bibliography style. Read back from Word's own files too, IEEE's bibliography of a table inside its field included; a citation takes its result's lettering. **RTF**: the same fields, the sources in #Writer's `{\*\swsources}` and, so Word has them, in **Word's own `{\*\datastore}`**: an OLE 1 object (Msxml2.SAXXMLReader.6.0) whose data is a **compound file** (`Model/CompoundFile.cs`, MS-CFB version 3 read and written: the FAT and DIFAT, the mini stream below 4,096 bytes, the directory as balanced trees) holding `MsoDataStore/<id>/Item` and its `\u0003Properties`, as Word's; Word's own RTF read the same way. ODT, HTML (the entries' italics and hanging indent), Markdown (italics in asterisks, spaces outside them), LaTeX (`\hangindent=0.5in`, `\textit`), plain text and PDF show the words. *Left out:* several sources in one citation (Word's `\m`; read as its first), suppressing a citation's author, year or title, Word's master list of sources across documents, placeholders, and the styles' other languages. *Verified:* 41 unit tests (1,494 in all): **every style against Word's own output** for 18 sources, the citations and the whole bibliography with its italics; Word's DOCX, RTF and IEEE's table read back; sources through Word's XML and .swdoc; fields; plain text; the compound file read as Word writes it and written so it reads back; the datastore; the source fields. 18 layout checks (the citations' and entries' words, the hanging indent's wrap, IEEE's numbers in citation order, a source or the style changed and everything following, none, a missing source, sixty entries over pages, draft view; Insert, Edit Citation and undo, the Bibliography heading; shot citations.png). 24 export checks (valid DOCX; the customXml part and its schema; the fields, their content controls and their results; the entries in the Bibliography style with the hang; back from DOCX and RTF the same; every style through DOCX; ODT, HTML, Markdown, LaTeX, plain text, PDF). 11 input checks (the menu; Insert Citation with New, the tag made, the preview; Style ▸ MLA ticked; Bibliography; a .docx saved and opened again whole). **Word** opened #Writer's DOCX in each of the nine styles and its RTF: each time its style and four sources, its citations and bibliography as #Writer wrote them, and, its fields updated, **the same words in every style** (IEEE's numbers in Word's table, the words the same). Word puts a space before an RTF citation it updates, its own RTF's too.

**Phase 59: a thesaurus ✅ 2026-11-15** (version 0.53.0). **Tools ▸ Th_esaurus...** (Shift+F7, Word's key; the keymap cycle moves from Shift+F7 to **Ctrl+F7**, the same F7 column) and, on the right-click menu of a word spelled right, **S_ynonyms ▸**: its first eight synonyms in the word's form and **_Thesaurus...**, as Word's. The dialog is Word's Thesaurus dialog: **Looked up**, the **meanings** (each headed as Word heads them, by a word and its part of speech, "cheerful (adj.)", WordNet's definition under the lists, **Antonyms** as the last), the chosen meaning's **synonyms**, **Replace with**; **Look Up** follows the word in Replace with (or one typed in Looked up), **Previous** comes back, a double-click looks up, **Replace** puts it in. A word it lacks: "Not found." and an **alphabetical list** of the words near it, as Word's. On the text screen, a text dialog: each synonym a line under its meaning. **The word looked up** is the selection (its spaces and closing punctuation left off), else the word at the caret or just before it; **the synonym put in** takes the word's lettering and its capitals ("Happy" gives "Cheerful", "HAPPY" "CHEERFUL"), is left selected, and is one undo. **The data** is Princeton **WordNet 3.0** (147,306 words, 117,659 meanings; downloaded as approved, its licence in THIRD-PARTY-NOTICES), compiled by the new **tools/wordnet** into `Assets/thesaurus-en.gz` (4.3 MB, embedded, read in the background the first time it is wanted): each synset with its words **most used first** (WordNet's tag counts, so "begin" is headed "start", not "get"), its definition's first clause, an adjective's also-see and similar-to synsets, a noun's or verb's broader terms; each word's meanings most used first, its antonyms and its tag count; the irregular forms. **Model/Thesaurus.cs** finds a meaning's synonyms (its own words, single words before phrases as Word's; an adjective's also-see then similar-to; broader terms while it has fewer than three; a verb's also-see last), a word's **parts of speech each given a share** of the 24 meanings (run's nouns as well as its 41 verb senses), most used first. **An inflected word** is found by WordNet's own rules and exception lists (ran, houses, running, bigger, better) and its **synonyms put in its form**, as Word's are ("ran": sped, hurried, went, flowed; "houses": homes, dwellings; "running": operating, flowing): plurals, -s, past (an irregular past chosen over its participle, went not gone; spread and its kind unchanged), -ing and comparatives with English's spelling rules (stopped, moving, dying, bigger, happier); a phrase is left as it is ("take part"), as Word leaves it, and a long adjective too ("beneficial"). *Left out:* Word's research pane, other languages, and looking up from the Find box. *Verified:* 41 unit tests (1,535 in all): headings, definitions and antonyms; every part of speech its share; inflected look-ups in five forms; not found and nearby; the spelling rules and inflections; case; and **against Word's own thesaurus** (Fixtures/word-thesaurus.txt and -2.txt: 52 words through Word's `SynonymInfo` in hidden Word): every word Word knows, #Writer knows, each sharing at least two of Word's words, 568 of Word's 2,157 synonyms in all (26%), the antonyms the same where WordNet has them (quickly: slowly; happy's unhappy for Word's sad). Word's thesaurus is Microsoft's own, so the lists are alike rather than the same. 11 layout checks (the word at the caret, before it, the selection, the full stop left off; replaced in its lettering and capitals, selected, one undo; the right-click Synonyms in the word's form and choosing one). 13 input checks (the menu and Shift+F7; the meanings, antonyms last, the synonyms, Look Up and Previous, Replace and its status, Ctrl+Z; not found; on the text screen, a text dialog and Enter; shots dialog-thesaurus.png, screen-thesaurus.png); Ctrl+F7 cycles the keymaps.

**Phase 60: envelopes and labels ✅ 2026-11-16** (version 0.54.0), the last of the "do them all" list. **Tools ▸ E_nvelopes...** and **Tools ▸ _Labels...** open one dialog, Word's **Envelopes and Labels**, at its Envelopes or its Labels tab. Word was probed first (hidden Word: `Envelope.Insert` for each of its sizes, `MailingLabel.CreateNewDocument` for Avery's products and for a custom label with gaps, the documents' XML read back), and #Writer makes what Word makes.
- **The Envelopes tab:** Delivery address (the selection, when there is one; else the document's envelope's), Return address (remembered in the preferences, as Word keeps it) and **Omit**; **Envelope size**, Word's fifteen (Size 6 3/4, Monarch, Size 9, 10, 11, 12, 14, DL, C4, C5, C6, C65, B4, B5, B6; Size 10 first, Word's default) or a custom size; **From left** and **From top** for each address, Auto or inches. **Add to Document** (**Change Document** when the document has one, which replaces it) and **Print...** (the envelope alone, through the Print dialog; `MainWindow.PrintDocument` is the seam).
- **An envelope is Word's** (`Model/Envelopes.cs`): a first section of its own, the envelope's size, landscape, Word's margins (0.4 in left, 0.25 top, 0.5 right and foot), its pages numbered from 0 so the letter still starts at 1; the return address as paragraphs in the **Envelope Return** style (the body's font at 10 pt, nothing after), one empty paragraph when omitted, as Word leaves; the delivery address in the **Envelope Address** style (12 pt, 2 in in, nothing after), whose **frame** is Word's: 7920 × 1980 twips, the height exact, 180 twips beside, centred on the paper, at the foot of the margins, so the text stands 4 in across and 2¼ in down a Size 10; an empty paragraph ends the section. A position of one's own gives the address a frame of its own at that place on the paper. One undo step takes it all away, styles and all.
- **Frames** (new: `Model/Frames.cs`, `ParagraphFormat.Frame`, `DocumentEditor.Frames.cs`), Word's `w:framePr`: a paragraph, or a run with the same frame, placed on the page out of the flow. A width (or the anchor's), a height at least or exactly (text past it cut off), anchored across to the column, margins or paper and down to the paragraph, margins or paper, aligned (left, centre, right; top, centre, bottom) or at an offset, room beside. Page view, print and PDF place it; draft view and the text screen keep its paragraphs in the text, as Word's draft does. The text after a frame is not wrapped round it (an envelope has nothing after it). Styles carry frames, re-stamped by delta. **Files:** DOCX `w:framePr` both ways (a paragraph's attributes over its style's, as Word inherits them: Word's envelope says only `wrap="auto"` and keeps its style's frame); RTF `\absw` `\absh` `\phpg`/`\phmrg`/`\phcol` `\pvpg`/`\pvmrg`/`\pvpara` `\posx`/`\posxc`… `\posy`/`\posyb`… `\dfrmtxtx`/`\dfrmtxty` both ways (a drop cap's frame stays a drop cap); .swdoc keeps it; other formats write the paragraphs in the text.
- **The Labels tab:** Address and **Use return address**; **Label**, the products (Avery US Letter 5160, 5161, 5162, 5163, 5164, 5167, 5168, 5126, 5165, 5371 from Avery's measurements; Avery A4 L7159, L7160, L7161, L7162, L7163, L7165, L7173, L7651 as Word lays them out) with their **details** as Word's Label Options and Details show them: top and side margins, label height and width, vertical and horizontal pitch, number down and across, page size. Changed details make a **custom label**, checked as Word checks (the labels must fit the paper, the pitches no less than the labels). **Full page of the same label** or **Single label** at a row and column. **New Document** (the sheet in a new tab) and **Print...**.
- **A sheet is Word's** (`Model/Labels.cs`): one table on the sheet's paper, its margins the sheet's top and side, none at the foot; a column per label and, where labels have room between them, a narrow one between each pair (5160: 3780, 180, 3780, 180, 3780 twips, as Word's); a row exactly the label's height per label down and, where they have room, a spacer row of the gap (Word's custom label with gaps: 1440, 360, 1440...); no borders, ¾ pt cell margins, the text 4½ pt in at each side, 5 pt below a label's top, single-spaced; after the table an empty paragraph, its mark hidden. A single label fills only its cell.
- **Row heights** (new: `TableFormat.RowHeights`, RTF's rule: positive at least, negative exactly, 0 as tall as the text). The layout gives a row at least its height, or exactly it, the text past an exact row's foot cut off (still there, still reached by the caret); the text screen keeps its lines. Inserted rows take the height of the row they came from, as Word's; deleting, dividing and sorting rows keep them in step. **Files:** DOCX `w:trHeight` with `hRule` (and `w:cantSplit`), RTF `\trrh` (and `\trkeep`), ODT `style:row-height`/`style:min-row-height`, all both ways; HTML a row's `height`.
- **Found on the way:** DOCX styles based on Normal now say "0 after" (and before) where Normal has some, or Word gave them Normal's: an envelope's address lines came out 6 pt apart. A document with no header or footer in any section now writes no empty ones for later sections (DOCX and RTF), where Word let the letter's empty header push the envelope's text down. RTF's document-wide `\landscape` is written only when every section is landscape: Word gave every section the document's, turning the letter after an envelope.
- *Left out:* Word's postal bar codes and e-postage, feed method and printer trays, label vendors beyond Avery's common sheets, mail-merged envelopes and labels (Word's Mailings ▸ Start Mail Merge ▸ Labels, with «Next Record»), and text wrapping round frames.
- *Verified:* 10 unit tests (1,545 in all: Word's sizes and page; the styles and their frame; Add to Document and Change Document; Omit and positions; a 5160 sheet as Word's table; gaps making spacer rows, and a single label; every product fitting; row heights through insert and delete; .swdoc; RTF frames and row heights read). 21 layout checks (`Checks.Envelopes.cs`: the envelope's page and its addresses where Word's frame puts them, 288 and 162 pt; the frame's box; the letter on its own page; Change Document; a place of one's own; Omit; draft view; the 5160 sheet's 50 cells, its columns, exact rows and the text's place; an exact row not growing; a single label; spacer rows), the baseline unchanged. 15 export checks (`EnvelopesExport.cs`: valid DOCX; Word's framePr in the paragraphs and the style; the section 13680 × 5940, landscape, pages from 0; rows exactly 1440 twips and Word's grid; DOCX and RTF read back the same; ODT's rows; HTML; the PDF's pages 684 × 297 then 612 × 792). 21 input checks (the menu; Add to Document, its page and status, one undo; Change Document, a bad place refused; Print through the Print dialog; the selection as the address and the return address remembered; the Labels tab, a product's details, a custom label, a single label past the sheet refused, New Document's table on one page; the text screen). **Word** opened #Writer's envelope.docx and .rtf (two sections, 684 × 297 landscape and the letter portrait, the envelope's pages from 0, the address in Word's Envelope Address style in a frame 396 × 99 exactly, centred on the page, at the margin's foot) and labels.docx and .rtf (10 rows exactly 72 pt, columns 189, 9, 189, 9, 189). Its pages, drawn beside its own envelope and labels, put every line where its own are.

**Phase 61: tables, as Word's** (the first of the Word features #Writer never had; 2026-11-16). In parts: 61.1 Convert and AutoFit; 61.2 table styles; 61.3 formulas.

**61.1: Convert Text to Table and back, and AutoFit ✅ 2026-11-16.** Word probed first (hidden Word: `ConvertToTable` with each separator and column count, `AutoFitBehavior` 0, 1 and 2, `ConvertToText`, the XML of each).
- **Table ▸ Con_vert ▸ _Text to Table...**: the selected paragraphs (or the caret's) as a table, Word's dialog: **Table size** (Number of columns, the rows it makes, kept in step), **AutoFit behavior** (Fixed column width, AutoFit to contents, AutoFit to window), **Separate text at** Paragraphs, Commas, Tabs or Other. As Word's dialog (not its macro default), tabs are chosen when the text has them, and the columns are the most fields in a paragraph; another separator sets the columns to what it makes. Short rows are padded with empty cells at the end (Word's commas example: a b c / d e / f g h i in 3 rows of 4); with Paragraphs each paragraph is a cell, filling rows of that many columns. Each cell keeps its text's lettering, run by run, and its paragraph format, less list and frame. One undo step; the caret in the first cell. Not in a table.
- **Table ▸ Con_vert ▸ Table to Te_xt...**: the caret's table as text, Word's dialog: **Separate text with** Paragraph marks, Tabs (first, as Word's), Commas or Other. Each row a line, its cells joined (a cell of several paragraphs breaks the line there, as Word's); with paragraph marks, every cell's paragraphs one after another; a table nested in it becomes text too; in the table it was nested in, if any. The empty paragraph the model keeps before a table at the very start goes with it. One undo step.
- **Table ▸ Auto_Fit**: **AutoFit _Contents**, **AutoFit _Window**, **_Fixed Column Width** (`TableFormat.Fit`, `TableFit`). To the contents: each column as wide as its text, measured as the document is laid out (`DocumentEditor.AutoFit.cs`: each column's widest unbroken line and longest word, padding and indents in, from its cells of one column) and refitted as the text changes; all at their widest if they fit the text's width, else each its longest word and the room left shared out as each wants more; the widths fitted are kept in `ColumnWidths` for the files and the text screen. To the window: the text's full width, the columns in proportion, following the margins. Fixed: the widths it has now. Dragging a column's edge ends fitting to the contents.
- **Files:** DOCX as Word writes each: fixed, `tblLayout` fixed; contents, `tblW` and every `tcW` auto, no layout; window, `tblW` 5000 pct and each cell its share; read back the same way (Word's own tables, AutoFit on with widths given, are fixed). **Every #Writer table now says fixed**, so Word no longer widens a column for a long word where #Writer did not. RTF `\trautofit1` with `\clftsWidth1` cells for the contents, `\trftsWidth2\trwWidth5000` for the window, `\trautofit0` for fixed, both ways. ODT and HTML: the window's table 100% wide (ODT both ways).
- *Verified:* 8 unit tests (1,554 in all: the dialog's guess; commas padded as Word's; paragraphs filling rows; lettering kept and the model's paragraphs; back to text three ways; a cell of two paragraphs; the window's proportions and a drag ending the fit; .swdoc and RTF's fits). 16 layout checks (`Checks.TableFit.cs`: convert, its shape, the caret, even widths, undo; contents narrow, the widths kept, the cells drawn so; refitted as a word is typed; too much text sharing the text's width out; the window following the margins; fixed; back to text and undo; the share-out), the baseline unchanged. 6 export checks (`TableFitExport.cs`: valid; Word's attributes for each fit; DOCX, RTF and ODT read back; HTML). 11 input checks (the menus; the dialog's guess; Paragraphs instead; OK; AutoFit Window and Fixed; Table to Text's dialog, OK and Ctrl+Z; the text screen). **Word** read the three fits from DOCX and RTF (AllowAutoFit off and on, 100% for the window), and refitting the contents table to its text gave the outer columns the same widths as #Writer's, 37.3 and 32.1 pt.

**61.2: table styles ✅ 2026-11-16.** Word probed first: each of its 247 table styles applied to a table in hidden Word and the styles part read back; its gallery's 105 (Table Grid, Table Grid Light, Plain Table 1 to 5, Grid Table and List Table 1 to 7, each plain and in six accents) are #Writer's.
- **Table ▸ Table St_yles...** (`TableStylesWindow`): the gallery (and any of the document's own), a live preview of a five-by-five table in the style chosen (`TableStylePreview`), and Word's **Table Style Options**: Header Row, Total Row, Banded Rows, First Column, Last Column, Banded Columns, Word's 04A0 to begin with; **Clear**. A text dialog on the text screen. One undo step.
- **The model** (`Model/TableStyles.cs`): `TableStyleDefinition` (the table's six rules; each part's rules, fill, bold, italic, caps and colour; band sizes), `TableFormat.StyleName` and `Look`; `TableStyles.Parse` reads Word's `w:style` of type table (colours as Word resolved them, its theme set aside); `LookOf` works out a cell's look as Word does — the table's rules at its edges, inside rules between cells, then each part that covers it and its look switches on, in Word's precedence (whole table, column bands, row bands, first and last column, first and last row, the corners), a row's part ruling its own inside verticals and a column's its horizontals; bands counted from after the header row and first column. `Shown` letters a run by the style only where the run has its paragraph style's own lettering, so direct formatting stands, as in Word.
- **The data** (`Assets/table-styles.json`, 99 KB, embedded) is derived by the new **tools/tablestyles** from that probe: each style's rule widths and colours, fills and emphasis, not Word's XML. Word's names are kept as its gallery shows them ("Grid Table 4 - Accent 1"); its XML's ("Grid Table 4 Accent 1", "Grid Table Light" for Table Grid Light) are the same to #Writer.
- **Drawn** (`DocumentEditor.TableStyles.cs`): each cell's fill and four rules (double as two hairlines, dotted and dashed) on screen, in print and PDF, in place of the table's own border and header shading; the cells' text lettered by the style in the paragraphs layout reads (`WithTableStyles` in `BuildLaid`, kept per paragraph so lines stay cached), never in the document.
- **Files:** DOCX writes `w:tblStyle` with Word's id, `w:tblLook` (its bits, as Office 2007's schema has them), no borders or header shading of the table's own, and each style used in the styles part under Word's name, so Word takes it for its own; reads Word's back, a gallery style by name and any other from the document's definition (kept in `TextDocument.TableStyles`, and .swdoc). RTF writes each cell as its style draws it (`\clcbpat`, `\clbrdr*` per cell) and `{\*\swtablestyle name;look}` for #Writer to read back; ODT and HTML write each cell's fill and rules (HTML its bold and colour too).
- *Left out:* a style's paragraph spacing and text emphasis in RTF (Word shows the RTF's fills and rules but not a header's bold), custom styles' "based on", new table styles of one's own, and a style's cell margins and alignment.
- *Verified:* 7 unit tests (1,561 in all: the gallery; Grid Table 4 - Accent 1 as Word's XML has it; a cell's look by precedence and banding; the look options; direct formatting standing; Word's XML read; .swdoc and RTF). 10 layout checks (`Checks.TableStyles.cs`: unstyled as before; every cell's look; the header's fill and the bands; the header's text shown bold and white, its runs unchanged; the first column; a red word staying red; the options; undo; Clear), the baseline unchanged. 12 export checks (`TableStylesExport.cs`). 9 input checks (the menu; the gallery and options; the preview; OK; Ctrl+Z; reopened; Clear; the text screen). **Word** opened table-styles.docx with each table in its own gallery style ("Grid Table 4 - Accent 1", "Plain Table 1", "List Table 3 - Accent 2"), every look option as set, the header fills #156082 and #E97132 and the band #C1E4F5, and bold in exactly the cells #Writer shows bold (asked cell by cell); its page drawn beside #Writer's PDF matches.

**61.3: formulas ✅ 2026-11-16, and with it Phase 61** (version 0.55.0). Word probed first: 50 formulas through `Cell.Formula` in hidden Word, each result read back (`TableFormulaTests` holds #Writer to every one).
- **Table ▸ Form_ula...** (`FormulaWindow`): **Formula**, Word's guess first (=SUM(ABOVE) under a number, =SUM(LEFT) beside one, else =); **Number format**, Word's seven or none; **Paste function**, Word's eighteen, put at the end with its brackets, the caret inside; and, beyond Word's dialog, what it will show. A text dialog on the text screen. **Table ▸ Upda_te Formulas**: every formula worked out again, one undo step, as Word's F9 (a formula keeps its result when the numbers change, as Word's does).
- **The field** is Word's = field (`DateFieldKind.Formula` on `DateFieldContent`, beside the date fields of Phase 52, so every writer and reader carries it: its expression, its picture, the result it keeps); DOCX and RTF write `=SUM(ABOVE) \# "0.00"` with the result; read back, and **worked out again from the table as read** (`TextDocument.RecalculateFormulas`); ODT, HTML, Markdown, LaTeX and plain text write the result.
- **Word's rules** (`Model/TableFormulas.cs`), each one Word showed: ABOVE, BELOW, LEFT and RIGHT skip the cells next to the formula that are not numbers, then take numbers until one is not (a blank or words end them); a cell named outright, or in a range, gives the first number in its words ("about 3 units" is 3 to B4, but ends ABOVE); numbers read with $, commas, brackets and %; cells A1 to the letter of the column and the row's number, ranges A1:B3; + − * / ^, a % after a number, = < > <= >= <>; ABS, AND, AVERAGE, COUNT, DEFINED, FALSE, IF, INT, MAX, MIN, MOD, NOT, OR, PRODUCT, ROUND, SIGN, SUM, TRUE; a cell past the table is 0. **Shown** without a picture as Word's general format (up to two decimals, more when a number in the formula has them; a $ or grouping taken up from the numbers it read: "$1,200.50" and 4 and 5 make "$1,209.50"); in a picture as Word's (0 always a digit, # a digit or a space, ',' grouping, a ';' section for negatives and zero, % and $ as they are: 8 in "#,##0.00" is "   8.00"). **Errors** as Word's: "!Zero Divide", "!Unexpected End of Formula", "!Syntax Error, )". A formula's result counts as a number to the formulas after it.
- *Left out:* bookmarks in formulas, R1C1 references, whole rows and columns (A:A, 1:1), formulas outside tables naming cells, and Word's "Update fields before printing".
- *Verified:* 49 unit tests from Word's results (1,610 in all), and reading one from RTF, worked out; one feeding another. 9 export checks (`TableFormulaExport.cs`: the results as Word gives them; DOCX valid, Word's fields and their results; DOCX and RTF read back and worked out again; ODT, HTML, Markdown). 8 input checks (the menu; Word's guess and what it will show; Paste function; OK; a number changed and the field as it was; Update Formulas; Ctrl+Z; up to date). **Word** opened table-formulas.docx and .rtf and updated every field itself: its results the same as #Writer's, to the spaces ("  15.00", "$  26.33").

**Phase 62: Word's Find and Replace ✅ 2026-11-16** (version 0.56.0). Word probed first (hidden Word, `Find.Execute` on a known text: each special character, each wildcard, prefix and suffix, the replacements and their capitals; every result is now a test).
- **62.1, Word's syntax** (`WordSearch.cs`, `SearchQuery.Create(term, SearchOptions)`): **special characters** in plain text — ^p ^t ^l ^? ^# ^$ ^w ^s ^~ ^- ^+ ^= ^f ^e ^g ^^ and codes such as ^0013 — and in Replace with ^p ^t ^l ^& ^^ and the dashes and spaces; ^m, ^n and ^b are said not to be characters in #Writer (breaks are a paragraph's). **Use wildcards**, Word's: ? any character, * as few as will do and across paragraphs, @, {n}, {n,}, {n,m}, [abc], [a-z], [!a-z], &lt; and &gt; (an apostrophe within a word: "Luc's"), ( ) groups and \1 to \9 in Replace with, \ for a character as it is; always case-sensitive, Match case and Whole word greyed as Word's; a bad pattern says Word's message. **Match prefix** and **Match suffix**. **Special**: Word's list, put in the box last typed in. ^f, ^e and ^g find a footnote's mark, an endnote's and a picture through `IFindTarget.SearchText` (`TextDocument.SearchText`: each object character its own private one, every offset the same). On the text screen too.
- **62.2, formatting** (`Model/FindFormat.cs`, `FindFormatWindow`): **Format...** sets the formatting the box last typed in asks for or gives — bold, italic, underline, strikethrough, small and all caps, hidden, highlight (each any, on or off), font, size, colour, superscript or subscript, paragraph style — and **No Formatting** takes it away; each written under the boxes as Word writes it. Formatting alone finds each stretch with it (`FormatSearch.Spans`); with words, the words only where they have it. Replace gives the formatting to its new words, or, nothing typed, keeps the words found and changes only their formatting (`TextReplacement.Format`, `KeepText`); a style is given to their paragraphs. One undo step.
- **62.3, notes**: Find and Replace go through **footnotes and endnotes**, as Word's every story (`FindSession.IncludeNotes`, on). The count says how many are in notes ("5 matches (3 in notes)"); **Find Next** goes on into a note at its mark's place, selecting the mark and quoting the note ("In footnote 1: “The cat is grey.”"); **Replace All** changes the notes in the same undo step (`NoteSearch.Apply`, the editor's `ReplaceSpans` with a note function).
- **Replace takes the found text's capitals**, as Word's with Match case off and no pattern (`WordSearch.MatchCaseOf`): "CAT" (and a lone "C") makes "DOG", "Cat" and "Cats" make "Dog" and "Dogs", "big dog" for "Cat" is "Big dog".
- *Left out:* Word's Find All Word Forms, Sounds like, Ignore punctuation and Ignore white-space; ^c (the clipboard) in Replace with; searching headers, footers and text boxes; Find's Reading Highlight and Find In ▸ Selection.
- *Verified:* 39 unit tests (1,649 in all): Word's special characters, wildcards, prefix and suffix, replacements and their capitals, its error messages, ^f ^e ^g; formatting alone and with words, not and any, Replace giving formatting with words and without; notes counted, Find Next into them and on, Replace All through them, a note's lettering kept. 21 input checks (62.1: the boxes, Word's greying, a wildcard Replace All with \2-\1, Special into the box last typed in, ^p replacing, Match suffix, ^$, ^m said; 62.2: Format..., the format said, bold words and bold alone, Find Next, formatting only, words in red, undo, No Formatting; 62.3: the count, Find Next into the footnote, Replace All through it, one undo). Every rule is one Word showed for the same text.

**Audit after Phase 60 (2026-11-16).** Every suite run fresh (1,546 unit tests; layout harness, baseline unchanged; export, round-trip, input and chrome harnesses), then every file the export harness writes — 134 DOCX, RTF, ODT and HTML — opened in hidden Word: all 134 opened, none hung. Word's page counts beside #Writer's for the 73 DOCX: 69 the same. **Fixed:** a page or column break at the top of a section that starts a new page anyway (#Writer ignores it) was written, and Word obeyed it, leaving a blank page (roundtrip-sections: Word 4 pages, #Writer 3); DOCX and RTF now leave it out (`Sections.RedundantBreaks`), and Word makes it 3. **Left as they are:** the equation gallery (Word sets equations more compactly than CSharpMath: 2 pages to 3) and the two Pathfinder libraries (stat blocks kept whole in Word; see Open items). The Open items below were brought up to date with every known limit the phases recorded.

## Open items — where to pick up

The one list of what is left, gathered from the deferrals and known limits above (each phase's own notes have the detail). Nothing here is started.

*On the roadmap (asked by the user, 2026-11-05):*
- **Adventure systems as separately installable plugin modules.** Today 5e, DCC and the three Pathfinder systems are built into #Writer, with their libraries in its assets (5.3 MB of Pathfinder data alone). Split out, each would be a module installed on its own: its `AdventureSystem` (styles, page, skeleton, template), its stat-block kind and editor, its encounter rules, its library and its licence notices, found by the app at start. That needs a plugin contract (what a module may add: styles, menus, dialogs, stat-block rendering in every format, encounter rules, a library), a way to load modules (assemblies or data packages, signed or not), and a rule for documents written with a module that is not installed (open, show the stat blocks as text, keep them whole). Not started.

*On the roadmap: the ordinary word-processor gaps (asked by the user, 2026-11-06), in this order:*
1. ~~**Character formatting**~~: done in Phase 39 (superscript and subscript, small and all caps, underline styles and colour, Change Case, the Font dialog). Character spacing is left: see Phase 39 (hidden text came in Phase 43).
2. ~~**Tab stops and a ruler**~~: done in Phase 40, with first-line indents, which the editor had never laid out.
3. ~~**A Paragraph dialog**~~, with borders and shading: done in Phase 41, with Word's line spacing rules and the DOCX document defaults.
4. ~~**Styles of your own**~~: done in Phase 42 (new, modify, rename, delete, update to match; Heading 4 to 9; Word's own styles kept). "Based on" and character styles are left.
5. ~~**Show formatting marks**~~: done in Phase 43, with hidden text. **The first group of the roadmap is done**; next is the list below.
6. Then: ~~captions and a list of figures~~ (Phase 44); ~~an index~~ (Phase 45; bold/italic page numbers, page ranges and a concordance file left out by the user's choice); ~~odd and even headers~~ (Phase 47); ~~page-number formats and restarts~~ (done in Phases 8.2 and 9.3); ~~multilevel list styles~~ (Phase 46); ~~drop caps~~ (Phase 48); ~~sorting~~ (Phase 49); ~~Paste Special~~ (Phase 50); ~~split window~~ (Phase 51); ~~date fields~~ (Phase 52); ~~watermarks and page borders~~ (Phase 53); ~~OpenDocument (.odt)~~ (Phase 56); ~~real HTML export~~ (Phase 57); ~~citations~~ (Phase 58); ~~line numbers~~ (Phase 54) and ~~hyphenation~~ (Phase 55); ~~thesaurus~~ (Phase 59); ~~envelopes and labels~~ (Phase 60). **Open items 6 is done.** Password protection and macros are left out on purpose.

*Deferred features, never begun:*
- **IME composition** (CJK input), via `TextInputMethodClientRequested`. See Phase 2's deferrals.
- **A Word-for-DOS keymap.** It needs historical key tables; only WordStar exists.
- **Spell check off Windows** (Hunspell); Windows' own checker is used today.
- ~~A long document's first layout~~: done in Phase 34 — about a sixth of a second for 385 pages, from 0.9 s (lines formatted ahead on every core; the app compiled ahead).
- ~~Nested tables~~: done in 9.7, in the editor, .swdoc, DOCX and RTF both ways, and PDF.
- **Printing off Windows** (CUPS). ~~Vector printing~~: done in Phase 24.
- ~~Replacing QuestPDF~~: done — the app in Phase 25 (Skia's PDF of the editor's pages), the manual builder on 2026-10-31 (the manual is now a #Writer document, exported by #Writer).
- ~~PDF picture placement~~: Phase 25's PDF is the page view, floats and all.

*Smaller gaps in finished features:* ~~all five~~ done in Phase 27 (odd- and even-page section breaks; a table beside a float; a blank first page; a tall band in a page of columns; a float in a cut row).

*Known limits left in finished phases* (gathered 2026-11-16 from each phase's notes, which have the detail; none started):
- **Layout:** a table starts at the margin, where Word sets its cells' padding out into the margin so their text lines up with the body's (Word's tables are 8 pt wider: 476 to 468 at 4 pt padding; found in 61.1); text is not wrapped round frames (60); a header row is not repeated when a float pushes the table down (8.1); footnotes span the page in columns and cannot run on to the next page, and a tall table band keeps no room for them (11.2); only Word's two column presets, one gap for all columns (9.4b); every line is placed on each edit, and text-screen tables are rebuilt (9.6).
- **Text screen:** a continuous section break shows only as a change of line length (7.3a); pictures are labels in the line (8.4).
- **Headers and footers:** each slot a single line (9.1).
- **Character and styles:** character spacing (39); "based on", character styles, a style's outline level and small caps through RTF (42).
- **Tracked changes:** formatting changes, table operations and inserted objects are not tracked; the caret steps through hidden text; in Final view a deleted paragraph mark still ends its line (16.2, 17).
- **Find:** the body only, not notes; no Word wildcards or `^p` codes; counting slow in a huge document (12.1).
- **Tabs and windows:** no dragging tabs; recovery in the first window only; a document cannot move back into a window; settings do not sync between windows (12.2, 12.3).
- **Equations:** CSharpMath's matrix minus; no `\overrightarrow`, `\boxed`, `\genfrac`, `\substack`; pasting "$x^2$" gives text; Word sees RTF equations as pictures (10.1, 10.2). LaTeX: one paper size, no CJK set-up; its import skips `\newcommand`, bibliographies, cross-references and numbering restarts (10.3).
- **Notes in files:** separators, custom marks and numbering options not read; LaTeX `\footnotemark` kept as text (11.3).
- **Importing:** drawing shapes and floating frames other than text (6.1, 6.2, 35.2: text boxes bring their text only); charts a placeholder (35.2); tables inside SRD entries as plain lines (14.3); HTML opens as plain text (57).
- **Formats:** page borders and line numbers not written to LaTeX, HTML or Markdown (53, 54); ODT formulas, text boxes and shapes, contents and index as fields (56).
- **Paste Special:** Paste link, Display as icon, pasting HTML (50). **Fields:** PRINTDATE, Word's other field types, an Update Field key (52).
- **Hyphenation:** manual hyphenation; languages besides English (55). **Thesaurus:** the research pane, other languages, looking up from Find (59).
- **Citations:** several sources in one citation, suppressing author, year or title, a master source list, placeholders, other languages (58).
- **Envelopes and labels:** postal bar codes and e-postage, feed and trays, vendors beyond Avery's common sheets, mail-merged envelopes and labels (60).
- **Printing:** duplex set once from the first sheet (24). **Dark mode:** mid-tone shading weak after turning (10). **Beta themes:** stand-in fonts, no dithering, no per-machine frames.
- ~~**Stat blocks in Word**~~: decided by the user (2026-11-16): a long block runs on to the next page, as #Writer lays it out and the printed books do. DOCX and RTF no longer keep its lines with the next, and Word makes pf2-remaster-orc-library 4 pages (from 5). What is left between Word's pages and #Writer's in the Pathfinder libraries (Word 4 or 5, #Writer 3 or 4) is the long licence text's line spacing.

*Word features #Writer has never had.* **The user (2026-11-16): "keep adding the missing features", all of them, in this order, a phase each, finished as before; then the known limits above.** ~~61 tables: Convert Text to Table and back, AutoFit, table styles, formulas~~ (done, 0.55.0); ~~62 Find and Replace by formatting and special characters, and in notes~~ (done, 0.56.0); 63 a Bookmark dialog; 64 Outline view (Web Layout, Read Mode and Focus where they come cheaply); 65 page colour; 66 Quick Parts and AutoText, cover pages; 67 cropping pictures; 68 Compare Documents and Combine; 69 Restrict Editing and Mark as Final, with the Document Inspector; 70 an accessibility checker; 71 Read Aloud (Dictation if Windows offers it); 72 a language per run of text (spelling by it; grammar, readability and Translate only if there is a local way); 73 right-to-left text; 74 drawing shapes, WordArt and charts (SmartArt if it fits); 75 customising the keyboard; 76 a Styles pane. The list as first gathered: table formulas, table styles, AutoFit, Convert Text to Table; drawing shapes, WordArt, SmartArt, charts; a Bookmark dialog; Find and Replace by formatting and special characters; Compare and Combine; Restrict Editing, Mark as Final, Document Inspector; an accessibility checker; Read Aloud and Dictation; a language per run of text, grammar and readability, Translate; Web Layout, Read Mode, Focus and Outline views; page colour; cover pages, Quick Parts and AutoText; cropping pictures; right-to-left text; customising the keyboard; a Styles pane.

*Unresolved, needing the user:*
- ~~Widow and orphan control~~: done in Phase 36, on by default, as the user chose.
- ~~QuestPDF licence~~: no longer a question — nothing in the repository uses QuestPDF since 2026-10-31. *(User's decision, 2026-10-13: keep Community for now and replace it later; it is replaced.)*
- ~~Word checks for Phases 8 and 9~~: done 2026-10-13, after 9.7c. Since 2026-10-30 the Word check runs at the end of each feature without asking (the user's standing approval).
- **Installer signing:** a self-signed certificate for now; a real one is needed to ship. *Deferred by the user, 2026-10-13. Installers for their own testing are built unsigned (`installer\build-installer.ps1` with no thumbprint).*
