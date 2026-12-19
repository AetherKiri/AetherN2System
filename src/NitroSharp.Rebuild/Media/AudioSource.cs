using System;
using System.IO.Pipelines;
using System.Threading.Tasks;

namespace NitroSharp.Media;

internal abstract class AudioSource : IAsyncDisposable
{
    public abstract bool IsPlaying { get; }
    internal virtual Exception? PlaybackError => null;
    public abstract double SecondsElapsed { get; }
    public abstract float Volume { get; set; }
    public virtual float Pan { get; set; }
    public virtual float PlaybackRate { get; set; } = 1;

    // DirectSound balance attenuates the opposite channel in hundredths of a decibel.
    protected static float PanGain(float direction) => direction >= 1 ? 0 : MathF.Pow(10, -5 * Math.Max(0, direction));

    public abstract void Play(PipeReader audioData);
    public abstract void Pause();
    public abstract void Resume();
    public abstract void Stop();
    public abstract void FlushBuffers();
    public abstract ReadOnlySpan<short> GetCurrentBuffer();

    public abstract ValueTask DisposeAsync();
}
