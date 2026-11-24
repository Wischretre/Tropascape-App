using System.IO;
using System.Media;

namespace Tropascape.WinForms.Components;

/// <summary>
/// The new-notification chime: two short sine tones (880 Hz, then 1320 Hz 0.18 s later), the same as the web app.
/// The WAV is built in memory, so no sound file ships with the app.
/// </summary>
public static class NotificationChime
{
    private const int SampleRate = 22050;
    private const double Seconds = 0.7;

    private static SoundPlayer? _player;

    /// <summary>Plays the chime once. Does not wait for it to finish. Failure is ignored: alerts still work without sound.</summary>
    public static void Play()
    {
        try
        {
            _player ??= new SoundPlayer(new MemoryStream(BuildWav()));
            _player.Play();
        }
        catch (Exception)
        {
            // No audio device: the pop-up still shows.
        }
    }

    private static byte[] BuildWav()
    {
        int samples = (int)(SampleRate * Seconds);
        short[] pcm = new short[samples];

        AddTone(pcm, 880, start: 0.0, duration: 0.5);
        AddTone(pcm, 1320, start: 0.18, duration: 0.5);

        int dataBytes = samples * sizeof(short);

        using MemoryStream stream = new();
        using (BinaryWriter writer = new(stream))
        {
            writer.Write("RIFF"u8);
            writer.Write(36 + dataBytes);
            writer.Write("WAVE"u8);
            writer.Write("fmt "u8);
            writer.Write(16);
            writer.Write((short)1);              // PCM
            writer.Write((short)1);              // mono
            writer.Write(SampleRate);
            writer.Write(SampleRate * sizeof(short));
            writer.Write((short)sizeof(short));  // block align
            writer.Write((short)16);             // bits per sample
            writer.Write("data"u8);
            writer.Write(dataBytes);

            foreach (short sample in pcm)
            {
                writer.Write(sample);
            }

            writer.Flush();
        }

        return stream.ToArray();
    }

    /// <summary>Adds one tone with a fast fade-out, mixed into the buffer.</summary>
    private static void AddTone(short[] pcm, double frequency, double start, double duration)
    {
        const double amplitude = 0.25 * short.MaxValue;
        int first = (int)(start * SampleRate);
        int last = Math.Min(pcm.Length, (int)((start + duration) * SampleRate));

        for (int i = first; i < last; i++)
        {
            double t = (i - first) / (double)SampleRate;
            double envelope = Math.Exp(-6.0 * t / duration);
            double value = amplitude * envelope * Math.Sin(2.0 * Math.PI * frequency * t);
            pcm[i] = (short)Math.Clamp(pcm[i] + (int)value, short.MinValue, short.MaxValue);
        }
    }
}
