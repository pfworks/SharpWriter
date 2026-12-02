using System;
using System.Globalization;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter;

/// <summary>The size and wrapping the user settled on. Sizes are in points.</summary>
public sealed record ImageSizeResult(
    double Width, double Height, bool KeepAspect, ImageWrap Wrap,
    ImageWrapStyle WrapStyle = ImageWrapStyle.Square);

/// <summary>
/// Resizes a picture. Sizes are shown in inches, which is how people think
/// about a printed image, and converted to the model's points on the way out.
/// </summary>
public partial class ImageSizeWindow : DialogWindowBase
{
    private ImageContent _image = new();
    private bool _updating;

    public ImageSizeWindow()
    {
        InitializeComponent();
    }

    protected override void CancelDialog() => Close(null);

    public static Task<ImageSizeResult?> ShowAsync(Window owner, ImageContent image)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host)
            return ShowTextAsync(host, image);

        var dialog = new ImageSizeWindow();
        dialog.Load(image);
        return dialog.ShowDialog<ImageSizeResult?>(owner);
    }

    /// <summary>
    /// Picture size on the text screen — the one dialog where the screen
    /// cannot show what it is changing, so the sizes, the natural size and the
    /// scale say it in words. Width and height stay in proportion while the
    /// lock is on, exactly as in the graphical dialog.
    /// </summary>
    private static async Task<ImageSizeResult?> ShowTextAsync(ITextScreenHost host, ImageContent image)
    {
        var box = new TextDialog("Picture", 54, 15);
        var (naturalWidth, naturalHeight) = ImageContent.NaturalSize(image.PixelWidth, image.PixelHeight);

        box.Add(new TextLabel("_Width:") { Column = 2, Row = 1 });
        var width = box.Add(new TextField(Inches(image.Width)) { Column = 11, Row = 1, Width = 8 });
        box.Add(TextLabel.Literal("in", 20, 1));
        box.Add(new TextLabel("_Height:") { Column = 2, Row = 2 });
        var height = box.Add(new TextField(Inches(image.Height)) { Column = 11, Row = 2, Width = 8 });
        box.Add(TextLabel.Literal("in", 20, 2));
        var locked = box.Add(new TextCheck("_Lock aspect ratio", true) { Column = 26, Row = 1 });

        box.Add(TextLabel.Literal("Text wrapping", 2, 4, bright: true));
        var wrap = box.Add(new TextRadioGroup(
            new[] { "_In line with text", "Left, text wraps _right", "Right, text wraps l_eft" },
            image.Wrap switch { ImageWrap.Left => 1, ImageWrap.Right => 2, _ => 0 }) { Column = 2, Row = 5 });

        // How closely text follows a floated picture: its rectangle, or its outline.
        box.Add(TextLabel.Literal("Wrap:", 4, 8));
        var style = box.Add(new TextRadioGroup(new[] { "S_quare", "_Tight", "Thr_ough" }, (int)image.WrapStyle)
            { Column = 12, Row = 8, Across = true });

        box.Add(TextLabel.Literal(
            $"Natural size {Inches(naturalWidth)} × {Inches(naturalHeight)} in ({image.PixelWidth} × {image.PixelHeight} px)", 2, 10));
        var scale = box.Add(TextLabel.Literal("", 2, 11));

        box.Buttons(("OK", "ok", true, false), ("Re_set", "reset", false, false), ("Cancel", "cancel", false, true));

        static double Read(TextField field, double fallback)
        {
            var text = field.Text.Trim();
            if (text.Length == 0) return fallback;
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var inches) &&
                !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out inches))
                return fallback;
            return PageSetup.InchesToPoints(Math.Max(0.05, inches));
        }

        var updating = false;
        void ShowScale() =>
            scale.Text = naturalWidth <= 0 ? "" : $"Scale {Read(width, image.Width) / naturalWidth * 100:0}%";

        width.TextChanged += _ =>
        {
            if (updating) return;
            if (locked.IsChecked && image.AspectRatio > 0)
            {
                updating = true;
                height.Text = Inches(Read(width, image.Width) / image.AspectRatio);
                updating = false;
            }
            ShowScale();
        };
        height.TextChanged += _ =>
        {
            if (updating) return;
            if (locked.IsChecked && image.AspectRatio > 0)
            {
                updating = true;
                width.Text = Inches(Read(height, image.Height) * image.AspectRatio);
                updating = false;
            }
            ShowScale();
        };
        ShowScale();

        // Reset puts the natural size back and stays open.
        box.OnButton = id =>
        {
            if (id != "reset") return true;
            updating = true;
            width.Text = Inches(naturalWidth);
            height.Text = Inches(naturalHeight);
            updating = false;
            ShowScale();
            return false;
        };

        if (await host.ShowTextDialogAsync(box) != "ok") return null;

        var chosenWrap = wrap.Selected switch { 1 => ImageWrap.Left, 2 => ImageWrap.Right, _ => ImageWrap.None };
        return new ImageSizeResult(Read(width, image.Width), Read(height, image.Height), locked.IsChecked, chosenWrap,
                                   (ImageWrapStyle)style.Selected);
    }

    private void Load(ImageContent image)
    {
        _image = image;

        var (naturalWidth, naturalHeight) =
            ImageContent.NaturalSize(image.PixelWidth, image.PixelHeight);

        NaturalText.Text =
            $"Natural size {Inches(naturalWidth)} × {Inches(naturalHeight)} in " +
            $"({image.PixelWidth} × {image.PixelHeight} px)";

        WrapNoneBox.IsChecked = image.Wrap == ImageWrap.None;
        WrapLeftBox.IsChecked = image.Wrap == ImageWrap.Left;
        WrapRightBox.IsChecked = image.Wrap == ImageWrap.Right;

        StyleSquareBox.IsChecked = image.WrapStyle == ImageWrapStyle.Square;
        StyleTightBox.IsChecked = image.WrapStyle == ImageWrapStyle.Tight;
        StyleThroughBox.IsChecked = image.WrapStyle == ImageWrapStyle.Through;

        Set(image.Width, image.Height);
        UpdateScale();
    }

    private ImageWrap ChosenWrap =>
        WrapLeftBox.IsChecked == true ? ImageWrap.Left
        : WrapRightBox.IsChecked == true ? ImageWrap.Right
        : ImageWrap.None;

    private ImageWrapStyle ChosenStyle =>
        StyleTightBox.IsChecked == true ? ImageWrapStyle.Tight
        : StyleThroughBox.IsChecked == true ? ImageWrapStyle.Through
        : ImageWrapStyle.Square;

    private static string Inches(double points) =>
        PageSetup.PointsToInches(points).ToString("0.##", CultureInfo.CurrentCulture);

    private void Set(double widthPoints, double heightPoints)
    {
        _updating = true;
        WidthBox.Text = Inches(widthPoints);
        HeightBox.Text = Inches(heightPoints);
        _updating = false;
    }

    /// <summary>Reads a box in inches, returning points. Keeps the old value mid-edit.</summary>
    private static double Read(TextBox box, double fallbackPoints)
    {
        var text = box.Text?.Trim();
        if (string.IsNullOrEmpty(text)) return fallbackPoints;

        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var inches) &&
            !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out inches))
            return fallbackPoints;

        return PageSetup.InchesToPoints(Math.Max(0.05, inches));
    }

    private double WidthPoints => Read(WidthBox, _image.Width);
    private double HeightPoints => Read(HeightBox, _image.Height);

    private bool Locked => LockAspectBox.IsChecked == true;

    private void OnWidthChanged(object? sender, TextChangedEventArgs e)
    {
        if (_updating) return;

        // With the ratio locked, editing one dimension drives the other, so the
        // dialog always shows the size that will actually be applied.
        if (Locked && _image.AspectRatio > 0)
        {
            _updating = true;
            HeightBox.Text = Inches(WidthPoints / _image.AspectRatio);
            _updating = false;
        }
        UpdateScale();
    }

    private void OnHeightChanged(object? sender, TextChangedEventArgs e)
    {
        if (_updating) return;

        if (Locked && _image.AspectRatio > 0)
        {
            _updating = true;
            WidthBox.Text = Inches(HeightPoints * _image.AspectRatio);
            _updating = false;
        }
        UpdateScale();
    }

    private void OnLockChanged(object? sender, RoutedEventArgs e)
    {
        if (Locked) OnWidthChanged(sender, null!);
    }

    private void UpdateScale()
    {
        var (naturalWidth, _) = ImageContent.NaturalSize(_image.PixelWidth, _image.PixelHeight);
        if (naturalWidth <= 0) { ScaleText.Text = ""; return; }

        var percent = WidthPoints / naturalWidth * 100;
        ScaleText.Text = $"Scale {percent:0}%";
    }

    private void OnReset(object? sender, RoutedEventArgs e)
    {
        var (width, height) = ImageContent.NaturalSize(_image.PixelWidth, _image.PixelHeight);
        Set(width, height);
        UpdateScale();
    }

    private void OnOk(object? sender, RoutedEventArgs e) =>
        Close(new ImageSizeResult(WidthPoints, HeightPoints, Locked, ChosenWrap, ChosenStyle));
}
