param([string]$Folder, [string[]]$Files, [int]$Most = 12)
# Each of the first paragraphs' page and top, as Word lays them out (points). Read-only.
$word = New-Object -ComObject Word.Application
$word.Visible = $false
$word.DisplayAlerts = 0
try {
    foreach ($name in $Files) {
        $doc = $word.Documents.Open((Join-Path $Folder $name), $false, $true, $false, 'not-the-password', 'not-the-password')
        try {
            $doc.ActiveWindow.View.Type = 3
            $doc.Repaginate()
            "== $name"
            $count = [Math]::Min($Most, $doc.Paragraphs.Count)
            for ($n = 1; $n -le $count; $n++) {
                $p = $doc.Paragraphs.Item($n)
                $r = $p.Range
                $start = $doc.Range($r.Start, $r.Start)
                $text = $r.Text -replace "[\r\n\f\x0B]", ' ' -replace "\x0C", '<pb>'
                if ($text.Length -gt 30) { $text = $text.Substring(0, 30) }
                $codes = ($r.Text.ToCharArray() | Select-Object -First 3 | ForEach-Object { [int]$_ }) -join ','
                "{0,3} page {1} top {2,6:0.0} after {3,4} [{4}] {5}" -f $n, $start.Information(3), $start.Information(6), $p.SpaceAfter, $codes, $text
            }
        }
        finally { $doc.Close([ref]0) }
    }
}
catch { "ERROR: " + $_.Exception.Message + " (line " + $_.InvocationInfo.ScriptLineNumber + ")" }
finally { $word.Quit() }
