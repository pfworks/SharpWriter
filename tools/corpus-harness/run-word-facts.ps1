param([string]$Folder, [string]$Out, [int]$SecondsPerFile = 45)
# Runs word-facts.ps1 over a folder in a background job, and when Word hangs on
# a file (a dialog it will not show, a document it cannot lay out), kills the
# Word it started, notes that file as a hang, and carries on after it.
$script = Join-Path $PSScriptRoot 'word-facts.ps1'
if (Test-Path $Out) { Clear-Content $Out }
$all = Get-ChildItem $Folder -Filter *.docx | Sort-Object Name | Select-Object -ExpandProperty Name
while ($true) {
    $done = if (Test-Path $Out) { Get-Content $Out -Encoding UTF8 | ForEach-Object { ($_ | ConvertFrom-Json).file } } else { @() }
    $left = @($all | Where-Object { $done -notcontains $_ })
    if ($left.Count -eq 0) { break }
    $started = Get-Date
    $job = Start-Job -ScriptBlock { param($s, $f, $o, $only) & $s -Folder $f -Out $o -Only $only } -ArgumentList $script, $Folder, $Out, $left
    $before = $left.Count
    while ($true) {
        if (Wait-Job $job -Timeout $SecondsPerFile) { break }
        $now = if (Test-Path $Out) { (Get-Content $Out -Encoding UTF8).Count } else { 0 }
        if ($now -gt $all.Count - $before) { $before = $all.Count - $now; continue }   # progress: wait on
        # No file finished in the time allowed: the current one hangs Word.
        $current = (Get-Content ($Out + '.current') -Encoding UTF8 -ErrorAction SilentlyContinue | Select-Object -First 1)
        Stop-Job $job
        Get-Process WINWORD -ErrorAction SilentlyContinue | Where-Object { $_.StartTime -ge $started } | ForEach-Object { Stop-Process -Id $_.Id -Force }
        if ($current) { Add-Content -Path $Out -Value (@{ file = $current; ok = $false; error = 'Word did not finish with it (hung)' } | ConvertTo-Json -Compress) -Encoding UTF8 }
        Write-Host "  Word hung on $current; carrying on"
        break
    }
    Remove-Job $job -Force
    Get-Process WINWORD -ErrorAction SilentlyContinue | Where-Object { $_.StartTime -ge $started } | ForEach-Object { Stop-Process -Id $_.Id -Force }
}
Remove-Item ($Out + '.current') -ErrorAction SilentlyContinue
Write-Host "  $((Get-Content $Out).Count) files"
