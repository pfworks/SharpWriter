# SharpWriter (#Writer)

A cross-platform word processor inspired by Microsoft Word for Windows 1.1a, built with C# and Avalonia.

See [FEATURES.md](FEATURES.md) for the roadmap and current status, and the
**[user manual](docs/SharpWriter-User-Manual.pdf)** (PDF) for how to use it. The manual's
source is `docs/manual/manual.md`; rebuild it with `dotnet run --project tools/manual`.

## Prerequisites

- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) or newer
  (the project targets `net8.0`; a newer SDK builds it fine)
- Windows 10/11, macOS, or Linux

## Quick Start

```powershell
cd SharpWriter
dotnet restore
dotnet run
```

## Installing

A Windows installer is built with Inno Setup — see [installer/README.md](installer/README.md):

```powershell
powershell -File installer\build-installer.ps1 [-CertThumbprint <thumbprint>]
```

It installs for the current user or for everyone, needs the .NET 8 Runtime or later,
registers `.swdoc`, offers #Writer under Open With for `.docx` and `.rtf`, and on uninstall
asks before removing your settings.

## Build for Release

```powershell
dotnet publish SharpWriter/SharpWriter.csproj -c Release -r win-x64 --self-contained -o publish/win-x64
```

## Tests

```powershell
dotnet test SharpWriter.Tests/SharpWriter.Tests.csproj
```

Plus four headless harnesses for the things unit tests cannot reach — editor
layout and rendering, export validity, window chrome, and the real window driven by
real keystrokes. See
[tools/README.md](tools/README.md). Run the first of these before and after any
change to `DocumentEditor`:

```powershell
dotnet run --project tools/layout-harness
```

## Project Structure

```
SharpWriter/
├── SharpWriter.sln
├── build.bat                    # Windows build script
├── installer/                   # The Inno Setup installer, its build and signing scripts
├── FEATURES.md                  # Roadmap
├── SharpWriter/
│   ├── SharpWriter.csproj       # Avalonia, OpenXml, CSharpMath
│   ├── Program.cs               # Entry point
│   ├── App.axaml                # Application theme + palette resources
│   ├── MainWindow.axaml(.cs)    # Main UI and event handlers
│   ├── DocumentEditor.cs        # The editing surface (line layout, caret, input)
│   ├── TextJustification.cs     # Stretches one line to fill its column
│   ├── EmacsKeyHandler.cs       # Optional emacs bindings
│   ├── FunctionKeyBar.cs        # The F1-F10 legend along the bottom
│   ├── Keyboard/                # Key tables (UI-free) and the handlers that run them
│   │   ├── AppCommand.cs        # Commands the window carries out, from any route
│   │   ├── FunctionKeyMap.cs    # F1-F10 on four layers
│   │   ├── WordStarKeys.cs      # WordStar as a state machine
│   │   ├── WordStarKeyHandler.cs# ...run against the editor
│   │   └── MenuKeyboard.cs      # F10, and letters inside an open menu
│   ├── Sound/
│   │   ├── TypewriterSynth.cs   # Typewriter sounds made from noise and sines (UI-free)
│   │   └── WaveOutSoundOutput.cs# ...played through Windows' waveOut
│   ├── AppPaths.cs              # Where settings live; SHARPWRITER_DATA_DIR moves them
│   ├── Model/
│   │   ├── CharacterFormat.cs   # Run-level formatting
│   │   ├── ParagraphFormat.cs   # Paragraph-level formatting
│   │   ├── Run.cs, Paragraph.cs # Immutable content
│   │   ├── DocumentFragment.cs  # The unit every edit is expressed in
│   │   ├── TextDocument.cs      # The document
│   │   ├── UndoStack.cs         # Invertible edits
│   │   └── DocumentFile.cs      # Native .swdoc format
│   ├── ImageTextRun.cs          # Pictures in the text source; float anchors
│   ├── ThemeCatalog.cs          # Modern / Modern Dark / DOS / Amber / Green, + experimental
│   ├── ColorPalette.cs          # Swatches and hex parsing (UI-free)
│   ├── ColorPickerFlyout.cs     # The colour/highlight palette
│   ├── RecentFiles.cs           # MRU rules (UI-free)
│   ├── AutosaveStore.cs         # Crash snapshots (UI-free)
│   ├── Preferences.cs           # Persisted settings
│   ├── TextSearch.cs            # Find/Replace engine (UI-free)
│   ├── SearchQuery.cs           # A term or regex made ready to search with (UI-free)
│   ├── DocumentTab.cs           # One open document: editor, file, unsaved flag, snapshot
│   ├── MainWindow.Tabs.cs       # The window's documents: tab strip, Window menu, switching
│   ├── DocumentStats.cs         # Word/character/page counting (UI-free)
│   ├── DialogWindowBase.cs      # Shared dialog chrome
│   ├── DialogStyles.axaml       # Shared dialog styling
│   ├── FindReplaceWindow.axaml(.cs)
│   ├── WordCountWindow.axaml(.cs)
│   ├── AboutWindow.axaml(.cs)
│   ├── MessageBox.axaml(.cs)    # Avalonia ships no message box
│   ├── ExportHelper.cs          # DOCX, RTF export
│   ├── PdfExporter.cs           # PDF export: the editor's pages, through Skia
│   ├── Pdf/                     # rewriting Skia's PDF: fonts cut to their glyphs (UI-free)
│   ├── Import/                  # RTF and DOCX in: formatting, lists, tables, pictures (UI-free)
│   ├── MainWindow.Files.cs      # Which format a file is read and saved in
│   └── app.manifest
└── SharpWriter.Tests/           # xunit tests for the UI-free logic
```

## Features

- **Rich text editing** with word wrap, on a custom editor built over a
  paragraph/run document model
- **Per-selection character formatting**: bold, italic, underline, strikethrough,
  font family, size, text colour and highlight. Toggling with nothing selected arms the
  format for whatever you type next, and the toolbar always reflects the formatting at
  the caret — including the colour bars under the two picker glyphs.
- **Lettering** (Format ▸ Text, and the Font dialog on Ctrl+D): superscript and subscript
  (Ctrl+Shift+= and Ctrl+=, as in Word), small caps, all caps, and underlines single,
  words only, double, thick, dotted, dashed or wavy, in a colour of their own; Change Case
  to sentence case, lower, upper, each word capitalised or toggled. Kept in DOCX, RTF,
  LaTeX and Markdown both ways; Word reads them as written.
- **Colour and highlight pickers**: a 40-swatch palette with Automatic / No Highlight
  and a hex box that accepts `f00`, `#FF0000` or `ff0000`. Text that leaves its colour
  automatic follows the theme, so it stays readable on the phosphor palettes.
- **Paragraph formatting**: left/centre/right/justify, line spacing, indent/outdent, first-line
  and hanging indents
- **Captions** (Insert ▸ Caption): Figure, Table, Equation or a label of your own, numbered
  1, a, A, i or I, above or below; each number counts itself, so adding or deleting one
  renumbers the rest. **Insert ▸ Table of Figures** lists a label's captions with their pages,
  always up to date. Word's own SEQ and TOC fields in DOCX and RTF, both ways.
- **Drop caps** (Insert ▸ Drop Capital): dropped or in the margin, any number of lines, its own
  font; Word's own drop caps in DOCX and RTF, both ways.
- **Sorting** (Table ▸ Sort): a table's rows or the selected paragraphs, by up to three keys as text,
  numbers or dates, in Word's order; a header row kept on top.
- **Odd and even headers** and a **different first page** (File ▸ Header and Footer), as Word's,
  in DOCX, RTF and LaTeX both ways.
- **Multilevel lists** (Format ▸ Numbering ▸ Multilevel List): Word's schemes (1. a. i., 1. 1.1. 1.1.1.,
  Article I. / Section 1.01, bullets) or your own from Define New (number style, format, start,
  positions, legal numbering, any symbol for a bullet); Restart, Continue and Set Numbering Value;
  named list styles; **numbered headings** (1 / 1.1, Chapter 1), shown in the contents, the
  navigation pane and cross-references. Word's own numbering in DOCX and RTF, both ways.
- **An index** (Insert ▸ Mark Index Entry, Alt+Shift+X; Insert ▸ Index): entries and subentries,
  cross-references ("See Fruit"), Mark All; marks are hidden text until formatting marks show
  them. The index is live, in Word's order and look (two balanced columns, or letter headings and
  right-aligned numbers). Word's own XE and INDEX fields in DOCX and RTF, both ways.
- **Formatting marks** (View ▸ Formatting Marks, Ctrl+Shift+8, ¶ on the toolbar): ¶, ·, →, ↵
  and ° over the text, never printed; and **hidden text** (Ctrl+Shift+H), which takes no room
  and never prints, shown underlined with dots while the marks are on. Kept in DOCX and RTF.
- **Styles of your own** (Format ▸ Style ▸ Styles): new from the selection, modify (font,
  paragraph, borders, next style, outline level), rename, delete, update to match; every
  paragraph in a style follows a change but keeps what was set on it directly. Heading 1 to 9
  built in. Kept in DOCX and RTF by name, and a Word document's own styles come in as yours.
- **The Paragraph dialog** (Format ▸ Paragraph ▸ Paragraph): alignment, indents (first-line
  and hanging), spacing before and after, and line spacing single, 1.5, double, at least or
  exactly a height, or any multiple; the line and page breaks; a preview. **Borders and
  shading** on any side, single, double, dotted or dashed, in any width and colour.
- **Tab stops and the ruler** (View ▸ Ruler, Format ▸ Paragraph ▸ Tabs): left, centre, right
  and decimal stops with dot, dash or line leaders, past which the half-inch defaults go on,
  as in Word; set, moved and cleared on the ruler, where the indents are dragged too. Kept
  in DOCX (with a style's stops) and RTF both ways; Word lays the text out in the same places.
- **Markdown** (Open, Save As, File ▸ Export as Markdown): CommonMark with GitHub's tables,
  strikethrough, footnotes and maths, and front matter for the properties. Headings,
  quotes, lists, emphasis, code (in Courier New), tables, pictures (saved beside the file),
  equations, notes and a table of contents as links; not fonts, colours or the page.
- **Mail merge** (Tools ▸ Mail Merge): a CSV list's columns become «fields» to put in
  the text and in headers and footers; a preview of each recipient's page; merge to one
  new document (a page each) or to one PDF per recipient, named by a field. Saved as
  DOCX or RTF the fields are Word's own MERGEFIELDs, and Word's are read back as «fields».
- **Templates** (File ▸ New from Template): Letter, Memo, Report, Essay, Résumé,
  Meeting Notes, and a whole 5e, DCC or Pathfinder adventure module to write over, with a picture of
  each first page; a new, untitled document with its
  first [placeholder] selected to type over. File ▸ Save as Template keeps your own
  (`.swdot`, in `%APPDATA%\SharpWriter\templates`, where Word `.dotx` files are offered
  too); opening a template file starts a new document from it.
- **Version history** (File ▸ Version History): every save as a #Writer document keeps a
  version in the file, with when, who and a comment; view one (read only), compare it with
  now as tracked changes, restore it (one undo step), or delete versions. Pictures are
  stored once however many versions show them. Other formats save the current text only.
- **Document properties** (File ▸ Properties): title, subject, author, keywords and a
  description; saving records when it was created and last saved, and by whom, and fills
  in the author. Kept in .swdoc, DOCX (core properties), RTF (`\info`), PDF metadata and
  LaTeX (hyperref), and read back from DOCX, RTF and LaTeX.
- **AutoCorrect** as you type, as in Word: curly quotes, em and en dashes, (c) © and the
  other symbols, ½ ¼ ¾, common slips (teh → the), a capital to begin a sentence,
  TWo INitial CApitals, lists begun by typing `1. ` or `* `, and typed web and e-mail
  addresses made links. Ctrl+Z straight after a
  correction gives back what you typed. **Tools ▸ AutoCorrect turns it all off and on**;
  Tools ▸ AutoCorrect Options turns each kind off and on and edits the replacement list.
- **Hyperlinks** (Insert ▸ Hyperlink, Ctrl+K): the text to show and the address, or a heading in the document to go to; on a link,
  edit or remove it. Shown blue and underlined; Ctrl+click follows it (web and e-mail
  addresses only, so a document cannot run anything), pointing at it says where it goes.
  Kept as Word's own hyperlinks in DOCX, HYPERLINK fields in RTF, `[text](address)` in
  Markdown, `\href` in LaTeX and clickable areas in PDF, and read back from all of them.
- **Keep with next and keep lines together** (Format ▸ Line and Page Breaks), as in Word: a
  heading never left at the foot of a page, a paragraph never split. The headings have both
  from their styles; kept in Word and RTF files.
- **Widow/orphan control**, on unless turned off, as in Word: a split paragraph keeps two
  lines at least on each side of the page break.
- **Dice roller** (Tools ▸ Dice Roller): any roll 5e or DCC calls for — `2d6+1`, `d%`,
  `4d6dl1`, advantage and disadvantage, every die from d2 to d100 with DCC's d3, d5, d7,
  d14, d16, d24 and d30, and a step up or down DCC's dice chain. Insert puts "13 (d24+2)"
  in the text; Ctrl+click a roll written in the text, "7 (2d6)", to roll it there.
- **Rich copy and paste:** a copy keeps its formatting in Word, mail and browsers (RTF and
  HTML on the clipboard), and a paste from Word keeps its own; Edit ▸ Paste Text Only
  takes just the words. **Paste Special** (Ctrl+Alt+V) lists the clipboard's forms by Word's
  names (formatted, RTF, unformatted, a picture); screenshots paste as pictures.
- **Split window** (View ▸ Split Window, Ctrl+Alt+S): two panes on one document, each with its own
  place, view and zoom; edits and undo shared.
- **Date fields** (Insert ▸ Date and Time, Alt+Shift+D, Alt+Shift+T): Word's formats, as text or
  kept up to date; Word's DATE, TIME, CREATEDATE and SAVEDATE fields in DOCX and RTF, both ways.
- **Watermarks** (Insert ▸ Watermark) and **page borders** (File ▸ Page Borders): words or a
  picture behind every page, sized as Word sizes its own, and a border round the page; Word's
  own in DOCX and RTF, both ways.
- **Line numbers** (Format ▸ Paragraph ▸ Line Numbers): down the margin as Word's, from any number,
  counting by any step, restarting each page or section or running on; a paragraph can be left out.
- **A thesaurus** (Tools ▸ Thesaurus, Shift+F7, or right-click ▸ Synonyms): WordNet's meanings
  and synonyms, put in the word's form ("ran": sped, hurried) and its capitals, as Word's.
- **Find and Replace as Word's**: its special characters (^p, ^t, ^#…) and wildcards, Match prefix
  and suffix, finding and replacing formatting, footnotes and endnotes searched too, and the
  found word's capitals kept in a replacement.
- **Tables as Word's** (Table menu): Convert Text to Table and back, AutoFit to contents or window,
  Word's 105 table styles with their options, and formulas (=SUM(ABOVE), cells, functions, number
  formats) worked out as Word works them; all Word's own in DOCX and RTF, both ways.
- **Envelopes and labels** (Tools ▸ Envelopes, Tools ▸ Labels): Word's envelope sizes, added before
  the letter as a page of its own or printed alone; sheets of Avery labels as a table of exact rows,
  a full page or one label; Word's own in DOCX and RTF, both ways.
- **Hyphenation** (Tools ▸ Hyphenation): long words broken at line ends by TeX's English patterns,
  as Word's automatic hyphenation; optional (Ctrl+-) and non-breaking (Ctrl+Shift+-) hyphens.
- **OpenDocument** (.odt): LibreOffice's format, opened and saved: styles, lists, tables, pictures,
  notes, comments, fields, sections, headers and footers; Word opens #Writer's and #Writer opens Word's.
- **Web pages** (.html, File ▸ Export as Web Page): HTML5 with a style sheet, linked contents and
  notes, equations drawn as SVG; a page saved as .html opens again in #Writer whole.
- **Citations and a bibliography** (Insert ▸ Citations and Bibliography): sources made as in
  Word, cited with their pages, and the bibliography in any of Word's styles (APA, Chicago, MLA,
  Harvard, IEEE, ISO 690, Turabian, GB7714), as Word writes each; Word's fields and sources in DOCX and RTF.
- **Cross-references** (Insert ▸ Cross-reference): "see Part 1: The Road on page 4, below" —
  a heading's words, the page it is on, or whether it is above or below, kept up to date as
  the document changes; Ctrl+click goes to the heading. Word's REF and PAGEREF fields in
  DOCX and RTF, `\pageref` in LaTeX, links in Markdown and PDF, all read back.
- **Symbols** (Insert ▸ Symbol): the 20 last used, by name, then More Symbols — every
  character Unicode names, by block or searched for by name (`arrow`, `em dash`), code
  (`U+2192`) or the character itself, in any font, Wingdings included. Insert leaves the
  picker open for the next. Alt+X turns a typed code into its character and back, as in
  Word. On the text screen, a box of DOS code page 437.
- **Format painter** (the brush on the toolbar, or Format ▸ Format Painter; `FMT` in the
  status bar): click it, then drag over text or click a word to give it the look at the
  caret; double-click it to keep painting until Esc. Ctrl+Shift+C / Ctrl+Shift+V copy and
  paste formatting, across documents. A bare caret or a whole paragraph brings the
  paragraph's formatting too. Tracked changes and comments are never painted over.
- **Named styles**: Normal, Title, Heading 1-3 and Quote, on the toolbar and under
  Format ▸ Style (Ctrl+Alt+1/2/3). Editing a style re-stamps every paragraph using it
  while keeping direct formatting inside them.
- **Navigation pane** (View ▸ Navigation Pane): the headings as a folding outline; click
  to go, the caret's heading highlighted as it moves; drag a heading to move its whole
  section, right-click or Alt+Shift+arrows to promote, demote or move it, each one undo
  step. A Navigation box on the text screen does the same.
- **Table of contents** (Insert ▸ Table of Contents): Heading 1–3 with dot leaders and
  page numbers, always up to date as headings change or move between pages; Ctrl+click
  an entry to go to it. It runs on over pages as it needs, and shows on the text screen too.
  Saved as Word's own TOC (DOCX, RTF), linked entries (PDF) or `\tableofcontents` (LaTeX),
  and read back from each. Paragraph styles are kept in DOCX and RTF, so headings are
  Word's headings.
- **Adventure writing** (File ▸ New Adventure, or Format ▸ Make This an Adventure): D&D 5e
  (SRD 5.2) module layout in two columns, with boxed read-aloud text, area headings,
  sidebars and DM notes. Boxes are Word's own borders and shading in DOCX and RTF,
  tcolorboxes in LaTeX, and drawn in PDF; every format reads an adventure back.
  **Stat blocks** in the 2024 layout (Adventure ▸ Insert Stat Block): edited in a dialog
  with a live preview, modifiers, saves, XP and proficiency bonus worked out, running on
  across columns, and kept whole in DOCX, RTF and LaTeX. **The SRD library**
  (Adventure ▸ SRD Library): search SRD 5.2.1's 330 monsters, 339 spells, 258 magic
  items and 15 conditions, and insert them, monsters as editable stat blocks, with the
  CC-BY credit added once. **The encounter builder** (Adventure ▸ Encounter Builder):
  the party and its monsters weighed against the 2024 XP budgets (Low, Moderate,
  High), live, then a DM note summing it up and any missing stat blocks inserted.
- **DCC RPG adventures** (File ▸ New Adventure ▸ DCC RPG): the black-and-white module
  look, Judge Notes, and DCC's one-paragraph stat lines ("Goblin (1d6): Init +1; Atk …;
  AL C."), edited in their own dialog and kept in every format. No DCC content is
  bundled, and DCC has no encounter builder.
- **Pathfinder adventures** (File ▸ New Adventure ▸ Pathfinder 1e, 2e Legacy or 2e
  Remaster): Paizo's module look, GM Notes, and each edition's stat block (first
  edition's Defense/Offense/Statistics; second edition's level, traits and ◆ ◆◆ ◆◆◆
  actions), written as text beside the block it makes. **The Reference Library** has
  each edition's open content: about 2,100, 1,300 and 1,400 creatures, with their spells,
  items and conditions, from Paizo's rulebooks only (OGL 1.0a, or ORC for the remaster),
  and the licence's whole text added to a document that uses it. **The encounter
  builder** uses each edition's budgets (Easy–Epic by party level; Trivial–Extreme by
  creature level).
- **Lists**: bulleted and numbered, nested with Tab/Shift+Tab. Numbering is derived from
  the document, so it can never go stale.
- **Pictures**: insert PNG/JPEG/GIF/BMP, resize by inches with an aspect lock. Inline
  pictures sit on the text baseline and wrap with it; the bytes are embedded so a
  `.swdoc` stays self-contained.
- **Text wrap around a picture**: float one left or right and text flows beside it —
  not just in its own paragraph but in every paragraph the picture crosses, as Word
  does. A floated picture is still a single character in the text, so selecting,
  deleting and undoing it work exactly as before. Click it to select it; right-click
  for size and wrapping. Wrapping is square, or tight (or through) to the picture's own
  outline, its transparent parts letting the text in. A picture floats inside a table
  cell too, wrapping the cell's text.
- **Equations** (Insert > Equation, Alt+=): write LaTeX — `\frac{a}{b}`, `\int_0^\infty`,
  matrices, cases, aligned lines — with a live typeset preview and a palette of
  structures and symbols. Inline in the text, or on a centred line of their own in
  display style. Typeset as TeX does (CSharpMath, Latin Modern Math), at the text's size
  and colour, sharp at any zoom and in print; double-click one to edit it. On the text
  screen an equation shows as its LaTeX between dollars, and copying one to another
  program gives its LaTeX. Equations export as vector maths in PDF, as real Word
  equations in DOCX (and Word's come back as LaTeX), and as pictures in RTF.
- **LaTeX documents**: File > Export as LaTeX writes a complete, compilable .tex (pdfLaTeX,
  XeLaTeX or LuaLaTeX) with its pictures beside it — headings as `\section*`, lists, tables
  with merged cells, equations, page setup, columns, headers and footers. Opening a .tex
  reads the common subset back, and keeps anything it cannot place as visible LaTeX.
- **Footnotes and endnotes** (Insert > Footnote, Ctrl+Alt+F; Insert > Endnote, Ctrl+Alt+D):
  a note has its own formatted paragraphs, edited in a small editor of its own;
  double-click a reference to change it. Footnotes are numbered 1, 2, 3 and endnotes i, ii,
  iii, renumbering as notes come and go. Footnotes sit at the foot of their page, with room
  kept for them, and endnotes follow the text. They go to and come back from DOCX (Word's
  own notes), RTF and LaTeX; in PDF they are where the page view puts them.
- **Tracked changes** (Review ▸ Track Changes, Ctrl+Shift+E; `TRK` in the status bar):
  - insertions are underlined and deletions struck through, in each author's colour, with
    a bar beside every changed line;
  - Next/Previous Change, Accept/Reject (this one, the selection's, or all), each one undo step;
  - Show All Markup, Final or Original.
  Changes are marked with Tools ▸ User Name (the Windows name by default).
- **Comments** (Review ▸ New Comment, Ctrl+Alt+M): on the selection or the word at the caret,
  shaded yellow. They are listed in a pane down the right with replies, Edit, Resolve and
  Delete; on the text screen, in a Comments box. Changes and comments go to and come back
  from DOCX and RTF as Word's own, replies and resolved ones included. PDF, LaTeX and plain
  text get the final text.
- **Tables**: insert with a sized preview, Tab between cells (tabbing off the end adds a
  row), insert/delete rows and columns, header rows with shading, borders. Merge any
  block of cells, and split a cell into rows × columns as Word does. Rows stay whole
  across a page break — as do rows a merged cell ties together — and tables export as
  real tables in PDF, DOCX and RTF, merges included.
- **Nested tables**: with the caret in a cell, Insert Table puts a table inside it, to any
  depth; table commands act on the innermost. Kept in DOCX and RTF both ways, and in PDF.
- **Undo/redo that restores formatting**, not just text, with consecutive typing
  coalesced into one step
- File: New, Open, Save, Save As — with a Save / Don't Save / Cancel prompt
  before anything discards unsaved work — plus a **recent-files list** of the last ten,
  which hides files that have since been deleted and tells two same-named files apart
  by their folder
- **Autosave and crash recovery**: a snapshot every 30 seconds while the document is
  dirty, offered back on the next launch with Recover / Discard / Keep for Later.
  Snapshots are ordinary `.swdoc` files, so a missed prompt is still recoverable by hand.
- **Native `.swdoc` format** that round-trips formatting; `.txt` still available
- **Opens Word documents (.docx) and RTF** with their formatting — resolved through Word's
  styles and theme fonts — lists, tables, pictures (floated ones too) and headers. Save
  writes back in the same format, after asking once whether to keep a format that cannot
  hold everything. Word 97-2003 `.doc` files are refused with a reason.
- `SharpWriter.exe <file>` opens that file, which is how Windows opens a double-clicked or
  Open With document.
- Export: PDF, DOCX (Open XML SDK), RTF — all carrying formatting through. The PDF is the
  page view itself, as Print Preview shows it: real text in its own fonts (cut down to the
  characters used), vector maths and lines, the contents linked to its headings and the
  headings as bookmarks
- Edit: Cut, Copy, Paste, Select All. Copying inside the app keeps formatting;
  pasting from elsewhere takes the formatting at the caret.
- **Several documents**, each in a tab (Ctrl+N, or open a file): Ctrl+Tab and
  Ctrl+Shift+Tab move between them, Ctrl+W closes one, and the Window menu lists them.
  A dot marks an unsaved tab; closing asks about each. On the text screen the status
  line says "Doc 2/3" instead. **Move to New Window** (Window menu, or right-click a
  tab) takes a document, undo history and all, into a window of its own; each window's
  Window menu lists the others' documents too.
- **Find and Replace**: modeless dialog, find next/previous, replace, replace all,
  match case, whole word, wrap-around, live "Match 3 of 12" readout. Replace All is
  one undo step and preserves the formatting around each match. **Regular expressions**
  (.NET): `^`/`$` are a paragraph's start and end, `\n` in a pattern finds a paragraph
  mark, and the replacement can use `$1`, `${name}`, `\t` and `\n`. A broken pattern
  says what is wrong as you type it.
- **Page layout**: paper size, orientation and margins, with a Page Setup dialog and a
  live thumbnail. A page view shows real sheets with margin guides; pagination breaks
  between lines, so a long paragraph splits across the boundary.
- **Sections** (Insert > Section Break: next page, continuous, odd page or even page): each section has its
  own page size, orientation, margins, header and footer, or the previous section's.
  The page is saved with the document; the preference is only the default for new
  ones. DOCX, RTF and PDF keep the sections.
- **Newspaper columns** (Page Setup > Columns), per section: text runs down each column
  in turn, and a section before a continuous break has its columns balanced, with a line
  between them if asked. Two columns can be unequal: a narrow one left or right. Kept in DOCX, RTF and PDF.
- **Line breaks** (Shift+Enter): a new line within the paragraph, so a list item stays one
  item. Read from and written to Word's files.
- **Page and column breaks** (Insert > Page Break, Ctrl+Enter; Column Break,
  Ctrl+Shift+Enter). Backspace straight after one takes it away. Kept in DOCX, RTF and PDF,
  and read from Word's files.
- **Headers and footers**: three slots each (left/centre/right) with page-number, total,
  date, time and document-name fields, and a switch to suppress them on a title page.
  A section can restart its page numbers at any number, or carry on from the last, and
  write them as figures, roman numerals or letters.
  DOCX and RTF get live field codes, so page numbers stay correct after editing there.
- **Spell check**: red squiggles, right-click suggestions, Ignore and Add to Dictionary.
  It ships no dictionary — on Windows it uses the operating system's, so it follows your
  installed languages and your own custom words.
- **Print preview** with page navigation, fit-page/fit-width and zoom
- **Printing** with printer selection, page range (all, odd or even), copies and collation,
  two-sided, colour or greyscale, 1–6 pages per sheet, scale (actual, fit, or a percentage),
  and the printer's own Properties dialog for trays, quality and the rest (Windows). Pages
  go to the printer as vectors (XPS): text as text, drawn at the printer's own resolution,
  from the same layout as the screen; "Microsoft Print to PDF" makes a PDF with real text
- View: draft or page layout, toggle toolbar/status bar, zoom in/out/reset,
  fit width, fit page
- **Go To** (Ctrl+G): jump to a line or a page, with the valid range shown
- **Overtype**: Insert toggles it, `OVR` appears in the status bar, and the caret
  becomes a translucent block as wide as the character about to be replaced
- Word Count dialog (whole document or selection)
- Status bar: live word count, page, `Ln n, Col n` with selection length, `OVR`, and a
  zoom readout that opens 50–200% presets plus Fit Width and Fit Page
- Five themes: Modern, Modern Dark, DOS Blue (CGA's sixteen colours), Amber Phosphor
  and Green Phosphor (every colour a shade of the phosphor), plus **Match Windows**,
  which follows Windows' light or dark setting as it changes. Modern Dark has a dark
  page, with the document's colours turned for it on screen only (navy shows light
  blue; printing and export are unchanged); View > Theme > White Page in Dark Mode
  keeps the page white under the dark chrome. Four more are **experimental (beta)**,
  under View > Theme > Experimental: Classic Mac (one bit), NeXT Greyscale (four greys),
  Atari ST (GEM's four colours) and Amiga Workbench (1.3's four). Document colours
  show as the nearest each machine had. The retro themes add a CRT:
  scanlines, glow, darkened corners and, in text mode, curved glass. View > CRT
  Effects turns it off.
- **User manual**: Help ▸ User Manual opens the PDF manual, installed beside the
  program and in the Start menu
- **Function-key bar**: F1–F10 along the bottom, on four layers — hold Shift, Ctrl or
  Alt and the legend shows that layer. F1 opens a keyboard reference.
- **Keyboard-driven menus**: every item has its own access key; F10 opens the menu bar
  without Alt
- **Text mode** (View > Text Mode, or F6): the window becomes an 80×25 character
  screen — menu bar, document, status line and function-key legend on one grid of cells,
  in the theme's sixteen CGA colours or as a monochrome monitor. Text wraps at the
  page's real line length (10 characters to the inch), page breaks fall every 54 lines,
  bold is bright and italic a colour, and the menus are the real ones drawn in boxes.
  Every dialog — Find, the file dialogs, Page Setup, Print and the rest — is a
  text-mode box too; only Print Preview switches to graphics. Editing, undo, Find and
  every keymap work exactly as in the other views.
- **Keymaps**: Standard, Emacs or WordStar (Tools > Keyboard, or Ctrl+F7). WordStar
  has the cursor diamond, ^Q quick moves, ^K blocks that stay marked while you move,
  and place markers that follow the text as it is edited.
- **Typewriter sounds** (Tools > Typewriter Sounds, off by default): key strikes, the
  space bar, backspace, the carriage return, and the margin bell eight characters
  before the end of a line — synthesised, never recorded. Windows only.
- Preferences persist to `%APPDATA%\SharpWriter\settings.json`, or wherever
  `SHARPWRITER_DATA_DIR` points

## Known Limitations

- **No IME support.** Western keyboards and dead keys work; CJK composition does not.
- **Opening a very long document is quick** (about a sixth of a second for 400 pages):
  its first layout formats the lines on every core, and the app is compiled ahead
  (ReadyToRun). After that, typing re-formats only the paragraph changed, and only
  what is near the screen is drawn.
- **"Line" means paragraph.** Go To, the status bar's `Ln` readout and the word-count
  dialog all count paragraphs, not wrapped visual lines. Word counts visual lines; ours
  agree with each other instead, which is what makes Go To trustworthy.
- **Through wrapping works as tight does**, and a picture's outline comes from its
  transparency alone: a picture with none wraps square. A table meeting a float goes
  beside it, narrowed to the room there, or below it when the room is under an inch or a
  third of the column.
- **A floated picture in DOCX and RTF** is a real float, square, tight or through, with
  the outline as Word's wrap polygon; Word may wrap it a little differently. PDF is the
  page view, so it wraps as the editor does.
- **Spell check is Windows-only**, because it borrows the OS dictionaries rather than
  bundling one. Elsewhere the menu item says so rather than doing nothing. A Hunspell
  backend can sit behind `ISpellCheckProvider` where the user supplies `.aff`/`.dic`.
- **Printing is Windows-only.** It renders pages with the editor's own layout and hands
  them to `System.Drawing.Printing`, which is Windows-only on .NET 8. Other platforms
  fall back to opening a PDF in the system viewer.
- **Printing falls back to a 300dpi image of each page** when a document's sections differ
  in paper or orientation (one print ticket cannot change them mid-job), or a printer
  cannot take XPS; the Print dialog's "Print each page as an image" asks for it.
- **Importing keeps what the model can hold.** Opening a `.docx` brings a text box's
  or shape's text in as boxed paragraphs after the one that anchors it, not floating
  where Word drew it; a chart is a placeholder, "[Chart: name]"; EMF, WMF and TIFF
  pictures are drawn by Windows on reading (elsewhere they are placeholders, as is SVG).
  Tracked formatting changes are left out, and headers and footers keep their text only.
  Word 97-2003 `.doc` files are refused.
- **Fonts a document names but Windows lacks** are looked for in Office's cloud-font
  cache (Aptos, Word's font since 2023, lives there); without Office, another font
  stands in and the pages run a little longer.
- **Only text edits are tracked.** Typing, deleting, pasting and Replace All are tracked;
  formatting, table changes and inserted objects are made untracked.
- **Table rows break across pages only when they must.** A row, or rows a merged cell
  ties together, moves to the next page whole if it fits there; only one taller than a
  whole page runs on across pages. Header rows (Table > Header Row, from the top
  down to the caret's row) are repeated at the top of each page the table continues onto,
  unless a merged cell ties the last of them to the rows below.

## Third-Party Content

`THIRD-PARTY-NOTICES.txt` gathers these, and is installed beside the program.

`SharpWriter/Assets/unicode-names.txt.gz`, the symbol picker's character names and blocks, is made by `tools/unicode` from the Unicode Character Database 18.0.0, under the Unicode License V3 (its full text is in `THIRD-PARTY-NOTICES.txt`). Copyright © 1991-2026 Unicode, Inc.

`SharpWriter/Assets/srd-5.2.1.json`, the SRD library's data, is made from the System Reference Document 5.2.1 by `tools/srd`.

This work includes material from the System Reference Document 5.2.1 ("SRD 5.2.1") by Wizards of the Coast LLC, available at https://www.dndbeyond.com/srd. The SRD 5.2.1 is licensed under the Creative Commons Attribution 4.0 International License, available at https://creativecommons.org/licenses/by/4.0/legalcode.

## Architecture

- **UI Framework**: Avalonia 11.1 (cross-platform XAML UI)
- **Document model**: `Model/TextDocument` — paragraphs of formatted runs. Offsets are
  absolute and count a paragraph break as one character, so they index the plain text
  directly and search/counting need no second coordinate system.
- **Editor**: `DocumentEditor`, a custom control that formats a paragraph one visual
  line at a time with `TextFormatter.FormatLine` and places each line as it goes. Layout
  and arrangement are a single interleaved pass, because a line's width depends on where
  it lands once a picture can be floated into the column.
- **Undo**: every edit is `Replace(start, length, fragment)` returning what it
  displaced, so each one is exactly invertible
- **PDF Export**: the editor's pages recorded as Skia drawing commands into SkiaSharp's PDF writer (`PdfExporter`), then each font cut down to its glyphs (`Pdf/`) · **DOCX**: DocumentFormat.OpenXml · **RTF**: custom converter
- **Equations**: CSharpMath 0.5.1 (MIT), with the Latin Modern Math font it carries (GUST Font License), drawn through SkiaSharp

Theme brushes live in `Application.Resources` (see `App.axaml`) and are swapped at
runtime by `MainWindow.ApplyTheme`, so dialogs follow the palette automatically. The
theme deliberately does *not* set the editor font any more — fonts belong to the
document's runs. Runs that leave their colour empty follow the palette, which is what
keeps unstyled text readable on every theme.

### A note on keyboard shortcuts

Avalonia's `MenuItem.InputGesture` only *renders* the accelerator text — it registers
no binding. Every shortcut is therefore dispatched from `MainWindow.OnKeyDown`, which
runs in the bubble phase so the editor's own bindings and the emacs or WordStar keymap
get the key first. Function keys are the exception: they are caught tunnelling in at the
window, so they work wherever focus is.

Two gaps in Avalonia 11.1's menus are filled by `MenuKeyboard`: it has no F10 handling,
and with a menu open it matches a letter against the first access key registered
anywhere under the menu bar, so a top-level header could win over the open menu's own
item.
