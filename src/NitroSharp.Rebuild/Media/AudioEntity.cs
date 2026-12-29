using System;
using System.IO;
using NitroSharp.NsScript;
using NitroSharp.NsScript.VM;

namespace NitroSharp.Media;

/// <summary>Script-visible audio with a reusable source and reopenable media.</summary>
internal sealed partial class AudioEntity : Entity
{
    private readonly Func<Stream> _openStream;
    private readonly AudioContext _audioContext;
    private PooledAudioSource? _pooledSource;
    private TimeSpan? _duration;
    private readonly float _volumeMultiplier;
    private readonly NsAudioKind _kind;
    private NsScriptVM? _vm;
    private float _systemGain = 1;
    private float _appliedVolume = float.NaN;
    private MediaStream? _stream;
    private bool _playbackStarted;
    private bool _pausedByMenu;
    private TimeSpan _startPosition;
    private bool _hasPlayed;
    private bool _disposed;
    private bool _looping;
    private LoopRegion? _loopRegion;
    private float _volume = 1;
    private AudioRamp _pan = new(0);
    private AudioRamp _frequency = new(1);
    private float _fadeStart;
    private float _fadeTarget;
    private float _fadeDuration;
    private float _fadeElapsed;

    public AudioEntity(
        EntityName name,
        Entity? parent,
        Func<Stream> openStream,
        AudioContext audioContext,
        NsAudioKind kind,
        NsScriptVM? vm = null)
        : base(name, parent)
    {
        _openStream = openStream;
        _audioContext = audioContext;
        _kind = kind;
        _vm = vm;
        _volumeMultiplier = kind switch
        {
            NsAudioKind.BackgroundMusic => 0.7f,
            NsAudioKind.Voice => 0.9f,
            _ => 1.0f
        };
        if (vm is not null) _systemGain = SystemAudioSettings.GetGain(vm, kind);
    }

    public TimeSpan Duration
    {
        get
        {
            if (_duration is { } known) return known;
            using Stream input = _openStream();
            return (_duration = MediaStream.ProbeAudioDuration(input)).Value;
        }
    }
    public TimeSpan Elapsed => _playbackStarted ? _stream?.Elapsed ?? TimeSpan.Zero : _startPosition;
    public bool IsPlaying => _playbackStarted && _stream is { IsPlaying: true };
    private bool IsFadedOut => _volume == 0 && _fadeDuration == 0;
    public bool IsIdle => (_hasPlayed && !IsPlaying) || IsFadedOut;
    internal bool IsPlaybackWaitActive => !_disposed && (_fadeDuration > 0 || (!_looping && IsPlaying));
    public float Volume => _volume;

    private MediaStream GetPlaybackStream()
    {
        if (_stream is not null) return _stream;
        Stream input = _openStream();
        try
        {
            var source = _audioContext.RentAudioSource();
            _pooledSource = source;
            source.Value.Pan = _pan.Value;
            source.Value.PlaybackRate = _frequency.Value;
            _appliedVolume = float.NaN;
            ApplyVolume();
            _stream = new MediaStream(input, null, source.Value,
                _audioContext.Device.AudioParameters);
            if (_loopRegion is { } region)
                _stream.SetLoopRegion(region);
            _stream.ToggleLooping(_looping);
            _duration = _stream.Duration;
            return _stream;
        }
        catch
        {
            if (_stream is null) input.Dispose();
            Stop();
            throw;
        }
    }

    internal bool CompulsorySuspend { get; private set; }
    internal bool SuspendForMenu => CompulsorySuspend || _kind is NsAudioKind.SoundEffect or NsAudioKind.Voice;

    // Request changes the policy. The menu transition owns the pause, so
    // manually paused streams must stay paused when the story resumes.
    internal void SetMenuSuspended(bool suspended)
    {
        if (suspended)
        {
            if (!SuspendForMenu || !_playbackStarted || _stream is not { SavePaused: false }) return;
            _stream.Pause();
            _pausedByMenu = true;
        }
        else if (_pausedByMenu)
        {
            _pausedByMenu = false;
            _stream?.Resume();
        }
    }

    public override bool Request(NsEntityAction action)
    {
        if (_disposed)
            return false;
        switch (action)
        {
            case NsEntityAction.CompulsorySuspend:
            case NsEntityAction.EntrustSuspend:
                CompulsorySuspend = action == NsEntityAction.CompulsorySuspend;
                return true;
            case NsEntityAction.DestroyWhenIdle:
                RetireWhenIdle = true;
                return true;
            case NsEntityAction.Start:
            case NsEntityAction.Play:
                Play();
                return true;
            case NsEntityAction.Stop:
                Stop();
                return true;
            case NsEntityAction.Pause:
                _pausedByMenu = false;
                if (_playbackStarted)
                    _stream?.Pause();
                return true;
            case NsEntityAction.Resume:
                _pausedByMenu = false;
                if (_playbackStarted)
                    _stream?.Resume();
                return true;
            default:
                return base.Request(action);
        }
    }

    public void SetPosition(TimeSpan position)
    {
        if (_disposed || position < TimeSpan.Zero || position >= Duration) return;
        bool playing = _playbackStarted;
        bool paused = _stream?.SavePaused == true;
        // Seek before starting the decoder workers, just as on slot restoration.
        Stop();
        _startPosition = position;
        if (!playing) return;
        Play();
        if (paused) _stream?.Pause();
    }

    private void Play()
    {
        if (_vm is not null) UpdateSystemGain(_vm);
        if (_playbackStarted && _stream is { IsPlaying: false })
            Stop();
        MediaStream stream = GetPlaybackStream();
        if (_playbackStarted)
            stream.Resume();
        else
        {
            if (_startPosition > TimeSpan.Zero) stream.RestorePosition(_startPosition);
            _startPosition = TimeSpan.Zero;
            _playbackStarted = true;
            _hasPlayed = true;
            stream.Start();
        }
    }

    private void Stop()
    {
        // Join all decoder workers before reusing this source for another play.
        try { _stream?.Dispose(); }
        finally
        {
            _stream = null;
            _startPosition = TimeSpan.Zero;
            _playbackStarted = false;
            _pausedByMenu = false;
            _pooledSource?.Dispose();
            _pooledSource = null;
        }
    }

    public void SetLooping(bool enabled)
    {
        _looping = enabled;
        _stream?.ToggleLooping(enabled);
    }

    public void SetLoopRegion(TimeSpan start, TimeSpan end)
    {
        _loopRegion = new LoopRegion(start, end);
        _stream?.SetLoopRegion(_loopRegion);
        SetLooping(true);
    }

    public void SetVolume(float volume, TimeSpan duration)
    {
        _fadeStart = _volume;
        _fadeTarget = Math.Max(0, volume);
        _fadeDuration = _fadeStart == _fadeTarget ? 0 : (float)Math.Max(0, duration.TotalMilliseconds);
        _fadeElapsed = 0;
        if (_fadeDuration == 0)
            FinishVolumeChange();
    }

    public void SetPan(NsRational pan, TimeSpan duration, NsEaseFunction ease)
    {
        _pan.Start(Math.Clamp((pan.IsDelta ? _pan.Value : 0) + (float)pan, -1, 1), duration, ease);
        if (_pooledSource is { } source) source.Value.Pan = _pan.Value;
    }

    public void SetFrequency(NsRational rate, TimeSpan duration, NsEaseFunction ease)
    {
        _frequency.Start(Math.Max(4f / _audioContext.Device.AudioParameters.SampleRate,
            (rate.IsDelta ? _frequency.Value : 0) + (float)rate), duration, ease);
        if (_pooledSource is { } source) source.Value.PlaybackRate = _frequency.Value;
    }

    public override void Update(GameContext ctx)
    {
        if (_stream?.PlaybackError is { } error)
        {
            ctx.RootLog.Warn($"Audio playback failed for '{SourcePath}': {error.Message}");
            Stop();
        }
        UpdateSystemGain(ctx.VM);
        AdvanceVolume(ctx.DeltaTime);
        bool panChanged = _pan.Advance(ctx.DeltaTime);
        bool rateChanged = _frequency.Advance(ctx.DeltaTime);
        if (_pooledSource is { } source)
        {
            if (panChanged) source.Value.Pan = _pan.Value;
            if (rateChanged) source.Value.PlaybackRate = _frequency.Value;
        }
        if (RetireWhenIdle && !IsLocked && _fadeDuration == 0 && IsIdle)
            World.DestroyEntity(this);
    }

    internal void UpdateSystemGain(NsScriptVM vm)
    {
        _vm = vm;
        _systemGain = SystemAudioSettings.GetGain(vm, _kind);
        ApplyVolume();
    }

    internal void AdvanceVolume(float milliseconds)
    {
        if (_fadeDuration == 0)
            return;
        _fadeElapsed = Math.Min(_fadeDuration, _fadeElapsed + Math.Max(0, milliseconds));
        if (_fadeElapsed >= _fadeDuration)
        {
            FinishVolumeChange();
            return;
        }
        _volume = _fadeStart + (_fadeTarget - _fadeStart) * (_fadeElapsed / _fadeDuration);
        ApplyVolume();
    }

    private void FinishVolumeChange()
    {
        _volume = _fadeTarget;
        _fadeDuration = 0;
        // N2 stops playback at script volume zero, even on a locked sound.
        // Keep the entity and alias for Play. A later group volume change
        // must not bring the old loop back. System mute only affects gain.
        if (_volume == 0 && _playbackStarted)
            Stop();
        else
            ApplyVolume();
    }

    private void ApplyVolume()
    {
        float volume = _volume * _volumeMultiplier * _systemGain;
        if (_pooledSource is not { } source || volume == _appliedVolume) return;
        source.Value.Volume = volume;
        _appliedVolume = volume;
    }

    public override void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Stop();
    }
}

internal struct AudioRamp(float value)
{
    private float _start = value, _target = value, _duration, _elapsed;
    private NsEaseFunction _ease;
    public float Value => _elapsed >= _duration ? _target
        : _start + (_target - _start) * Animation.GetFactor(_elapsed / _duration, _ease);

    public void Start(float target, TimeSpan duration, NsEaseFunction ease)
    {
        _start = Value;
        _target = target;
        _duration = _start == target ? 0 : (float)Math.Max(0, duration.TotalMilliseconds);
        _elapsed = 0;
        _ease = ease;
    }

    public bool Advance(float milliseconds)
    {
        if (_elapsed >= _duration) return false;
        _elapsed = Math.Min(_duration, _elapsed + Math.Max(0, milliseconds));
        return true;
    }

    public void Write(BinaryWriter writer)
    {
        writer.Write(_start); writer.Write(_target); writer.Write(_duration); writer.Write(_elapsed); writer.Write((byte)_ease);
    }

    public static AudioRamp Read(BinaryReader reader)
    {
        var value = new AudioRamp { _start = reader.ReadSingle(), _target = reader.ReadSingle(),
            _duration = reader.ReadSingle(), _elapsed = reader.ReadSingle(), _ease = (NsEaseFunction)reader.ReadByte() };
        if (!float.IsFinite(value._start) || !float.IsFinite(value._target) || !float.IsFinite(value._elapsed)
            || !float.IsFinite(value._duration) || value._elapsed < 0 || value._elapsed > value._duration || !Enum.IsDefined(value._ease))
            throw new InvalidDataException("Invalid saved audio automation.");
        return value;
    }
}
