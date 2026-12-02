using Avalonia;
using Avalonia.Headless;
using SharpWriter;

namespace manual;

/// <summary>
/// Avalonia on its headless platform, drawing with Skia: for the screenshots,
/// and for laying the manual out and exporting it. Started once.
/// </summary>
static class Headless
{
    static bool _started;

    public static void Start()
    {
        if (_started) return;
        _started = true;
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .SetupWithoutStarting();
    }
}
