<!--
  The #Writer user manual. Build the PDF with:  dotnet run --project tools/manual
  The dialect is described in tools/manual/Markdown.cs. [[Ctrl+S]] is a key,
  @ref(id) a cross-reference, ![Caption](shot:name) a screenshot, and a line
  starting @ a table made from the app itself.
-->

# Welcome {#welcome}

#Writer is a word processor in the spirit of Microsoft Word for Windows 1.1a, rebuilt for today. It writes proper documents (styles, tables, pictures, equations, footnotes, sections and columns) and reads and writes Word's own files. It also keeps the character of the early 1990s: an F-key bar along the bottom, every menu reachable from the keyboard, an 80 × 25 text screen, phosphor and CGA themes, and WordStar and Emacs keys for those whose fingers remember them.

This manual explains everything #Writer does, with the keys for it. You can read it straight through, but each chapter also stands on its own. To open it from #Writer, choose **Help ▸ User Manual**; it is also in the Start menu, as **#Writer User Manual**.

## How this manual is written

- Menu commands are written **File ▸ Save As**: open the File menu, then choose Save As.
- Keys look like [[Ctrl+S]]. Hold the first key, press the second, then let go of both. [[Ctrl+Shift+Tab]] means holding Ctrl and Shift together while you press Tab.
- Text you type, and names you will see on screen, look like `this`.
- Boxes like the one below carry tips and warnings.

> **Tip:** Press [[F1]] at any time for a keyboard reference, made from the same tables that drive the keys. It always matches the keymap you are using.

## What #Writer can do

- **Write and format:** fonts, sizes, bold, italic, underlines of every kind, strikethrough, superscript and subscript, small and all capitals, colours and highlighting; paragraph alignment, spacing and indents; named styles; bulleted and numbered lists; a format painter to copy one look onto other text; every Unicode symbol, found by name; AutoCorrect as you type, which you can turn off.
- **Build documents:** tables (merged cells, header rows, tables inside tables), pictures with text wrapped round them, mathematical equations, footnotes and endnotes.
- **Lay out pages:** paper size, margins and orientation, sections with their own page settings, newspaper columns, headers and footers with page numbers.
- **Work with other programs:** open and save Word documents (.docx), Rich Text (.rtf), OpenDocument (.odt), LaTeX and Markdown; export PDF.
- **Find and replace:** with whole words, matching case, regular expressions, Word's wildcards and special characters, formatting, and through footnotes and endnotes.
- **Start and send:** templates for letters, reports and the rest; mail merge from a spreadsheet to letters or PDFs; document properties carried into every format.
- **Review:** track changes, accept or reject them, and write comments and replies, all kept in Word's own files.
- **Keep your work safe:** undo for everything, an automatic snapshot every 30 seconds, and recovery after a crash.
- **Work several documents at once:** in tabs, or in separate windows.
- **Print:** two-sided, several pages to a sheet, any scale, with a preview.
- **Choose a look:** modern light and dark, DOS blue, amber and green phosphor, and four experimental themes after classic computers.

# Getting started {#getting-started}

## Installing

#Writer comes as a single setup program, `SharpWriter-0.5.0.0-setup.exe` or similar. Run it and follow the steps.

- **Who it is for:** you can install for yourself alone (no administrator rights needed) or for everyone who uses the computer.
- **What it needs:** the .NET 8 Runtime, or a later one.
- **What it sets up:** a Start menu entry, `.swdoc` files opening in #Writer, and #Writer under **Open with** for `.docx`, `.rtf` and `.odt` files.
- **Removing it:** use Windows' **Installed apps**. You are asked before your settings are removed.

> **Note:** The current installer is not yet signed with a commercial certificate, so Windows SmartScreen may warn that it does not recognise the publisher. Choose **More info ▸ Run anyway** to continue.

## Starting #Writer

Start #Writer from the Start menu, or double-click a document. A document you double-click, or open with **Open with ▸ #Writer**, opens straight away. From a command prompt, `SharpWriter.exe report.docx` does the same.

A new window opens with an empty document called `Document1`, in the font, size, theme and view you used last time.

## Your first document

1. Type. Text wraps at the right margin by itself; press [[Enter]] only to start a new paragraph.
2. Select a word by double-clicking it, and press [[Ctrl+B]] to make it bold.
3. Choose **Heading 1** from the style box at the left of the toolbar to turn a line into a heading.
4. Press [[Ctrl+S]] to save. The first time, you are asked for a name and a place. #Writer's own format, `.swdoc`, keeps everything.
5. Press [[Ctrl+P]] to print, or use **File ▸ Export as PDF** to make a PDF.

## Where #Writer keeps its settings

Your settings (theme, font, view, toolbar, window position, recent files and so on) are saved when you close #Writer and restored when you start it. They live in `%APPDATA%\SharpWriter`:

| File | What it holds |
|---|---|
| `settings.json` | Your settings |
| `dictionary.txt` | Words you added to the dictionary, one per line |
| `recovery\` | Crash snapshots of unsaved documents (see @ref(autosave)) |
| `templates\` | Your templates, from File ▸ Save as Template (see @ref(templates)) |

To keep everything somewhere else, set the environment variable `SHARPWRITER_DATA_DIR` to a folder before starting #Writer.

# The window {#window}

![The #Writer window, in page layout view](shot:window-page)

From top to bottom, the window has:

- **The title bar:** the document's name, with `*` in front while it has unsaved changes.
- **The menu bar:** File, Edit, View, Insert, Format, Tools, Table, Window and Help. Every command is in a menu, and every menu item has its own underlined letter (see @ref(menus-by-keyboard)).
- **The toolbar:** the commands used most, described below.
- **The tab strip:** once more than one document is open, a tab for each (see @ref(tabs)).
- **The document:** the page, or the text in draft view.
- **The function-key bar:** what [[F1]] to [[F10]] do. Hold [[Shift]], [[Ctrl]] or [[Alt]] and the bar shows that layer instead (see @ref(function-keys)).
- **The status bar:** messages on the left; word count, page, position and zoom on the right.

## The toolbar

| Button | What it does |
|---|---|
| New, Open, Save | Start a new document in a tab of its own; open a file; save |
| Cut, Copy, Paste | The clipboard (see @ref(clipboard)) |
| Brush | The format painter: copy formatting from one place to another (see @ref(format-painter)) |
| Undo, Redo | Take back the last change, or put it back |
| Style box | The paragraph style at the caret; choose one to apply it |
| Font and size | The font and size at the caret; choose to change the selection |
| **B**, *I*, U, S | Bold, italic, underline, strikethrough |
| Text colour, Highlight | The colour bar under each shows the colour at the caret; click for the palette |
| Alignment | Left, centre, right, justified |
| Bullets, Numbering | Turn the paragraph into a list item, or back |
| Find | Find and Replace |

The toolbar always shows the formatting at the caret: move the caret into bold text and **B** lights up. With nothing selected, clicking **B** turns bold on for whatever you type next.

**View ▸ Toolbar** hides or shows the toolbar; **View ▸ Status Bar** and **View ▸ Function Key Bar** do the same for those.

## The status bar

| Readout | Meaning |
|---|---|
| Message | What the last command did, such as `Saved report.swdoc` |
| `FMT` | The format painter is armed (see @ref(format-painter)) |
| `TRK` | Changes are being tracked (see @ref(review)) |
| `OVR` | Overtype is on (see @ref(overtype)) |
| Keymap | `EMACS` or `WS` (WordStar) when one of those keymaps is on |
| `97 words` | Words in the document (counted a moment after you stop typing) |
| `Page 2 of 5` | The page the caret is on; `Sec 2/3` when the document has sections |
| `Ln 4, Col 12` | Paragraph and position of the caret; with a selection, its length too |
| `100%` | The zoom. Click it for 50% to 200%, Fit Width and Fit Page |

# Documents and files {#files}

## New, Open and Save {#new-open-save}

- **File ▸ New** ([[Ctrl+N]]) starts a new, empty document in a tab of its own: `Document2`, `Document3` and so on.
- **File ▸ Open** ([[Ctrl+O]]) opens a file. If the document in front is new, empty and untouched, the file goes there; otherwise it opens in a new tab. A file that is already open is brought to the front instead of being opened twice.
- **File ▸ Save** ([[Ctrl+S]]) saves the document to its file, in that file's own format. A document that has never been saved asks for a name first.
- **File ▸ Save As** ([[Ctrl+Shift+S]]) saves under a new name or in another format, chosen by the file type in the dialog.
- **File ▸ Recent Files** lists the last ten files you opened or saved. Files that no longer exist are left off, and two files with the same name are told apart by their folder. **Clear List** empties it.

## Version history {#versions}

A #Writer document carries its own history. **Each time you save it as a #Writer document (`.swdoc`)**, the document as it is then is kept in the file as a version, with the date, your name (from Tools ▸ User Name) and any comment. A save with nothing changed since the last one adds no version. Word, Rich Text and the other formats save the current text only.

**File ▸ Version History** lists the versions, newest first.

![The Version History window](shot:dialog-versions 70%)

- **View** opens a version in a tab of its own, to read or copy from. It is read only: typing in it does nothing, and the status bar says why.
- **Compare with Current** opens a read-only tab showing what has changed since that version: what was taken out struck through, what was put in underlined, as tracked changes are shown. A paragraph that changed is compared word by word. Changes of formatting alone are not shown.
- **Restore** makes a version the document's text again, with its styles and page. It is one undo step, so [[Ctrl+Z]] takes it back, and the next save keeps the restored text as a new version, so nothing is lost.
- **Delete** takes the selected versions out of the history. They are gone from the file when it is next saved, and still there if you close it without saving. Delete old versions before sending a document to someone, if you would rather they did not see them.
- **Save Now**, with a **Comment**, saves the document and records the version with that comment, such as "sent to the editor".
- **The file grows** with each version, but each is stored compressed, and a picture shown in several versions is stored once.

## The formats #Writer reads and writes {#formats}

| Format | Open | Save | Notes |
|---|---|---|---|
| #Writer document (`.swdoc`) | Yes | Yes | Keeps everything. The best choice for your own work |
| Word document (`.docx`) | Yes | Yes | Formatting, styles, lists, tables, pictures, equations, notes, sections, headers and footers |
| Rich Text (`.rtf`) | Yes | Yes | Much the same as Word; equations become pictures that #Writer can read back as equations |
| OpenDocument Text (`.odt`) | Yes | Yes | LibreOffice's and OpenOffice's format, and Word's too: formatting, styles, lists, tables, pictures, notes, comments, sections, headers and footers |
| LaTeX (`.tex`, `.ltx`) | Yes | Yes | The common subset; anything it cannot place is kept as visible LaTeX |
| Markdown (`.md`) | Yes | Yes | Headings, lists, emphasis, tables, pictures, equations and notes; not fonts, colours or the page (see below) |
| Web page (`.html`) | Its own | Yes | A page for any browser, its styles as a style sheet; one #Writer saved opens again whole, another program's as its text |
| Plain text (`.txt`, and anything else) | Yes | Yes | Text only |
| PDF | No | Export | See @ref(exporting) |
| Word 97–2003 (`.doc`) | No | No | Refused with a reason; save it as `.docx` in Word first |

What decides how a file is read is what is inside it, not its name: Word has long saved Rich Text with a `.doc` name, and #Writer reads it as Rich Text.

### Markdown

Markdown is the plain-text format of README files, wikis and many note-taking programs. #Writer reads and writes it as GitHub does (CommonMark, with tables, strikethrough, footnotes and `$`maths`$`):

- **Kept:** headings (a Title becomes `#` and the headings beneath it `##` onwards), quotes, bulleted and numbered lists, bold, italic, strikethrough, underline, superscript and subscript (as `<sup>` and `<sub>`), line breaks, tables, pictures (saved in a folder beside the file, named after it, such as `Notes-images`), equations, footnotes, a table of contents (as links to the headings), and the document's properties (as front matter at the top).
- **Code:** text in Courier New is written as `code`, and a paragraph all in Courier New as a code block; Markdown's code comes back in Courier New.
- **Not kept:** fonts, sizes, colours, highlighting, alignment, spacing, page setup, headers and footers, and columns: Markdown has no way to say them. Tracked changes are saved as the final text, and comments not at all.
- Opening Markdown, links keep their text, and HTML is dropped except for underlining and line breaks.

**File ▸ Export as Markdown** writes a copy and leaves the document as it is.

### Web pages

Saving as a `.html` file (or **File ▸ Export as Web Page**) makes a page any browser shows as the document looks: its styles as a style sheet, headings with links to them from a table of contents, lists, tables (tables in tables too), pictures in the page, equations drawn, footnotes and endnotes linked to where they stand and back, links, page breaks and boxes, and the page's size and margins for printing it. Its title, author, description and keywords go in the page's head. Hidden text and comments are left out, tracked changes saved as they stand, and headers and footers belong to printed pages, not to a web page.

A page **saved** as `.html` also keeps the whole document inside it, unseen, as Word's web pages keep theirs, so #Writer opens it again exactly as it was. **Export as Web Page** leaves that out, for a page to put on the web (Word calls it "filtered"). A page from another program opens as its text.

### OpenDocument

OpenDocument Text (`.odt`) is the format of LibreOffice and OpenOffice, which Word opens and saves too. #Writer reads and writes it as LibreOffice does: the styles, headings, lettering, paragraphs and their spacing, lists, tables (merged cells, tables in tables), pictures, footnotes and endnotes, links, comments, captions' numbers, index entries, date fields, the page, its headers and footers, sections and line numbering. Equations are saved as pictures, which #Writer reads back as equations; a table of contents, a stat block and an index are saved as their words. Tracked changes are saved as they stand. **File ▸ Export as OpenDocument** writes a copy and leaves the document as it is.

### Saving back to Word, Rich Text, OpenDocument, a web page, LaTeX or Markdown

The first time you save a document back to a `.docx`, `.rtf`, `.odt`, `.html`, `.tex` or `.md` file, #Writer asks whether to keep that format, because these formats cannot hold quite everything a `.swdoc` can. You can:

- **Keep the format:** save as `.docx` (or `.rtf`, `.odt`, `.tex`). You are not asked again for this document.
- **Save as #Writer:** go to Save As with the same name and a `.swdoc` ending.
- **Cancel:** leave the file as it was.

## Templates {#templates}

A template is a document to start from. **File ▸ New from Template** shows #Writer's own, and yours, with a picture of each one's first page:

| Template | What it is |
|---|---|
| Blank Document | An empty page, as **File ▸ New** makes |
| Letter | A block-style letter: your address, the date, theirs, the greeting and the closing |
| Memo | To, From, Date and Subject lines, then the memo |
| Report | A title, a table of contents, and sections to fill in |
| Essay | Double-spaced, with your name and the page number in the header |
| Résumé | Experience, education and skills on one page |
| Meeting Notes | An agenda, notes, and a table of actions with who and by when |
| 5e Adventure | A whole D&D 5e module to write over, in two columns: introduction, background, synopsis, hooks, keyed areas with boxed text and DM notes, a stat block, treasure and the ending (see @ref(adventure)) |
| DCC Adventure | A whole DCC RPG module to write over, in two columns: the player start, keyed areas with judge's notes, a stat line, a sidebar, and an appendix (see @ref(dcc)) |
| Pathfinder 1e Adventure, Pathfinder 2e Adventure (Legacy), (Remaster) | A whole Pathfinder module to write over, in two columns: background and summary, getting started, keyed areas with boxed text and GM notes, a stat block in its edition's form, treasure and rewards (see @ref(pathfinder)) |

Choose one and click **Create** (or double-click it). It opens as a new, untitled document, so the template itself never changes. The text to replace is in [square brackets], and the first is already selected: just type. Select each of the others in turn, or use Find for `[`.

**Your own templates.** Make a document the way you want new ones to start, with its styles, page setup, header and footer and any text, then choose **File ▸ Save as Template** and give it a name. It appears under **Yours** in New from Template. Select one there and click **Delete Template** to remove it; #Writer asks first. A Word template (`.dotx`) put in the same folder is offered too.

Opening a template file (`.swdot`, or Word's `.dotx`) with **File ▸ Open** starts a new document from it, as Word does.

![File ▸ New from Template](shot:dialog-templates 60%)

## Document properties {#properties}

**File ▸ Properties** holds what a document says about itself: its **title**, **subject**, **author**, **keywords** and a **description**. They are not part of the text, and do not print, but other programs show them: Windows Explorer, Word's File ▸ Info, and a PDF reader's Document Properties.

Saving fills in the rest. It records when the document was first saved and when last, and who saved it, using your User Name (see @ref(review)). If the document has no author yet, the first save puts in your name, as Word does.

The properties are kept in every format that has a place for them: #Writer's own, Word, Rich Text (all of them); PDF (title, author, subject and keywords); and LaTeX, which passes title, author, subject and keywords on to the PDF it makes. Opening a Word, Rich Text or LaTeX file reads them back. Changing them is not undone with [[Ctrl+Z]], but it does count as a change to save.

![File ▸ Properties](shot:dialog-properties 50%)

## Autosave and crash recovery {#autosave}

While a document has unsaved changes, #Writer takes a snapshot of it every 30 seconds. Saving the document, or closing #Writer normally, removes its snapshot.

If #Writer closes unexpectedly, the next start offers your work back:

- **Recover:** reopens each unsaved document, each in its own tab, marked as unsaved. Save them as usual; a recovered document still knows the file it came from.
- **Discard:** throws the snapshots away.
- **Keep for Later:** leaves them, and asks again next time.

> **Tip:** Snapshots are ordinary `.swdoc` files in `%APPDATA%\SharpWriter\recovery`, so you can open one by hand if you ever need to.

## Several documents at once {#tabs}

Every document you open or start has its own tab. Once there are two, the tab strip appears under the toolbar.

![Three documents in tabs. The dot marks one with unsaved changes](shot:tabs)

- Click a tab to bring its document to the front. Its tooltip shows the full path.
- A **dot** after the name means unsaved changes.
- Click a tab's **×**, or middle-click the tab, to close it. Right-click a tab for **Close** and **Move to New Window**.
- **+** at the right starts a new document.
- [[Ctrl+Tab]] and [[Ctrl+Shift+Tab]] step forward and back through the documents.
- [[Ctrl+W]] closes the document in front. (In the Emacs keymap [[Ctrl+W]] is Emacs's own; use **Window ▸ Close Document** instead.)

Each document keeps its own undo history, its own place and its own file. Theme, zoom and view are shared by all the documents in a window.

### The Window menu

**Window** lists **Next Document**, **Previous Document**, **Close Document** and **Move to New Window**, then every open document by number, the front one ticked and an unsaved one starred. Choose one, or press its number while the menu is open. Documents in other #Writer windows are listed too, after this window's own, and choosing one brings that window forward.

### Move to New Window

**Window ▸ Move to New Window**, or right-click a tab, takes the document into a new window of its own, a little below and to the right. It keeps everything: its unsaved changes, its undo history, even its crash snapshot. The only document in a window cannot be moved, since that would leave the window empty.

## Closing

- Closing a document with unsaved changes asks **Save**, **Don't Save** or **Cancel** first.
- Closing the last document in a window leaves a new, empty one, so the window is never empty.
- Closing a window (or **File ▸ Exit**, [[Alt+F4]]) asks about each unsaved document in turn. Cancel on any of them keeps the window open.
- #Writer itself ends when its last window closes.

# Typing and editing {#editing}

## Moving around

| Keys | Move to |
|---|---|
| [[Left]] / [[Right]] | The previous or next character |
| [[Ctrl+Left]] / [[Ctrl+Right]] | The previous or next word |
| [[Up]] / [[Down]] | The line above or below |
| [[Home]] / [[End]] | The start or end of the line |
| [[Ctrl+Home]] / [[Ctrl+End]] | The start or end of the document |
| [[PgUp]] / [[PgDn]] | A screen up or down |
| [[Ctrl+G]] or [[F4]] | Go To: a paragraph or page by number (see below) |

Hold [[Shift]] with any of these to select as you move.

## Selecting with the mouse

- **Click** to place the caret; **drag** to select.
- **Shift+click** extends the selection to where you click.
- **Double-click** a word to select it.
- **Triple-click** to select the whole paragraph.
- [[Ctrl+A]] selects the whole document.

## Typing, deleting and overtype {#overtype}

- [[Backspace]] deletes the character before the caret, [[Delete]] the one after. With a selection, either deletes the selection.
- [[Ctrl+Backspace]] and [[Ctrl+Delete]] delete a word at a time.
- [[Insert]] turns **overtype** on and off. In overtype, what you type replaces the character to the right; the caret becomes a block as wide as that character, and `OVR` shows in the status bar. Overtype never swallows the end of a paragraph.

## Breaks

| Keys | What it makes |
|---|---|
| [[Enter]] | A new paragraph |
| [[Shift+Enter]] | A new line in the same paragraph, so a list item stays one item |
| [[Ctrl+Enter]] | A page break: the next paragraph starts a new page |
| [[Ctrl+Shift+Enter]] | A column break: the text goes on in the next column |

[[Backspace]] straight after a page or column break takes the break away, and nothing else. A page break at the very start of a document leaves a blank first page, as in Word. Section breaks are in **Insert ▸ Section Break** (see @ref(sections)).

## Symbols and special characters {#symbols}

**Insert ▸ Symbol** lists the 20 symbols you used last, with their names; click one to put it in at the caret. Until you have used any, it holds a starting set: € £ ¥ © ® ™ ± ≠ ≤ ≥ ÷ × ∞ µ α β π Ω ∑ ☺.

**Insert ▸ Symbol ▸ More Symbols** opens the symbol picker, with every character Unicode names:

- **Search:** type a name or part of one (`arrow`, `euro`, `em dash`), a code (`U+2192` or `2192`), or paste the character itself. The best matches fill the grid.
- **Subset:** or choose a Unicode block, such as Arrows, Currency Symbols or Box Drawing, to see it all.
- **Font:** the characters are shown in the font of the text at the caret. Choose another, such as Wingdings or Segoe UI Symbol, to see its own characters; one inserted from there is inserted in that font. A character the font does not have is shown dim, from a font that does.
- **Insert** (or [[Enter]], or a double-click) puts the selected character in, and leaves the picker open for the next. **Recently used** along the bottom are one click away.

The picker shows each character's name and code. Type a code and press [[Alt+X]] to turn it into its character: `2192` then [[Alt+X]] gives →. Press [[Alt+X]] just after a character to see its code instead: → becomes `U+2192`. [[Ctrl+Z]] takes either back.

![The symbol picker, searching for arrows](shot:dialog-symbol 60%)

On the text screen, the picker is a box of the 256 characters a DOS screen could show (code page 437: box drawing, ☺ ♥ ♪, ½ and the rest). Move with the arrow keys and press [[Enter]], or type any code into its field.

## AutoCorrect {#autocorrect}

As you type, AutoCorrect tidies what you have just written:

| You type | You get |
|---|---|
| `"quotes"` and `it's` | “quotes” and it’s |
| `this--that` | this—that (an em dash) |
| `pages 10 - 12` | pages 10 – 12 (an en dash) |
| `(c)` `(r)` `(tm)` `(e)` `...` `->` | © ® ™ € … → |
| `1/2` `1/4` `3/4` | ½ ¼ ¾ |
| `teh`, `recieve`, `dont` | the, receive, don't |
| `the start. the next` | The start. The next |
| `THis` | This |
| `1. ` or `* ` at the start of a paragraph | a numbered or bulleted list item |
| `www.example.com` or `ada@example.org`, then a space | a link to it (see @ref(hyperlinks)) |

Each correction happens when you finish the word (with a space, punctuation or [[Enter]]), and the status bar says what it did. **If AutoCorrect gets it wrong,** press [[Ctrl+Z]] straight away: that takes back only the correction and leaves exactly what you typed.

**Turning it off and on:** **Tools ▸ AutoCorrect** turns all of it off, or on again; the menu shows a tick while it is on. To keep some kinds and not others, use **Tools ▸ AutoCorrect Options**: untick the ones you do not want. Unticking **Correct as you type** there is the same as turning it off from the menu, and your other choices are kept for when you turn it back on. #Writer remembers all of this.

**The replacement list** is in AutoCorrect Options too. To add your own, type what to replace and what to replace it with, and click **Add**; an entry that is there already gets the new replacement. Select one and click **Delete** to remove it, or **Starting List** to put the list back as it first was. A slip typed with a capital is corrected with one: `Teh` becomes `The`.

![AutoCorrect Options](shot:dialog-autocorrect 55%)

## Undo and redo

**Edit ▸ Undo** ([[Ctrl+Z]]) takes back the last change, formatting included, and **Edit ▸ Redo** ([[Ctrl+Y]] or [[Ctrl+Shift+Z]]) puts it back. A run of typing undoes as one step; so do a Replace All, a style change, and a change to page setup.

## The clipboard {#clipboard}

**Cut** ([[Ctrl+X]]), **Copy** ([[Ctrl+C]]) and **Paste** ([[Ctrl+V]]) are on the Edit menu, the toolbar and the right-click menu.

- Copying and pasting within #Writer keeps all the formatting.
- **Copying to another program keeps the formatting too.** A copy offers rich text (RTF) for Word, WordPad and their like, and HTML for mail, browsers' editors and online documents: fonts, sizes, colours, bold and the rest, headings, lists, tables, pictures and links. Programs that take only text get plain text, with an equation as its LaTeX and a footnote's text in brackets. A cross-reference goes as the words it shows.
- **Pasting from another program keeps its formatting** when it offers rich text, as Word does: a paste from Word keeps its fonts, headings, lists, tables, pictures, links and footnotes. Tracked changes come in as they stand (deleted text left out), comments are left behind, and part of a paragraph pastes into the line at the caret. Text from a program without rich text takes the formatting at the caret.
- **Pasting a picture**: a screenshot, or a picture copied from a browser or another program, pastes as a picture when the Clipboard has nothing else.
- **Edit ▸ Paste Text Only** pastes just the words, in the formatting at the caret, whatever the copy had.

## Paste Special {#paste-special}

**Edit ▸ Paste Special** ([[Ctrl+Alt+V]], as in Word) shows where the Clipboard's contents came from and the forms they can be pasted as, under Word's names, with what each does:

- **#Writer Formatted Text**: what you copied in #Writer, as it was, styles, equations and all.
- **Formatted Text (RTF)**: rich text, with its fonts and tables.
- **Unformatted Text**: the words only, in the formatting at the caret.
- **Picture (PNG)** or **Device Independent Bitmap**: a picture.

Only the forms the Clipboard holds are listed; choose one and click **OK**, or double-click it. Word's Paste link and Display as icon are not offered, since #Writer does not embed other programs' objects.

![Paste Special, for a copy made in #Writer](shot:dialog-paste-special 55%)

## Hyperlinks {#hyperlinks}

A hyperlink is text that goes somewhere when it is clicked: a web page, or a new e-mail to someone. #Writer shows a link in blue, underlined.

**To make one,** select the words that should be the link and choose **Insert ▸ Hyperlink** ([[Ctrl+K]]). Type the address and click **OK**. With nothing selected, type the words to show in **Text to display** as well; left empty, the link shows its address. An address can be typed short: `www.example.com` becomes `https://www.example.com`, and `ada@example.org` becomes a link that writes to Ada. AutoCorrect makes a link of an address you type, too, as soon as you type the space after it.

![Making a link of the selected words](shot:dialog-hyperlink 60%)

**To link to a heading in the same document,** choose it from **Or a heading** in the same dialog: the address becomes `#` and the heading's words, such as `#Part 1: The Road`. A link to a heading follows it wherever it moves; if the heading is renamed or deleted, the link goes nowhere and Ctrl+click says so.

![Linking to a heading in the document](shot:dialog-hyperlink-place 60%)

**To follow a link,** hold [[Ctrl]] and click it. Pointing at a link shows where it goes in the status bar. A plain click just puts the caret in it, so you can edit its words like any others. Typing straight after a link is not part of it.

**To change or remove a link,** put the caret in it and press [[Ctrl+K]] again: change its words or its address, or click **Remove Link** to make it ordinary text. Right-clicking a link offers the same, with **Open Hyperlink** and **Copy Hyperlink** (its address).

> **Note:** #Writer follows only web addresses (`http`, `https`), e-mail (`mailto`) and headings in the document. A link to anything else, such as a file or a program, is kept and saved, but Ctrl+click only says where it goes, because a document from someone else should not be able to run anything on your computer.

Links are kept in every format: Word's own hyperlinks in .docx, Word's HYPERLINK fields in Rich Text, `[text](address)` in Markdown, `\href` in LaTeX, and clickable links in an exported PDF. A link to a heading goes to a bookmark on it in Word and Rich Text, to GitHub's anchor for it in Markdown (`#part-1-the-road`), to a `\hypertarget` in LaTeX, and to the heading in a PDF. Opening those formats reads them back; a Word link to a bookmark that is not on a heading is opened as plain text.

## Cross-references {#cross-references}

A cross-reference is a mention of a heading elsewhere in the document that keeps itself right: "see *Pruning Roses* on page 4", where the words and the page number follow the heading as the document changes.

**To put one in,** place the caret where it belongs and choose **Insert ▸ Cross-reference**. Pick the heading, then what to show of it:

- **Heading text** — the heading's words.
- **Page number** — the page the heading is on, numbered as its section numbers pages.
- **Above or below** — the word "above" or "below", as the heading comes before or after the reference.

The dialog says what the reference will show, before you click **Insert**. Type the words around it yourself: "on page ", then a page reference, reads "on page 4".

![Inserting a cross-reference](shot:dialog-cross-reference 60%)

A cross-reference is one piece of the text, like a footnote's number: the caret steps over it, and [[Backspace]] or [[Delete]] takes it away whole. It is never stale: add a page of text before the heading and its page reference moves on with it. Hold [[Ctrl]] and click it to go to the heading; pointing at it names the heading. Copying it copies what it shows.

It finds its heading by name, as a link to a heading does. If the heading is renamed or deleted, the reference shows **Error! Reference source not found.**, as Word's does; insert it again to point it at the new name.

Word and Rich Text keep cross-references as Word's own REF and PAGEREF fields to a bookmark on the heading, and Word updates them as it does its own. LaTeX gets `\pageref` for a page, which LaTeX works out as it sets the pages, and `\hyperlink` for the rest. Markdown has no pages, so it gets a link showing the heading's words, and a PDF a link to the heading. Opening Word and Rich Text files reads cross-references back, and LaTeX's page references (its links come back as links); a Word reference to something that is not a heading, such as a figure, keeps the words Word last showed.

## Go To and Word Count

**Edit ▸ Go To** ([[Ctrl+G]], or [[F4]]) jumps to a paragraph or a page by number, showing the range there is to choose from. **Format ▸ Word Count** ([[F8]]) counts words, characters (with and without spaces), paragraphs, lines and pages, for the selection if there is one, otherwise for the whole document.

@gallery dialog-goto|Go To; dialog-word-count|Word Count

> **Note:** In Go To, the status bar's `Ln` and Word Count, a "line" is a paragraph, not a line as wrapped on screen. All three agree, so Go To always takes you where the status bar said.

# Formatting characters {#characters}

Character formatting applies to the selection. With nothing selected, it applies to whatever you type next.

| Format | How |
|---|---|
| Bold | [[Ctrl+B]], **B** on the toolbar, or **Format ▸ Bold** |
| Italic | [[Ctrl+I]] |
| Underline | [[Ctrl+U]] |
| Strikethrough | **S** on the toolbar, or **Format ▸ Strikethrough** |
| Superscript | [[Ctrl+Shift+=]], or **x²** on the toolbar |
| Subscript | [[Ctrl+=]], or **x₂** on the toolbar |
| Small caps | [[Ctrl+Shift+K]] |
| All caps | [[Ctrl+Shift+A]] |
| Double underline | [[Ctrl+Shift+D]] |
| Hidden text | [[Ctrl+Shift+H]] (see @ref(formatting-marks)) |
| Font | The font box on the toolbar |
| Size | The size box on the toolbar |
| Everything at once | **Format ▸ Text ▸ Font** ([[Ctrl+D]]) |
| Text colour | **A** on the toolbar, or **Format ▸ Text Colour** |
| Highlight | The marker on the toolbar, or **Format ▸ Highlight** |
| Back to plain | **Format ▸ Clear Formatting** |
| Like other text | The format painter: the brush on the toolbar, or [[Ctrl+Shift+C]] then [[Ctrl+Shift+V]] (see @ref(format-painter)) |

The keys are Word's. Each one turns its setting on, or off again if the selection already has it all through. Superscript and subscript are the two sides of one setting, so turning one on turns the other off.

## The Font dialog {#font-dialog}

**Format ▸ Text ▸ Font** ([[Ctrl+D]]) sets everything about the letters in one place: the font and size, bold and italic, the colour, the underline's style and colour, and the effects (strikethrough, superscript, subscript, small caps and all caps). The preview at the foot shows the result between two words of plain text, so you can see raised and lowered text against the line.

![The Font dialog](shot:dialog-font)

The dialog opens showing the formatting at the start of the selection, and **OK** changes only what you changed. Make a selection of bold and plain words italic, and the bold words stay bold and the plain ones plain.

The underline can be **Single**, **Words only** (no line under the spaces between words), **Double**, **Thick**, **Dotted**, **Dashed** or **Wavy**, and can have a colour of its own. The text screen draws one kind of underline, but the others are kept and show on the page and in print.

**Small caps** shows lower-case letters as small capitals. **All caps** shows every letter as a capital. Neither changes the text itself: turn them off and the letters come back as you typed them, and Find still finds the words as they are written.

## Change Case

**Format ▸ Text ▸ Change Case** changes the letters of the selection, or of the word the caret is in if nothing is selected:

| Choose | To get |
|---|---|
| **Sentence case.** | A capital at the start of each sentence; the rest as they are |
| **lowercase** | every letter small |
| **UPPERCASE** | EVERY LETTER A CAPITAL |
| **Capitalize Each Word** | A Capital At The Start Of Each Word |
| **tOGGLE cASE** | each letter the other way round |

Unlike all caps, this changes the text itself. Each word keeps its own formatting, and one [[Ctrl+Z]] puts the case back.

## Colours

The colour and highlight buttons open a palette of 40 colours. **Automatic** text has no colour of its own: it follows the theme, so it stays readable on the dark and phosphor themes. **No Highlight** removes highlighting. To pick any colour, type it into the box as `f00`, `#FF0000` or `ff0000` and press [[Enter]].

> **Tip:** On the dark and retro themes, colours are shown as the screen can show them (navy appears light blue on Modern Dark, for example), but printing and exporting always use the colours you chose.

## Clear Formatting

**Format ▸ Clear Formatting** returns the selection to plain text in the default font and size, and its paragraphs to the plain paragraph format.

## The format painter {#format-painter}

The format painter copies how some text looks onto other text.

1. Put the caret in the text whose look you want, or select some of it.
2. Click the brush on the toolbar, or choose **Format ▸ Format Painter**. The pointer becomes a brush and `FMT` shows in the status bar.
3. Drag over the text to change, or click a word to change just that word. The brush is then put down.

Double-click the brush to keep painting: every selection you make with the mouse is painted until you press [[Esc]] or click the brush again.

From the keyboard, [[Ctrl+Shift+C]] (**Format ▸ Copy Formatting**) picks up the formatting at the caret or selection, and [[Ctrl+Shift+V]] (**Format ▸ Paste Formatting**) paints it over the selection, or the word at the caret. What you copy stays until you copy again, and pastes into any open document.

**What is copied:**
- The letters' look: font, size, bold, italic, underline, strikethrough, colour and highlight, taken from the first character.
- The paragraph's look as well, when you started from just the caret, or selected a whole paragraph or across its end: alignment, spacing, indents, style, list and box. It is painted on every paragraph the new selection touches.

Painting never copies or removes tracked changes or comments: those stay with the text they were on. Painting is a change of formatting, so it is not tracked. Each painting is one step for [[Ctrl+Z]] to undo.

# Paragraphs, styles and lists {#paragraphs}

Paragraph formatting applies to every paragraph the selection touches, or to the caret's paragraph.

| Format | How |
|---|---|
| Align left, centre, right, justify | [[Ctrl+L]], [[Ctrl+E]], [[Ctrl+R]], [[Ctrl+J]], the toolbar, or **Format** |
| Line spacing | **Format ▸ Line Spacing**: Single, 1.5 Lines or Double; at least or exactly a height in the Paragraph dialog (see @ref(paragraph-dialog)) |
| Borders and shading | **Format ▸ Paragraph ▸ Borders and Shading** (see @ref(borders)) |
| Indent | [[Ctrl+M]] moves the paragraph in half an inch; [[Ctrl+Shift+M]] moves it back; the ruler sets every indent (see @ref(ruler)) |
| Tab stops | The ruler, or **Format ▸ Paragraph ▸ Tabs** (see @ref(tabs)) |

Justified text is stretched to both margins on every line but a paragraph's last, which stays at its natural width, as in print.

**Line and page breaks.** Three of Word's settings decide where a page may break, from **Format ▸ Paragraph**:

- **Widow/Orphan Control**, on for every paragraph unless you turn it off, as in Word: where a page splits a paragraph, at least two of its lines stay on each side. A first line left alone at the foot of a page (an orphan) goes over with the rest, and a last line alone at the top of the next (a widow) takes the line before it along. A paragraph of two or three lines is never split. The same holds between columns.
- **Keep with Next** puts the paragraph on the page where the next one starts, so a heading is never left alone at the foot of a page. A run of such paragraphs (a heading, then a subheading) goes over together with the first lines of the text after them.
- **Keep Lines Together** keeps the whole paragraph on one page, rather than splitting it.

A tick shows which are on for the caret's paragraph; choosing one turns it on or off. The headings have both keep settings from their styles, as Word's do, and so do an adventure's area keys. A paragraph that would need more than a whole page breaks where it must. All three settings are kept in Word and Rich Text files and read from them, and they decide the pages of a printout and a PDF as they do on screen. Draft view has no pages, so nothing moves there.

## The Paragraph dialog {#paragraph-dialog}

**Format ▸ Paragraph ▸ Paragraph** sets everything about a paragraph's shape in one place, as Word's dialog does:

- **Alignment**: left, centred, right or justified.
- **Indentation**: the left and right indents, and a **Special** one for the first line. **First line** starts it further in. **Hanging** starts it further out, so the rest of the paragraph hangs beneath it, as in a numbered list or a bibliography. Indents are in inches unless you write `cm`, `mm` or `pt` after the number.
- **Spacing**: the space before and after the paragraph, in points, and the **line spacing**. **Single**, **1.5 lines** and **Double** follow the size of the text. **At least** is a line height in points that taller text may exceed. **Exactly** is a line height that never changes, even if the text is bigger. **Multiple** is any multiple of the text's own line, such as `1.15`.
- **Line and page breaks**: the three settings described above, and **Page break before**, which starts the paragraph on a new page.

The preview shows the paragraph between two of grey as it will be laid out. **Tabs** opens the Tabs dialog. The dialog shows the first paragraph of the selection, and **OK** changes only what you changed. Give a selection of paragraphs with different spacing a new indent, and each keeps its own spacing.

![The Paragraph dialog](shot:dialog-paragraph)

## Borders and shading {#borders}

**Format ▸ Paragraph ▸ Borders and Shading** rules lines around a paragraph and shades it:

- **None** takes them away, **Box** rules all four sides, and **Custom** rules the sides you tick: top, bottom, left and right, in any combination.
- **Style** is a single, double, dotted or dashed rule; **Width** runs from a quarter of a point to six; **Colour** is the rules' colour.
- **Shading** fills the paragraph behind its text.

Neighbouring paragraphs with the same borders and shading share one box, as in Word. Borders and shading are kept in Word documents, Rich Text and LaTeX (as a `tcolorbox`), and read from Word and Rich Text, each side and style as it was.

![Borders and Shading](shot:dialog-borders)

## The ruler {#ruler}

The ruler across the top of the document measures the caret's column in inches from the left margin, with the margins shaded either side. It shows the caret's paragraph: its indents as markers and its tab stops as their marks. **View ▸ Ruler** hides it or shows it again. The text screen has no ruler; use **Format ▸ Paragraph ▸ Tabs** there.

![The ruler over a price list: a left stop for the names, a centred one, a decimal one with a dot leader for the prices, and a right one for the quantities](shot:ruler)

- **Indents.** Drag the top triangle to set where the first line starts, and the bottom one to set where the other lines start (the first line stays where it is). Drag the box under the bottom triangle to move both together, and the triangle at the right to set the right indent. A first line further left than the rest is a *hanging* indent: on its first line a tab goes to where the other lines start, as in Word, which is how numbered paragraphs and bibliographies line up.
- **Tab stops.** Click on the ruler to set a stop there. The box at the ruler's left end chooses the kind of stop a click sets; click it to step through them. Drag a stop to move it, or drag it down off the ruler to take it away. Double-click one for the Tabs dialog.

Positions snap to a sixteenth of an inch; hold [[Alt]] while dragging to place a marker freely. Each change is one step for [[Ctrl+Z]].

## Tab stops {#tabs}

Press [[Tab]] to move the text after it to the next tab stop. Until a paragraph has stops of its own, there is one every half inch from the margin. A stop of its own clears the default ones before it, and past its last stop the half-inch ones come back. A stop lines up the text after it in one of four ways:

| Stop | Lines up | Use it for |
|---|---|---|
| **Left** | The text starts at the stop | Columns of words |
| **Centre** | The text is centred on it | Headings over columns |
| **Right** | The text ends at it | Page numbers, totals at the right |
| **Decimal** | The decimal point sits on it (the text ends there if it has none) | Prices and other numbers |

A stop can also have a *leader*, a row of dots, dashes or a line that fills the space up to it, as between a chapter's name and its page number in a table of contents.

**Format ▸ Paragraph ▸ Tabs** sets them exactly. Type a position (inches, unless you write `cm`, `mm` or `pt` after it), choose the alignment and the leader, and press **Set**. Choose a stop in the list to change it, or **Clear** it. **Clear All** goes back to the default stops. **OK** puts the stops on every paragraph the selection touches.

![The Tabs dialog](shot:dialog-tabs)

Tab stops are kept in #Writer documents, Word documents and Rich Text, and read from them, including the stops a Word paragraph takes from its style. Word puts the text in the same places #Writer does.

## Styles

A style gives a paragraph a whole look at once: font, size, weight, spacing and alignment. Choose one from the style box on the toolbar or **Format ▸ Style**.

| Style | Keys | Use it for |
|---|---|---|
| Normal | [[Ctrl+Shift+N]] | Body text |
| Title | | The document's title |
| Heading 1 | [[Ctrl+Alt+1]] | Main headings |
| Heading 2 | [[Ctrl+Alt+2]] | Sub-headings |
| Heading 3 | [[Ctrl+Alt+3]] | Minor headings |
| Heading 4 to Heading 9 | | Deeper headings, each smaller than the last |
| Quote | | Quotations |

Pressing [[Enter]] at the end of a heading or title starts a Normal paragraph. Bold or italic you added yourself inside a styled paragraph is kept when the style changes. Styles are kept when you save as `.docx` or `.rtf`, so headings are Word's own headings there, in its navigation pane too. In LaTeX, headings become sections.

## Styles of your own {#own-styles}

Any style can be changed, and you can make your own. **Format ▸ Style ▸ Styles** lists the document's styles, with each one described in words and how many paragraphs use it.

![The Styles dialog](shot:dialog-styles)

- **Apply** gives the selection the style, as the style box does.
- **New** makes a style from the caret's paragraph as it looks now, and opens it to be named and adjusted. **Format ▸ Style ▸ New Style from Selection** does the same from the menu. The paragraph takes the new style at once.
- **Modify** opens the style. Its **Font**, **Paragraph** and **Borders** buttons open the dialogs of those names, set for the style instead of the text. **Next paragraph** is the style [[Enter]] gives the paragraph after one of these. **Outline level** makes the style a heading: a style at level 1 or deeper is in the navigation pane and the table of contents, and is a heading in Word, Markdown and HTML. Your own styles can be renamed, but #Writer's built-in styles keep their names.
- **Delete** takes away a style of your own. Its paragraphs become Normal. #Writer's own styles can't be deleted.
- **Update to Match** redefines the style as the caret's paragraph looks: its lettering and its paragraph formatting. **Format ▸ Style ▸ Update Style to Match Selection** does it for the caret's own style.

![Modifying a style](shot:dialog-style)

When a style changes, every paragraph in it follows, but whatever you set directly on one paragraph is kept. A word you made bold stays bold, and a paragraph you indented stays indented. Each change is one step for [[Ctrl+Z]].

Your styles are kept in #Writer documents, and in Word documents and Rich Text by their names. A Word document's own styles come in as styles of yours, with their outline levels.

## Headings and the navigation pane {#navigation}

**View ▸ Navigation Pane** opens a pane down the left of the window, listing the document's headings (the Title, Heading 1 to 9, and any style of yours with an outline level) as an outline. It keeps up as you write.

![The navigation pane, with the heading the caret is under highlighted](shot:navigation-pane)

- **Go to a heading:** click it. The heading the caret is under is highlighted, and the highlight follows you as you move about.
- **Fold:** the arrow beside a heading hides or shows the headings under it.
- **Move a section:** drag a heading up or down the pane. Its whole section moves with it: everything under it, down to the next heading at its level or above. A blue line shows where it will land.
- **Promote or demote:** right-click a heading. Demoting a Heading 1 makes it a Heading 2, and the headings under it go down a level with it.
- **From the keyboard:** with the pane clicked, the arrow keys move through it and [[Enter]] goes. In the document itself, with the caret in a heading:

| Keys | Does |
|---|---|
| [[Alt+Shift+Left]] / [[Alt+Shift+Right]] | Promote / demote the heading, with those under it |
| [[Alt+Shift+Up]] / [[Alt+Shift+Down]] | Move its section above the one before / below the one after |

Each move or change of level is a single step for [[Ctrl+Z]]. Drag the pane's right edge to make it wider. On the text screen, **View ▸ Navigation Pane** opens a **Navigation** box instead, with **Go To**, **Up**, **Down**, **Promote** and **Demote**.

> **Note:** Headings inside tables are not in the outline, since a section cannot start in a cell. A Title can be moved but not promoted or demoted.

## Table of contents {#contents}

**Insert ▸ Table of Contents** puts a table of contents at the caret, in a paragraph of its own: a **Contents** heading, then every Heading 1, 2 and 3 with dot leaders and its page number.

![A table of contents: indented levels, dot leaders, page numbers](shot:contents)

- **It is always up to date.** Add, rename, move or delete a heading, or let the text push one onto another page, and the table of contents changes with it. There is nothing to refresh.
- **Ctrl+click an entry** to go to that heading, as in Word. A plain click selects the table of contents, to copy, cut or delete it like a single character.
- **Page numbers** follow each section's numbering, roman numerals included. Draft view shows the entries without numbers, since it has no pages.
- **A long table of contents** carries on over as many pages as it needs.
- The document's Title is not listed, as in Word. The navigation pane shows it.

**In other formats,** the table of contents is each format's own, and opens as a table of contents again:

| Format | What it becomes |
|---|---|
| Word (`.docx`) | Word's own table of contents, with entries that link to their headings. Word updates the page numbers when it opens the file; if it asks to update fields, say **Yes**. |
| RTF | The same Word field, with the entries and page numbers filled in. |
| PDF | Entries that link to their headings, with their page numbers as printed. The headings are also the PDF's bookmarks. |
| LaTeX | `\tableofcontents`, filled in when the file is compiled. |

A table of contents in a file from Word or another program opens as a #Writer table of contents. Its entries are made again from the headings.

## Captions and a table of figures {#captions}

**Insert ▸ Caption** puts a numbered caption under the paragraph the caret is in, such as a picture's: **Figure 1: The garden in May**, in the **Caption** style. Type its words in the dialog, or leave them out for just "Figure 1".

@gallery dialog-caption|The Caption dialog, showing the number the caption will have; captions|A table of figures, and two captions under their pictures

- **The label** is Figure, Table or Equation, or one of your own (**New Label**). Each label counts on its own, so Figure 3 can follow Table 1. The dialog offers the label you used last.
- **The position** is below the paragraph or above it. With the caret in a table, the caption goes outside the table: above it unless you choose below, as Word puts a table's.
- **The numbering** is 1, 2, 3, or letters or roman numerals.
- **The number counts itself.** Add a caption before another, delete one or move one, and every caption after it renumbers. There is nothing to update. You can edit the caption's words like any other text. The number is one character, so the caret steps over it.

**Insert ▸ Table of Figures** lists one label's captions, with dot leaders and page numbers, under a title: **Figures**, **Tables** or **Equations**, or **Other Label** for one of your own. It behaves like a table of contents (see @ref(contents)): always up to date, **Ctrl+click** an entry to go to its caption, and draft view shows it without page numbers.

**In other formats,** captions are Word's own: each number is a `SEQ` field and a table of figures a `TOC \c` field, in Word documents and RTF, and both open as #Writer's again, from Word's files too. PDF, Markdown, HTML and LaTeX write the numbers as they show, and a table of figures as its list of captions.

## An index {#index}

An index is made in two steps, as in Word: mark the words it should list, then insert the index where it goes, usually at the end.

**Insert ▸ Mark Index Entry** ([[Alt+Shift+X]]) marks an entry. Select the word or words first, and they become the **main entry**. You can change them, and add a **subentry** to list the entry under its main one (Apples, then Green indented under it). The entry lists the **current page**, or, as a **cross-reference**, words such as "See Fruit trees" instead of a page.

@gallery dialog-mark-index|Mark Index Entry, with the selected word as the main entry; index|An index in Word's two columns, subentries indented

- **Mark** puts the mark just after the selection. **Mark All** marks the first time the selected words appear in each paragraph of the document, matched as written: whole words, capitals and all. Both are one undo.
- **A mark is hidden text.** It takes no room and never prints. #Writer turns on **formatting marks** when you mark an entry, as Word does, so you can see it: `{XE "Apples:Green"}`, underlined with dots. [[Ctrl+Shift+8]] hides them again (see @ref(formatting-marks)). Delete a mark like any other character.

**Insert ▸ Index** puts the index at the caret, in a paragraph of its own. It looks like Word's to begin with: two columns, subentries indented, and the page numbers after a comma ("Apples, 3, 7"). The dialog also offers one to four columns, **letter headings** (a bold A, B, C before each group), and **page numbers at the right** after dot leaders.

- **It is always up to date.** Mark, unmark or move text, and the index changes with it. A page appears once however often its entry is marked there, and the order is Word's: capitals ignored, numbers first.
- **Long indexes** fill each page's columns in turn and balance the columns on the last page.
- **Ctrl+click an entry** to go to the first place it is marked. A plain click selects the index, to copy or delete it.
- **To change it,** put the caret on the index and choose **Insert ▸ Index** again.
- **Draft view** shows the entries without page numbers, since it has no pages.

**In other formats:** in Word documents and RTF the marks are Word's own XE fields and the index is Word's INDEX field, with its columns set as Word sets them, so Word updates it as its own. Both open as #Writer's again, including files made in Word. A PDF has the index as printed. LaTeX gets the entries with each page as a `\pageref`, so the pages are right once compiled. Markdown has no pages, so the index is a list of the entries. Copied to another program, the index goes as its lines of text, with the pages.

## Citations and a bibliography {#citations}

As in Word, a document keeps its own list of **sources**: the books, articles and web pages it cites. You **cite** one in the text, and the **bibliography** lists them all, each written the way the chosen style wants it. Everything is under **Insert ▸ Citations and Bibliography**.

@gallery citations|Citations in the text and the bibliography below, in APA; dialog-sources|Insert Citation: the style, the sources and the pages to cite

**Insert Citation...** opens the document's sources. Pick one, type the **pages** if you are citing particular ones, and choose **Insert Citation**: the citation goes in at the caret, such as "(Smith, 2019, p. 23)". The line under the list shows what it will say. **New...** makes a source, as Word's Add New Source does; **Edit...** and **Delete** change the list.

@shot dialog-source|Create Source: the fields a book has

- **Create Source** asks for what that kind of source has: a book its author, title, year, city and publisher; a journal article its journal, volume, issue and pages; a web site its address and when you looked at it. Change the **type of source** and the fields change with it, keeping what you typed.
- **Names** go in as "Last, First Middle", with a semicolon between people: `Smith, John A.; Brown, Ann`. A society or a department as author goes in **Corporate author**.
- **The tag** is how citations name the source. Leave it empty and #Writer makes one as Word does, from the author and year (Smi19).
- **Manage Sources...** shows the same list without citing anything. What you change there is kept however you close it.
- **Edit Citation...** changes the pages of the citation just before the caret.

**Style ▸** sets how every citation and the bibliography are written, for the whole document. #Writer has Word's styles: **APA**, **Chicago**, **GB7714**, **Harvard - Anglia**, **IEEE**, **ISO 690** (by first element and date, or numbered), **MLA** and **Turabian**. Each follows Word's rules to the letter: how many authors are named before "et al.", how a source with no date or no author is written, the dash for an author repeated in the list, and the order of the details. In **IEEE** and **ISO 690 numbered** the sources are numbered in the order they are first cited, and citations show the numbers: "[1, p. 23]".

**Insert ▸ Citations and Bibliography ▸ Bibliography** puts a "Bibliography" heading at the caret with the bibliography under it. Rename the heading as you like: "References" and "Works Cited" are common.

- **It is always up to date.** Add a source, correct a year or change the style, and every citation and the bibliography change with it.
- **The bibliography lists every source of the document**, as Word's does, cited or not, with Word's half-inch hanging indent and the titles in italics.
- A citation whose source has been deleted says "Invalid source specified.", as in Word.
- **Undo** takes back a citation or a bibliography like any other insertion. The list of sources itself is the document's, as in Word, and is not undone.

**In other formats:** in Word documents and RTF, citations and the bibliography are Word's own CITATION and BIBLIOGRAPHY fields and the sources are where Word keeps them, so Word updates them as its own, and documents made in Word open with their sources, citations and bibliography. In OpenDocument, web pages, Markdown, LaTeX, plain text and PDF they are their words. Several sources in one citation, as Word can make, open as the first of them.

## Lists

**Format ▸ Bullets** and **Format ▸ Numbering ▸ Numbered List**, or the two list buttons on the toolbar, turn paragraphs into list items, or back into plain paragraphs.

- [[Enter]] starts the next item. [[Enter]] on an empty item ends the list.
- [[Tab]] at the start of an item moves it a level in; [[Shift+Tab]] moves it back out.
- Numbers are worked out from the document, so they are always right after you insert, delete or move items.
- [[Shift+Enter]] starts a new line inside the same item.

## Multilevel lists {#multilevel-lists}

**Format ▸ Numbering ▸ Multilevel List** offers Word's numbering schemes and #Writer's own: 1. a. i., legal numbering (1. 1.1. 1.1.1.), Article I. / Section 1.01, three kinds of bullets, and three for headings. Choose one for the selected paragraphs. With the caret already in a list, the whole list takes the new scheme. **None** takes the numbering away.

@gallery dialog-multilevel-list|The gallery, a scheme's first three levels each; dialog-define-list|Define New, with a preview of all nine levels

- **Each list counts on its own.** A scheme used in two places is two lists, each from 1, unless the second follows straight on from the first. Items of one list count on across the paragraphs between them, as in Word.
- **Define New** sets each of the nine levels: its number style (1, 01, a, A, i, I, a bullet or none), its number format (**%1** stands for level 1's number, **%2** for level 2's, so `%1.%2.` shows 3.2.), where it starts, where the number and the text stand, and legal numbering (1.1 whatever the levels above are). For a bullet, **Symbol…** chooses any symbol in any font. If a number is too wide for the room before the text, the text moves on to the next half-inch, as in Word.
- **Format ▸ Numbering ▸ Restart Numbering** starts the list again at the caret, **Continue Numbering** carries on from the list before, and **Set Numbering Value** gives the caret's item a number of your choosing. The items after it count on from there.
- **List styles:** give a definition a name in Define New (**Save as a list style named**) and it is offered first in the gallery. Change it and every list of it changes. **Delete List Style** takes it out of the gallery, and its lists keep their numbers.

### Numbered headings

Choose **1 Heading 1**, **Chapter 1 Heading 1** or **I. Heading 1** in the gallery to number every heading in the document. A new heading numbers itself. [[Enter]] after a heading gives an unnumbered paragraph, and [[Tab]] at a heading's start makes it the next heading level down. The numbers show in the table of contents, the navigation pane and a PDF's bookmarks, and **Insert ▸ Cross-reference** can refer to a heading's number (**Heading number**).

![Numbered headings, in the document and its table of contents](shot:numbered-headings)

**In other formats:** in Word documents, lists, restarts, numbered headings and list styles are Word's own, and Word numbers every item as #Writer does. RTF is the same, except that Word sees a list style there as just a list (#Writer still reads it back as a list style). LaTeX gets each item's exact number; Markdown and HTML keep plain numbers as list numbers and write any other marker (such as "Article I.") as text.

# Tables {#tables}

## Inserting a table

**Table ▸ Insert Table** ([[F9]]) asks for the number of columns and rows, with a preview of the shape, and whether the first row is a header row. The table goes in at the caret.

![Insert Table](shot:dialog-insert-table 45%)

## Moving and typing in a table

- [[Tab]] moves to the next cell and [[Shift+Tab]] to the one before.
- [[Tab]] in the last cell adds a new row.
- A cell holds as many paragraphs as you like: [[Enter]] starts a new one in the same cell.
- To leave the table, click below it, or press [[Ctrl+End]].

## Changing a table

The **Table** menu works on the table and cell the caret is in:

| Command | What it does |
|---|---|
| Insert Row Above / Below | A new row, above or below the caret's |
| Insert Column Left / Right | A new column beside the caret's |
| Delete Row / Column / Table | Remove the caret's row, column, or the whole table |
| Merge Cells | Join every cell the selection reaches into one ([[Ctrl+F9]]) |
| Split Cells | Divide the caret's cell into rows and columns ([[Alt+F9]]) |
| Header Row | Make rows from the top down to the caret's into header rows, or not |
| Distribute Columns Evenly | Make every column the same width |
| AutoFit ▸ AutoFit Contents | Make each column as wide as its text, refitting as you type |
| AutoFit ▸ AutoFit Window | Make the table the full width of the text, keeping the columns' proportions |
| AutoFit ▸ Fixed Column Width | Keep the columns as they are now |
| Toggle Borders | Turn the table's borders on or off |

**Header rows** are shaded, and when a table runs onto another page they are repeated at the top.

**AutoFit Contents** makes narrow columns for short entries and wide ones for long, and fits the table within the text's width when the text needs more: each column then gets at least its longest word. Dragging a column's edge on the ruler fixes the widths again.

@gallery dialog-insert-table|Insert Table

## Table styles

**Table ▸ Table Styles...** dresses the caret's table in one of Word's table styles: Table Grid, the Plain Tables, and the Grid and List Tables, each in black and in the six accent colours. The preview shows a small table in the style you pick.

![Table Styles](shot:dialog-table-styles 70%)

**Table Style Options** say which parts of the style show, as in Word: a different **Header Row**, a **Total Row** at the foot, **Banded Rows** in alternating shades, a bold **First Column** or **Last Column**, and **Banded Columns**. **Clear** takes the style away and the table has its own plain borders again.

A style's bold or colour applies only to text you have not formatted yourself: a word you made red stays red in a coloured header. The style is Word's own, so a Word document keeps it, and Word's documents open in #Writer with theirs, even styles of their own that are not in the gallery.

## Formulas in a table

**Table ▸ Formula...** works out a sum, an average or any calculation from the numbers in the table and puts the answer in the caret's cell, as Word's table formulas do.

![Formula](shot:dialog-formula 60%)

- **Formula** starts with **=**. Under a column of numbers #Writer offers **=SUM(ABOVE)**, and beside a row of them **=SUM(LEFT)**. **ABOVE**, **BELOW**, **LEFT** and **RIGHT** take the numbers next to the cell, up to the first cell that is not a number.
- Cells have names, as in a spreadsheet: columns are letters from A, rows numbers from 1, so **=B2*C2** multiplies two cells and **=SUM(B2:B5)** adds a block.
- **Paste function** puts in one of Word's functions: ABS, AND, AVERAGE, COUNT, DEFINED, FALSE, IF, INT, MAX, MIN, MOD, NOT, OR, PRODUCT, ROUND, SIGN, SUM, TRUE. The operators are + − * / ^ and %, and = < > <= >= <> compare.
- **Number format** chooses how the answer looks: `#,##0.00` for 1,234.50, `$#,##0.00;($#,##0.00)` for money with losses in brackets, `0%` and others. With none, the answer takes the look of the numbers it came from.

The dialog shows the answer before you click OK. A mistake shows as Word shows it, for example **!Zero Divide** or **!Syntax Error**.

As in Word, an answer is not worked out again by itself when the numbers change: choose **Table ▸ Update Formulas** (Word's F9). Formulas are Word's own fields, so they update in Word too, and they are worked out afresh whenever a document is opened.

## Turning text into a table, and back

Lines of text with tabs or commas between their parts turn into a table, a line to a row: select them and choose **Table ▸ Convert ▸ Text to Table...**.

![Convert Text to Table](shot:dialog-text-to-table 60%)

- **Separate text at** says where one cell ends and the next begins: at each tab, each comma, another character of your choosing, or at the end of each paragraph. #Writer chooses **Tabs** for you when the lines have tabs, as Word does.
- **Number of columns** is set from the line with the most parts; the number of rows follows. Shorter lines get empty cells at the end. With **Paragraphs**, each paragraph is a cell, filling a row of that many columns at a time.
- **AutoFit behavior** chooses the columns' widths: even across the page (**Fixed column width**), as wide as their text (**AutoFit to contents**), or the page's full width (**AutoFit to window**).

**Table ▸ Convert ▸ Table to Text...** does the opposite with the caret's table: each row becomes a line with its cells separated by tabs, commas or another character, or each cell becomes a paragraph. A table inside the table becomes text too. Either way, [[Ctrl+Z]] puts it back as it was.

## Tables across pages

A row is never split between pages if it fits whole on the next one. Rows tied together by a merged cell move together. Only a row taller than a whole page runs on across pages, through the columns too when the page has them; a picture in it that would be cut by the foot of a page starts the next page instead, with the cell's text after it.

## Tables inside tables

With the caret in a cell, **Table ▸ Insert Table** puts a new table inside that cell, to any depth. Table commands work on the innermost table at the caret. Tables inside tables are kept in Word and Rich Text files, both ways, and in PDF.

## Sorting {#sorting}

**Table ▸ Sort** puts a table's rows in order, or, with no table at the caret, the selected paragraphs. Sort by up to three keys: a column (or, for paragraphs, the whole paragraph or one of its fields), as **Text**, **Number** or **Date**, **Ascending** or **Descending**. Ties on the first key go by the second, then the third, and rows that tie on all of them keep their order.

![The Sort dialog: paragraphs split at tabs, by their second field, as numbers, largest first](shot:dialog-sort 55%)

**My list has a header row** keeps the first row (or paragraph) where it is; in a table with a header row it is ticked for you, and the columns go by their headings. Paragraphs split into fields at **Tabs**, **Commas** or a character of your choice. Sorting as Word does: text ignores capitals unless **Case sensitive** is ticked, and digits come before letters; numbers go by the first number in the text, and those with none come first; dates go by the first date, those with none first. A table with cells merged down several rows cannot be sorted. One undo puts everything back.

# Pictures {#pictures}

**Insert ▸ Picture** inserts a PNG, JPEG, GIF or BMP picture at the caret. The picture is stored inside the document, so a `.swdoc` never loses it.

A picture is a single character in the text: select it, delete it, copy it or undo it like a letter. Click a picture to select it; right-click it for its size and wrapping.

## Size

**Insert ▸ Picture Size** (or right-click ▸ **Picture Size**) sets the picture's width and height in inches. **Lock aspect ratio** keeps its shape as you change one. **Reset** returns it to its natural size.

![Picture Size, with its wrapping choices](shot:dialog-picture-size 55%)

## Wrapping text round a picture

**Insert ▸ Picture Wrapping** chooses where the picture sits and how text flows round it:

| Choice | Effect |
|---|---|
| In Line with Text | The picture sits on the line like a large letter |
| Left, Text Wraps Right | The picture floats at the left margin; text runs down its right |
| Right, Text Wraps Left | The picture floats at the right; text runs down its left |
| Square | Text keeps clear of the picture's rectangle |
| Tight | Text follows the picture's own outline (its transparent parts let text in) |
| Through | As Tight |

A floated picture wraps not only its own paragraph but every paragraph it reaches, as in Word. Pictures float inside table cells too. A table that meets a floated picture goes beside it, narrowed to the room there; when that room is less than an inch, or a third of the column, the table goes below the picture instead.

![A picture floated left, the text wrapping down its right](shot:picture-wrap)

# Equations {#equations}

#Writer typesets mathematics as TeX does. You write an equation in LaTeX, the language mathematicians use, and see it typeset as you type.

## Inserting an equation

1. Choose **Insert ▸ Equation**, or press [[Alt+=]].
2. Type the LaTeX, without dollar signs: for example `\frac{a}{b}`.
3. Or click the buttons: **Structures** (fractions, roots, sums, integrals, matrices, cases and more) and **Symbols** (Greek letters, relations, arrows, sets) insert their LaTeX for you.
4. Watch the preview. If the LaTeX has a mistake, the dialog says what it is and **OK** stays off until it is fixed.
5. Tick **On its own line** for a display equation, centred on a line of its own; leave it clear for an equation in the text.
6. Click **OK**.

![The equation dialog, with a live preview](shot:dialog-equation 75%)

An equation takes the size and colour of the text around it, and stays sharp at any zoom and in print. **Double-click** an equation to change it. Like a picture, it is one character in the text.

## A little LaTeX

| You type | You get |
|---|---|
| `x^2`, `x_i` | A superscript, a subscript |
| `x^{10}`, `a_{ij}` | Braces group more than one character |
| `\frac{a}{b}` | A fraction |
| `\sqrt{x}`, `\sqrt[3]{x}` | Roots |
| `\sum_{i=1}^{n}`, `\int_0^1` | Sums and integrals with limits |
| `\alpha \beta \pi \Omega` | Greek letters |
| `\leq \geq \neq \approx` | Relations: ≤ ≥ ≠ ≈ |
| `\left( \frac{a}{b} \right)` | Brackets that grow to fit |
| `\text{ if }` | Ordinary words inside an equation |

@ref(equation-reference) lists every structure and symbol on the palette, typeset.

## Equations in other formats

| Format | Equations become |
|---|---|
| PDF | Vector mathematics, sharp at any size |
| Word (`.docx`) | Real Word equations, editable in Word; Word's equations open as equations |
| Rich Text (`.rtf`) | Pictures, with the LaTeX kept inside so #Writer reads them back as equations |
| LaTeX (`.tex`) | Themselves |
| The text screen | Their LaTeX between dollar signs, `$x^2$` |

# Footnotes and endnotes {#notes}

## Inserting a note

1. Put the caret where the note's number should go.
2. Choose **Insert ▸ Footnote** ([[Ctrl+Alt+F]]) or **Insert ▸ Endnote** ([[Ctrl+Alt+D]]).
3. Type the note. It has its own small editor: [[Ctrl+B]], [[Ctrl+I]] and [[Ctrl+U]] format it, and [[Enter]] starts a new paragraph within it.
4. Click **OK** or press [[Ctrl+Enter]]. The number appears, raised, at the caret.

![Writing a footnote](shot:dialog-footnote 60%)

## Numbering and placing

Footnotes are numbered 1, 2, 3 and endnotes i, ii, iii, each in order through the document. Insert, delete or move a note and the rest renumber themselves.

- **Footnotes** sit at the foot of the page their number is on, under a short rule. #Writer keeps room for them as it lays out the page, so a number and its note are always on the same page.
- **Endnotes** follow the last of the text, under the same rule.
- In draft view and on the text screen only the numbers show: `[1]` on the text screen.

![A footnote at the foot of the page, an endnote after the text](shot:notes-page 70%)

## Changing and deleting a note

**Double-click** a note's number to open it again; change it and click **OK**. Clicking a note's text at the foot of the page selects its number in the text. To delete a note, delete its number like any character.

## Notes in other formats

Word and Rich Text files keep notes as real footnotes and endnotes, both ways. LaTeX uses `\footnote` and the `endnotes` package. In PDF, notes are where the page view shows them: footnotes at the foot of their page, endnotes after the text.

# Tracked changes and comments {#review}

When someone else is to read your document, or you are reading theirs, #Writer can keep every change for review and hold comments beside the text, as Word does. Both are in the **Review** menu.

![Two people's changes, each in their own colour, and their comments in the pane](shot:review)

## Your name

Changes and comments are marked with your name. It is your Windows name unless you choose another in **Tools ▸ User Name**. Each person's changes and comments have their own colour.

## Tracking changes

Choose **Review ▸ Track Changes** ([[Ctrl+Shift+E]]). `TRK` shows in the status bar, and from then on every edit is kept:

- Text you type is **underlined** in your colour.
- Text you delete stays, **struck through**, until the deletion is accepted. Deleting your own new text simply removes it.
- Typing over a selection does both: the old text struck through, the new after it.
- A bar in the left margin marks every line with a change on it.

Whether changes are tracked is saved with the document. Formatting changes are not tracked.

## Reviewing

- **Review ▸ Next Change** and **Previous Change** select each change in turn. The status bar says what it is, whose, and when.
- **Accept Change** makes the change part of the text. **Reject Change** undoes it. Either acts on the change at the caret, or on every change in a selection, then moves on to the next.
- **Accept All Changes** and **Reject All Changes** do the whole document at once.

Each of these is one step of undo.

**Review ▸ Show** chooses how changes look: **All Markup** shows them all; **Final** shows the text as if every change were accepted, and **Original** as it was before them. Show changes the screen only, never the document.

## Comments

1. Select the text to comment on. With nothing selected, the comment goes on the word at the caret.
2. Choose **Review ▸ New Comment** ([[Ctrl+Alt+M]]). The comments pane opens with a box to write in.
3. Type the comment and press [[Ctrl+Enter]], or click **Post**.

The commented text is shaded yellow. The pane lists the comments in the order their text comes, each with its replies under it. Click a comment to select its text. Each comment has these buttons:

- **Reply**, **Edit** and **Delete**.
- **Resolve**, which marks a comment and its replies as dealt with. The comment stays, greyed, and its text is no longer shaded. **Reopen** brings it back.

**Review ▸ Comments Pane** shows or hides the pane. On the text screen it opens a **Comments** box that does the same.

## In other formats

Word and Rich Text files keep tracked changes and comments, replies and resolved ones included, both ways. Word shows them as its own. PDF, LaTeX and plain text get the final text: every change accepted and no comments. To keep a copy with changes and comments, save it as `.swdoc`, `.docx` or `.rtf`.

# Mail merge {#mail-merge}

Mail merge makes one copy of a document for each person on a list, each with their own details filled in: the same letter to two hundred people, each addressed properly; certificates; invitations; invoices.

## The list

The list is a spreadsheet saved as CSV (in Excel, **File ▸ Save As ▸ CSV**). Its first row names the columns, and each row after it is one person:

```
FirstName,LastName,Town,Amount
Ada,Lovelace,London,£40
Alan,Turing,"Milton Keynes, Bucks",£25
```

Commas, semicolons or tabs between the values all work, and a value in double quotes may hold any of them.

## Making a mail merge

1. Write the document, or start from a template.
2. Choose **Tools ▸ Mail Merge**, then **Choose List...**, and pick the CSV file. The dialog shows how many people it has and its columns.
3. Put the caret where a detail goes, select the column under **Fields**, and click **Insert Field** (or double-click it). The field appears as «FirstName», and the dialog stays open for the next. Fields can be formatted like any text, made bold for example, and go in headers and footers too: type them there, with their guillemets.
4. Check the **Preview**: each person's first page, with **‹ Previous** and **Next ›** to step through them.
5. Merge:
   - **Merge to New Document** makes one new, untitled document with everyone's copy, each starting a new page, ready to print or save.
   - **Merge to PDF Files...** makes a PDF for each person. Choose where, and the start of the files' names; then each is that name and their number ("Letter 1.pdf"), or their value of the field under **Name each PDF by** ("Letter - Ada.pdf").

The document remembers its list: save it, and next time Tools ▸ Mail Merge picks up where you were. **Detach** makes it an ordinary document again, with the «fields» left as text.

Only the list's column names are fields, so guillemets used as quotation marks, as in French («Bonjour»), stay as they are. A field whose column is missing from the list is left empty, and the dialog says so before you merge.

![Tools ▸ Mail Merge](shot:dialog-mail-merge 70%)

## With Word

Saved as a Word document or as Rich Text, the fields are Word's own merge fields, so Word's Mailings can merge it too. A Word mail merge document opens in #Writer with its fields as «fields»: choose its list with Tools ▸ Mail Merge.

# Envelopes and labels {#envelopes}

**Tools ▸ Envelopes...** and **Tools ▸ Labels...** open the Envelopes and Labels dialog, as Word's Mailings does, at its Envelopes tab or its Labels tab.

## An envelope

![The Envelopes tab](shot:dialog-envelopes 70%)

- **Delivery address** is who the letter goes to. Select the address in your letter before opening the dialog and it is filled in for you.
- **Return address** is yours. #Writer remembers it for next time. Tick **Omit** to leave it off, for envelopes printed with your address already on them.
- **Envelope size** offers Word's sizes, from Size 6 3/4 to Size 14, Monarch, DL, and the C and B sizes, or a **custom size**. Size 10 is the usual business envelope.
- **From left** and **From top** put an address somewhere of your own, in inches. **Auto** puts it where Word does: the delivery address in the middle, towards the foot; the return address at the top left.

Then:

- **Add to Document** puts the envelope before your letter, as a page of its own the envelope's size. Its page is numbered 0, so the letter still starts at page 1, and printing the document prints the envelope first. [[Ctrl+Z]] takes it away again. Once the document has an envelope the button is **Change Document**, which puts the new one in its place.
- **Print...** prints the envelope alone, through the Print dialog, without adding it to the document.

![An envelope added before a letter](shot:envelope 80%)

The addresses are in two styles, **Envelope Address** and **Envelope Return**, so changing a style changes every envelope's look. The delivery address stands in a **frame**, a box placed on the page out of the run of the text, as Word's does.

## Labels

![The Labels tab](shot:dialog-labels 70%)

- **Address** is what goes on each label. **Use return address** fills it with your return address, for labels of your own.
- **Label** chooses the sheet: Avery's common US Letter sheets (5160 address labels, 30 to a sheet, and others) and A4 sheets (L7160, L7163 and others). Its measurements are shown under it, as Word's Label Options shows them: the margins, each label's size, the **pitch** (from the start of one label to the start of the next), how many go across and down, and the page size. Change any of them for a sheet of your own, and the label becomes a **custom label**.
- **Full page of the same label** fills the sheet. **Single label** puts the text on one label only, at the **row** and **column** you give, for a sheet you have already used part of.

Then:

- **New Document** makes the sheet as a new document: a table with a cell for each label, its rows exactly the labels' height, so the labels can be changed one by one before printing.
- **Print...** prints the sheet straight away.

![A sheet of 5160 labels](shot:labels 80%)

## With Word

Envelopes and labels are saved as Word's own: the envelope's section, its two styles and its framed address in a Word document or Rich Text, and the labels' table with its exact row heights in Word, Rich Text and OpenDocument documents. Word opens them and places everything where #Writer does. Word's own envelopes and labels open in #Writer the same way.

# Writing adventures {#adventure}

#Writer can lay out an adventure for a tabletop roleplaying game in the style of a published module: **Dungeons & Dragons fifth edition**, following the System Reference Document 5.2 (the 2024 rules), **Dungeon Crawl Classics** (see @ref(dcc)) and **Pathfinder**, first and second editions (see @ref(pathfinder)).

**File ▸ New Adventure** starts one in a new tab. It is set in two columns, with the title across the top, and has a short skeleton to write over: a title, the line saying who the adventure is for, an introduction, and a first keyed area with its boxed text. To turn a document you have already written into an adventure, choose **Format ▸ Make This an Adventure**. Its text takes on the adventure's look, and anything you formatted yourself stays as it was. One undo puts it back.

**For a whole module's outline,** choose **File ▸ New from Template** and pick **5e Adventure**, **DCC Adventure** or one of the **Pathfinder** adventures (see @ref(templates)). Each is a page laid out as its system's modules are, every part in its own style with [bracketed] text to type over: the introduction and background, how the adventure starts, keyed areas with boxed text and notes, a sidebar, a creature in the system's own form, treasure, and the ending. The template's words are all placeholders: no text from any game's books is in it.

![An adventure page: boxed read-aloud text, a sidebar and a DM note in two columns](shot:adventure)

@gallery template-5e|The 5e Adventure template; template-dcc|The DCC Adventure template; template-pf1|The Pathfinder 1e Adventure template; template-pf2|The Pathfinder 2e Adventure (Remaster) template

An adventure has an **Adventure** menu with its styles. They are in the toolbar's style box too.

| Style | Use it for |
|---|---|
| Read-Aloud Text | What the Dungeon Master reads out to the players. It is shaded, with a rule down the left. |
| Area Heading | A keyed area of a map, such as *A1. Entrance*. Pressing [[Enter]] after it starts read-aloud text, and it shows in the navigation pane and the table of contents. |
| Sidebar, Sidebar Heading | Background, variant rules and advice, set apart in a shaded panel ruled above and below. |
| DM Note | A note for the Dungeon Master, marked by a bar in the margin. |

- **Paragraphs in a row with the same style share one box.** A box that reaches the foot of a column carries on into the next.
- **Saving keeps it all.** A `.swdoc` remembers that the document is an adventure. Word and RTF files keep the boxes as Word's own paragraph borders and shading, and a hidden note that the document is an adventure, so it opens as one again. PDF draws the boxes as they look on screen. LaTeX draws them with the `tcolorbox` package.
- **Adventure ▸ Make an Ordinary Document** removes the Adventure menu and keeps the styles.

## DCC RPG adventures {#dcc}

#Writer also writes adventures for **Dungeon Crawl Classics**. Choose **File ▸ New Adventure ▸ DCC RPG**, or **Format ▸ Make This an Adventure ▸ DCC RPG**. Picking D&D 5e (SRD 5.2) from the same menus gives a 5e adventure.

- **The look** is black and white, after Goodman Games' modules. Read-aloud text sits in grey boxes ruled all round, and areas are keyed "Area 1-1". The new adventure is a Level 0 funnel to write over.
- **Notes for the judge:** the Adventure menu has **Judge Note** in place of DM Note.
- **Stat lines:** **Adventure ▸ Insert Stat Line** writes a creature the DCC way, as one paragraph with its name in bold. For example: "**Goblin (1d6):** Init +1; Atk spear +1 melee (1d8); AC 10; HD 1d6; hp 4 each; MV 20'; Act 1d20; SP infravision 60'; SV Fort +0, Ref +1, Will -1; AL C." The dialog has a field for each part, in the order the line reads, and shows the line as you type. Leave SP empty and it is left out. A double-click on the line edits it. It is saved and exported like a 5e stat block, and opens again as one.
- **What DCC does not have:** no reference library is bundled, as Goodman Games publishes no open reference document like the SRD. DCC has no XP budgets, so there is no encounter builder either; both are hidden from the menu in a DCC adventure.

## Pathfinder adventures {#pathfinder}

#Writer writes adventures for **Pathfinder** in three forms, each a choice under **File ▸ New Adventure** and **Format ▸ Make This an Adventure**:

| System | For | Its rules come from |
|---|---|---|
| Pathfinder 1e (OGL) | the first edition (2009–2019) | the Core Rulebook, Bestiaries 1–5, the NPC and Monster Codexes and the other rulebooks |
| Pathfinder 2e Legacy (OGL) | the second edition as first published (2019–2023) | the Core Rulebook, Bestiaries 1–3 and the rulebooks before the remaster |
| Pathfinder 2e Remaster (ORC) | the second edition remastered (2023 on) | Player Core, GM Core, Monster Core, NPC Core and the remastered rulebooks |

- **The look** is after Paizo's modules: headings in dark red, boxed text on parchment, sidebars a shade darker, and the **GM Note** style for notes to the game master. The adventure is in two columns.
- **Stat blocks** follow each edition's book. A first-edition creature has its CR and XP, then **Defense**, **Offense**, **Statistics**, **Ecology** and **Special Abilities**, each under its heading. A second-edition creature has its level and traits, then three parts between rules: perception, languages, skills, attributes and items; AC, saves and hit points; then speed, its Strikes, spells and abilities. Actions are marked ◆, ◆◆ and ◆◆◆, a free action ◇ and a reaction ⤾.
- **Writing a stat block:** **Adventure ▸ Insert Stat Block** opens a dialog with the creature's name, its CR (first edition) or level and traits (second), and its lines as text, beside the block they make. In the text, put `**` round a label to make it bold, start a line with `# ` for a heading, `---` for a rule, or `> ` for an ability. Pathfinder's numbers come from rules a word processor should not re-run, so the block shows them as you write them.
- **The Reference Library** (Adventure ▸ Reference Library) has each system's open content: thousands of creatures, spells, items and conditions. It works like the SRD library (see @ref(srd-library)).
- **The Encounter Builder** uses each edition's own rules. In the first edition, the party's average level sets the budget for an **Easy**, **Average**, **Challenging**, **Hard** or **Epic** encounter. In the second, a party of four has 40, 60, 80, 120 or 160 XP for a **Trivial**, **Low**, **Moderate**, **Severe** or **Extreme** encounter, more or less for each character more or fewer. Each creature is worth more the higher its level is above the party's.
- **The licences.** Pathfinder's rules are open content: the first edition and the legacy second edition under the **Open Game License 1.0a**, the remaster under the **ORC License**. The first time anything from a library goes into a document, #Writer adds what the licence asks for at the end of it, once. That is the licence's notice and, for OGL content, the licence's whole text with its copyright notices (its section 15). Leave them in if you publish your adventure. Only the books' game mechanics are included. Lore, names, places, art and anything from Paizo's adventures and setting books are left out.
- **Templates:** File ▸ New from Template has a module outline for each, as for 5e and DCC.

## Stat blocks {#stat-blocks}

**Adventure ▸ Insert Stat Block** adds a creature's stat block in the 2024 layout: its name, type, Armor Class with initiative, hit points, speed, the six abilities with their modifiers and saving throws, its other properties, then its traits and actions. The dialog starts with a goblin warrior to write over, and shows the block as it will look while you type.

![The Stat Block dialog, with its live preview](shot:dialog-stat-block)

- **You give the numbers; #Writer works out the rest.**
  - Each ability's modifier comes from its score.
  - A saving throw adds the proficiency bonus when its **Save** box is ticked.
  - Initiative is the Dexterity modifier unless you give another.
  - Experience points and the proficiency bonus come from the challenge rating.
- **Traits, actions and the other sections** take one entry a line, written as *Name. What it does.* The name is everything before the first full stop, and is set in bold italic. Sections left empty are left out.
- **Legendary actions** have a line of their own above them, for how many uses there are and when they are taken.
- **Double-click a stat block**, or put the caret on it and choose **Adventure ▸ Edit Stat Block**, to change it. A click selects the whole block, to copy, cut or delete it like a single character. Every change is one undo step.
- **A long stat block** carries on into the next column or page.
- **On the text screen** the dialog has every field on one line. A section's entries share a line, separated by `//`.
- **In other formats** a stat block looks the same: shaded, with a bar at the top and bottom.

## The SRD library {#srd-library}

**Adventure ▸ SRD Library** opens the reference content of the System Reference Document 5.2.1: 330 monsters, 339 spells, 258 magic items and the 15 conditions.

![The SRD library: a search, its matches, and the chosen entry as it will go in](shot:dialog-srd-library)

- **Search** by name, or by any words in the text. Names that start with what you type come first, then names that contain it, then entries that mention it. The buttons under the search narrow it to one kind.
- **The right-hand side** shows the chosen entry as it will look in your document.
- **Insert** (or [[Enter]], or a double-click) puts it in at the caret:
  - a **monster** as a stat block, which you can then edit like any other: rename it, change its numbers, add an action;
  - a **spell, magic item or condition** as ordinary text, its name as a Heading 3.
- **The credit.** The SRD's licence (Creative Commons Attribution 4.0) asks that a work using it says so. The first time you insert anything, #Writer adds the credit wording the licence requires at the end of the document, once. Leave it in if you publish your adventure.
- **On the text screen** the library has a search line, the kinds, the list of matches, and the chosen entry's text beside it.

## Building encounters {#encounters}

**Adventure ▸ Encounter Builder** weighs a combat encounter the way the 2024 rules do. Each character has an XP budget for a Low, Moderate or High difficulty encounter at their level, and the party's budget is those added up. The encounter's XP is its monsters' XP added up, with no multipliers.

![The Encounter Builder: a party, its monsters, and the difficulty](shot:dialog-encounter)

- **The party:** how many characters, and their level. A second line takes characters of another level, for a party of mixed levels. The adventure remembers the party for next time.
- **Monsters:** search the stat blocks already in your document (listed first) and the SRD's monsters. **Add** (or [[Enter]], or a double-click) adds one. On the right, **+1** and **−1** change how many, and **In Its Lair** counts the XP a creature is worth in its lair, where it has one.
- **The verdict** updates as you go: the total XP, the three budgets, and where the total falls among them (Low, Moderate, High, or Beyond High). The bar fills towards the High budget.
- **Insert Encounter** puts a DM note at the caret that sums it up, for example: "Encounter (Moderate): 2 Bugbear Warriors (400 XP) and 2 Goblin Bosses (400 XP), 800 XP in all, for four 3rd-level characters…". It also adds stat blocks for any monsters the document doesn't have yet, unless you untick that box. If any of them come from the SRD, its credit is added once, as for the library.
- **On the text screen** the party, the search, the matches and the encounter each have their place. [[Enter]] on a match adds one; [[Enter]] on the encounter's list takes one away. Word, RTF and LaTeX files also keep the whole creature hidden inside, so it opens as a stat block you can edit. In other programs it is ordinary formatted text.

## Rolling dice {#dice}

**Tools ▸ Dice Roller** rolls anything 5e or DCC asks for, in any document, adventure or not.

![The Dice Roller: a roll, each die, and the rolls so far](shot:dialog-dice 70%)

- **Type a roll** and press [[Enter]] or **Roll**: `2d6+1`, `d20`, `d%` (or `d100`), `3d6-2`, `d30+d24`.
  - `4d6dl1` drops the lowest die, and `2d20kh1` keeps the highest (`kl` keeps the lowest).
  - `adv` and `dis` are 5e's advantage and disadvantage, and take a modifier: `adv+5`.
- **Or click a die**, from d2 to d100, DCC's d3, d5, d7, d14, d16, d24 and d30 among them. **Dice** says how many to roll and **plus** what to add.
- **Advantage**, **Disadvantage** and **4d6, drop lowest** (an ability score) are a click each.
- **DCC's dice chain:** **Down a step** and **Up a step** move each die in the roll one step along the chain and roll it. The chain is d3, d4, d5, d6, d7, d8, d10, d12, d14, d16, d20, d24, d30, so a d20 steps to a d16 or a d24.
- **The result** shows the total, each die (a dropped one in brackets), what the roll could come to, and a natural 20 or natural 1 on a lone d20.
- **Rolled so far** lists the session's rolls, latest first; double-click one to roll it again.
- **Insert** puts the result in at the caret as a stat block writes hit points, `13 (d24+2)`, and leaves the roller open.

**A roll written in your text can be rolled where it is.** Hold [[Ctrl]] and click a roll such as the `2d6` in "Hit Points 7 (2d6)" or the `1d8 + 2` in a monster's attack. Or right-click it and choose **Roll 2d6**. The status bar says what came up, and the roll joins the roller's list. A link's Ctrl+click still follows the link.

**On the text screen** the roller is a box: type a roll, **Roll** shows what came up and stays open, and **Insert** puts in the last one.

The dice are .NET's own random numbers, seeded afresh each time #Writer starts. Every face is equally likely, whatever the die.

# Pages, sections and columns {#pages}

## Views

| View | How | Shows |
|---|---|---|
| Draft | **View ▸ Draft** | Text in one continuous column, fastest for writing |
| Page Layout | **View ▸ Page Layout** | Real sheets: margins, headers and footers, columns, footnotes |
| Text Mode | **View ▸ Text Mode** | The 80 × 25 text screen (see @ref(text-screen)) |

[[F6]] steps through the three. In page layout, **View ▸ Margin Guides** shows the text area as a dotted outline.

@gallery window-draft|Draft view; window-page|Page layout view

## Split window {#split-window}

**View ▸ Split Window** ([[Ctrl+Alt+S]], as in Word) shows the document in two panes, one above the other, so you can read one part while you write another. Each pane scrolls on its own and has its own caret, view and zoom: draft in one and page layout in the other, if you like. What you type in either is in both, and **Undo** takes back the last change whichever pane it was made in. Drag the bar between them to give one more room.

The menus, toolbar, ruler and status bar work on the pane you are in; click in the other to work there. **Split Window** again, or [[Ctrl+Alt+S]], goes back to one pane, keeping the one you were working in. Text Mode is one screen, so it takes the split away.

![The window split: draft above, page layout below](shot:split-window 70%)

## Date and time {#date-time}

**Insert ▸ Date and Time** puts today's date, or the time, at the caret, in any of Word's formats: the list shows each as today looks in it. Tick **Update automatically** for a date that keeps itself up to date, as Word's DATE field does: it shows the date whenever the document is opened or printed, so a letter's date is always today's. Leave it unticked for the date as plain text, which never changes. **Date** can also be when the document was created, or when it was last saved (Word's CREATEDATE and SAVEDATE). The dialog remembers your last choice.

![Date and Time, with Update automatically ticked](shot:dialog-date-time 55%)

[[Alt+Shift+D]] puts in a date field and [[Alt+Shift+T]] a time field at once, as in Word. A date field is one character in the text: select it, delete it or copy it like a letter. In Word documents and Rich Text it is Word's own field, so Word keeps it up to date too; other formats get the date as it was when written.
## Drop caps {#drop-caps}

**Insert ▸ Drop Capital** sets a large first letter for the paragraph the caret is in, as Word's Drop Cap does. **Dropped** sets the letter into the paragraph, and its first lines move over beside it. **In margin** stands it in the margin, and the lines stay where they are. **Lines to drop** sets how tall it is, **Distance from text** how far it stands from the lines, and **Font** gives it a typeface of its own. **None** takes it away.

@gallery drop-cap|A drop cap three lines tall; dialog-drop-cap|The Drop Cap dialog

The letter is still the paragraph's first character, so you edit it as you would any other, and [[Enter]] at the paragraph's end starts a plain paragraph. In Word documents and RTF it is Word's own drop cap, as Word writes it. LaTeX uses `lettrine`, HTML a floated letter, and Markdown has the plain text.

## Formatting marks and hidden text {#formatting-marks}

**View ▸ Formatting Marks** ([[Ctrl+Shift+8]], or **¶** on the toolbar) shows the characters you can't otherwise see, as Word does: **¶** at the end of each paragraph, **·** in each space, **→** across each tab, **↵** at each line break ([[Shift+Enter]]) and **°** in each space that does not break. They are drawn faintly over the text, so nothing moves, and they are never printed or exported.

![Formatting marks, and hidden text shown underlined with dots](shot:formatting-marks)

**Hidden text** ([[Ctrl+Shift+H]], **Format ▸ Text ▸ Hidden**, or **Hidden** in the Font dialog) stays in the document but takes no room: the text around it closes up, and it is never printed or put in a PDF. With formatting marks shown, it shows too, underlined with dots, so you can find it, edit it or make it ordinary text again. Use it for notes to yourself, or answers on a worksheet.

Hidden text is kept in Word documents and Rich Text, where Word treats it the same way, and Word's own hidden text comes in as hidden. Markdown, HTML and LaTeX leave it out.

## Zoom

**View ▸ Zoom In** ([[Ctrl]] with the keypad's **+**), **Zoom Out** ([[Ctrl]] with the keypad's **-**) and **Zoom Reset** ([[Ctrl+0]]) change the size on screen; **Fit Width** and **Fit Page** fit the page to the window. Click the zoom readout on the status bar for 50% to 200%. Zoom never changes the printed size.

## Page setup {#page-setup}

**File ▸ Page Setup** sets the paper, orientation, margins and columns, with a thumbnail of the result.

![Page Setup](shot:dialog-page-setup 70%)

- **Paper size:** Letter, Legal, Tabloid, A4, A5 or Executive.
- **Orientation:** portrait or landscape.
- **Margins:** top, bottom, left and right, in inches.
- **Columns:** how many, the space between them, whether they are equal or one is narrow, and a line between them.
- **Apply to:** the caret's section, or the whole document, when the document has more than one section.
- **Make this the default for new documents:** new documents start with these settings.

A document carries its own page setup, so it prints the same on any computer.

## Watermarks {#watermarks}

**Insert ▸ Watermark** puts words or a picture faintly behind the text of every page, as Word's Printed Watermark does: DRAFT across a first version, CONFIDENTIAL on a report. Choose **Text watermark** and pick Word's words (ASAP, CONFIDENTIAL, COPY, DO NOT COPY, DRAFT and the rest) or type your own, with a font, a size (**Auto** fits it to the page), a colour, **Semitransparent**, and **Diagonal** or **Horizontal**. **Picture watermark** takes a picture, at a scale (**Auto** fits it to the text's width), **Washout** fading it so the text reads over it. **No watermark** takes it away.

@gallery watermark-page|A DRAFT watermark and a double page border; dialog-watermark|Printed Watermark

A watermark shows in page layout, in print and in a PDF; draft view shows the text alone, as Word's does, so #Writer turns to page layout when you add one. In Word documents and Rich Text it is Word's own watermark, in each section's headers, sized as Word sizes its own; Word's watermarks come in as watermarks. LaTeX uses the `draftwatermark` package.

## Page borders {#page-borders}

**File ▸ Page Borders** puts a border round the page, as Word's Page Border does. **Box** rules all four sides; tick and untick **Top**, **Bottom**, **Left** and **Right** for your own (**Custom**). Choose the rule's **Style** (single, double, dotted or dashed), **Color** and **Width**, and **Apply to** the whole document, this section, or only its first page, or all its pages but the first. **Margin** sets how far each side stands from the **Edge of page** (Word's 24 points) or from the **Text**, when the border goes round the header and footer too, as Word's does.

![Page Borders](shot:dialog-page-borders 55%)

Page borders are drawn in page layout, print and PDF, and kept in Word documents and Rich Text, both ways.

## Line numbers {#line-numbers}

**Format ▸ Paragraph ▸ Line Numbers** numbers the lines down the left of the text, as Word's Line Numbers does: for a contract, a script, or lines of verse to refer to. Tick **Add line numbering**, then choose the first number (**Start at**), how far the numbers stand from the text (**From text**: Auto is a quarter of an inch), and **Count by** to show only every so many (5, 10, 15 and so on), all the lines still counted. **Numbering** starts again on each page, at each section, or runs on through the document (**Continuous**).

@gallery line-numbers|A poem numbered, its title left out; dialog-line-numbers|Line Numbers

Every line of the body text is counted, blank ones too, but not a table's, nor headers, footers or notes, as in Word. **Format ▸ Paragraph ▸ Suppress Line Numbers** (or **Suppress line numbers** in the Paragraph dialog) leaves a paragraph's lines out, numbered and counted neither: a title, a heading. Line numbers show in page layout and print, not in draft view, and are kept in Word documents and Rich Text, both ways.

## Hyphenation {#hyphenation}

**Tools ▸ Hyphenation** breaks long words at the ends of lines, as Word's automatic hyphenation does, so justified text has smaller gaps and ragged text an evener edge. Tick **Automatically hyphenate document**; it is off to begin with, as in Word. A word is broken only where English allows it (hy-phen-ation, not hyph-enation), by the same patterns TeX uses, with at least two letters before the break and three after. **Hyphenate words in CAPS** breaks words in capitals too. The **Hyphenation zone** is how much room a line may leave at its end before a word is broken: wider breaks fewer words, narrower makes evener lines. **Limit consecutive hyphens to** stops a run of broken lines.

@gallery hyphenation|A justified paragraph with its long words broken; dialog-hyphenation|Hyphenation

The words themselves never change: the hyphen is only drawn, and moves if the line does. **Don't hyphenate** in the Paragraph dialog keeps a paragraph's words whole, for a heading or an address. [[Ctrl+-]] puts an *optional hyphen* where you want a word broken: it shows only when a line ends there, hyphenation on or off, and a word with one breaks only there. [[Ctrl+Shift+-]] puts a *non-breaking hyphen*, which no line ends at, for a number or a name. All of it is kept in Word documents and Rich Text, as Word's own, both ways; LaTeX hyphenates in its own way, and takes the optional hyphens as TeX's `\-`.
## Sections {#sections}

A section is a part of the document with its own page setup, columns, header, footer and page numbering. **Insert ▸ Section Break** ends the section at the caret:

- **Next Page:** the new section starts on a new page.
- **Continuous:** the new section starts straight away, on the same page. Use this to change the number of columns partway down a page.
- **Odd Page** and **Even Page:** the new section starts on the next odd-numbered (or even-numbered) page, as a book's chapters start on a right-hand page. When the next page would be the wrong kind, #Writer leaves one page blank, with no header or footer, as Word prints it.

The status bar shows `Sec 2/3` once there are sections. Page Setup and Header and Footer then work on the caret's section.

## Columns {#columns}

Choose the number of columns in **Page Setup**. Text runs down the first column to the foot of the page, then into the next. Before a continuous section break, the columns are balanced so they end level. Two columns can be unequal, a narrow one at the left or right, and can have a line between them. [[Ctrl+Shift+Enter]] moves on to the next column at once. Columns show in page layout view, in print and in a PDF; draft view runs them as one column, as Word's does, and the status bar says so when a document with columns is opened or started there, the adventure templates among them.

![Two columns with a line between](shot:columns 70%)

## Headers and footers {#headers}

**File ▸ Header and Footer** sets the text at the top and bottom of every page. Each has three slots, **Left**, **Centre** and **Right**, and buttons that insert fields:

| Field | Becomes |
|---|---|
| `{page}` | The page number |
| `{pages}` | The number of pages |
| `{date}`, `{time}` | Today's date, the time now |
| `{name}` | The document's file name |

So `Page {page} of {pages}` in the centre of the footer prints "Page 3 of 12".

![Header and Footer](shot:dialog-header-footer 75%)

- **Different first page:** the section's first page has a header and footer of its own, or none: leave its slots empty for a title page without them.
- **Different odd and even pages:** even-numbered pages have a header and footer of their own, as in a book, where the page number sits on the outside edge. It applies to the whole document, as in Word. With either ticked, **Pages** chooses which pages' header and footer the slots are showing: odd, even or first.
- **Same as previous section:** a section can share the header or footer before it, or have its own.
- **Page numbers:** a section can continue from the last, or start again at any number, written as `1, 2, 3`, `i, ii, iii`, `I, II, III`, `a, b, c` or `A, B, C`.

In Word and Rich Text files the page numbers are real fields, so they stay right after editing there.

# Find and Replace {#find}

**Edit ▸ Find** ([[Ctrl+F]]) and **Edit ▸ Replace** ([[Ctrl+H]]) open the same dialog. It stays open while you work in the document.

![Find and Replace, with a regular expression](shot:dialog-find 75%)

- Type what to find. The dialog counts the matches as you type.
- **Find Next** ([[Enter]] or [[F3]]) selects the next match and says which it is: `Match 3 of 12`. **Find Previous** ([[Shift+Enter]] or [[Shift+F3]]) goes back.
- **Replace** replaces the selected match, then finds the next. **Replace All** replaces every match as one undo step.
- Replacements keep the formatting of the text they replace. With **Match case** off, a replacement takes the capitals of what it replaces, as in Word: replacing `cat` with `dog` turns `Cat` into `Dog` and `CAT` into `DOG`.
- If you select a word before opening the dialog, it is filled in for you.
- Find and Replace go through **footnotes and endnotes** too. The count says how many matches are in notes, **Find Next** selects a note's mark and shows its words when the next match is there, and **Replace All** changes the notes in the same undo step.

| Option | Effect |
|---|---|
| Match case | `Garden` does not find `garden` |
| Whole word | `cat` does not find `concatenate` |
| Wrap around | Searching carries on from the top after the end |
| Use regular expressions | What you type is a pattern (below) |
| Use wildcards | What you type uses Word's wildcards (below) |
| Match prefix | `cat` finds `cattle` but not `bobcat`: the start of a word |
| Match suffix | `cat` finds `bobcat` but not `cattle`: the end of a word |

## Special characters

Word's special characters work in Find and Replace, typed with a caret or picked from **Special**, which puts the one you choose into the box you were last in:

| Type | Finds | | Type | Finds |
|---|---|---|---|---|
| `^p` | a paragraph mark | | `^?` | any one character |
| `^t` | a tab | | `^#` | any digit |
| `^l` | a line break | | `^$` | any letter |
| `^s` | a non-breaking space | | `^w` | white space |
| `^+` | an em dash | | `^f` | a footnote's mark |
| `^=` | an en dash | | `^e` | an endnote's mark |
| `^~` | a non-breaking hyphen | | `^g` | a picture |
| `^-` | an optional hyphen | | `^^` | a caret |

In **Replace with**, `^&` is the text that was found, so `[^&]` puts brackets round each match. `^p` there starts a new paragraph.

## Wildcards

With **Use wildcards**, Find reads Word's own patterns. Wildcard searches always match case, as Word's do.

| Type | Finds | Example |
|---|---|---|
| `?` | any one character | `?at` finds cat, sat, mat |
| `*` | any run of characters, as few as will do | `c*t` finds cat, and `c` to the next `t` |
| `[abc]`, `[a-z]` | one of these | `[bcm]at` finds bat, cat, mat |
| `[!a-z]` | any one but these | `[!bcm]at` finds sat, hat |
| `{2}`, `{2,}`, `{1,3}` | so many of what is before | `colou{1,2}r` finds colour and colouur |
| `@` | one or more of what is before | `colo@r` finds color |
| `<`, `>` | the start, the end of a word | `<cat` finds cat and cattle |
| `( )` | a group, for `\1` in Replace with | `(?)(attle)` and `\2-\1` turn cattle into attle-c |
| `\` | the next character as it is | `\?` finds a question mark |

## Finding and replacing formatting

**Format...** sets the formatting to look for, or to give, in the box you were last in: bold, italic, underline and the rest, the font, its size and colour, superscript or subscript, highlighting, and the paragraph's style. A box filled in means the text must have it; a box ticked off means it must not; a grey box means either. **No Formatting** takes it away again. What each box asks for is written under them.

![Find Format](shot:dialog-find-format 60%)

- With formatting and nothing typed in **Find what**, each stretch of text with that formatting is a match: every bold phrase, for instance.
- With formatting for **Replace with** and nothing typed there, Replace keeps the text and only changes its formatting: find bold, replace with italic and not bold, and every bold phrase turns italic.
- Typed text and formatting together find the text only where it has that formatting, and replace it with new text in the new formatting.

The options are remembered for next time. After you close the dialog, [[F3]] and [[Shift+F3]] still find the next and previous match.

## Regular expressions {#regex}

A regular expression describes text instead of spelling it out: `\d+` means "one or more digits". #Writer uses .NET's regular expressions. These are the parts you need most:

| Pattern | Matches |
|---|---|
| `.` | Any one character (not the end of a paragraph) |
| `\d`, `\w`, `\s` | A digit; a letter, digit or underscore; a space or tab |
| `[aeiou]`, `[^aeiou]` | One of these characters; any but these |
| `x*`, `x+`, `x?` | None or more, one or more, none or one of `x` |
| `x{3}`, `x{2,4}` | Exactly three, two to four |
| `^`, `$` | The start, the end of a paragraph |
| `\b` | The edge of a word |
| `(...)` | A group, which the replacement can use |
| `a\|b` | `a` or `b` |
| `\n` | The end of a paragraph itself |
| `\.`, `\(`, `\$` | A full stop, bracket or dollar sign itself |

In the replacement:

| Write | To insert |
|---|---|
| `$1`, `$2` | What the first, second group matched |
| `${name}` | What the group `(?<name>...)` matched |
| `$0` | The whole match |
| `$$` | A dollar sign |
| `\t` | A tab |
| `\n` | A new paragraph |

Some examples:

| Find | Replace | Does |
|---|---|---|
| `(\d{4})-(\d\d)-(\d\d)` | `$3/$2/$1` | Turns `2026-10-16` into `16/10/2026` |
| `^(\w+), (\w+)$` | `$2 $1` | Turns `Smith, Ada` into `Ada Smith` |
| `\s+$` | (nothing) | Removes spaces at the ends of paragraphs |
| `\n\n` | `\n` | Removes empty paragraphs |
| `; ` | `\n` | Splits a list into one paragraph per item |
| `\bteh\b` | `the` | Fixes a typing slip, whole words only |

If a pattern has a mistake, the dialog says what it is (`Pattern error: Not enough )'s (at character 10).`) instead of searching. A pattern that would take too long is stopped after two seconds, with a message.

> **Tip:** With regular expressions on, a word you select before opening the dialog is filled in with any special characters escaped, so it still finds exactly itself.

# Spelling {#spelling}

**Tools ▸ Check Spelling** ([[F7]]) turns spell checking on and off. Words the dictionary does not know get a red wavy underline. Right-click one for:

- **Suggestions:** click one to replace the word.
- **Ignore:** stop marking this word until #Writer closes.
- **Add to Dictionary:** never mark it again. Your words are kept in `dictionary.txt`.

#Writer has no dictionary of its own: it uses the dictionaries Windows has for your languages, and the words you have added to Windows too.

> **Note:** Spell checking needs Windows. On other systems the menu item says it is not available.

## The thesaurus {#thesaurus}

**Tools ▸ Thesaurus** ([[Shift+F7]], as in Word) looks up the word at the caret, or the word just before it, or what you have selected, and offers other words for it.

@shot dialog-thesaurus|The Thesaurus: the meanings of "happy", and the synonyms of the first

- **Meanings** lists the word's senses, each headed by a word and its part of speech, such as "cheerful (adj.)", with a short definition under the lists. **Antonyms**, when it has some, come last.
- **Synonyms** lists the words for the meaning chosen. Click one to put it in **Replace with**, or type your own.
- **Replace** puts the word in for the one in the text. It takes the word's capitals ("Happy" becomes "Cheerful") and its lettering, stays selected, and [[Ctrl+Z]] takes it back.
- **Look Up** looks up the word in Replace with, to go further; a double-click on a synonym does the same. **Previous** goes back.
- **A word in another form** is found and answered in that form: "ran" offers sped, hurried, went; "houses" offers homes and dwellings; "bigger" offers larger. Phrases such as "take part" are left as they are, as in Word.
- **A word it does not have** gets "Not found." and an alphabetical list of the words near it.

**Right-click a word** (one spelled right) for **Synonyms**: its first eight, in the word's form, and **Thesaurus...** to open the dialog.

The words come from Princeton's WordNet 3.0, which #Writer carries with it, so the thesaurus needs no connection and works on any system. Its lists are much like Word's, though not the same words: Word's thesaurus is Microsoft's own.

# Printing and exporting {#printing}

## Print Preview

**File ▸ Print Preview** ([[F5]]) shows the pages exactly as they will print, from the same layout as the screen. Step through them with the arrow buttons, fit a page or its width to the window, zoom in and out, and print from there.

![Print Preview](shot:dialog-print-preview)

## Printing

**File ▸ Print** ([[Ctrl+P]], or [[Shift+F5]]) opens the print dialog.

![Print](shot:dialog-print 60%)

| Setting | Choices |
|---|---|
| Printer | Any printer Windows knows; **Properties** opens the printer's own settings (trays, quality, finishing) |
| Page range | All pages, or from one page to another |
| Print | Every page in the range, odd pages only, or even pages only |
| Copies, Collate | How many; whether each copy is printed whole before the next |
| Two-sided | One-sided, or both sides flipped on the long or short edge |
| Colour | Colour or greyscale |
| Pages per sheet | 1, 2, 4 or 6 |
| Scale | Actual size, fit to the printable area, or a percentage |
| Print each page as an image | Off: for a printer that misprints text (see below) |

The line at the foot of the dialog says how many pages will print, and on how many sheets when several go to a sheet.

**How pages reach the printer.** #Writer sends the printer the page itself — text as text in its own fonts, lines and shading as shapes — and the printer draws it at its own full resolution, however fine. Small type and thin rules come out sharp, long documents spool quickly, and printing to **Microsoft Print to PDF** makes a PDF whose text can be selected and searched. It is the same layout as the screen and Print Preview, so the paper always matches what you saw.

Two things are printed instead as an image of each page, at 300 dots per inch: a document whose sections differ in paper size or orientation (one print job cannot change paper partway through), and a printer that cannot take a page this way. You can also choose **Print each page as an image** yourself, if a printer misprints text; that is how #Writer printed before version 0.17.

## Exporting {#exporting}

The **File** menu exports the document without changing its own file:

| Command | Makes |
|---|---|
| Export as PDF | A PDF of the pages exactly as Print Preview shows them: text in its own fonts, which can be selected and searched; pictures, tables, equations, sections, columns, headers, footers and notes; the table of contents linked to its headings, and the headings as bookmarks |
| Export as DOCX | A Word document |
| Export as RTF | A Rich Text document |
| Export as LaTeX | A complete `.tex` file, ready to compile with pdfLaTeX, XeLaTeX or LuaLaTeX, with its pictures beside it |

See @ref(file-formats) for what each format keeps.

# Themes and the screen {#themes}

**View ▸ Theme** changes how #Writer looks. Themes change only the screen: printing and exporting are never affected.

| Theme | Look |
|---|---|
| Modern | Light, clean, the default |
| Modern Dark | Dark chrome and a dark page. Document colours are turned for the dark page, on screen only |
| Match Windows | Modern or Modern Dark, following Windows' light or dark setting as it changes |
| DOS Blue | White on blue, in CGA's sixteen colours |
| Amber Phosphor | An amber monochrome monitor |
| Green Phosphor | A green monochrome monitor |

**View ▸ Theme ▸ White Page in Dark Mode** keeps a white page under the dark chrome, if you prefer. [[Shift+F6]] steps through the main themes.

@gallery theme-modern|Modern; theme-modern-dark|Modern Dark; theme-dos|DOS Blue; theme-amber|Amber Phosphor; theme-green|Green Phosphor

## Experimental themes

**View ▸ Theme ▸ Experimental (Beta)** has four themes after classic computers. They are marked beta because their palettes are deliberately tiny, so some documents look odd on them.

| Theme | After |
|---|---|
| Classic Mac | The black-and-white Macintosh |
| NeXT Greyscale | NeXTSTEP's four greys |
| Atari ST | GEM's four colours |
| Amiga Workbench | Workbench 1.3's blue, white, black and orange |

On these themes, document colours show as the nearest the machine had, and the colour pickers offer only those.

@gallery theme-mac|Classic Mac; theme-next|NeXT Greyscale; theme-atari|Atari ST; theme-amiga|Amiga Workbench

## The CRT

The retro themes draw the window as a picture tube: scanlines, a soft phosphor glow and darkened corners, and on the text screen the curve of the glass. **View ▸ CRT Effects** turns this off.

# The text screen {#text-screen}

**View ▸ Text Mode** ([[F6]] until you reach it) turns the whole window into an 80 × 25 character screen, like a word processor of the late 1980s: a menu bar on the top line, the document, a status line and the function-key legend at the bottom.

![The text screen, on the DOS Blue theme](shot:text-screen)

- Text wraps at the page's real line length, ten characters to the inch, and a page break falls every 54 lines.
- Bold is shown bright and italic in a colour. Equations show as `$latex$` and notes as `[1]`.
- On DOS Blue the screen uses CGA's sixteen colours; on the phosphor themes, one colour in shades.
- Editing, undo, Find and every keymap work exactly as in the other views.

## Menus and dialogs

The menus are the real menus, drawn in boxes. Open them with [[Alt]] and a letter, with [[F10]], or by pressing and releasing [[Alt]] alone; move with the arrow keys, [[Enter]] and [[Esc]], or the mouse.

![A menu on the text screen](shot:text-menu)

Every dialog has a text-screen version: Find, Open and Save, Page Setup, Print and the rest. Use [[Tab]] to move between fields, [[Space]] to tick a box, and [[Enter]] for the default button. Only Print Preview switches back to graphics while it is open.

![Find and Replace on the text screen](shot:text-find)

With several documents open, the status line shows `Doc 2/3`, and the Window menu lists them.

# Keyboards {#keyboards}

## The function keys {#function-keys}

The function-key bar along the bottom shows what [[F1]] to [[F10]] do. Each key has four layers: alone, and with [[Shift]], [[Ctrl]] or [[Alt]]. Hold a modifier and the bar shows that layer. You can also click a key on the bar. Each column keeps a theme: [[F2]] is files, [[F3]] searching, [[F5]] output.

@functionkeys

## Menus by keyboard {#menus-by-keyboard}

Every menu, and every item in every menu, has its own underlined letter.

- [[Alt]] and a menu's letter opens it: [[Alt+F]] for File. Then press an item's letter alone.
- [[F10]] gives the menu bar the keyboard without [[Alt]], which is how to reach the menus when the Emacs keymap is using [[Alt]].
- The arrow keys move through open menus; [[Esc]] closes them.

## Keymaps

**Tools ▸ Keyboard** chooses how the editing keys behave; [[Ctrl+F7]] steps through the choices. The status bar shows `EMACS` or `WS` while one is on. The menus, the function keys and the window's own shortcuts work in every keymap, unless the keymap uses that key itself.

### Standard

The keys in this manual: the ones every Windows program uses.

### Emacs

The Emacs editor's keys for moving and editing. [[Alt]] is Emacs's Meta key, so press [[F10]] for the menus. For the same reason [[Alt+X]] does not turn codes into characters here: use **Insert ▸ Symbol**.

@emacs

### WordStar

WordStar's keys, from the program many people first wrote on. The "cursor diamond" [[Ctrl+E]] [[Ctrl+S]] [[Ctrl+D]] [[Ctrl+X]] moves the caret. [[Ctrl+Q]] starts quick moves, and [[Ctrl+K]] starts block commands. A block stays marked while you move about, so you can copy or move it elsewhere. Place markers follow the text as you edit round them.

@wordstar

## Typewriter sounds

**Tools ▸ Typewriter Sounds** plays a typewriter as you type: a strike for each key, a duller thump for the space bar, a tick for [[Backspace]], the carriage return's ratchet and thud for [[Enter]], and the margin bell eight characters before the end of a line. The sounds are made as you type, never recorded, and are off until you turn them on. Windows only.

# Limits and troubleshooting {#limits}

## Things to know

- **Typing in Chinese, Japanese or Korean** through an input method is not yet supported. Western keyboards and dead keys work.
- **Very long documents** open in a fraction of a second (about a sixth of a second for 400 pages on a recent computer). After that, editing is quick.
- **Word 97–2003 `.doc` files** cannot be opened. Open them in Word and save them as `.docx`.
- **Opening Word or Rich Text files** keeps what #Writer can hold:
  - the text of a text box or drawing shape comes in as boxed paragraphs after the paragraph it was anchored to, rather than floating where Word drew it;
  - a chart becomes a line that says "[Chart: …]" in its place;
  - pictures in EMF, WMF or TIFF are converted by Windows as the file opens (on other systems, and for SVG, a placeholder stands in);
  - an embedded spreadsheet or document shows the picture Word shows of it;
  - tracked formatting changes are left out, and headers and footers keep their text only.
- **Pages of a Word document** break where Word's do in most documents. Where #Writer's lettering fits a few words fewer or more to a line than Word's, a long document's pages can drift a line or two from Word's.
- **Fonts a document uses that Windows does not have**, such as Aptos (Word's font since 2023), are taken from Office's own font store when Office is installed. Without it, another font stands in, and the pages run a little longer than in Word.
- **Tracked changes** cover typing, deleting, pasting and Replace All. Formatting, and changes to tables and pictures, are made without being tracked.
- **Printing and spell checking** need Windows. On other systems, printing opens a PDF in your viewer instead.
- **Tabs** cannot yet be dragged to reorder them or into another window.

## If something goes wrong

| Problem | What to do |
|---|---|
| #Writer closed unexpectedly | Start it again and choose **Recover** (see @ref(autosave)) |
| A file will not open | Check its type in @ref(formats); a `.doc` must be saved as `.docx` in Word first |
| Saving asks about the format every time | It asks once per document; choose **Keep** to stop it asking |
| Text is the wrong colour on a dark theme | Colours are turned for the screen only; the printout is unchanged |
| The window opened off-screen | It cannot: a saved position off every screen is ignored. Delete `settings.json` to start afresh |
| The menus do not open with Alt in Emacs mode | Emacs uses Alt; press [[F10]] instead |
| No red underlines | Turn on **Tools ▸ Check Spelling**, and check that Windows has a dictionary for your language |

@appendices

# Menu reference {#menu-reference}

Every command in every menu, with its shortcut. This list is made from the menus themselves, so it always matches them.

@menus

# Keyboard shortcuts {#shortcuts}

## Files and documents

| Keys | Command |
|---|---|
| [[Ctrl+N]] | New document, in a new tab |
| [[Ctrl+O]] | Open |
| [[Ctrl+S]] | Save |
| [[Ctrl+Shift+S]] | Save As |
| [[Ctrl+P]] | Print |
| [[F5]] | Print Preview |
| [[Ctrl+Tab]] / [[Ctrl+Shift+Tab]] | Next / previous document |
| [[Ctrl+W]] | Close the document |
| [[Alt+F4]] | Exit |

## Editing

| Keys | Command |
|---|---|
| [[Ctrl+Z]] | Undo |
| [[Ctrl+Y]] or [[Ctrl+Shift+Z]] | Redo |
| [[Ctrl+X]] / [[Ctrl+C]] / [[Ctrl+V]] | Cut / copy / paste |
| [[Ctrl+Alt+V]] | Paste Special: choose the form to paste |
| [[Ctrl+Alt+S]] | Split the window in two panes, or back to one |
| [[Alt+Shift+D]] / [[Alt+Shift+T]] | A date field / a time field |
| [[Ctrl+A]] | Select all |
| [[Ctrl+F]] / [[Ctrl+H]] | Find / replace |
| [[F3]] / [[Shift+F3]] | Find next / previous |
| [[Ctrl+G]] | Go To |
| [[Insert]] | Overtype on or off |
| [[Ctrl+Backspace]] / [[Ctrl+Delete]] | Delete a word back / forward |
| [[Ctrl+Shift+E]] | Track changes on or off |
| [[Ctrl+Alt+M]] | A new comment |

## Formatting

| Keys | Command |
|---|---|
| [[Ctrl+B]] / [[Ctrl+I]] / [[Ctrl+U]] | Bold / italic / underline |
| [[Ctrl+D]] | The Font dialog |
| [[Ctrl+Shift+=]] / [[Ctrl+=]] | Superscript / subscript |
| [[Ctrl+Shift+K]] / [[Ctrl+Shift+A]] | Small caps / all caps |
| [[Ctrl+Shift+D]] | Double underline |
| [[Ctrl+Shift+C]] / [[Ctrl+Shift+V]] | Copy formatting / paste it onto the selection |
| [[Esc]] | Put the format painter down |
| [[Ctrl+L]] / [[Ctrl+E]] / [[Ctrl+R]] / [[Ctrl+J]] | Align left / centre / right / justify |
| [[Ctrl+M]] / [[Ctrl+Shift+M]] | Indent / outdent |
| [[Ctrl+Shift+N]] | Normal style |
| [[Ctrl+Alt+1]] / [[Ctrl+Alt+2]] / [[Ctrl+Alt+3]] | Heading 1 / 2 / 3 |
| [[Ctrl+Shift+L]] | Bulleted list on or off |
| [[Tab]] / [[Shift+Tab]] | In a list: a level in / out. In a table: next / previous cell |
| [[Alt+Shift+Left]] / [[Alt+Shift+Right]] | Promote / demote a heading |
| [[Alt+Shift+Up]] / [[Alt+Shift+Down]] | Move a heading's section up / down |

## Inserting

| Keys | Inserts |
|---|---|
| [[Shift+Enter]] | A line break |
| [[Ctrl+Enter]] | A page break |
| [[Ctrl+Shift+Enter]] | A column break |
| [[Alt+=]] | An equation |
| [[Alt+X]] | The character for the code before the caret (`2192` gives →), or the code for the character |
| [[Ctrl+Alt+F]] | A footnote |
| [[Ctrl+Alt+D]] | An endnote |
| [[Ctrl+K]] | A hyperlink, or changes the one at the caret |
| [[F9]] | A table |

## Viewing

| Keys | Command |
|---|---|
| [[F6]] | Next view: draft, page layout, text mode |
| [[Shift+F6]] | Next theme |
| [[Ctrl]] and keypad **+** / keypad **-** / [[Ctrl+0]] | Zoom in / out / 100% |
| [[Ctrl+-]] / [[Ctrl+Shift+-]] | An optional hyphen / a non-breaking hyphen |
| [[F10]] | The menu bar |
| [[F1]] | Keyboard reference |

## The function keys

@functionkeys

# Equation reference {#equation-reference}

## Structures

The **Structures** buttons in the equation dialog, typeset by #Writer itself. Change the letters to suit.

@structures

## Symbols

The **Symbols** buttons: type the LaTeX, or click the button.

@symbols

## Also understood

Besides the palette, #Writer understands the everyday commands of LaTeX's `amsmath` package, including `\tfrac`, `\dfrac`, `\binom`, `\operatorname`, `\overset`, `\underset`, `\boxed`, the `matrix`, `pmatrix`, `bmatrix`, `vmatrix`, `cases` and `aligned` environments, and the usual function names `\sin`, `\cos`, `\log`, `\ln`, `\exp`, `\max`, `\min` and `\lim`.

# File formats at a glance {#file-formats}

What each format keeps when #Writer saves or exports to it:

| Feature | .swdoc | .docx | .rtf | .tex | .md | PDF |
|---|---|---|---|---|---|---|
| Character formatting and colours | Yes | Yes | Yes | Yes | Bold, italic, strikethrough, underline, superscript and subscript | Yes |
| Styles and headings | Yes | Yes | Yes | As sections | Headings and quotes | Yes |
| Lists | Yes | Yes | Yes | Yes | Yes | Yes |
| Tables, merged cells, header rows | Yes | Yes | Yes | Yes | Simple tables | Yes |
| Tables inside tables | Yes | Yes | Yes | No | No | Yes |
| Lists in table cells | Yes | Yes | Yes | Markers before each item | Markers before each item | Yes |
| Pictures | Yes | Yes | Yes | Beside the file | Beside the file | Yes |
| Floated pictures | Yes | Yes | Yes | No | In line | Yes |
| Equations | Yes | Word equations | Pictures | Yes | Yes | Vector |
| Footnotes and endnotes | Yes | Yes | Yes | Yes | As footnotes | Yes |
| Hyperlinks | Yes | Yes | Yes | Yes | Yes | Clickable |
| Cross-references | Yes | Word's fields | Word's fields | `\pageref`, links | Links | Clickable |
| Sections and page setup | Yes | Yes | Yes | Yes | No | Yes |
| Columns | Yes | Yes | Yes | Yes | No | Yes |
| Headers, footers, page numbers | Yes | Live fields | Live fields | Yes | No | Yes |
| Line, page and column breaks | Yes | Yes | Yes | Yes | Line breaks | Yes |
| Table of contents | Yes | Word's own | Word's field | Yes | Links | Linked |
| Adventures and their boxes | Yes | Yes | Yes | Yes | Text | Yes |
| Stat blocks | Yes | Yes | Yes | Yes | Text | Shown |
| Tracked changes | Yes | Yes | Yes | Accepted | Accepted | Accepted |
| Comments and replies | Yes | Yes | Yes | No | No | No |
| Document properties | Yes | Yes | Yes | Title, author, subject, keywords | Front matter | Yes |
| Mail merge fields | Yes | Word's own | Word's own | As text | As text | As text |

Opening a file reads back the same features, with the exceptions in @ref(limits).
