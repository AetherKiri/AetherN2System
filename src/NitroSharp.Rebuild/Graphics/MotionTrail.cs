using System;
using System.IO;
using System.Numerics;
using NitroSharp.Saving;

namespace NitroSharp.Graphics;

// Keep one transform per script interval, independent of display frame rate.
// Neither the texture nor the render target is copied for a trail.
internal sealed class MotionTrail(int count, int opacity, int interval, bool behind)
{
    private readonly Transform[] _history = new Transform[count + 1];
    private double _remainder;
    private double _remaining;
    public bool Behind => behind;
    public float Alpha => opacity / 1000f;
    public int VisibleCount => _remaining > 0 ? count : 0;

    public void Update(in Transform from, in Transform to, float milliseconds, bool moving, bool skip)
    {
        if (skip || (!moving && _remaining <= milliseconds))
        {
            _remaining = 0;
            return;
        }
        if (milliseconds <= 0) return;
        if (_remaining == 0)
        {
            Array.Fill(_history, from);
            _remainder = 0;
        }
        _remaining = moving ? (double)count * interval : _remaining - milliseconds;
        _remainder += milliseconds;
        int steps = (int)Math.Min(_history.Length, Math.Floor(_remainder / interval));
        if (steps == 0) return;
        _remainder %= interval;
        Array.Copy(_history, 0, _history, steps, _history.Length - steps);
        for (int i = 0; i < steps; i++)
            _history[i] = Interpolate(from, to, 1 - (float)((_remainder + (double)i * interval) / milliseconds));
    }

    public Transform Sample(int age)
        => Interpolate(_history[age], _history[age - 1], (float)(_remainder / interval));

    private static Transform Interpolate(in Transform from, in Transform to, float t) => new()
    {
        Position = Vector3.Lerp(from.Position, to.Position, t),
        Scale = Vector3.Lerp(from.Scale, to.Scale, t),
        Rotation = Vector3.Lerp(from.Rotation, to.Rotation, t),
        Pivot = to.Pivot
    };

    public void Write(BinaryWriter writer)
    {
        writer.Write(count);
        writer.Write(opacity);
        writer.Write(interval);
        writer.Write(behind);
        writer.Write(_remaining);
        if (_remaining == 0) return;
        writer.Write(_remainder);
        foreach (Transform sample in _history)
        {
            SaveIO.WriteVector(writer, sample.Position);
            SaveIO.WriteVector(writer, sample.Scale);
            SaveIO.WriteVector(writer, sample.Rotation);
            writer.Write(sample.Pivot.HasValue);
            if (sample.Pivot is { } pivot) SaveIO.WriteVector(writer, pivot);
        }
    }

    public static MotionTrail Read(BinaryReader reader)
    {
        int count = reader.ReadInt32(), opacity = reader.ReadInt32(), interval = reader.ReadInt32();
        bool behind = reader.ReadBoolean();
        double remaining = reader.ReadDouble();
        if (count is <= 0 or > 128 || opacity is <= 0 or > 1000 || interval <= 0
            || !(remaining >= 0 && remaining <= (double)count * interval))
            throw new InvalidDataException("Invalid motion trail.");
        var trail = new MotionTrail(count, opacity, interval, behind) { _remaining = remaining };
        if (remaining == 0) return trail;
        trail._remainder = reader.ReadDouble();
        if (!(trail._remainder >= 0 && trail._remainder < interval))
            throw new InvalidDataException("Invalid motion trail time.");
        for (int i = 0; i < trail._history.Length; i++)
        {
            ref Transform sample = ref trail._history[i];
            sample.Position = SaveIO.ReadVector3(reader);
            sample.Scale = SaveIO.ReadVector3(reader);
            sample.Rotation = SaveIO.ReadVector3(reader);
            sample.Pivot = reader.ReadBoolean() ? SaveIO.ReadVector2(reader) : null;
        }
        return trail;
    }
}
