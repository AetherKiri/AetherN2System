using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO.Pipelines;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using static OpenAL.AL10;
using static OpenAL.ALC10;

namespace NitroSharp.Media;

internal sealed class OpenALAudioDevice : AudioDevice
{
    // ALC_SOFT_system_events and ALC_SOFT_reopen_device values from OpenAL
    // Soft's alext.h. OpenAL-CS has no bindings for these extensions, so their
    // functions are loaded through alcGetProcAddress.
    private const int ALC_PLAYBACK_DEVICE_SOFT = 0x19D4;
    private const int ALC_EVENT_TYPE_DEFAULT_DEVICE_CHANGED_SOFT = 0x19D6;
    private const int ALC_EVENT_SUPPORTED_SOFT = 0x19D9;

    // Bumped from an OpenAL-internal thread whenever the default playback
    // output changes; each device remembers the last value it acted on.
    private static int s_defaultOutputGeneration;
    private static bool? s_defaultOutputEvents;

    internal static readonly object Sync = new();
    private readonly nint _device;
    private readonly nint _context;
    private readonly List<OpenALAudioSource> _sources = [];
    private readonly unsafe delegate* unmanaged[Cdecl]<nint, byte*, int*, byte> _reopenDevice;
    private int _seenDefaultOutputGeneration;

    public unsafe OpenALAudioDevice(in AudioParameters parameters)
        : base(parameters)
    {
        lock (Sync)
        {
            _device = alcOpenDevice(null!);
            if (_device == 0)
                throw new InvalidOperationException(
                    "OpenAL could not open the audio output device."
                );
            _context = alcCreateContext(_device, [0]);
            if (_context == 0)
            {
                alcCloseDevice(_device);
                throw new InvalidOperationException("OpenAL could not create an audio context.");
            }
            Activate();
            if (EnableDefaultOutputEvents())
            {
                _reopenDevice = (delegate* unmanaged[Cdecl]<nint, byte*, int*, byte>)
                    alcGetProcAddress(_device, "alcReopenDeviceSOFT");
                _seenDefaultOutputGeneration = Volatile.Read(ref s_defaultOutputGeneration);
            }
        }
    }

    internal void Activate() => alcMakeContextCurrent(_context);

    /// <summary>
    /// True when the device can follow changes of the system default output.
    /// </summary>
    internal unsafe bool FollowsDefaultOutput => _reopenDevice != null;

    /// <summary>
    /// Reopens the device on the current system default output when it changed
    /// since the previous call, e.g. when headphones connect after the game
    /// started. Reopening keeps the context, sources and queued buffers. Call
    /// it periodically from the host; returns true when the device moved.
    /// </summary>
    internal unsafe bool FollowDefaultOutput()
    {
        if (_reopenDevice == null)
            return false;
        int generation = Volatile.Read(ref s_defaultOutputGeneration);
        if (generation == _seenDefaultOutputGeneration)
            return false;
        _seenDefaultOutputGeneration = generation;
        lock (Sync)
            return _reopenDevice(_device, null, null) != 0;
    }

    /// <summary>Raises a default output change as OpenAL would. Tests only.</summary>
    internal static void SimulateDefaultOutputChangeForTesting() =>
        Interlocked.Increment(ref s_defaultOutputGeneration);

    // Registers the process-wide event callback once. Called under Sync.
    private static unsafe bool EnableDefaultOutputEvents()
    {
        if (s_defaultOutputEvents is bool enabled)
            return enabled;
        s_defaultOutputEvents = false;
        var isSupported = (delegate* unmanaged[Cdecl]<int, int, int>)
            alcGetProcAddress(0, "alcEventIsSupportedSOFT");
        var control = (delegate* unmanaged[Cdecl]<int, int*, byte, byte>)
            alcGetProcAddress(0, "alcEventControlSOFT");
        var setCallback = (delegate* unmanaged[Cdecl]<
            delegate* unmanaged[Cdecl]<int, int, nint, int, nint, nint, void>,
            nint,
            void>)
            alcGetProcAddress(0, "alcEventCallbackSOFT");
        // Missing on older OpenAL Soft and on Apple's OpenAL framework, and
        // unsupported by backends without device notifications such as iOS.
        if (isSupported == null || control == null || setCallback == null)
            return false;
        if (
            isSupported(ALC_EVENT_TYPE_DEFAULT_DEVICE_CHANGED_SOFT, ALC_PLAYBACK_DEVICE_SOFT)
            != ALC_EVENT_SUPPORTED_SOFT
        )
            return false;
        setCallback(&OnSystemEvent, 0);
        int eventType = ALC_EVENT_TYPE_DEFAULT_DEVICE_CHANGED_SOFT;
        if (control(1, &eventType, 1) == 0)
        {
            setCallback(null, 0);
            return false;
        }
        s_defaultOutputEvents = true;
        return true;
    }

    // Runs on an OpenAL-internal thread: only record the change here and let
    // the host tick reopen the device.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnSystemEvent(
        int eventType,
        int deviceType,
        nint device,
        int length,
        nint message,
        nint userParam
    )
    {
        if (
            deviceType == ALC_PLAYBACK_DEVICE_SOFT
            && eventType == ALC_EVENT_TYPE_DEFAULT_DEVICE_CHANGED_SOFT
        )
            Interlocked.Increment(ref s_defaultOutputGeneration);
    }

    public override AudioBackend Backend => AudioBackend.OpenAL;

    public override AudioSource CreateAudioSource(int bufferSize = 16384, int bufferCount = 16)
    {
        lock (Sync)
        {
            Activate();
            var source = new OpenALAudioSource(this, bufferSize, bufferCount);
            _sources.Add(source);
            return source;
        }
    }

    public void PauseAll(bool pause)
    {
        foreach (var source in _sources)
            source.SetHostPause(pause);
    }

    public override async ValueTask DisposeAsync()
    {
        foreach (var source in _sources)
            await source.DisposeAsync();
        _sources.Clear();
        lock (Sync)
        {
            alcMakeContextCurrent(0);
            alcDestroyContext(_context);
            alcCloseDevice(_device);
        }
    }
}

internal sealed class OpenALAudioSource : AudioSource
{
    private readonly OpenALAudioDevice _device;
    private readonly uint[] _channels;
    private uint _source => _channels[0];
    private readonly uint[] _rightBuffers;
    private float _pan, _rate = 1;
    private readonly uint[] _buffers;
    private readonly int _bufferSize;
    private readonly Dictionary<uint, int> _queuedSizes = [];
    private PipeReader? _reader;
    private CancellationTokenSource? _cancel;
    private Task? _task;
    private bool _paused,
        _hostPaused;
    private long _bytesPlayed;
    private float _volume = 1;
    private short[] _current = [];
    private Exception? _failure;

    public OpenALAudioSource(OpenALAudioDevice device, int size, int count)
    {
        _device = device;
        _bufferSize = Math.Max(4, size / 4 * 4);
        _buffers = new uint[Math.Max(2, count)];
        _channels = new uint[device.AudioParameters.ChannelCount == 2 ? 2 : 1];
        _rightBuffers = _channels.Length == 2 ? new uint[_buffers.Length] : [];
        alGenSources(_channels.Length, _channels);
        if (_source == 0) throw new InvalidOperationException("OpenAL could not allocate playback sources.");
        alGenBuffers(_buffers.Length, _buffers);
        if (_rightBuffers.Length > 0) alGenBuffers(_rightBuffers.Length, _rightBuffers);
    }

    private void Activate() => _device.Activate();

    public override bool IsPlaying
    {
        get
        {
            lock (OpenALAudioDevice.Sync)
            {
                Activate();
                if (_failure is not null)
                    throw new InvalidOperationException("OpenAL streaming failed.", _failure);
                alGetSourcei(_source, AL_SOURCE_STATE, out int state);
                return state is AL_PLAYING or AL_PAUSED || _task is { IsCompleted: false };
            }
        }
    }
    public override double SecondsElapsed
    {
        get
        {
            lock (OpenALAudioDevice.Sync)
            {
                Activate();
                alGetSourcef(_source, 0x1024, out float seconds);
                return _bytesPlayed
                        / (double)(
                            _device.AudioParameters.SampleRate
                            * _device.AudioParameters.ChannelCount
                            * 2
                        )
                    + seconds;
            }
        }
    }
    public override float Volume
    {
        get => _volume;
        set
        {
            lock (OpenALAudioDevice.Sync)
            {
                Activate();
                _volume = Math.Max(0, value);
                ApplyBalance();
            }
        }
    }

    public override float Pan
    {
        get => _pan;
        set
        {
            lock (OpenALAudioDevice.Sync)
            {
                Activate();
                _pan = Math.Clamp(value, -1, 1);
                ApplyBalance();
            }
        }
    }

    public override float PlaybackRate
    {
        get => _rate;
        set
        {
            lock (OpenALAudioDevice.Sync)
            {
                Activate();
                _rate = value;
                foreach (uint channel in _channels) alSourcef(channel, AL_PITCH, value);
            }
        }
    }

    private void ApplyBalance()
    {
        if (_channels.Length == 2)
        {
            alSourcef(_source, AL_GAIN, _volume * PanGain(_pan));
            alSourcef(_channels[1], AL_GAIN, _volume * PanGain(-_pan));
        }
        else
        {
            alSourcef(_source, AL_GAIN, _volume);
            alSourcei(_source, AL_SOURCE_RELATIVE, 1);
            alSource3f(_source, AL_POSITION, _pan, 0, -MathF.Sqrt(1 - _pan * _pan));
        }
    }

    public override ReadOnlySpan<short> GetCurrentBuffer() => _current;

    public override void Play(PipeReader data)
    {
        Stop();
        _failure = null;
        _reader = data;
        _cancel = new();
        _bytesPlayed = 0;
        _paused = false;
        _task = Task.Run(() => Consume(data, _cancel.Token));
    }

    private async Task Consume(PipeReader reader, CancellationToken cancel)
    {
        var free = new Queue<int>();
        for (int i = 0; i < _buffers.Length; i++) free.Enqueue(i);
        var bytes = new byte[_bufferSize];
        var right = _channels.Length == 2 ? new byte[_bufferSize] : null;
        try
        {
            while (!cancel.IsCancellationRequested)
            {
                lock (OpenALAudioDevice.Sync)
                {
                    Activate();
                    alGetSourcei(_source, AL_BUFFERS_PROCESSED, out int processed);
                    if (_channels.Length == 2)
                    {
                        alGetSourcei(_channels[1], AL_BUFFERS_PROCESSED, out int rightProcessed);
                        processed = Math.Min(processed, rightProcessed);
                    }
                    while (processed-- > 0)
                    {
                        uint buffer = 0;
                        alSourceUnqueueBuffers(_source, 1, ref buffer);
                        if (_queuedSizes.Remove(buffer, out int size))
                            _bytesPlayed += size;
                        int index = Array.IndexOf(_buffers, buffer);
                        if (_channels.Length == 2)
                        {
                            uint rightBuffer = 0;
                            alSourceUnqueueBuffers(_channels[1], 1, ref rightBuffer);
                        }
                        free.Enqueue(index);
                    }
                }
                if (free.Count == 0 || _paused || _hostPaused)
                {
                    await Task.Delay(5, cancel);
                    continue;
                }
                ReadResult result = await reader.ReadAsync(cancel);
                ReadOnlySequence<byte> sequence = result.Buffer;
                int count = (int)Math.Min(sequence.Length, _bufferSize);
                count -= count % (_device.AudioParameters.ChannelCount * 2);
                if (count > 0)
                {
                    sequence.Slice(0, count).CopyTo(bytes);
                    reader.AdvanceTo(sequence.GetPosition(count));
                    lock (OpenALAudioDevice.Sync)
                    {
                        Activate();
                        int index = free.Dequeue();
                        uint buffer = _buffers[index];
                        int sampleRate = (int)_device.AudioParameters.SampleRate;
                        _current = MemoryMarshal.Cast<byte, short>(bytes.AsSpan(0, count)).ToArray();
                        if (right is not null)
                        {
                            // Separate stereo buses keep the authored balance responsive even for
                            // PCM already queued at the device, without spatialising a stereo asset.
                            SplitStereo(bytes, right, count);
                            uint rightBuffer = _rightBuffers[index];
                            alBufferData(rightBuffer, AL_FORMAT_STEREO16, right, count, sampleRate);
                            alSourceQueueBuffers(_channels[1], 1, ref rightBuffer);
                        }
                        alBufferData(buffer, right is null ? AL_FORMAT_MONO16 : AL_FORMAT_STEREO16,
                            bytes, count, sampleRate);
                        _queuedSizes[buffer] = count;
                        alSourceQueueBuffers(_source, 1, ref buffer);
                        alGetSourcei(_source, AL_SOURCE_STATE, out int state);
                        if (state != AL_PLAYING && !_paused && !_hostPaused)
                            alSourcePlayv(_channels.Length, _channels);
                    }
                }
                else
                {
                    reader.AdvanceTo(sequence.Start, sequence.End);
                    if (result.IsCompleted || result.IsCanceled)
                        break;
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            _failure = e;
        }
    }

    private static void SplitStereo(byte[] left, byte[] right, int count)
    {
        var leftSamples = MemoryMarshal.Cast<byte, short>(left.AsSpan(0, count));
        var rightSamples = MemoryMarshal.Cast<byte, short>(right.AsSpan(0, count));
        for (int i = 1; i < leftSamples.Length; i += 2)
        {
            rightSamples[i] = leftSamples[i];
            leftSamples[i] = 0;
        }
    }

    public override void Pause()
    {
        _paused = true;
        UpdatePause();
    }

    public override void Resume()
    {
        _paused = false;
        UpdatePause();
    }

    internal void SetHostPause(bool paused)
    {
        _hostPaused = paused;
        UpdatePause();
    }

    private void UpdatePause()
    {
        lock (OpenALAudioDevice.Sync)
        {
            Activate();
            if (_paused || _hostPaused)
                alSourcePausev(_channels.Length, _channels);
            else
            {
                alGetSourcei(_source, AL_BUFFERS_QUEUED, out int queued);
                if (queued > 0)
                    alSourcePlayv(_channels.Length, _channels);
            }
        }
    }

    public override void Stop()
    {
        _cancel?.Cancel();
        _reader?.CancelPendingRead();
        _task?.GetAwaiter().GetResult();
        _task = null;
        _reader = null;
        _cancel?.Dispose();
        _cancel = null;
        FlushBuffers();
    }

    public override void FlushBuffers()
    {
        lock (OpenALAudioDevice.Sync)
        {
            Activate();
            alSourceStopv(_channels.Length, _channels);
            foreach (uint channel in _channels)
            {
                alGetSourcei(channel, AL_BUFFERS_QUEUED, out int queued);
                while (queued-- > 0)
                {
                    uint unused = 0;
                    alSourceUnqueueBuffers(channel, 1, ref unused);
                }
            }
            _queuedSizes.Clear();
            _current = [];
        }
    }

    public override ValueTask DisposeAsync()
    {
        if (_source == 0)
            return default;
        Stop();
        lock (OpenALAudioDevice.Sync)
        {
            Activate();
            alDeleteSources(_channels.Length, _channels);
            alDeleteBuffers(_buffers.Length, _buffers);
            if (_rightBuffers.Length > 0) alDeleteBuffers(_rightBuffers.Length, _rightBuffers);
            Array.Clear(_channels);
        }
        return default;
    }
}
