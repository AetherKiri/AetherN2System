using System;
using System.IO;
using System.Numerics;
using NitroSharp.Graphics.Core;
using Veldrid;

namespace NitroSharp.Graphics;

// Sample the lower layers in screen coordinates so moving the lens moves the
// optical center, even when the lens is larger than the viewport.
internal sealed class LensEffect(EntityName name, Entity? parent, int priority, DesignSizeU size,
    float curvature, float distance) : RenderItem(name, parent, priority)
{
    private RenderTarget? _source;
    private GraphicsDevice? _device;

    public override DesignSize GetSize(RenderContext ctx) => size.ToFloatSize();

    internal void Capture(GameContext ctx, ReadOnlySpan<RenderItem> below)
    {
        var render = ctx.RenderContext;
        if (_source?.Size != render.RenderResolution)
        {
            ReleaseTarget();
            _device = render.GraphicsDevice;
            _source = render.CreateSceneTarget();
        }
        render.CaptureScene(ctx, below, _source);
    }

    public override void Render(GameContext ctx)
    {
        if (_source is null || size.Width == 0 || size.Height == 0 || Color.A <= 0) return;
        RenderContext render = ctx.RenderContext;
        var matrix = GetVisualMatrix(render, GetSize(render), true, false);
        var resolution = new Vector2(render.RenderResolution.Width, render.RenderResolution.Height);
        var center = GetSize(render).ToVector2() * .5f;
        float radius = center.X;
        float sphere = MathF.Max(1, curvature / 1000) * radius;
        float rim = MathF.Sqrt(sphere * sphere - radius * radius);
        var color = Color.ToVector4();
        int columns = Math.Clamp((int)size.Width / 16, 8, 64);
        int rows = Math.Clamp((int)size.Height / 16, 8, 64);
        Span<QuadVertex> previous = stackalloc QuadVertex[columns + 1];
        for (int x = 0; x <= columns; x++) previous[x] = Vertex(x, 0);
        for (int y = 1; y <= rows; y++)
        {
            QuadVertex topLeft = previous[0];
            previous[0] = Vertex(0, y);
            for (int x = 1; x <= columns; x++)
            {
                QuadVertex topRight = previous[x];
                previous[x] = Vertex(x, y);
                var quad = new QuadPrimitive { TopLeft = topLeft, TopRight = topRight,
                    BottomLeft = previous[x - 1], BottomRight = previous[x] };
                PushQuad(render, render.MainBatch, quad, _source.ColorTarget, null);
                topLeft = topRight;
            }
        }

        QuadVertex Vertex(int x, int y)
        {
            Vector2 local = new(size.Width * (x / (float)columns), size.Height * (y / (float)rows));
            Vector2 offset = local - center;
            float depth = MathF.Sqrt(MathF.Max(rim * rim, sphere * sphere - offset.LengthSquared())) - rim;
            float ratio = depth / (MathF.Max(.001f, distance) * radius + depth);
            return new QuadVertex
            {
                Position = Vector2.Transform(local, matrix),
                TexCoord = Vector2.Transform(local - ratio * offset, matrix) / resolution,
                Color = color
            };
        }
    }

    public void WriteSave(BinaryWriter writer)
    {
        writer.Write(size.Width); writer.Write(size.Height);
        writer.Write(curvature); writer.Write(distance);
    }

    public static LensEffect ReadSave(EntityName name, Entity? parent, int priority, BinaryReader reader)
    {
        var bounds = new DesignSizeU(reader.ReadUInt32(), reader.ReadUInt32());
        float curvature = reader.ReadSingle(), distance = reader.ReadSingle();
        if (!float.IsFinite(curvature) || !float.IsFinite(distance)) throw new InvalidDataException("Invalid lens.");
        return new LensEffect(name, parent, priority, bounds, curvature, distance);
    }

    private void ReleaseTarget()
    {
        if (_source is not null) GraphicsUtils.DisposeAfterIdle(_device!, _source);
        _source = null;
    }

    public override void Dispose()
    {
        ReleaseTarget();
        base.Dispose();
    }
}
