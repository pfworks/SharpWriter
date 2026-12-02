using System.Diagnostics;
using Avalonia;
using SharpWriter;
using SharpWriter.Model;

namespace wrap;

/// <summary>
/// How long a long document takes to lay out: once from scratch, and again
/// after one typed character, in each view, plus one frame drawn. Not a pass
/// or fail — machines differ — but the numbers incremental layout (9.6) is
/// measured against. Run with <c>-- bench</c>.
/// </summary>
public static class Benchmark
{
    public static void Run(bool formatAhead = true)
    {
        DocumentEditor.PrefetchEnabled = formatAhead;
        const int paragraphs = 3000;
        var list = new List<Paragraph>();
        for (var i = 0; i < paragraphs; i++)
        {
            var bold = CharacterFormat.Default with { Bold = true };
            list.Add(new Paragraph(new[]
            {
                new Run($"Paragraph {i}. ", bold),
                new Run("The quick brown fox jumps over the lazy dog, and then keeps running well past the edge of " +
                        "the column so that this paragraph wraps onto a few lines on any page; " +
                        "sections, tables and pictures make a document long, but plain text makes it longest."),
            }, ParagraphFormat.Default));
        }

        // The very first layout in this process, as opening a long document straight
        // after starting the app is: nothing compiled or cached yet. Page view.
        {
            var first = Harness.NewEditor(new TextDocument(list), EditorViewMode.Page);
            first.Zoom = 1;
            var watch = Stopwatch.StartNew();
            Lay(first);
            Console.WriteLine($"  the first layout in a fresh process, page view: {watch.Elapsed.TotalMilliseconds:F0} ms " +
                              $"(lines formatted ahead {(DocumentEditor.PrefetchEnabled ? "on" : "off")})");
        }

        foreach (var mode in new[] { EditorViewMode.Page, EditorViewMode.Draft, EditorViewMode.Text })
        {
            // The first layout's stages, cold: a fresh editor, nothing cached.
            {
                var cold = Harness.NewEditor(new TextDocument(list), mode);
                cold.Zoom = 1;
                var t = typeof(DocumentEditor);
                const System.Reflection.BindingFlags np = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                double Cold(string method, params object?[] args)
                {
                    var watch = Stopwatch.StartNew();
                    t.GetMethod(method, np)!.Invoke(cold, args);
                    return watch.Elapsed.TotalMilliseconds;
                }
                var parts = new List<string> { $"sections {Cold("BuildSections"):F0}", $"laid {Cold("BuildLaid"):F0}", $"paragraph info {Cold("BuildParagraphInfo", 1300.0):F0}" };
                if (mode == EditorViewMode.Draft) parts.Add($"arrange {Cold("ArrangeDraft", 1300.0):F0}");
                else
                {
                    var g = t.GetNestedType("PageGeometry", System.Reflection.BindingFlags.NonPublic)!;
                    parts.Add($"flow {Cold("BuildFlow"):F0}");
                    parts.Add($"arrange {Cold("ArrangePages", 1300.0, Enum.Parse(g, mode == EditorViewMode.Page ? "Sheets" : "Grid")):F0}");
                }
                Console.WriteLine($"    cold stages (ms): {string.Join(", ", parts)}");
            }

            // A fresh editor's first layout, lines formatted ahead in parallel or not (34),
            // alternately, after the code and fonts are warm.
            {
                var off = new List<double>();
                var on = new List<double>();
                for (var round = 0; round < 3; round++)
                    foreach (var parallel in new[] { false, true })
                    {
                        DocumentEditor.PrefetchEnabled = parallel;
                        var fresh = Harness.NewEditor(new TextDocument(list), mode);
                        fresh.Zoom = 1;
                        var watch = Stopwatch.StartNew();
                        Lay(fresh);
                        (parallel ? on : off).Add(watch.Elapsed.TotalMilliseconds);
                    }
                DocumentEditor.PrefetchEnabled = true;

                // Stage by stage on a fresh editor: formatting ahead, then arranging what it made.
                if (mode != EditorViewMode.Draft)
                {
                    var t = typeof(DocumentEditor);
                    const System.Reflection.BindingFlags np = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                    var g = t.GetNestedType("PageGeometry", System.Reflection.BindingFlags.NonPublic)!;
                    foreach (var parallel in new[] { false, true, false, true })
                    {
                        var staged = Harness.NewEditor(new TextDocument(list), mode);
                        staged.Zoom = 1;
                        double Stage(string method, params object?[] args)
                        {
                            var w = Stopwatch.StartNew();
                            t.GetMethod(method, np)!.Invoke(staged, args);
                            return w.Elapsed.TotalMilliseconds;
                        }
                        Stage("BuildSections"); Stage("BuildLaid");
                        var info = Stage("BuildParagraphInfo", 1300.0);
                        var ahead = parallel ? Stage("PrefetchLines") : 0;
                        var arrange = Stage("ArrangePages", 1300.0, Enum.Parse(g, mode == EditorViewMode.Page ? "Sheets" : "Grid"));
                        Console.WriteLine($"    staged{(parallel ? " ahead" : "      ")}: info {info:F0}, ahead {ahead:F0}, arrange {arrange:F0} ms; GCs {GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)}");
                    }
                }

                Console.WriteLine($"    first layout, warm (ms): one thread {string.Join(" ", off.Select(v => v.ToString("F0")))}; " +
                                  $"lines ahead on {Environment.ProcessorCount} cores {string.Join(" ", on.Select(v => v.ToString("F0")))}");
            }

            var editor = Harness.NewEditor(new TextDocument(list), mode);
            editor.Zoom = 1;

            var clock = Stopwatch.StartNew();
            Lay(editor);
            var first = clock.Elapsed.TotalMilliseconds;

            // One character typed in the middle, laid out again — several times, for a steadier figure.
            var middle = editor.Document.StartOfParagraph(paragraphs / 2) + 5;
            var edits = new List<double>();
            for (var n = 0; n < 5; n++)
            {
                editor.SetSelection(middle + n, middle + n);
                Lay(editor);

                // The keystroke itself lays out again, to bring the caret into view.
                clock.Restart();
                editor.InsertText("x");
                Lay(editor);
                edits.Add(clock.Elapsed.TotalMilliseconds);
            }

            // Where a layout's time goes, stage by stage, run by hand.
            var type = typeof(DocumentEditor);
            const System.Reflection.BindingFlags priv = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            double Time(string method, params object?[] args)
            {
                var watch = Stopwatch.StartNew();
                type.GetMethod(method, priv)!.Invoke(editor, args);
                return watch.Elapsed.TotalMilliseconds;
            }
            var stages = new List<string>
            {
                $"sections {Time("BuildSections"):F0}",
                $"laid {Time("BuildLaid"):F0}",
                $"paragraph info {Time("BuildParagraphInfo", 1300.0):F0}",
            };
            if (mode == EditorViewMode.Draft) stages.Add($"arrange {Time("ArrangeDraft", 1300.0):F0}");
            else
            {
                var geometry = type.GetNestedType("PageGeometry", System.Reflection.BindingFlags.NonPublic)!;
                stages.Add($"arrange {Time("ArrangePages", 1300.0, Enum.Parse(geometry, mode == EditorViewMode.Page ? "Sheets" : "Grid")):F0}");
            }
            Console.WriteLine($"    stages (ms): {string.Join(", ", stages)}");

            // One frame drawn, as the window draws it: through a scroller,
            // half way down, where only what is near the viewport is drawn.
            var scroller = new Avalonia.Controls.ScrollViewer { Content = editor };
            scroller.Measure(new Size(1300, 900));
            scroller.Arrange(new Rect(0, 0, 1300, 900));
            scroller.Offset = new Vector(0, editor.Bounds.Height / 2);
            scroller.Arrange(new Rect(0, 0, 1300, 900));
            using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(1300, 900), new Vector(96, 96));
            clock.Restart();
            bitmap.Render(scroller);
            var frame = clock.Elapsed.TotalMilliseconds;
            Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "shots"));
            bitmap.Save(Path.Combine(AppContext.BaseDirectory, "shots", $"bench-{mode.ToString().ToLowerInvariant()}.png"));

            using (var self = Process.GetCurrentProcess())
                Console.WriteLine($"    memory: working set {self.WorkingSet64 / (1024 * 1024)} MB, private {self.PrivateMemorySize64 / (1024 * 1024)} MB, " +
                                  $"managed {GC.GetTotalMemory(false) / (1024 * 1024)} MB; server GC {System.Runtime.GCSettings.IsServerGC}");

            var probe = new Probe(editor);
            Console.WriteLine($"  {mode,-5}: {paragraphs} paragraphs, {probe.Lines().Count} lines, {Math.Max(1, probe.PageBoxCount)} pages — " +
                              $"first layout {first:F0} ms, after a keystroke {edits.Skip(1).Average():F0} ms (median {edits.OrderBy(e => e).ElementAt(2):F0}), one frame {frame:F0} ms");
        }
    }

    private static void Lay(DocumentEditor editor)
    {
        editor.InvalidateMeasure();
        editor.Measure(new Size(1300, 900));
        editor.Arrange(new Rect(0, 0, 1300, 900));
    }
}
