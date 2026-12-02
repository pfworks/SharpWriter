using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SharpWriter.Model;

namespace SharpWriter.Import;

// Watermarks and page borders (Phase 53), read as Word's RTF has them: a
// shape of words (gtext) or a picture (pib) in a header, named
// PowerPlusWaterMarkObject or WordPictureWatermark; \pgbrdropt and \pgbrdrt,
// \pgbrdrl, \pgbrdrb, \pgbrdrr with their rules.
public static partial class RtfImporter
{
    private sealed partial class Reader
    {
        private Watermark? _watermark, _lastWatermark;

        private BoxEdges? _pageSide;
        private readonly Dictionary<BoxEdges, (double Width, int Colour, double Space)> _pageSides = new();
        private BorderStyle _pageStyle;
        private int _pageOptions = -1;

        /// <summary>A page border's word, while one is being read; false for any other, which ends it.</summary>
        private bool PageBorderWord(string word, int p)
        {
            switch (word)
            {
                case "sectd":
                    _lineMod = 0;
                    _lineDistance = 0;
                    _lineStart = 1;
                    _lineRestart = LineNumberRestart.EachPage;
                    _pageSide = null;
                    _pageSides.Clear();
                    _pageStyle = BorderStyle.Single;
                    _pageOptions = -1;
                    return false;
                // Line numbers (Phase 54): every so many shown, from the text, the first, when they restart.
                case "linemod": _lineMod = p; return true;
                case "linex": _lineDistance = p / 20.0; return true;
                case "linestarts": _lineStart = p; return true;
                case "lineppage": _lineRestart = LineNumberRestart.EachPage; return true;
                case "linerestart": _lineRestart = LineNumberRestart.EachSection; return true;
                case "linecont": _lineRestart = LineNumberRestart.Continuous; return true;
                case "pgbrdropt":
                    _pageOptions = p;
                    return true;
                case "pgbrdrt" or "pgbrdrl" or "pgbrdrb" or "pgbrdrr":
                    _pageSide = word[6] switch { 't' => BoxEdges.Top, 'l' => BoxEdges.Left, 'b' => BoxEdges.Bottom, _ => BoxEdges.Right };
                    _pageSides[_pageSide.Value] = (0.5, 0, 24);
                    if (_pageOptions < 0) _pageOptions = 0;
                    return true;
                case "pgbrdrhead" or "pgbrdrfoot" or "pgbrdrsnap":
                    return true;
            }
            if (_pageSide is not { } side) return false;
            var (width, colour, space) = _pageSides[side];
            switch (word)
            {
                case "brdrw": _pageSides[side] = (p / 20.0, colour, space); return true;
                case "brdrcf": _pageSides[side] = (width, p, space); return true;
                case "brsp": _pageSides[side] = (width, colour, p / 20.0); return true;
                case "brdrnone" or "brdrnil": _pageSides.Remove(side); return true;
                case "brdrdb" or "brdrtriple" or "brdrtnthsg" or "brdrthtnsg": _pageStyle = BorderStyle.Double; return true;
                case "brdrdot" or "brdrdashd" or "brdrdashdd": _pageStyle = BorderStyle.Dotted; return true;
                case "brdrdash" or "brdrdashsm": _pageStyle = BorderStyle.Dashed; return true;
                case var rule when rule.StartsWith("brdr", StringComparison.Ordinal): return true;
            }
            _pageSide = null;   // something else: the page border is done
            return false;
        }

        private int _lineMod, _lineStart = 1;
        private double _lineDistance;
        private LineNumberRestart _lineRestart;

        /// <summary>The section's line numbers as read so far: none without \linemod.</summary>
        private LineNumbering? LineNumbersNow() => _lineMod <= 0 ? null
            : new LineNumbering { CountBy = _lineMod, Start = _lineStart, Distance = _lineDistance, Restart = _lineRestart }.Sanitized();

        /// <summary>The section's page border as read so far, or null.</summary>
        private PageBorder? PageBorderNow()
        {
            if (_pageSides.Count == 0) return null;
            var first = _pageSides.OrderBy(s => s.Key).First().Value;
            double Space(BoxEdges edge) => _pageSides.TryGetValue(edge, out var s) ? s.Space : 24;
            var colour = ColorAt(first.Colour) is { Length: 7 } hex ? hex : "#000000";
            var options = Math.Max(0, _pageOptions);
            return new PageBorder
            {
                Edges = _pageSides.Keys.Aggregate(BoxEdges.None, (all, e) => all | e),
                Style = _pageStyle,
                Width = Math.Max(0.25, first.Width),
                Colour = colour,
                FromText = (options & 32) == 0,
                Top = Space(BoxEdges.Top),
                Bottom = Space(BoxEdges.Bottom),
                Left = Space(BoxEdges.Left),
                Right = Space(BoxEdges.Right),
                Pages = (options & 3) switch { 1 => PageBorderPages.FirstOnly, 2 => PageBorderPages.AllButFirst, _ => PageBorderPages.All },
            };
        }

        /// <summary>A header's shape as a watermark: Word's, by name, or any shape of words or a picture behind the text.</summary>
        private Watermark? WatermarkOf(Shape shape)
        {
            string? Prop(string name) => shape.Properties.TryGetValue(name, out var v) ? v : null;
            int? Number(string name) => int.TryParse(Prop(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;
            var name = Prop("wzName") ?? "";
            var named = name.StartsWith("PowerPlusWaterMarkObject", StringComparison.OrdinalIgnoreCase) || name.StartsWith("WordPictureWatermark", StringComparison.OrdinalIgnoreCase);
            if (!named && Number("fBehindDocument") != 1) return null;
            var setup = CurrentSetup();
            var width = (shape.Right - shape.Left) / 20.0;
            var height = (shape.Bottom - shape.Top) / 20.0;
            bool Near(double a, double b) => Math.Abs(a - b) <= Math.Max(2, b * 0.03);

            if (Prop("gtextUNICODE") is { Length: > 0 } words)
            {
                var fill = Number("fillColor") ?? 0xC0C0C0;   // blue, green, red
                var colour = $"#{fill & 0xFF:X2}{(fill >> 8) & 0xFF:X2}{(fill >> 16) & 0xFF:X2}";
                var watermark = new Watermark
                {
                    Text = words,
                    Font = Prop("gtextFont") is { Length: > 0 } font ? font : "Calibri",
                    Colour = colour,
                    SemiTransparent = (Number("fillOpacity") ?? 65536) < 62000,
                    Diagonal = (Number("rotation") ?? 0) != 0,
                };
                var size = (Number("gtextSize") ?? 65536) / 65536.0;
                if (size > 1) return watermark with { Size = Math.Round(size) };
                var auto = watermark.BoxSize(setup.ContentWidth, setup.ContentHeight).Width;
                return Near(width, auto) || width <= 0 ? watermark : watermark with { Size = Math.Round(height) };
            }
            if (shape.Picture is { } picture)
            {
                var natural = ImageContent.NaturalSize(picture.PixelWidth, picture.PixelHeight);
                var watermark = new Watermark
                {
                    Kind = WatermarkKind.Picture,
                    Picture = picture with { Width = natural.Width, Height = natural.Height },
                    Washout = Prop("pictureContrast") != null || Prop("pictureBrightness") != null || Prop("pictureGain") != null,
                };
                var (autoWidth, _) = watermark.BoxSize(setup.ContentWidth, setup.ContentHeight);
                return Near(width, autoWidth) || width <= 0 ? watermark : watermark with { Scale = Math.Round(width / natural.Width * 100) };
            }
            return null;
        }
    }
}
