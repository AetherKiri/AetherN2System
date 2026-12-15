using System;
using System.IO;
using System.Numerics;
using NitroSharp.Content;
using Veldrid;

namespace NitroSharp.Graphics;

// Rain travels along fixed paths. Drop uses the script's image, drift and
// depth groups. Derive positions from time so saving never has to store a bitmap.
internal sealed class WeatherEffect : RenderItem
{
    private readonly DesignSizeU _size;
    private AssetRef<Texture>? _image;
    private readonly Particle[] _particles;
    private readonly float _speed;
    private readonly float _swing;
    private double _seconds;

    private readonly record struct Particle(float X, float Phase, float Drift, float Scale, float Velocity);

    public WeatherEffect(EntityName name, Entity? parent, int priority, DesignSizeU size, AssetRef<Texture>? image,
        int density, float speed, float swing) : base(name, parent, priority)
    {
        _size = size;
        _image = image;
        _speed = speed;
        _swing = swing;
        _particles = new Particle[Math.Clamp(density, 0, image.HasValue ? 256 : 128)];
        var random = new Random(unchecked((int)(size.Width * 397 ^ size.Height) + priority));
        for (int i = 0; i < _particles.Length; i++)
        {
            float scale = image.HasValue ? (i % 4) switch { 0 => 1, 1 => .75f, 2 => .5f, _ => .3f } : 1;
            float velocity = image.HasValue ? speed * scale : Math.Max(1, speed - random.Next(12) * 8);
            _particles[i] = new(random.NextSingle() * size.Width, random.NextSingle(),
                random.NextSingle() * 2 - 1, scale, velocity);
        }
    }

    public override DesignSize GetSize(RenderContext ctx) => _size.ToFloatSize();

    public override void Update(GameContext ctx)
    {
        base.Update(ctx);
        _seconds += ctx.DeltaTime / 1000.0;
    }

    public override void Render(GameContext ctx)
    {
        RenderContext render = ctx.RenderContext;
        Texture? texture = _image is { } image ? ctx.Content.TryGet(image) : render.WhiteTexture;
        if (texture is null || Color.A <= 0) return;
        var matrix = GetVisualMatrix(render, GetSize(render), true, false);
        foreach (Particle p in _particles)
        {
            // The original rain strip is one pixel wide and 196 pixels tall.
            float width = _image.HasValue ? texture.Width * p.Scale : 1;
            float height = _image.HasValue ? texture.Height * p.Scale : 196;
            float path = _size.Height + height;
            double phase = p.Phase + _seconds * p.Velocity * 60 / path;
            float t = (float)(phase - Math.Floor(phase));
            float x = p.X + (_image.HasValue
                ? MathF.Sin(t * MathF.Tau + p.Phase * MathF.Tau) * _swing * p.Drift
                : t * 64 * p.Drift);
            float y = t * path - height;
            float left = Math.Max(0, x), top = Math.Max(0, y);
            float right = Math.Min(_size.Width, x + width), bottom = Math.Min(_size.Height, y + height);
            if (left >= right || top >= bottom) continue;
            var transform = Matrix4x4.CreateTranslation(left, top, 0) * matrix;
            var quad = QuadPrimitive.Create(new DesignSize(right - left, bottom - top), transform,
                new Vector2((left - x) / width, (top - y) / height),
                new Vector2((right - x) / width, (bottom - y) / height), Color.ToVector4());
            PushQuad(render, render.MainBatch, quad, texture, null);
        }
    }

    public void WriteSave(BinaryWriter writer)
    {
        writer.Write(_size.Width); writer.Write(_size.Height);
        writer.Write(_image?.Path ?? ""); writer.Write(_particles.Length);
        writer.Write(_speed); writer.Write(_swing); writer.Write(_seconds);
    }

    public static WeatherEffect ReadSave(EntityName name, Entity? parent, int priority, BinaryReader reader, GameContext ctx)
    {
        var size = new DesignSizeU(reader.ReadUInt32(), reader.ReadUInt32());
        string path = reader.ReadString();
        int count = reader.ReadInt32();
        float speed = reader.ReadSingle(), swing = reader.ReadSingle();
        double elapsed = reader.ReadDouble();
        if (!double.IsFinite(elapsed) || !float.IsFinite(speed) || !float.IsFinite(swing) || count is < 0 or > 256)
            throw new InvalidDataException("Invalid weather effect.");
        AssetRef<Texture>? image = path.Length == 0 ? null : ctx.Content.RequestTexture(path)
            ?? throw new InvalidDataException("Missing particle texture.");
        return new WeatherEffect(name, parent, priority, size, image, count, speed, swing) { _seconds = elapsed };
    }

    public override void Dispose()
    {
        _image?.Dispose();
        _image = null;
        base.Dispose();
    }
}
