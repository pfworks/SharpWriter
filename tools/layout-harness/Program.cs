using Avalonia;
using Avalonia.Media;
using Avalonia.Themes.Fluent;
using wrap;

class App : Application { public override void Initialize() => Styles.Add(new FluentTheme()); }

/// <summary>
/// Guards the editor's layout against regressions, and checks text wrap.
///
///   dotnet run --project tools/layout-harness            compare and check
///   dotnet run --project tools/layout-harness -- rebase  accept current behaviour
///
/// The report describes the editor's geometry and rendering on a document that
/// exercises every layout feature at once. It is compared line by line against
/// baseline.txt, so a change in how anything is laid out shows up as a diff
/// rather than as a bug noticed months later.
///
/// Rebase only when a difference has been understood and is wanted.
/// </summary>
class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        AppBuilder.Configure<App>().UsePlatformDetect().SetupWithoutStarting();

        var rebase = args.Contains("rebase", StringComparer.OrdinalIgnoreCase);
        if (args.Contains("bench", StringComparer.OrdinalIgnoreCase)) { Benchmark.Run(formatAhead: !args.Contains("one-thread", StringComparer.OrdinalIgnoreCase)); return 0; }



        // Green, so the picture can be told apart from text and selection.
        var image = Harness.MakeImage(40, 30, Color.Parse("#008000"));
        var report = Harness.Report(Harness.TortureDocument(image));

        var source = SourceDirectory();
        var baselinePath = Path.Combine(source, "baseline.txt");
        var currentPath = Path.Combine(AppContext.BaseDirectory, "current.txt");

        File.WriteAllText(currentPath, report);

        if (rebase)
        {
            File.WriteAllText(baselinePath, report);
            Console.WriteLine($"baseline rebased: {baselinePath}");
            Console.WriteLine();
        }
        else if (!File.Exists(baselinePath))
        {
            Console.WriteLine($"no baseline yet; writing one to {baselinePath}");
            File.WriteAllText(baselinePath, report);
            Console.WriteLine();
        }
        else
        {
            var differences = Compare(Lines(File.ReadAllText(baselinePath)), Lines(report));

            if (differences.Count == 0)
            {
                Console.WriteLine("layout matches the baseline");
            }
            else
            {
                Console.WriteLine($"LAYOUT DIFFERS FROM BASELINE: {differences.Count} line(s)");
                foreach (var line in differences.Take(40)) Console.WriteLine("  " + line);
                if (differences.Count > 40) Console.WriteLine($"  ... and {differences.Count - 40} more");
                Console.WriteLine($"  full report: {currentPath}");
            }

            Console.WriteLine();
        }

        Checks.Screenshots(image, Path.Combine(AppContext.BaseDirectory, "shots"));
        Checks.TableScreenshots(Path.Combine(AppContext.BaseDirectory, "shots"));
        Checks.TextModeScreenshots(image, Path.Combine(AppContext.BaseDirectory, "shots"));
        return Checks.RunAll(image);
    }

    /// <summary>
    /// Splits a report into comparable lines: line endings normalised, and
    /// trailing blanks dropped so a file that ends in a newline and a string
    /// that does not still compare equal.
    /// </summary>
    static List<string> Lines(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
        while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        return lines;
    }

    static List<string> Compare(List<string> expected, List<string> actual)
    {
        var differences = new List<string>();

        for (var i = 0; i < Math.Max(expected.Count, actual.Count); i++)
        {
            var was = i < expected.Count ? expected[i] : "(missing)";
            var now = i < actual.Count ? actual[i] : "(missing)";

            if (was == now) continue;

            differences.Add($"line {i + 1}:");
            differences.Add($"    was: {was}");
            differences.Add($"    now: {now}");
        }

        return differences;
    }

    /// <summary>
    /// Where the baseline lives, so rebasing edits the file in the repo rather
    /// than a copy under bin that the next build would overwrite.
    /// </summary>
    static string SourceDirectory()
    {
        var directory = AppContext.BaseDirectory;

        for (var i = 0; i < 6 && directory.Length > 0; i++)
        {
            if (File.Exists(Path.Combine(directory, "layout-harness.csproj"))) return directory;
            directory = Path.GetDirectoryName(directory.TrimEnd(Path.DirectorySeparatorChar)) ?? "";
        }

        return AppContext.BaseDirectory;
    }
}
