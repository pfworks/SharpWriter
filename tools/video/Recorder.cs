using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SharpWriter;
using SharpWriter.Sound;
using SkiaSharp;

namespace video;

/// <summary>
/// Films the real window, headless: each frame is the window as rendered, any
/// dialogs drawn over it where they would sit, and on top a pointer, click
/// ripples and captions. Keys and clicks are real input events, so the app
/// does what it would for a user — and the typewriter sounds it plays are
/// recorded at the frame they happen and mixed into the soundtrack.
/// </summary>
sealed class Recorder : ISoundOutput
{
    public const int Width = 1280, Height = 720, Fps = 30, SampleRate = TypewriterSynth.SampleRate;
    const BindingFlags Priv = BindingFlags.NonPublic | BindingFlags.Instance;

    readonly Mp4Writer _mp4;
    readonly short[] _empty = Array.Empty<short>();
    readonly List<float> _audio = new();
    readonly TypewriterBank _bank = new(seed: 7);
    long _audioWritten;
    long _frames;

    public MainWindow Window { get; set; }

    SKBitmap _base = new(Width, Height);
    SKPoint _cursor = new(Width * 0.6f, Height * 0.55f);
    bool _cursorShown;
    readonly List<(SKPoint At, long Frame)> _ripples = new();

    string? _title, _text;
    long _captionSince = -100;
    string? _fadingTitle, _fadingText;
    long _fadingSince = -100;

    public Recorder(MainWindow window, string output)
    {
        Window = window;
        _mp4 = new Mp4Writer(output, Width, Height, Fps, SampleRate, videoBitrate: 10_000_000);
    }

    public TimeSpan Elapsed => TimeSpan.FromSeconds(_frames / (double)Fps);

    // ========================================
    // SOUND
    // ========================================

    /// <summary>The app plays a typewriter sound: it goes into the soundtrack now.</summary>
    /// <summary>How many sounds of each kind went into the soundtrack.</summary>
    public Dictionary<TypewriterSound, int> SoundsHeard { get; } = new();

    public void Play(TypewriterSound sound)
    {
        SoundsHeard[sound] = SoundsHeard.GetValueOrDefault(sound) + 1;
        var samples = _bank.Variant(sound, _bank.NextVariant(sound));
        var at = (int)(_frames * SampleRate / Fps);
        while (_audio.Count < at + samples.Length) _audio.Add(0);
        for (var i = 0; i < samples.Length; i++) _audio[at + i] += samples[i] * 0.8f;
    }

    public void Dispose() { }

    /// <summary>Writes the soundtrack up to a little before now: later sounds may still land on it.</summary>
    void FlushAudio(bool all)
    {
        var upTo = all ? Math.Max(_audio.Count, _frames * SampleRate / Fps) : _frames * SampleRate / Fps - SampleRate * 3;
        if (upTo <= _audioWritten) return;
        while (_audio.Count < upTo) _audio.Add(0);
        var chunk = new short[upTo - _audioWritten];
        for (var i = 0; i < chunk.Length; i++)
            chunk[i] = (short)Math.Clamp(_audio[(int)(_audioWritten + i)], short.MinValue, short.MaxValue);
        _mp4.WriteAudio(chunk);
        _audioWritten = upTo;
    }

    public void Finish()
    {
        FlushAudio(all: true);
        _mp4.Finish();
    }

    // ========================================
    // THE PICTURE
    // ========================================

    public static void Pump() => Dispatcher.UIThread.RunJobs();

    /// <summary>The dialogs open over the window, oldest first.</summary>
    IEnumerable<Window> Dialogs => Window.OwnedWindows.Where(w => w.IsVisible);

    /// <summary>Where a dialog sits in the frame: centred on the window, as a dialog is.</summary>
    static SKPoint DialogOrigin(Window dialog)
    {
        var size = dialog.ClientSize;
        return new SKPoint((float)Math.Round((Width - size.Width) / 2), (float)Math.Round((Height - size.Height) / 2));
    }

    /// <summary>Renders the window and its dialogs afresh, after something changed.</summary>
    public void Refresh()
    {
        // The word count and page readouts wait on a timer that a headless run
        // outpaces: brought up to date here, as they would be a moment later.
        Invoke("UpdateCountStatus");
        Invoke("UpdatePageStatus");
        _dialogOpen = Dialogs.Any();
        Pump();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Pump();

        var frame = new SKBitmap(Width, Height);
        using (var canvas = new SKCanvas(frame))
        {
            canvas.Clear(SKColors.Black);
            Draw(canvas, Window, new SKPoint(0, 0));
            foreach (var dialog in Dialogs)
            {
                var origin = DialogOrigin(dialog);
                var size = dialog.ClientSize;
                using var shadow = new SKPaint { Color = new SKColor(0, 0, 0, 90), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 14) };
                canvas.DrawRect(origin.X + 4, origin.Y + 10, (float)size.Width, (float)size.Height, shadow);
                Draw(canvas, dialog, origin);
                using var edge = new SKPaint { Color = new SKColor(0, 0, 0, 60), Style = SKPaintStyle.Stroke, StrokeWidth = 1 };
                canvas.DrawRect(origin.X - 0.5f, origin.Y - 0.5f, (float)size.Width + 1, (float)size.Height + 1, edge);
            }
        }
        _base.Dispose();
        _base = frame;

        if (DumpDirectory != null)
        {
            using var png = frame.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(Path.Combine(DumpDirectory, $"f{_frames:00000}.png"), png.ToArray());
        }
    }

    /// <summary>Set to keep each refreshed frame as a PNG, to look at before encoding.</summary>
    public string? DumpDirectory { get; set; }

    static void Draw(SKCanvas canvas, TopLevel top, SKPoint at)
    {
        using var rendered = top.CaptureRenderedFrame();
        if (rendered is not WriteableBitmap bitmap) return;
        using var locked = bitmap.Lock();
        // The headless frame buffer says its own byte order; taking it for BGRA
        // turns Windows blue into orange.
        var order = locked.Format == Avalonia.Platform.PixelFormat.Rgba8888 ? SKColorType.Rgba8888 : SKColorType.Bgra8888;
        var info = new SKImageInfo(locked.Size.Width, locked.Size.Height, order, SKAlphaType.Premul);
        using var image = SKImage.FromPixelCopy(info, locked.Address, locked.RowBytes);
        canvas.DrawImage(image, at);
    }

    /// <summary>Writes frames of what is on screen now, the overlays moving on each.</summary>
    public void Hold(double seconds)
    {
        var count = Math.Max(1, (int)Math.Round(seconds * Fps));
        for (var i = 0; i < count; i++) Emit();
    }

    readonly byte[] _pixels = new byte[Width * Height * 4];

    void Emit(Action<SKCanvas>? extra = null)
    {
        using var frame = new SKBitmap(new SKImageInfo(Width, Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(frame))
        {
            canvas.DrawBitmap(_base, 0, 0);
            extra?.Invoke(canvas);
            DrawRipples(canvas);
            if (_cursorShown) DrawCursor(canvas, _cursor);
            DrawCaption(canvas);
        }
        System.Runtime.InteropServices.Marshal.Copy(frame.GetPixels(), _pixels, 0, _pixels.Length);
        _mp4.WriteFrame(_pixels);
        _frames++;
        if (_frames % (Fps * 2) == 0) FlushAudio(all: false);
    }

    // ========================================
    // CAPTIONS AND CARDS
    // ========================================

    /// <summary>A caption, faded in at the foot of the picture; null takes it away.</summary>
    public void Caption(string? title, string? text = null)
    {
        if (_title != null) { _fadingTitle = _title; _fadingText = _text; _fadingSince = _frames; }
        _title = title;
        _text = text;
        _captionSince = _frames;
    }

    void DrawCaption(SKCanvas canvas)
    {
        if (_fadingTitle != null)
        {
            var gone = (_frames - _fadingSince) / (Fps * 0.3);
            if (gone < 1) DrawCaptionBox(canvas, _fadingTitle, _fadingText, (float)(1 - gone));
            else _fadingTitle = null;
        }
        if (_title != null)
            DrawCaptionBox(canvas, _title, _text, (float)Math.Min(1, (_frames - _captionSince) / (Fps * 0.3)));
    }

    static readonly SKTypeface Bold = SKTypeface.FromFamilyName("Segoe UI", SKFontStyleWeight.SemiBold, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright);
    static readonly SKTypeface Regular = SKTypeface.FromFamilyName("Segoe UI");

    bool _dialogOpen;

    /// <summary>Captions under the toolbar rather than at the foot, for scenes about the foot of the page.</summary>
    public bool CaptionAtTop { get; set; }

    void DrawCaptionBox(SKCanvas canvas, string title, string? text, float alpha)
    {
        if (_dialogOpen) { DrawCaptionLine(canvas, title, text, alpha); return; }
        using var titlePaint = TextPaint(Bold, 26, new SKColor(255, 255, 255, (byte)(255 * alpha)));
        using var textPaint = TextPaint(Regular, 19, new SKColor(0xC9, 0xD6, 0xE8, (byte)(255 * alpha)));
        var titleWidth = titlePaint.MeasureText(title);
        var textWidth = text == null ? 0 : textPaint.MeasureText(text);
        var width = Math.Max(titleWidth, textWidth) + 56;
        var height = text == null ? 58 : 92;
        var x = (Width - width) / 2;
        // At the foot, over the page; at the top while a dialog is open, clear of its buttons.
        var y = CaptionAtTop ? 112 - 12 * (1 - alpha) : Height - 70 - height - 12 * (1 - alpha);

        using var back = new SKPaint { Color = new SKColor(22, 31, 46, (byte)(232 * alpha)), IsAntialias = true };
        canvas.DrawRoundRect(new SKRect(x, y, x + width, y + height), 12, 12, back);
        using var bar = new SKPaint { Color = new SKColor(0x4D, 0x9B, 0xF0, (byte)(255 * alpha)), IsAntialias = true };
        canvas.DrawRoundRect(new SKRect(x, y, x + 6, y + height), 3, 3, bar);

        canvas.DrawText(title, x + 30, y + 39, titlePaint);
        if (text != null) canvas.DrawText(text, x + 30, y + 73, textPaint);
    }

    /// <summary>The caption while a dialog is open: one slim line along the top, clear of the dialog's buttons.</summary>
    static void DrawCaptionLine(SKCanvas canvas, string title, string? text, float alpha)
    {
        using var titlePaint = TextPaint(Bold, 17, new SKColor(255, 255, 255, (byte)(255 * alpha)));
        using var textPaint = TextPaint(Regular, 16, new SKColor(0xC9, 0xD6, 0xE8, (byte)(255 * alpha)));
        var gap = text == null ? 0 : 14;
        var width = titlePaint.MeasureText(title) + gap + (text == null ? 0 : textPaint.MeasureText(text)) + 40;
        var x = (Width - width) / 2;
        const float y = 2, height = 34;
        using var back = new SKPaint { Color = new SKColor(22, 31, 46, (byte)(236 * alpha)), IsAntialias = true };
        canvas.DrawRoundRect(new SKRect(x, y, x + width, y + height), 9, 9, back);
        canvas.DrawText(title, x + 20, y + 23, titlePaint);
        if (text != null) canvas.DrawText(text, x + 20 + titlePaint.MeasureText(title) + gap, y + 23, textPaint);
    }

    static SKPaint TextPaint(SKTypeface face, float size, SKColor colour, SKTextAlign align = SKTextAlign.Left) =>
        new() { Typeface = face, TextSize = size, Color = colour, IsAntialias = true, TextAlign = align };

    /// <summary>A full-frame card, faded in and out: the title, and the end.</summary>
    public void Card(string heading, string sub, string? small, double seconds)
    {
        var count = (int)(seconds * Fps);
        for (var i = 0; i < count; i++)
        {
            var fade = Math.Min(1, Math.Min(i, count - 1 - i) / (Fps * 0.5f));
            Emit(canvas =>
            {
                using var bg = new SKPaint
                {
                    Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(Width, Height),
                        new[] { new SKColor(0x10, 0x2A, 0x4C), new SKColor(0x1F, 0x5F, 0xA8) }, SKShaderTileMode.Clamp),
                };
                canvas.DrawRect(0, 0, Width, Height, bg);
                using var headPaint = TextPaint(Bold, 96, SKColors.White, SKTextAlign.Center);
                using var subPaint = TextPaint(Regular, 30, new SKColor(0xCF, 0xE0, 0xF5), SKTextAlign.Center);
                using var smallPaint = TextPaint(Regular, 20, new SKColor(0xCF, 0xE0, 0xF5), SKTextAlign.Center);
                canvas.DrawText(heading, Width / 2f, Height / 2f - 20, headPaint);
                canvas.DrawText(sub, Width / 2f, Height / 2f + 34, subPaint);
                if (small != null)
                {
                    var lines = small.Split('\n');
                    for (var l = 0; l < lines.Length; l++)
                        canvas.DrawText(lines[l], Width / 2f, Height / 2f + 100 + l * 30, smallPaint);
                }
                using var veil = new SKPaint { Color = new SKColor(0, 0, 0, (byte)(255 * (1 - fade))) };
                canvas.DrawRect(0, 0, Width, Height, veil);
            });
        }
    }

    // ========================================
    // THE POINTER
    // ========================================

    public void ShowCursor(bool shown) => _cursorShown = shown;

    static void DrawCursor(SKCanvas canvas, SKPoint at)
    {
        using var path = new SKPath();
        path.MoveTo(0, 0); path.LineTo(0, 21); path.LineTo(5, 16); path.LineTo(9, 25); path.LineTo(12.5f, 23.5f);
        path.LineTo(8.5f, 15); path.LineTo(15, 15); path.Close();
        canvas.Save();
        canvas.Translate(at.X, at.Y);
        using var shadow = new SKPaint { Color = new SKColor(0, 0, 0, 70), IsAntialias = true, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 2) };
        canvas.Save(); canvas.Translate(1.5f, 2); canvas.DrawPath(path, shadow); canvas.Restore();
        using var fill = new SKPaint { Color = SKColors.White, IsAntialias = true };
        using var line = new SKPaint { Color = SKColors.Black, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.3f, StrokeJoin = SKStrokeJoin.Round };
        canvas.DrawPath(path, fill);
        canvas.DrawPath(path, line);
        canvas.Restore();
    }

    void DrawRipples(SKCanvas canvas)
    {
        _ripples.RemoveAll(r => _frames - r.Frame > Fps / 2);
        foreach (var (at, frame) in _ripples)
        {
            var t = (_frames - frame) / (Fps / 2f);
            using var ring = new SKPaint { Color = new SKColor(0x4D, 0x9B, 0xF0, (byte)(200 * (1 - t))), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3 };
            canvas.DrawCircle(at, 8 + 22 * t, ring);
        }
    }

    /// <summary>The pointer glides to a point of the frame.</summary>
    public void MoveTo(SKPoint target, double seconds = 0.45)
    {
        _cursorShown = true;
        var from = _cursor;
        var count = Math.Max(1, (int)(seconds * Fps));
        for (var i = 1; i <= count; i++)
        {
            var t = i / (float)count;
            var ease = t < 0.5f ? 2 * t * t : 1 - MathF.Pow(-2 * t + 2, 2) / 2;
            _cursor = new SKPoint(from.X + (target.X - from.X) * ease, from.Y + (target.Y - from.Y) * ease);
            Emit();
        }
    }

    /// <summary>Where a control's centre is in the frame, whether it is in the window or a dialog.</summary>
    public (TopLevel Top, Point Local, SKPoint Frame) Locate(Control control, Point? within = null)
    {
        var top = TopLevel.GetTopLevel(control) ?? throw new InvalidOperationException("not shown");
        var local = control.TranslatePoint(within ?? new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), top) ?? default;
        var origin = top is Window w && w != Window ? DialogOrigin(w) : new SKPoint(0, 0);
        return (top, local, new SKPoint(origin.X + (float)local.X, origin.Y + (float)local.Y));
    }

    /// <summary>Glides to a control and clicks it, with real mouse events.</summary>
    public void Click(Control control, MouseButton button = MouseButton.Left, Point? within = null, double hold = 0.35)
    {
        var (top, local, frame) = Locate(control, within);
        MoveTo(frame);
        top.MouseMove(local);
        top.MouseDown(local, button);
        top.MouseUp(local, button);
        _ripples.Add((frame, _frames));
        Refresh();
        Hold(hold);
    }

    // ========================================
    // THE KEYBOARD
    // ========================================

    /// <summary>The window input goes to: the topmost dialog, else the window.</summary>
    TopLevel Target => (TopLevel?)Dialogs.LastOrDefault() ?? Window;

    public void Key(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None, double hold = 0.3)
    {
        var target = Target;
        FocusDocument(target);
        target.KeyPressQwerty(key, modifiers);
        // A key that closes a dialog (Esc, Enter) leaves no window to let go of it in.
        if (target == Window || ((Window)target).IsVisible) target.KeyReleaseQwerty(key, modifiers);
        LetGoOfModifiers();
        Refresh();
        Hold(hold);
    }

    /// <summary>
    /// Keys for the window go to the document, as after a click in it: a
    /// toolbar box chosen from keeps the keyboard otherwise.
    /// </summary>
    void FocusDocument(TopLevel target)
    {
        if (target != Window)
        {
            // A dialog: its first text field or editor, unless one has the keyboard already.
            if (target is Window dialog && !dialog.IsActive) dialog.Activate();
            var focusedHere = target.FocusManager?.GetFocusedElement();
            if (focusedHere is TextBox or DocumentEditor) return;
            var field = target.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c is TextBox or DocumentEditor && c.IsEffectivelyVisible);
            field?.Focus();
            return;
        }
        var focused = Window.FocusManager?.GetFocusedElement();
        if (focused is TextBox) return;
        if (!Window.CurrentEditor.IsFocused) Window.CurrentEditor.Focus();
    }

    /// <summary>The field of a dialog that typing goes into: the focused one, else the first.</summary>
    static Control? InputOf(TopLevel dialog)
    {
        if (dialog.FocusManager?.GetFocusedElement() is Control { } focused && focused is TextBox or DocumentEditor) return focused;
        return dialog.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c is TextBox or DocumentEditor && c.IsEffectivelyVisible);
    }

    static string Contents(Control field) => field switch
    {
        TextBox box => box.Text ?? "",
        DocumentEditor editor => editor.Text,
        _ => "",
    };

    /// <summary>A simulated key's modifiers are never seen released: the F-key legend would stay on their layer.</summary>
    void LetGoOfModifiers()
    {
        if (Window.FindControl<FunctionKeyBar>("FunctionKeys") is { } keys) keys.Layer = SharpWriter.Keyboard.FunctionKeyLayer.Plain;
    }

    /// <summary>Types text a key at a time, about as fast as a quick typist.</summary>
    public void Type(string text, double perSecond = 13, Control? into = null)
    {
        var frames = Math.Max(1, (int)Math.Round(Fps / perSecond));
        var random = new Random(text.Length);
        foreach (var c in text)
        {
            var target = Target;
            if (into != null) { if (TopLevel.GetTopLevel(into) is Window w && !w.IsActive) w.Activate(); into.Focus(); }
            else FocusDocument(target);
            if (c == '\n')
            {
                target.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                target.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            }
            else if (target != Window && (into ?? InputOf(target)) is { } field)
            {
                // A dialog's field: the key, and if the headless dialog did not
                // take it, the character put in as typing would have.
                var before = Contents(field);
                target.KeyTextInput(c.ToString());
                Pump();
                if (Contents(field) == before)
                {
                    if (field is TextBox box)
                    {
                        var caret = Math.Clamp(box.CaretIndex, 0, (box.Text ?? "").Length);
                        box.Text = (box.Text ?? "").Insert(caret, c.ToString());
                        box.CaretIndex = caret + 1;
                    }
                    else if (field is DocumentEditor editor) editor.InsertText(c.ToString());
                }
            }
            else target.KeyTextInput(c.ToString());
            Refresh();
            var jitter = random.Next(-1, 2);
            for (var i = 0; i < Math.Max(1, frames + jitter) + (c == ' ' ? 1 : 0); i++) Emit();
        }
    }

    // ========================================
    // THE APP
    // ========================================

    public void Invoke(string method, params object?[] args) =>
        typeof(MainWindow).GetMethods(Priv).First(m => m.Name == method && m.GetParameters().Length == args.Length &&
            m.GetParameters().Zip(args).All(p => p.Second == null || p.First.ParameterType.IsInstanceOfType(p.Second)))
        .Invoke(Window, args);

    public void Handler(string name) => Invoke(name, Window, new RoutedEventArgs());

    public T? Dialog<T>() where T : Window => Dialogs.OfType<T>().LastOrDefault();
}
