using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using SharpWriter.TextMode;

namespace SharpWriter;

public partial class AboutWindow : DialogWindowBase
{
    public AboutWindow()
    {
        InitializeComponent();

        VersionText.Text = $"Version {Version}";
        RuntimeText.Text = Runtime;
        UiText.Text = Ui;

        SettingsPathText.Text = Preferences.FilePath;
        ToolTip.SetTip(SettingsPathText, Preferences.FilePath);
    }

    private static string Version
    {
        get
        {
            var version = Assembly.GetExecutingAssembly()
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? Assembly.GetExecutingAssembly().GetName().Version?.ToString()
                ?? "0.2";

            // Strip the source-revision suffix the SDK appends (e.g. "0.2.0+abc1234").
            var plus = version.IndexOf('+');
            return plus > 0 ? version.Substring(0, plus) : version;
        }
    }

    private static string Runtime => System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription;

    private static string Ui
    {
        get
        {
            var avaloniaVersion = typeof(Application).Assembly.GetName().Version;
            return avaloniaVersion != null
                ? $"Avalonia {avaloniaVersion.Major}.{avaloniaVersion.Minor}"
                : "Avalonia";
        }
    }

    public static Task ShowAsync(Window owner)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host)
        {
            var settings = Preferences.FilePath;
            if (settings.Length > 56) settings = "…" + settings[^55..];

            var box = new TextDialog("About #Writer", 62, 12);
            box.Add(TextLabel.Literal("#Writer", 2, 1, bright: true));
            box.Add(TextLabel.Literal($"Version {Version}", 2, 2));
            box.Add(TextLabel.Literal(Runtime, 2, 4));
            box.Add(TextLabel.Literal(Ui, 2, 5));
            box.Add(TextLabel.Literal("Settings:", 2, 7));
            box.Add(TextLabel.Literal(settings, 2, 8));
            box.Buttons(("OK", "ok", true, true));
            return host.ShowTextDialogAsync(box);
        }

        return new AboutWindow().ShowDialog(owner);
    }
}
