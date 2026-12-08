using System.Numerics;

namespace NitroSharp.Graphics;

internal sealed class SceneCamera : ConstraintBox
{
    public SceneCamera(EntityName name, Entity? parent, int depth) : base(name, parent, -1)
    {
        InitialDepth = depth;
        Transform.Position.Z = depth;
    }

    internal int InitialDepth { get; }
    public override bool IsContainer => false;
    public override DesignSize GetSize(RenderContext ctx) => default;

    internal Matrix4x4 Projection(RenderContext ctx, int layerPriority)
    {
        // N2 measures the image plane from 1000 and projects about the screen center.
        // The original stores the initial focal length separately for global draw order.
        float plane = 1000f - layerPriority;
        float zoom = plane == 0 ? 0 : Transform.Position.Z / plane;
        Vector2 center = ctx.DesignResolution.ToVector2() * (ctx.RenderScale * .5f)
            + new Vector2(ctx.ViewportLeft, ctx.ViewportTop);
        Vector3 pan = new(-Transform.Position.X * ctx.RenderScale, -Transform.Position.Y * ctx.RenderScale, 0);
        return Matrix4x4.CreateTranslation(pan)
            * Matrix4x4.CreateScale(new Vector3(zoom, zoom, 1), new Vector3(center, 0));
    }
}
