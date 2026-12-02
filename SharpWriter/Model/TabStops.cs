using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SharpWriter.Model;

/// <summary>How a tab stop lines up the text after it.</summary>
public enum TabAlignment
{
    /// <summary>The text starts at the stop.</summary>
    Left,

    /// <summary>The text is centred on the stop.</summary>
    Center,

    /// <summary>The text ends at the stop.</summary>
    Right,

    /// <summary>The decimal point sits on the stop (the text ends there if it has none).</summary>
    Decimal,
}

/// <summary>What fills the space a tab makes: nothing, or a row of dots, dashes, or a line.</summary>
public enum TabLeader
{
    None,
    Dots,
    Dashes,
    Line,
}

/// <summary>One tab stop: where it is, in points from the left margin (as in Word), how it aligns, and its leader.</summary>
public sealed record TabStop(double Position, TabAlignment Alignment = TabAlignment.Left, TabLeader Leader = TabLeader.None);

/// <summary>
/// A paragraph's tab stops, in order of position, no two at the same place.
/// Immutable and compared by value, so paragraph formats holding the same
/// stops are equal. Past the last stop the default stops take over, every
/// half inch from the margin, as in Word; before a stop of the paragraph's own,
/// the default stops are gone.
/// </summary>
[JsonConverter(typeof(TabStopsJson))]
public sealed class TabStops : IReadOnlyList<TabStop>, IEquatable<TabStops>
{
    /// <summary>Word's: every half inch.</summary>
    public const double DefaultInterval = 36;

    /// <summary>Two stops nearer than this are the same stop.</summary>
    public const double Tolerance = 0.5;

    public static readonly TabStops None = new(Array.Empty<TabStop>());

    private readonly TabStop[] _stops;

    public TabStops(IEnumerable<TabStop> stops)
    {
        // Sorted, and the later of two at one place wins, as setting a stop again does.
        var list = new List<TabStop>();
        foreach (var stop in stops.Where(s => s.Position >= 0 && !double.IsNaN(s.Position)))
        {
            list.RemoveAll(s => Math.Abs(s.Position - stop.Position) < Tolerance);
            list.Add(stop);
        }
        _stops = list.OrderBy(s => s.Position).ToArray();
    }

    public int Count => _stops.Length;
    public TabStop this[int index] => _stops[index];
    public IEnumerator<TabStop> GetEnumerator() => ((IEnumerable<TabStop>)_stops).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => _stops.GetEnumerator();

    /// <summary>These stops with one more, replacing any at its place.</summary>
    public TabStops With(TabStop stop) => new(_stops.Append(stop));

    /// <summary>These stops without the one at <paramref name="position"/>.</summary>
    public TabStops Without(double position) =>
        new(_stops.Where(s => Math.Abs(s.Position - position) >= Tolerance));

    /// <summary>The stop at a place, or null.</summary>
    public TabStop? At(double position) => _stops.FirstOrDefault(s => Math.Abs(s.Position - position) < Tolerance);

    /// <summary>
    /// Where a tab at <paramref name="x"/> points from the margin goes: the
    /// first of the paragraph's stops past it, or past the last of them the
    /// next default stop. <paramref name="hanging"/> is a hanging indent's
    /// place on the first line, which Word treats as a stop of its own.
    /// </summary>
    public static TabStop Next(TabStops? stops, double x, double? hanging = null, double interval = DefaultInterval)
    {
        const double past = 0.01;
        TabStop? found = stops?._stops.FirstOrDefault(s => s.Position > x + past);
        if (hanging is { } h && h > x + past && (found == null || h < found.Position)) found = new TabStop(h);
        if (found != null) return found;

        var last = stops is { Count: > 0 } ? stops._stops[^1].Position : 0;
        var from = Math.Max(x, last);
        interval = interval > 1 ? interval : DefaultInterval;
        return new TabStop((Math.Floor((from + past) / interval) + 1) * interval);
    }

    public bool Equals(TabStops? other) => other != null && _stops.SequenceEqual(other._stops);
    public override bool Equals(object? obj) => Equals(obj as TabStops);
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var s in _stops) hash.Add(s);
        return hash.ToHashCode();
    }

    public static bool operator ==(TabStops? a, TabStops? b) => a is null ? b is null : a.Equals(b);
    public static bool operator !=(TabStops? a, TabStops? b) => !(a == b);

    public override string ToString() => string.Join(", ", _stops.Select(s => $"{s.Position:0.#}pt {s.Alignment}{(s.Leader == TabLeader.None ? "" : " " + s.Leader)}"));

    /// <summary>In .swdoc, a plain list of stops.</summary>
    private sealed class TabStopsJson : JsonConverter<TabStops>
    {
        public override TabStops Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            new(JsonSerializer.Deserialize<List<TabStop>>(ref reader, options) ?? new List<TabStop>());

        public override void Write(Utf8JsonWriter writer, TabStops value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, value._stops, options);
    }
}
