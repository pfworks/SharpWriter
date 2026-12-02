// Makes docs/SharpWriter-Tour.mp4: a captioned tour of #Writer's features.
//
//   dotnet run --project tools/video                         the whole tour
//   dotnet run --project tools/video -- --scenes typing,tables   some scenes, to bin/.../preview.mp4
//
// The real window runs on Avalonia's headless platform: nothing appears on
// screen and nothing takes the keyboard. Keys and clicks are real input events;
// the typewriter sounds are the app's own, recorded as it plays them. Encoded
// with Windows' own H.264 and AAC encoders, so nothing is downloaded.

using Avalonia;
using Avalonia.Headless;
using SharpWriter;
using video;

if (args.Contains("--selftest")) return SelfTest();

var root = new DirectoryInfo(AppContext.BaseDirectory);
while (root != null && !File.Exists(Path.Combine(root.FullName, "SharpWriter.sln"))) root = root.Parent;
if (root == null) throw new InvalidOperationException("Run from inside the repository.");

var scenesArg = args.SkipWhile(a => a != "--scenes").Skip(1).FirstOrDefault();
var only = scenesArg?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet();
var output = only == null ? Path.Combine(root.FullName, "docs", "SharpWriter-Tour.mp4") : Path.Combine(AppContext.BaseDirectory, "preview.mp4");

var sandbox = Path.Combine(Path.GetTempPath(), "sharpwriter-video-" + Guid.NewGuid().ToString("N")[..8]);
Directory.CreateDirectory(sandbox);
Environment.SetEnvironmentVariable(AppPaths.OverrideVariable, sandbox);
new Preferences { FontFamily = "Georgia", FontSize = 12, ViewMode = "Page", SpellCheckEnabled = false, TypewriterSounds = false }.Save();

AppBuilder.Configure<App>()
    .UseSkia()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .SetupWithoutStarting();

var window = new MainWindow { Width = Recorder.Width, Height = Recorder.Height };
window.Show();
Recorder.Pump();

var recorder = new Recorder(window, output);
if (args.Contains("--dump"))
{
    recorder.DumpDirectory = Path.Combine(AppContext.BaseDirectory, "dump");
    if (Directory.Exists(recorder.DumpDirectory)) Directory.Delete(recorder.DumpDirectory, true);
    Directory.CreateDirectory(recorder.DumpDirectory);
}
// Sounds go to the soundtrack, never the speakers: the recorder is the output
// before typewriter sounds are turned on.
window.SoundOutput = recorder;
recorder.Invoke("SetTypewriterSounds", true);
recorder.Refresh();

Console.WriteLine($"Recording {(only == null ? "the tour" : string.Join(", ", only))}");
try
{
    Tour.Play(recorder, only);
}
finally
{
    recorder.Finish();
    foreach (var w in MainWindow.OpenWindows.ToList())
    {
        foreach (var t in w.Tabs) t.Modified = false;
        w.Close();
    }
    Recorder.Pump();
    try { Directory.Delete(sandbox, recursive: true); } catch { }
}
Console.WriteLine($"wrote {output} ({new FileInfo(output).Length / 1024} KB, {recorder.Elapsed:m\\:ss})");
Console.WriteLine("  sounds: " + string.Join(", ", recorder.SoundsHeard.Select(s => $"{s.Value} {s.Key}")));
return 0;

static int SelfTest()
{
    var path = Path.Combine(AppContext.BaseDirectory, "selftest.mp4");
    using (var mp4 = new Mp4Writer(path, 1280, 720, 30, 44100))
    {
        var frame = new byte[1280 * 720 * 4];
        for (var f = 0; f < 90; f++)
        {
            for (var y = 0; y < 720; y++)
                for (var x = 0; x < 1280; x++)
                {
                    var i = (y * 1280 + x) * 4;
                    var bar = Math.Abs(x - f * 14) < 40;
                    frame[i] = (byte)(bar ? 255 : x / 5);
                    frame[i + 1] = (byte)(bar ? 255 : y / 3);
                    frame[i + 2] = (byte)(y < 100 ? 255 : 30);
                    frame[i + 3] = 255;
                }
            mp4.WriteFrame(frame);
        }
        var tone = new short[44100 * 3];
        for (var i = 0; i < tone.Length; i++) tone[i] = (short)(8000 * Math.Sin(2 * Math.PI * 440 * i / 44100.0));
        mp4.WriteAudio(tone);
    }
    Console.WriteLine($"wrote {path} ({new FileInfo(path).Length / 1024} KB)");
    return 0;
}
