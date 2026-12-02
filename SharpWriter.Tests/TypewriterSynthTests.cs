using SharpWriter.Sound;

namespace SharpWriter.Tests;

public class TypewriterSynthTests
{
    public static TheoryData<TypewriterSound> AllSounds()
    {
        var data = new TheoryData<TypewriterSound>();
        foreach (var sound in Enum.GetValues<TypewriterSound>()) data.Add(sound);
        return data;
    }

    private static double Ms(short[] samples) => samples.Length * 1000.0 / TypewriterSynth.SampleRate;

    private static int Peak(short[] samples) => samples.Max(s => Math.Abs((int)s));

    /// <summary>Energy at one frequency (Goertzel), normalised by length.</summary>
    private static double EnergyAt(short[] samples, double hertz)
    {
        var w = 2 * Math.PI * hertz / TypewriterSynth.SampleRate;
        var coefficient = 2 * Math.Cos(w);
        double s1 = 0, s2 = 0;
        foreach (var x in samples)
        {
            var s0 = x / 32768.0 + coefficient * s1 - s2;
            s2 = s1;
            s1 = s0;
        }
        return (s1 * s1 + s2 * s2 - coefficient * s1 * s2) / samples.Length;
    }

    private static double ZeroCrossingRate(short[] samples)
    {
        var crossings = 0;
        for (var i = 1; i < samples.Length; i++)
            if ((samples[i - 1] < 0) != (samples[i] < 0)) crossings++;
        return crossings / (double)samples.Length;
    }

    [Theory, MemberData(nameof(AllSounds))]
    public void EverySoundIsAudibleButNeverClipped(TypewriterSound sound)
    {
        for (var v = 0; v < TypewriterSynth.Variants(sound); v++)
        {
            var peak = Peak(TypewriterSynth.Render(sound, v));
            Assert.InRange(peak, short.MaxValue / 10, short.MaxValue / 2);
        }
    }

    [Theory, MemberData(nameof(AllSounds))]
    public void EverySoundEndsInSilence(TypewriterSound sound)
    {
        // Or the device clicks as the buffer stops.
        var samples = TypewriterSynth.Render(sound, 0);
        Assert.True(Math.Abs((int)samples[^1]) < 40, $"last sample {samples[^1]}");
    }

    [Theory, MemberData(nameof(AllSounds))]
    public void TheSameVariantIsTheSameSound(TypewriterSound sound) =>
        Assert.Equal(TypewriterSynth.Render(sound, 0), TypewriterSynth.Render(sound, 0));

    [Fact]
    public void NoTwoKeyVariantsAreAlike()
    {
        var variants = Enumerable.Range(0, TypewriterSynth.Variants(TypewriterSound.Key))
            .Select(v => TypewriterSynth.Render(TypewriterSound.Key, v)).ToList();
        for (var a = 0; a < variants.Count; a++)
            for (var b = a + 1; b < variants.Count; b++)
                Assert.NotEqual(variants[a], variants[b]);
    }

    [Fact]
    public void AKeystrokeIsShortAndTheCarriageReturnLong()
    {
        Assert.InRange(Ms(TypewriterSynth.Render(TypewriterSound.Key, 0)), 50, 150);
        Assert.InRange(Ms(TypewriterSynth.Render(TypewriterSound.Backspace, 0)), 30, 120);
        Assert.InRange(Ms(TypewriterSynth.Render(TypewriterSound.Return, 0)), 400, 900);
        Assert.True(Ms(TypewriterSynth.Render(TypewriterSound.Bell, 0)) > Ms(TypewriterSynth.Render(TypewriterSound.Return, 0)));
    }

    [Fact]
    public void TheSpaceBarIsDullerThanAKey()
    {
        // Fewer zero crossings: its energy sits lower.
        var key = Enumerable.Range(0, 4).Average(v => ZeroCrossingRate(TypewriterSynth.Render(TypewriterSound.Key, v)));
        var space = Enumerable.Range(0, 4).Average(v => ZeroCrossingRate(TypewriterSynth.Render(TypewriterSound.Space, v)));
        Assert.True(space < key, $"space {space:F4}, key {key:F4}");
    }

    [Fact]
    public void TheBellRingsAtItsPitch()
    {
        var bell = TypewriterSynth.Render(TypewriterSound.Bell, 0);
        var atPitch = EnergyAt(bell, TypewriterSynth.BellPitch);
        Assert.True(atPitch > 20 * EnergyAt(bell, 1000), "not at 1 kHz");
        Assert.True(atPitch > 20 * EnergyAt(bell, 3500), "not at 3.5 kHz");
    }

    [Fact]
    public void TheBankNeverPlaysTheSameKeyTwiceRunning()
    {
        var bank = new TypewriterBank(seed: 3);
        var last = -1;
        var seen = new HashSet<int>();
        for (var i = 0; i < 200; i++)
        {
            var next = bank.NextVariant(TypewriterSound.Key);
            Assert.NotEqual(last, next);
            seen.Add(next);
            last = next;
        }
        Assert.Equal(TypewriterSynth.Variants(TypewriterSound.Key), seen.Count);
    }

    [Fact]
    public void ASoundWithOneVariantPlaysThatOne()
    {
        var bank = new TypewriterBank();
        Assert.Equal(0, bank.NextVariant(TypewriterSound.Bell));
        Assert.Equal(0, bank.NextVariant(TypewriterSound.Bell));
    }

    [Theory]
    [InlineData(10.0, 1.0, false)]   // ten characters of room: not yet
    [InlineData(8.0, 1.0, false)]    // exactly at the point: the next one crosses it
    [InlineData(7.0, 1.0, true)]     // this character crossed it
    [InlineData(7.5, 1.0, true)]
    [InlineData(6.0, 1.0, false)]    // already rung for this line
    [InlineData(-3.0, 1.0, false)]   // past the margin
    [InlineData(7.0, 0.0, false)]    // a zero-width character moves nothing
    public void TheMarginBellRingsOnceAsTheLinePassesTheWarning(double room, double width, bool rings) =>
        Assert.Equal(rings, MarginBell.Rings(room * 8, width * 8));
}
