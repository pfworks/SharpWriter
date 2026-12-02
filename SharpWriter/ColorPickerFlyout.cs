using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;

namespace SharpWriter;

/// <summary>
/// The colour picker: a grid of swatches, a way back to "no colour", and a hex
/// box for anything the grid doesn't offer.
///
/// Built in code rather than XAML because forty swatches of markup would be
/// forty chances to mistype a hex value, and the palette already lives in
/// <see cref="ColorPalette"/>.
/// </summary>
public sealed class ColorPickerFlyout : Flyout
{
    /// <summary>The chosen colour as "#RRGGBB", or null for no colour.</summary>
    public event Action<string?>? Selected;

    private const double SwatchSize = 18;
    private const double SwatchGap = 2;

    private readonly List<Button> _swatches = new();
    private readonly TextBox _hex;

    private string? _current;

    /// <param name="clearLabel">
    /// What "no colour" is called here — "Automatic" for text, "No Highlight"
    /// for the highlighter.
    /// </param>
    /// <param name="swatches">
    /// The colours to offer: the standard forty by default, or a theme's own —
    /// DOS Blue offers the sixteen its screen can show.
    /// </param>
    public ColorPickerFlyout(string clearLabel, IReadOnlyList<string>? swatches = null, int? columns = null)
    {
        Placement = PlacementMode.BottomEdgeAlignedLeft;

        var grid = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            // Pinned so the palette wraps exactly where it is meant to.
            Width = (columns ?? ColorPalette.Columns) * (SwatchSize + SwatchGap * 2),
        };

        foreach (var hex in swatches ?? ColorPalette.Standard)
        {
            var swatch = new Button
            {
                Width = SwatchSize,
                Height = SwatchSize,
                Margin = new Thickness(SwatchGap),
                Padding = new Thickness(0),
                MinWidth = 0,
                Background = new SolidColorBrush(Color.Parse(hex)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(60, 0, 0, 0)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(2),
                Tag = hex,
            };

            ToolTip.SetTip(swatch, hex);
            swatch.Click += (_, _) => Choose(hex);

            _swatches.Add(swatch);
            grid.Children.Add(swatch);
        }

        var clear = new Button
        {
            Content = clearLabel,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        clear.Classes.Add("flyout-action");
        clear.Click += (_, _) => Choose(null);

        _hex = new TextBox { Width = 92, Watermark = "#RRGGBB" };
        _hex.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            ApplyTypedHex();
            e.Handled = true;
        };

        var apply = new Button { Content = "Apply" };
        apply.Classes.Add("flyout-action");
        apply.Click += (_, _) => ApplyTypedHex();

        var body = new Border
        {
            Padding = new Thickness(8),
            Child = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    grid,
                    clear,
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 6,
                        Children = { _hex, apply },
                    },
                },
            },
        };

        // Painted here rather than left to the flyout presenter so the palette
        // follows the theme even where the presenter's own style does not
        // reach it — a phosphor theme's popup must not come up white.
        body[!Border.BackgroundProperty] = new DynamicResourceExtension("SwPopupBackground");

        Content = body;
    }

    /// <summary>
    /// The colour in force at the caret, ringed in the grid when it is one of
    /// the swatches and offered in the hex box either way.
    /// </summary>
    public void ShowCurrent(string? hex)
    {
        _current = ColorPalette.Normalize(hex);
        _hex.Text = _current ?? "";

        foreach (var swatch in _swatches)
        {
            var mine = (string)swatch.Tag!;
            var chosen = mine == _current;

            swatch.BorderThickness = new Thickness(chosen ? 2 : 1);
            swatch.BorderBrush = chosen
                // A ring that reads against the swatch it sits on.
                ? new SolidColorBrush(ColorPalette.IsDark(mine) ? Colors.White : Colors.Black)
                : new SolidColorBrush(Color.FromArgb(60, 0, 0, 0));
        }
    }

    private void ApplyTypedHex()
    {
        var normalized = ColorPalette.Normalize(_hex.Text);

        // A half-typed value is not an instruction to clear the colour, so an
        // unparseable box does nothing rather than wiping the formatting.
        if (normalized == null)
        {
            _hex.Text = _current ?? "";
            return;
        }

        Choose(normalized);
    }

    private void Choose(string? hex)
    {
        Hide();
        Selected?.Invoke(hex);
    }
}
