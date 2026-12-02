param([string]$Word, [string]$SharpWriter, [string]$Out)
# Two page pictures side by side in one, Word's on the left and #Writer's on
# the right, each labelled: to look at a document's page at a glance.
Add-Type -AssemblyName System.Drawing
$left = [System.Drawing.Image]::FromFile($Word)
$right = if (Test-Path $SharpWriter) { [System.Drawing.Image]::FromFile($SharpWriter) } else { $null }
$height = [Math]::Max($left.Height, $(if ($right) { $right.Height } else { 0 })) + 24
$bitmap = New-Object System.Drawing.Bitmap(($left.Width + 816 + 12), $height)
$g = [System.Drawing.Graphics]::FromImage($bitmap)
$g.Clear([System.Drawing.Color]::FromArgb(200, 200, 200))
$font = New-Object System.Drawing.Font('Segoe UI', 11, [System.Drawing.FontStyle]::Bold)
$g.DrawString('Word', $font, [System.Drawing.Brushes]::Black, 6, 2)
$g.DrawString('#Writer', $font, [System.Drawing.Brushes]::Black, ($left.Width + 18), 2)
$g.DrawImage($left, 0, 24, $left.Width, $left.Height)
if ($right) { $g.DrawImage($right, ($left.Width + 12), 24, 816, [int](816 * $right.Height / $right.Width)) }
else { $g.DrawString('(no such page)', $font, [System.Drawing.Brushes]::DarkRed, ($left.Width + 18), 60) }
$bitmap.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $bitmap.Dispose(); $left.Dispose(); if ($right) { $right.Dispose() }
