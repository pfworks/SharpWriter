using System;

namespace SharpWriter.Sound;

/// <summary>The noises a typewriter makes, as far as a word processor has use for them.</summary>
public enum TypewriterSound
{
    /// <summary>A typebar striking the platen.</summary>
    Key,

    /// <summary>The space bar: no typebar, a duller thump and the escapement.</summary>
    Space,

    /// <summary>The carriage stepping back one notch.</summary>
    Backspace,

    /// <summary>Line feed ratchet, the carriage sliding home, and the thud as it lands.</summary>
    Return,

    /// <summary>The bell that warns the line is nearly out of room.</summary>
    Bell,
}

/// <summary>
/// Makes typewriter sounds from nothing: decaying noise for the strike, damped
/// sine waves for the body of the machine and the ring of its metal, a few
/// inharmonic partials for the bell. Nothing is recorded, so nothing needs a
/// licence, and each sound comes in variants — real keys never sound twice
/// alike, and a single sample repeated is what makes synthetic typing grate.
///
/// Pure arithmetic: same sound and variant, same samples, on any platform.
/// Output is 16-bit mono PCM at <see cref="SampleRate"/>.
/// </summary>
public static class TypewriterSynth
{
    public const int SampleRate = 44100;

    /// <summary>How many variants each sound comes in.</summary>
    public static int Variants(TypewriterSound sound) => sound switch
    {
        TypewriterSound.Key => 8,
        TypewriterSound.Space => 4,
        TypewriterSound.Backspace => 3,
        TypewriterSound.Return => 2,
        _ => 1,
    };

    public static short[] Render(TypewriterSound sound, int variant)
    {
        var rng = new Random(((int)sound + 1) * 7919 + variant * 104729);

        // Peaks are kept well below full scale: these play under someone's
        // music, and a keyclick should never be the loudest thing in the room.
        var (samples, peak) = sound switch
        {
            TypewriterSound.Key => (Key(rng), 0.42),
            TypewriterSound.Space => (Space(rng), 0.36),
            TypewriterSound.Backspace => (Backspace(rng), 0.30),
            TypewriterSound.Return => (Return(rng), 0.42),
            // A sustained tone sounds far louder than a click of the same
            // peak, so the bell's peak is the lowest.
            _ => (Bell(rng), 0.24),
        };

        // Variants differ a little in loudness too.
        return ToPcm(samples, peak * Between(rng, 0.85, 1.0));
    }

    // ---- the sounds -------------------------------------------------------

    private static float[] Key(Random rng)
    {
        var b = Buffer(95);
        var pitch = Between(rng, 0.92, 1.08);

        // The typebar hits: a sharp crack, the thump of the platen, and the
        // ring of the type slug and frame.
        Click(b, 0, 1.0, 1.1, rng, bright: true);
        Tone(b, 0, 170 * pitch, 0.55, 18);
        Tone(b, 0, 880 * pitch, 0.22, 6);
        Tone(b, 0, 2350 * pitch, 0.12, 9);
        Tone(b, 0, 3650 * pitch, 0.07, 7);

        // The typebar falling back to rest, a little later each time.
        var back = Ms(Between(rng, 28, 40));
        Click(b, back, 0.28, 0.8, rng, bright: true);
        Tone(b, back, 230 * pitch, 0.14, 10);
        return b;
    }

    private static float[] Space(Random rng)
    {
        var b = Buffer(115);
        var pitch = Between(rng, 0.94, 1.06);

        // No typebar: a duller blow from the bar, and the escapement ticking
        // the carriage on.
        Click(b, 0, 0.55, 3.0, rng, bright: false);
        Tone(b, 0, 110 * pitch, 0.6, 30);
        Tone(b, 0, 560 * pitch, 0.15, 10);
        var tick = Ms(Between(rng, 12, 18));
        Click(b, tick, 0.25, 0.7, rng, bright: true);
        Tone(b, tick, 1500 * pitch, 0.06, 4);
        return b;
    }

    private static float[] Backspace(Random rng)
    {
        var b = Buffer(70);
        var pitch = Between(rng, 0.95, 1.05);

        // The carriage pulled back one notch: two light ticks.
        Click(b, 0, 0.6, 0.8, rng, bright: true);
        Tone(b, 0, 310 * pitch, 0.25, 6);
        var second = Ms(Between(rng, 18, 26));
        Click(b, second, 0.4, 0.7, rng, bright: true);
        Tone(b, second, 1350 * pitch, 0.08, 4);
        return b;
    }

    private static float[] Return(Random rng)
    {
        var b = Buffer(620);
        var pitch = Between(rng, 0.96, 1.04);

        // The lever: the line-feed ratchet, three teeth.
        for (var i = 0; i < 3; i++)
        {
            var at = Ms(Math.Max(0, i * 30 + Between(rng, -3, 3)));
            Click(b, at, 0.5, 0.7, rng, bright: true);
            Tone(b, at, 1400 * pitch, 0.08, 4);
        }

        // The carriage sliding home: a rush of filtered noise that swells and
        // holds, with the escapement chattering under it.
        var slideFrom = Ms(80);
        var slideTo = Ms(Between(rng, 400, 440));
        var low = 0.0;
        for (var i = slideFrom; i < slideTo; i++)
        {
            var t = (i - slideFrom) / (double)(slideTo - slideFrom);
            var envelope = Math.Min(1, t * 4) * (0.7 + 0.3 * t);
            low += 0.08 * (Noise(rng) - low);
            b[i] += (float)(low * 0.9 * envelope);
        }
        for (var at = slideFrom; at < slideTo; at += Ms(Between(rng, 7, 11)))
            Click(b, at, 0.07, 0.4, rng, bright: true);

        // And it lands against the stop.
        Click(b, slideTo, 1.0, 2.0, rng, bright: false);
        Tone(b, slideTo, 130 * pitch, 0.7, 45);
        Tone(b, slideTo, 260 * pitch, 0.25, 25);
        Tone(b, slideTo, 1900 * pitch, 0.06, 15);
        return b;
    }

    private static float[] Bell(Random rng)
    {
        var b = Buffer(1300);

        // A small struck bell: a fundamental and the inharmonic partials that
        // make it a bell rather than a beep, the higher ones dying first.
        Click(b, 0, 0.15, 0.5, rng, bright: true);
        var f = BellPitch;
        Tone(b, 0, f, 1.0, 420);
        Tone(b, 0, f * 2.32, 0.45, 220);
        Tone(b, 0, f * 4.25, 0.22, 110);
        Tone(b, 0, f * 6.63, 0.10, 60);
        return b;
    }

    /// <summary>The bell's fundamental, in hertz.</summary>
    public const double BellPitch = 2350;

    // ---- the parts --------------------------------------------------------

    private static float[] Buffer(double ms) => new float[Ms(ms)];

    private static int Ms(double ms) => (int)Math.Round(ms * SampleRate / 1000);

    private static double Between(Random rng, double low, double high) => low + rng.NextDouble() * (high - low);

    private static double Noise(Random rng) => rng.NextDouble() * 2 - 1;

    /// <summary>
    /// A burst of noise dying away: the strike itself. Bright keeps only the
    /// top of the noise, for a crack; otherwise only the bottom, for a thud.
    /// </summary>
    private static void Click(float[] b, int at, double amplitude, double decayMs, Random rng, bool bright)
    {
        at = Math.Clamp(at, 0, b.Length);
        var length = Math.Min(b.Length - at, Ms(decayMs * 7));
        var decay = Ms(decayMs);
        var low = 0.0;
        for (var i = 0; i < length; i++)
        {
            var n = Noise(rng);
            low += 0.12 * (n - low);
            var shaped = bright ? n - low : low * 2.5;
            b[at + i] += (float)(shaped * amplitude * Math.Exp(-i / (double)decay));
        }
    }

    /// <summary>A damped sine: something struck and ringing down.</summary>
    private static void Tone(float[] b, int at, double hertz, double amplitude, double decayMs)
    {
        at = Math.Clamp(at, 0, b.Length);
        var length = Math.Min(b.Length - at, Ms(decayMs * 7));
        var decay = Ms(decayMs);
        var attack = Ms(0.3);
        for (var i = 0; i < length; i++)
        {
            var rise = i < attack ? i / (double)attack : 1;
            b[at + i] += (float)(Math.Sin(2 * Math.PI * hertz * i / SampleRate) * amplitude * rise * Math.Exp(-i / (double)decay));
        }
    }

    /// <summary>Scaled to the given peak, faded out over the last few milliseconds so it ends in silence, and quantised.</summary>
    private static short[] ToPcm(float[] samples, double peak)
    {
        var max = 0.0;
        foreach (var s in samples) max = Math.Max(max, Math.Abs(s));
        var gain = max > 0 ? peak / max : 0;

        var fade = Ms(3);
        var pcm = new short[samples.Length];
        for (var i = 0; i < samples.Length; i++)
        {
            var tail = samples.Length - i;
            var g = tail < fade ? gain * tail / fade : gain;
            pcm[i] = (short)Math.Round(Math.Clamp(samples[i] * g, -1, 1) * short.MaxValue);
        }
        return pcm;
    }
}

/// <summary>
/// Every variant of every sound, rendered once, and which to play next: never
/// the same variant twice running, which the ear catches at once.
/// </summary>
public sealed class TypewriterBank
{
    private readonly short[][][] _samples;
    private readonly int[] _last;
    private readonly Random _rng;

    public TypewriterBank(int seed = 1)
    {
        var sounds = Enum.GetValues<TypewriterSound>();
        _samples = new short[sounds.Length][][];
        _last = new int[sounds.Length];
        foreach (var sound in sounds)
        {
            var variants = new short[TypewriterSynth.Variants(sound)][];
            for (var v = 0; v < variants.Length; v++) variants[v] = TypewriterSynth.Render(sound, v);
            _samples[(int)sound] = variants;
            _last[(int)sound] = -1;
        }
        _rng = new Random(seed);
    }

    public short[] Variant(TypewriterSound sound, int variant) => _samples[(int)sound][variant];

    /// <summary>The variant to play next for a sound: random, but never the last one again.</summary>
    public int NextVariant(TypewriterSound sound)
    {
        var count = _samples[(int)sound].Length;
        var last = _last[(int)sound];
        int next;
        if (count == 1) next = 0;
        else
        {
            next = _rng.Next(count - 1);
            if (next >= last && last >= 0) next++;
        }
        _last[(int)sound] = next;
        return next;
    }
}

/// <summary>
/// When a typewriter's bell rings: once, as the carriage passes a few
/// characters short of the right margin. Here the typed character is what
/// moves the carriage, and its width stands for a character's.
/// </summary>
public static class MarginBell
{
    /// <summary>How many characters before the margin the bell rings.</summary>
    public const int WarningCharacters = 8;

    /// <summary>
    /// Whether the character just typed carried the line past the warning
    /// point: <paramref name="roomLeft"/> is what remains after it,
    /// <paramref name="characterWidth"/> the width it took.
    /// </summary>
    public static bool Rings(double roomLeft, double characterWidth)
    {
        if (characterWidth <= 0) return false;
        var warning = WarningCharacters * characterWidth;
        return roomLeft < warning && roomLeft + characterWidth >= warning;
    }
}
