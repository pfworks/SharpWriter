param([string]$SharpWriter, [string]$Word, [string]$Report)
# Sets what #Writer and Word made of the same documents side by side, and
# lists every difference worth looking at: a file only one of them could open,
# words missing, and counts — tables, pictures, notes, sections, links, list
# items, headings, equations — that disagree; pages more than a quarter apart.
function Load($path) { $map = @{}; Get-Content $path -Encoding UTF8 | ForEach-Object { $r = $_ | ConvertFrom-Json; $map[$r.file] = $r }; $map }
$sw = Load $SharpWriter
$wd = Load $Word

function Words([string]$text) {
    $counts = @{}
    foreach ($m in [regex]::Matches(($text -replace '[\x00-\x1F￼]', ' '), '[\p{L}\p{N}]+')) { $w = $m.Value.ToLowerInvariant(); $counts[$w] = 1 + [int]$counts[$w] }
    $counts
}
function Overlap($a, $b) {
    $ta = ($a.Values | Measure-Object -Sum).Sum; $tb = ($b.Values | Measure-Object -Sum).Sum
    if ($ta -eq 0 -and $tb -eq 0) { return 1.0 }
    $common = 0
    foreach ($k in $a.Keys) { if ($b.ContainsKey($k)) { $common += [Math]::Min($a[$k], $b[$k]) } }
    $common / [Math]::Max($ta, $tb)
}
function Missing($a, $b, [int]$most = 8) {
    # Words Word has more of than #Writer, most first.
    $gone = foreach ($k in $b.Keys) { $d = $b[$k] - [int]$a[$k]; if ($d -gt 0) { [pscustomobject]@{ Word = $k; Missing = $d } } }
    ($gone | Sort-Object Missing -Descending | Select-Object -First $most | ForEach-Object { "$($_.Word)×$($_.Missing)" }) -join ' '
}

$rows = foreach ($file in ($wd.Keys | Sort-Object)) {
    $s = $sw[$file]; $w = $wd[$file]
    $issues = New-Object System.Collections.Generic.List[string]
    $score = $null
    if (-not $w.ok -and ($s -eq $null -or -not $s.ok)) { $issues.Add('neither opens it') }
    elseif (-not $w.ok) { $issues.Add('only #Writer opens it (Word: ' + $w.error + ')') }
    elseif ($s -eq $null -or -not $s.ok) { $issues.Add('#Writer cannot open it: ' + $s.error) }
    else {
        $a = Words $s.text; $b = Words ([string]$w.text + " " + [string]$w.boxText)
        $score = Overlap $a $b
        if ($score -lt 0.98) { $issues.Add(('text {0:P0} the same; missing: {1}' -f $score, (Missing $a $b))) }
        $wordPictures = [int]$w.pictures + [int]$w.floating
        foreach ($pair in @(@('tables', [int]$s.tables, [int]$w.tables), @('pictures', [int]$s.pictures, $wordPictures),
                            @('footnotes', [int]$s.footnotes, [int]$w.footnotes), @('endnotes', [int]$s.endnotes, [int]$w.endnotes),
                            @('sections', [int]$s.sections, [int]$w.sections), @('links', [int]$s.links, [int]$w.links),
                            @('list items', [int]$s.listParagraphs, [int]$w.listParagraphs), @('headings', [int]$s.headings, [int]$w.headings),
                            @('equations', [int]$s.equations, [int]$w.equations), @('charts', [int]$s.charts, [int]$w.charts), @('contents', [int]$s.contents, [int]$w.contents))) {
            if ($pair[1] -ne $pair[2]) { $issues.Add("$($pair[0]) $($pair[1]) vs Word's $($pair[2])") }
        }
        if ([int]$w.pages -gt 0 -and ([Math]::Abs([int]$s.pages - [int]$w.pages) / [double][int]$w.pages) -gt 0.25 -and [Math]::Abs([int]$s.pages - [int]$w.pages) -gt 1) {
            $issues.Add("pages $($s.pages) vs Word's $($w.pages)")
        }
    }
    [pscustomobject]@{ File = $file; Score = $score; Issues = $issues -join '; '; Count = $issues.Count }
}

$both = $rows | Where-Object { $_.Score -ne $null }
$lines = New-Object System.Collections.Generic.List[string]
$lines.Add("$($rows.Count) files; both opened $($both.Count); text the same (98% or more) in $(($both | Where-Object { $_.Score -ge 0.98 }).Count); no difference at all in $(($rows | Where-Object Count -eq 0).Count)")
$lines.Add("")
foreach ($r in ($rows | Where-Object Count -gt 0 | Sort-Object @{ e = { if ($_.Score -eq $null) { 2 } else { $_.Score } } }, File)) {
    $lines.Add(("{0,-44} {1}" -f $r.File, $r.Issues))
}
$lines | Set-Content -Path $Report -Encoding UTF8
$lines
