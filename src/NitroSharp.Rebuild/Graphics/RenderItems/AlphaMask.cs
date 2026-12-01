using System.Numerics;
using NitroSharp.Content;
using Veldrid;

namespace NitroSharp.Graphics;

// Rows of the affine mapping from framebuffer coordinates to mask UVs.
internal readonly record struct AlphaMaskParameters(Vector4 U, Vector4 V)
{
    public static AlphaMaskParameters Unmasked => new(new Vector4(0, 0, 0, 1), Vector4.Zero);
}

internal sealed class AlphaMask(EntityName name, Entity? parent, int priority, AssetRef<Texture> texture, bool inheritTransform)
    : ConstraintBox(name, parent, priority)
{
    internal AssetRef<Texture> Texture { get; } = texture;
    public override bool IsContainer { get; } = inheritTransform;
    public override DesignSize GetSize(RenderContext ctx) => ctx.Content.GetTextureSize(Texture).Reinterpret<DesignPixel>().ToFloatSize();

    internal AlphaMaskParameters Parameters(RenderContext ctx)
    {
        DesignSize size = GetSize(ctx);
        var matrix = ctx.GetTransformMatrix(VisualTransform, size, true, false);
        var plane = new Matrix3x2(matrix.M11, matrix.M12, matrix.M21, matrix.M22, matrix.M41, matrix.M42);
        if (IsHidden || !Matrix3x2.Invert(plane, out var inverse) || size.Width <= 0 || size.Height <= 0) return default;
        return new AlphaMaskParameters(
            new Vector4(inverse.M11 / size.Width, inverse.M21 / size.Width, inverse.M31 / size.Width, Color.A),
            new Vector4(inverse.M12 / size.Height, inverse.M22 / size.Height, inverse.M32 / size.Height, 0));
    }

    public override void Dispose()
    {
        Texture.Dispose();
        base.Dispose();
    }
}
