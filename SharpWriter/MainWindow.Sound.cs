using System;
using Avalonia.Interactivity;
using SharpWriter.Sound;

namespace SharpWriter;

// Typewriter sounds: the editor says what was typed, and this decides whether
// anyone hears it.
public partial class MainWindow
{
    private bool _typewriterSounds;

    /// <summary>
    /// Where the sounds go. Made on first use, so that with sounds off — the
    /// default — no audio device is ever opened. Settable so a harness can
    /// listen in without a sound card.
    /// </summary>
    public ISoundOutput? SoundOutput { get; set; }

    private void SetUpSound()
    {
        // Each document's keystrokes are heard through WireTab.
    }

    private void PlayTyped(Sound.TypewriterSound sound)
    {
        if (_typewriterSounds) SoundOutput?.Play(sound);
    }

    private void SetTypewriterSounds(bool on)
    {
        _typewriterSounds = on;
        if (on && SoundOutput == null)
            SoundOutput = OperatingSystem.IsWindows() ? new WaveOutSoundOutput() : new SilentSoundOutput();
        MenuTypewriter.Header = on ? "✓ _Typewriter Sounds" : "  _Typewriter Sounds";
    }

    private void OnToggleTypewriter(object? sender, RoutedEventArgs e)
    {
        SetTypewriterSounds(!_typewriterSounds);
        SetStatus(_typewriterSounds ? "Typewriter sounds on" : "Typewriter sounds off");
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        Unregister(this);
        SoundOutput?.Dispose();
    }
}
