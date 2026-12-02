param([string]$Folder, [string]$Out, [string[]]$Files, [int]$Pages = 3)
# Word's pages of some documents, as Word lays them out, saved as PNG: each
# page's picture (EnhMetaFileBits, an EMF of the page) drawn by Windows.
# Read-only; nothing is saved but the pictures. ExportAsFixedFormat would
# be simpler, but it hangs a hidden Word.
Add-Type -AssemblyName System.Drawing
New-Item -ItemType Directory -Force $Out | Out-Null
$word = New-Object -ComObject Word.Application
$word.Visible = $false
$word.DisplayAlerts = 0
try {
    foreach ($name in $Files) {
        $doc = $word.Documents.Open((Join-Path $Folder $name), $false, $true, $false, 'not-the-password', 'not-the-password')
        try {
            $doc.ActiveWindow.View.Type = 3
            $doc.Repaginate()
            $pane = $doc.ActiveWindow.Panes.Item(1)
            $count = [Math]::Min($Pages, $pane.Pages.Count)
            for ($n = 1; $n -le $count; $n++) {
                $bits = [byte[]]$pane.Pages.Item($n).EnhMetaFileBits
                $stream = New-Object System.IO.MemoryStream(, $bits)
                $metafile = New-Object System.Drawing.Imaging.Metafile($stream)
                # A US Letter or A4 page at 96 dpi, the size the PDF pages are rendered at.
                $width = 816; $height = [int]($width * $metafile.Height / [Math]::Max(1, $metafile.Width))
                $bitmap = New-Object System.Drawing.Bitmap($width, $height)
                $g = [System.Drawing.Graphics]::FromImage($bitmap)
                $g.Clear([System.Drawing.Color]::White)
                $g.SmoothingMode = 'HighQuality'; $g.TextRenderingHint = 'AntiAliasGridFit'
                $g.DrawImage($metafile, 0, 0, $width, $height)
                $bitmap.Save((Join-Path $Out (([IO.Path]::GetFileNameWithoutExtension($name)) + "-word-$n.png")), [System.Drawing.Imaging.ImageFormat]::Png)
                $g.Dispose(); $bitmap.Dispose(); $metafile.Dispose(); $stream.Dispose()
            }
            "$name : $($pane.Pages.Count) pages, $count drawn"
        }
        finally { $doc.Close([ref]0) }
    }
}
catch { "ERROR: " + $_.Exception.Message + " (line " + $_.InvocationInfo.ScriptLineNumber + ")" }
finally { $word.Quit() }
