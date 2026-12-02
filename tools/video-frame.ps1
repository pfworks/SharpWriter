param([string]$Video, [string]$Png, [double]$Seconds = 0)

# Looks at a video with Windows' own media APIs (no ffmpeg): prints its length,
# size and audio tracks, and saves the frame at -Seconds as a PNG.
# Windows PowerShell 5.1 (WinRT), like pdf-to-png.ps1.
$ErrorActionPreference = 'Stop'
$Video = (Resolve-Path -LiteralPath $Video).Path
$Png = [System.IO.Path]::GetFullPath($Png)

Add-Type -AssemblyName System.Runtime.WindowsRuntime
$null = [Windows.Storage.StorageFile, Windows.Storage, ContentType = WindowsRuntime]
$null = [Windows.Media.Editing.MediaComposition, Windows.Media.Editing, ContentType = WindowsRuntime]
$null = [Windows.Media.Editing.MediaClip, Windows.Media.Editing, ContentType = WindowsRuntime]
$null = [Windows.Storage.FileProperties.VideoProperties, Windows.Storage, ContentType = WindowsRuntime]
$null = [Windows.Graphics.Imaging.BitmapDecoder, Windows.Graphics.Imaging, ContentType = WindowsRuntime]

$asTask = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
    $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' } | Select-Object -First 1
function Await($operation, [Type]$type) {
    $task = $asTask.MakeGenericMethod($type).Invoke($null, @($operation))
    $task.Wait() | Out-Null
    $task.Result
}

$file = Await ([Windows.Storage.StorageFile]::GetFileFromPathAsync($Video)) ([Windows.Storage.StorageFile])
$props = Await ($file.Properties.GetVideoPropertiesAsync()) ([Windows.Storage.FileProperties.VideoProperties])
$clip = Await ([Windows.Media.Editing.MediaClip]::CreateFromFileAsync($file)) ([Windows.Media.Editing.MediaClip])
"duration: $($clip.OriginalDuration)  size: $($props.Width)x$($props.Height)  audio tracks: $($clip.EmbeddedAudioTracks.Count)  bitrate: $($props.Bitrate)"

$composition = New-Object Windows.Media.Editing.MediaComposition
# PowerShell does not see the WinRT list's Add; call it through the interface.
[System.Collections.Generic.ICollection[Windows.Media.Editing.MediaClip]].GetMethod('Add').Invoke($composition.Clips, @($clip)) | Out-Null
$at = [TimeSpan]::FromSeconds($Seconds)
$stream = Await ($composition.GetThumbnailAsync($at, [int]$props.Width, [int]$props.Height, [Windows.Media.Editing.VideoFramePrecision]::NearestFrame)) ([Windows.Graphics.Imaging.ImageStream])

$reader = [System.IO.WindowsRuntimeStreamExtensions]::AsStreamForRead($stream)
$out = [System.IO.File]::Create($Png)
$reader.CopyTo($out)
$out.Close()
"wrote $Png (frame at $Seconds s)"
