using System;
using System.IO;
using System.Numerics;
using NitroSharp.NsScript;
using Veldrid;

namespace NitroSharp.Graphics;

internal enum DistortionKind : byte { LowWave, MiddleWave, HighWave, SuperWave, Ripple, SoftSplit, Split, HardSplit }

internal sealed class SpriteDistortion(DistortionKind kind, int start, int end, TimeSpan duration, NsEaseFunction ease)
{
    private readonly double _duration = Math.Max(0, duration.TotalMilliseconds);
    private double _elapsed;
    public bool Animating => _elapsed < _duration;
    public float Strength => Animating
        ? float.Lerp(start, end, Animation.GetFactor((float)(_elapsed / _duration), ease)) : end;

    public void Update(float milliseconds, bool finish)
        => _elapsed = Math.Max(finish ? _duration : 0, _elapsed + Math.Max(0, milliseconds));

    internal void Write(BinaryWriter writer)
    {
        writer.Write((byte)kind); writer.Write(start); writer.Write(end); writer.Write((byte)ease);
        writer.Write(_duration); writer.Write(_elapsed);
    }

    internal static SpriteDistortion Read(BinaryReader reader)
    {
        var kind = (DistortionKind)reader.ReadByte();
        int start = reader.ReadInt32(), end = reader.ReadInt32();
        var ease = (NsEaseFunction)reader.ReadByte();
        double duration = reader.ReadDouble(), elapsed = reader.ReadDouble();
        if (!Enum.IsDefined(kind) || !Enum.IsDefined(ease) || !double.IsFinite(duration) || duration < 0
            || duration > TimeSpan.MaxValue.TotalMilliseconds || !double.IsFinite(elapsed) || elapsed < 0)
            throw new InvalidDataException("Invalid saved drawing effect.");
        return new SpriteDistortion(kind, start, end, TimeSpan.FromMilliseconds(duration), ease) { _elapsed = elapsed };
    }

    internal void Draw(RenderItem item, RenderContext context, DrawBatch batch, in QuadPrimitive quad, Texture texture, ScreenRectU? scissor)
    {
        var source = quad;
        DesignSize size = item.GetSize(context);
        if (size.Width <= 0 || size.Height <= 0) return;
        float strength = Strength;
        // The native wave and ripple tables step once per 32 milliseconds.
        float phase = (float)(Math.Floor(_elapsed / 32) % 256);
        if (kind < DistortionKind.Ripple)
        {
            int steps = kind switch { DistortionKind.LowWave => 64, DistortionKind.MiddleWave => 512,
                DistortionKind.HighWave => 1024, _ => 4096 };
            int rows = Math.Clamp((int)Math.Ceiling(size.Height), 1, 576);
            QuadVertex left = At(0, 0), right = At(1, 0);
            for (int i = 1; i <= rows; i++)
            {
                float y = (float)i / rows;
                var nextLeft = At(0, y); var nextRight = At(1, y);
                Push(left, right, nextLeft, nextRight);
                left = nextLeft; right = nextRight;
            }

            QuadVertex At(float x, float y)
            {
                float offset = MathF.Sin((MathF.Floor(steps * y) + phase) * (MathF.Tau / 256)) * strength / 2000;
                return Vertex(x + offset, y, x, y);
            }
        }
        else if (kind == DistortionKind.Ripple)
        {
            // Sample the original radial displacement on a mesh in texture coordinates.
            int columns = Math.Clamp((int)MathF.Ceiling(size.Width / 8), 1, 80);
            int rows = Math.Clamp((int)MathF.Ceiling(size.Height / 8), 1, 48);
            for (int row = 0; row < rows; row++)
            {
                float y0 = (float)row / rows, y1 = (float)(row + 1) / rows;
                var upper = At(0, y0); var lower = At(0, y1);
                for (int col = 1; col <= columns; col++)
                {
                    float x = (float)col / columns;
                    var right = At(x, y0); var bottom = At(x, y1);
                    Push(upper, right, lower, bottom);
                    upper = right; lower = bottom;
                }
            }

            QuadVertex At(float x, float y)
            {
                Vector2 ray = new((x - .5f) * size.Width, (y - .5f) * size.Height);
                float distance = ray.Length();
                float frequency = MathF.Floor(256 * 20 / size.Width);
                float offset = MathF.Sin((distance - phase) * frequency * (MathF.Tau / 256)) * MathF.Truncate(strength * .02f);
                Vector2 delta = distance > 0 ? ray * (offset / distance) : Vector2.Zero;
                return Vertex(x, y, Math.Clamp(x + delta.X / size.Width, 0, 1), Math.Clamp(y + delta.Y / size.Height, 0, 1));
            }
        }
        else
        {
            int n = kind switch { DistortionKind.SoftSplit => 4, DistortionKind.Split => 8, _ => 12 };
            // Every tile breaks along its diagonal, with opposite horizontal velocities.
            float frames = (float)Math.Min(_elapsed / (1000.0 / 60), 4096);
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float x0 = (float)x / n, x1 = (float)(x + 1) / n;
                float y0 = (float)y / n, y1 = (float)(y + 1) / n;
                for (int half = 0; half < 2; half++)
                {
                    int seed = x * 31 + y * 17 + half * 13;
                    float fall = frames * (2 + seed % 5);
                    float dx = (half == 0 ? -fall : fall) / size.Width;
                    float dy = (fall + strength * .001f * context.DesignResolution.Height) / size.Height;
                    var b = Vertex(x1 + dx, y0 + dy, x1, y0);
                    var c = Vertex(x0 + dx, y1 + dy, x0, y1);
                    if (half == 0) Push(Vertex(x0 + dx, y0 + dy, x0, y0), b, c, c);
                    else Push(b, b, c, Vertex(x1 + dx, y1 + dy, x1, y1));
                }
            }
        }

        QuadVertex Vertex(float x, float y, float u, float v) => new()
        {
            Position = source.TopLeft.Position + x * (source.TopRight.Position - source.TopLeft.Position)
                + y * (source.BottomLeft.Position - source.TopLeft.Position),
            TexCoord = new(float.Lerp(source.TopLeft.TexCoord.X, source.TopRight.TexCoord.X, u),
                float.Lerp(source.TopLeft.TexCoord.Y, source.BottomLeft.TexCoord.Y, v)),
            Color = source.TopLeft.Color
        };

        void Push(QuadVertex tl, QuadVertex tr, QuadVertex bl, QuadVertex br)
            => item.PushQuadCore(context, batch, new QuadPrimitive { TopLeft = tl, TopRight = tr,
                BottomLeft = bl, BottomRight = br }, texture, scissor);
    }
}
