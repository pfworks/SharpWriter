param([string]$Folder, [string]$Out, [string[]]$Only = @())
# What Word makes of each Word document in a folder: the same facts the corpus
# harness writes for #Writer, a JSON line a file. Read-only: each is opened
# read-only, with a wrong password so a protected one fails rather than asks,
# no repair, no conversion prompt; nothing is ever saved. Run it through
# run-word-facts.ps1, which restarts Word past a file it hangs on.
$word = New-Object -ComObject Word.Application
$word.Visible = $false
$word.DisplayAlerts = 0
$word.Options.CheckGrammarAsYouType = $false
$word.Options.CheckSpellingAsYouType = $false
$files = Get-ChildItem $Folder -Filter *.docx | Sort-Object Name
if ($Only.Count -gt 0) { $files = $files | Where-Object { $Only -contains $_.Name } }
$missing = [Type]::Missing
try {
    foreach ($f in $files) {
        Set-Content -Path ($Out + '.current') -Value $f.Name -Encoding UTF8
        $facts = [ordered]@{ file = $f.Name }
        $doc = $null
        try {
            # Open(FileName, ConfirmConversions, ReadOnly, AddToRecentFiles, PasswordDocument, PasswordTemplate,
            #      Revert, WritePasswordDocument, WritePasswordTemplate, Format, Encoding, Visible, OpenAndRepair,
            #      DocumentDirection, NoEncodingDialog)
            $doc = $word.Documents.Open($f.FullName, $false, $true, $false, 'not-the-password', 'not-the-password')
            $doc.ActiveWindow.View.Type = 3
            $doc.Repaginate()
            $facts.ok = $true
            $facts.text = $doc.Content.Text
            $facts.paragraphs = $doc.Paragraphs.Count
            $facts.tables = $doc.Tables.Count
            $shapes = @()
            foreach ($t in $doc.Tables) { try { $shapes += "$($t.Rows.Count)x$($t.Columns.Count)" } catch { $shapes += "$($t.Rows.Count)x?" } }
            $facts.tableShapes = $shapes
            # Pictures and embedded objects (in the line or floating); charts on their own;
            # and the text of every text box, a group's included, which Content.Text leaves out.
            $pictures = 0; $charts = 0; $boxText = New-Object System.Text.StringBuilder
            foreach ($s in $doc.InlineShapes) { switch ($s.Type) { { $_ -in 1, 2, 3, 4 } { $pictures++ } 12 { $charts++ } } }
            function ShapeFacts($shape) {
                switch ($shape.Type) { { $_ -in 7, 10, 11, 13 } { $script:pictures++ } 3 { $script:charts++ } 6 { foreach ($g in $shape.GroupItems) { ShapeFacts $g } } }
                try { if ($shape.TextFrame.HasText) { [void]$boxText.Append(' ').Append($shape.TextFrame.TextRange.Text) } } catch { }
            }
            foreach ($s in $doc.Shapes) { ShapeFacts $s }
            $facts.pictures = $pictures
            $facts.floating = 0
            $facts.charts = $charts
            $facts.boxText = $boxText.ToString()
            $facts.footnotes = $doc.Footnotes.Count
            $facts.endnotes = $doc.Endnotes.Count
            $facts.sections = $doc.Sections.Count
            $facts.links = $doc.Hyperlinks.Count
            # List paragraphs that show a number or a bullet: numbering of format "none" shows nothing.
            $shown = 0
            foreach ($lp in $doc.ListParagraphs) { if ($lp.Range.ListFormat.ListString) { $shown++ } }
            $facts.listParagraphs = $shown
            $facts.comments = $doc.Comments.Count
            $facts.trackedChanges = $doc.Revisions.Count
            $facts.pages = $doc.ComputeStatistics(2)
            $facts.contents = $doc.TablesOfContents.Count
            $facts.equations = $doc.OMaths.Count
            $headings = 0
            if ($doc.Paragraphs.Count -le 3000) { foreach ($p in $doc.Paragraphs) { if ($p.OutlineLevel -lt 10) { $headings++ } } }
            $facts.headings = $headings
            $facts.columns = ($doc.Sections | ForEach-Object { $_.PageSetup.TextColumns.Count } | Measure-Object -Maximum).Maximum
        }
        catch {
            $facts.ok = $false
            $facts.error = $_.Exception.Message + " (line " + $_.InvocationInfo.ScriptLineNumber + ")"
        }
        finally {
            if ($doc -ne $null) { try { $doc.Close([ref]0) } catch { } }
        }
        Add-Content -Path $Out -Value ($facts | ConvertTo-Json -Compress -Depth 4) -Encoding UTF8
    }
}
finally { $word.Quit() }
