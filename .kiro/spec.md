# SharpWriter (#Writer) - Product Specification

## Overview
SharpWriter is a word processor inspired by Microsoft Word for Windows 1.1a and the DOS
word processors before it, built with C# and Avalonia on .NET 8. It edits a real
paragraph-and-run document model, lays it out in pages, prints, imports and exports
Word and RTF documents, and has a full 80x25 text mode.

This file is a summary. **FEATURES.md is the record**: every feature, the decisions
behind it, the bugs found building it, and what is not yet verified. README.md covers
building, tests and limitations; installer/README.md the Windows installer.

## What it does
- **Editing**: a custom editor over a run-based model; per-selection character and
  paragraph formatting, named styles, lists, tables with merged cells, pictures inline
  or floated with text wrap, headers and footers with page fields; undo/redo that
  restores formatting; Find/Replace; Go To; word count; spell check (Windows).
- **Pages**: draft, page layout and text views; page setup; print preview; printing
  (Windows); zoom with fit-width and fit-page.
- **Files**: native `.swdoc` (JSON); opens and saves `.docx` and `.rtf`; exports PDF,
  DOCX and RTF; recent files; autosave with crash recovery; opens the file it is started
  with.
- **Character**: four themes (Modern, DOS Blue with CGA colours, Amber and Green
  phosphor) with an optional CRT effect; a whole-app 80x25 text mode; a function-key bar
  on four modifier layers; keyboard menus; Standard, Emacs and WordStar keymaps;
  synthesised typewriter sounds.

## Architecture
- Entry: `Program.cs` -> `App.axaml` -> `MainWindow` (partial classes by concern).
- Model: `SharpWriter/Model` - UI-free; offsets index `TextDocument.GetText()`.
- Editor: `DocumentEditor` (layout, rendering, input), `DocumentEditor.TextMode`.
- Text mode: `SharpWriter/TextMode` - cell buffer, text menus and dialogs, CRT overlay.
- Import/export: `SharpWriter/Import` (RTF, DOCX) and `ExportHelper` (PDF, DOCX, RTF).
- Tests: `SharpWriter.Tests` (unit) and `tools/*-harness` (headless layout, export,
  chrome and input harnesses).

## Next
Phase 7 works through what earlier phases deferred: see FEATURES.md.
