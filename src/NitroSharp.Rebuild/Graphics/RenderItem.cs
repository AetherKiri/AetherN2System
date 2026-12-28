using System;
using System.Numerics;
using NitroSharp.Common;
using NitroSharp.Content;
using NitroSharp.Graphics.Core;
using NitroSharp.NsScript;
using NitroSharp.NsScript.Primitives;
using Veldrid;

namespace NitroSharp.Graphics;

internal readonly record struct RenderItemKey(int Priority, int Id) : IComparable<RenderItemKey>
{
    public int CompareTo(RenderItemKey other)
    {
        if (Priority > other.Priority) { return 1; }
        if (Priority < other.Priority) { return -1; }
        if (Id > other.Id) { return 1; }
        return -1;
    }
}

internal abstract partial class RenderItem : Entity, IComparable<RenderItem>
{
    private static int s_lastId;

    private RenderItemKey _key;
    private readonly SceneCamera? _camera;
    private RgbaFloat _color = RgbaFloat.White;
    private Transform _transform = Transform.Default;
    private OpacityAnimation? _fadeAnimation;
    private MoveAnimation? _moveAnimation;
    private BezierMoveAnimation? _bezierMoveAnimation;
    private ScaleAnimation? _scaleAnimation;
    private RotationAnimation? _rotationAnimation;
    private MaskTransition? _transition;
    private bool _transitionActive;
    private ShakeAnimation? _shake;
    internal SpriteDistortion? Distortion { get; set; }

    protected RenderItem(EntityName name, Entity? parent, int priority) : base(name, parent)
    {
        for (Entity? ancestor = parent; ancestor is not null; ancestor = ancestor.Parent)
        {
            if (ancestor is not SceneCamera camera) continue;
            _camera = camera;
            break;
        }
        _key = new RenderItemKey(priority + (_camera?.InitialDepth ?? 0), s_lastId++);
        Priority = priority;
    }

    public int Priority { get; }

    public DesignRect BoundingRect { get; private set; }

    public ref RgbaFloat Color => ref _color;
    public ref Transform Transform => ref _transform;
    internal MotionTrail? Trail { get; set; }
    internal Transform VisualTransform
    {
        get
        {
            Transform result = _transform;
            if (_shake is not null) result.Position += new Vector3(_shake.Offset, 0);
            return result;
        }
    }

    protected Matrix4x4 GetVisualMatrix(RenderContext ctx, DesignSize size, bool useScaling, bool aligned)
    {
        var matrix = ctx.GetTransformMatrix(VisualTransform, size, useScaling, aligned);
        return _camera is null ? matrix : matrix * _camera.Projection(ctx, Priority);
    }

    internal void Shake(Vector2 start, Vector2 end, uint rate, TimeSpan duration, NsEaseFunction ease)
        => _shake = duration > TimeSpan.Zero && rate != 0 ? new ShakeAnimation(start, end, rate, duration, ease) : null;

    public BlendMode BlendMode { get; set; } = BlendMode.Alpha;
    public FilterMode FilterMode { get; set; } = FilterMode.Linear;
    public bool IsHidden { get; private set; }
    public bool HidesWithText { get; private set; }

    public override bool Request(NsEntityAction action)
    {
        switch (action)
        {
            case NsEntityAction.EnableFiltering:
                FilterMode = FilterMode.Linear;
                return true;
            case NsEntityAction.DestroyWhenIdle when this is Sprite or PlainEffect or WeatherEffect or LensEffect or SolidColorRect or TextBlock:
                RetireWhenIdle = true;
                return true;
            case NsEntityAction.HideWithText:
                HidesWithText = true;
                return true;
            case NsEntityAction.Disable:
                IsHidden = true;
                return true;
            case NsEntityAction.Enable:
                IsHidden = false;
                return true;
            case NsEntityAction.SetAdditiveBlend:
                BlendMode = NitroSharp.Graphics.BlendMode.Additive;
                return true;
            case NsEntityAction.SetReverseSubtractiveBlend when this is Sprite or SolidColorRect or PlainEffect or WeatherEffect or LensEffect or FrameSequence:
                BlendMode = NitroSharp.Graphics.BlendMode.ReverseSubtractive;
                return true;
            case NsEntityAction.SetNormalBlend:
                BlendMode = NitroSharp.Graphics.BlendMode.Alpha;
                return true;
            case NsEntityAction.SetMultiplicativeBlend:
                BlendMode = NitroSharp.Graphics.BlendMode.Multiplicative;
                return true;
            default:
                return base.Request(action);
        }
    }

    public abstract DesignSize GetSize(RenderContext ctx);

    public override void Update(GameContext ctx)
    {
        bool finish = ctx.StorySkipping;
        Transform previous = Trail is null ? default : Transform;
        bool moving = _moveAnimation is not null || _bezierMoveAnimation is not null
            || _scaleAnimation is not null || _rotationAnimation is not null;
        Distortion?.Update(ctx.DeltaTime, finish);
        AdvanceAnimation(ref _shake, ctx.DeltaTime, finish);
        AdvanceAnimation(ref _fadeAnimation, ctx.DeltaTime, finish);
        AdvanceAnimation(ref _moveAnimation, ctx.DeltaTime, finish);
        AdvanceAnimation(ref _bezierMoveAnimation, ctx.DeltaTime, finish);
        AdvanceAnimation(ref _scaleAnimation, ctx.DeltaTime, finish);
        AdvanceAnimation(ref _rotationAnimation, ctx.DeltaTime, finish);
        Trail?.Update(previous, Transform, ctx.DeltaTime, moving, finish);
        if (_transitionActive && _transition?.Update(ctx.DeltaTime, finish) is false) _transitionActive = false;

        if (RetireWhenIdle && !IsLocked && !HasActiveAnimations) World.DestroyEntity(this);
        PerformLayout(ctx, null);
    }

    private void PerformLayout(GameContext ctx, DesignRect? constraintRect)
    {
        // if (Parent is RenderItem parent)
        // {
        //     _color.SetAlpha(parent._color.A);
        // }

        // if (this is ConstraintBox)
        // {
        //     constraintRect = BoundingRect;
        // }
    }

    protected static void AdvanceAnimation<T>(ref T? anim, float dt, bool finish)
        where T : AnimationWithDuration
    {
        if (anim?.Update(dt, finish) is false)
        {
            anim = null;
        }
    }

    protected bool HasActiveAnimations => _fadeAnimation is not null || _moveAnimation is not null
        || _bezierMoveAnimation is not null || _scaleAnimation is not null || _rotationAnimation is not null || _transitionActive || _shake is not null || Distortion is { Animating: true };

    public override bool IsAnimationActive(AnimationKind animationKind)
    {
        return animationKind switch
        {
            AnimationKind.Distortion => Distortion is { Animating: true },
            AnimationKind.Shake => _shake is not null,
            AnimationKind.Fade => _fadeAnimation is not null,
            AnimationKind.Move => _moveAnimation is not null,
            AnimationKind.BezierMove => _bezierMoveAnimation is not null,
            AnimationKind.Zoom => _scaleAnimation is not null,
            AnimationKind.Rotate => _rotationAnimation is not null,
            AnimationKind.Transition => _transitionActive,
            _ => false
        };
    }

    public void BeginMaskTransition(AssetRef<Texture>? mask, float source, float destination, float feather,
        TimeSpan duration, NsEaseFunction ease)
    {
        _transition?.Dispose();
        _transition = new MaskTransition(mask, source, destination, feather, duration, ease);
        _transitionActive = duration > TimeSpan.Zero;
    }

    protected void DrawTexture(RenderContext ctx, DrawBatch batch, DesignSize size, Texture texture,
        Vector2 topLeft, Vector2 bottomRight)
    {
        if (Trail is { Behind: true, VisibleCount: > 0 } back) DrawTrail(back);
        var quad = QuadPrimitive.Create(size, GetVisualMatrix(ctx, size, true, false),
            topLeft, bottomRight, Color.ToVector4());
        PushQuad(ctx, batch, quad, texture, null);
        if (Trail is { Behind: false, VisibleCount: > 0 } front) DrawTrail(front);

        void DrawTrail(MotionTrail trail)
        {
            Vector4 tint = Color.ToVector4();
            tint.W *= trail.Alpha;
            for (int age = trail.VisibleCount; age > 0; age--)
            {
                var matrix = ctx.GetTransformMatrix(trail.Sample(age), size, true, false);
                if (_camera is not null) matrix *= _camera.Projection(ctx, Priority);
                var echo = QuadPrimitive.Create(size, matrix, topLeft, bottomRight, tint);
                PushQuad(ctx, batch, echo, texture, null);
            }
        }
    }

    protected void PushQuad(RenderContext context, DrawBatch batch, in QuadPrimitive quad, Texture texture, ScreenRectU? scissor)
    {
        if (Distortion is { } distortion && distortion.Strength != 0)
            distortion.Draw(this, context, batch, quad, texture, scissor);
        else
            PushQuadCore(context, batch, quad, texture, scissor);
    }

    internal void PushQuadCore(RenderContext context, DrawBatch batch, in QuadPrimitive quad, Texture texture, ScreenRectU? scissor)
    {
        Texture alphaMask = context.WhiteTexture;
        var maskParameters = AlphaMaskParameters.Unmasked;
        for (Entity? ancestor = Parent; ancestor is not null; ancestor = ancestor.Parent)
        {
            if (ancestor is not AlphaMask clip) continue;
            alphaMask = clip.ResolveTexture(context);
            maskParameters = clip.Parameters(context);
            break;
        }
        if (_transition is { } transition && transition.ProgressValue < 1)
        {
            if (transition.ProgressValue <= 0) return;
            if (transition.Mask is { } mask)
                batch.PushTransitionQuad(quad, texture, context.Content.Get(mask), transition.ProgressValue,
                    transition.Feather, FilterMode, scissor, blendMode: BlendMode, clip: alphaMask, clipParameters: maskParameters);
            else
            {
                var faded = quad;
                faded.TopLeft.Color.W *= transition.ProgressValue;
                faded.TopRight.Color.W *= transition.ProgressValue;
                faded.BottomLeft.Color.W *= transition.ProgressValue;
                faded.BottomRight.Color.W *= transition.ProgressValue;
                batch.PushQuad(faded, texture, alphaMask, BlendMode, FilterMode, scissor, maskParameters);
            }
        }
        else batch.PushQuad(quad, texture, alphaMask, BlendMode, FilterMode, scissor, maskParameters);
    }

    public override void Dispose()
    {
        _transition?.Dispose();
        _transition = null;
        base.Dispose();
    }

    public override void Move(RenderContext ctx, in NsCoordinate x, in NsCoordinate y, TimeSpan duration, NsEaseFunction easeFunction)
        => MoveTo(Point(ctx, x, y), duration, easeFunction);

    internal void MoveTo(Vector3 destination, TimeSpan duration, NsEaseFunction easeFunction)
    {
        _bezierMoveAnimation = null;
        if (duration > TimeSpan.Zero)
        {
            _moveAnimation = new MoveAnimation(this, Transform.Position, destination, duration, easeFunction);
        }
        else
        {
            _moveAnimation = null;
            Transform.Position = destination;
        }
    }

    public override void BezierMove(in ProcessedBezierCurve curve, TimeSpan duration,
        NsEaseFunction easeFunction)
    {
        _moveAnimation = null;
        _bezierMoveAnimation = null;
        if (curve.Segments.IsDefaultOrEmpty) return;
        if (duration > TimeSpan.Zero)
            _bezierMoveAnimation = new BezierMoveAnimation(this, curve, duration, easeFunction);
        else
        {
            Vector2 destination = curve.Segments[^1].P3;
            Transform.Position = new Vector3(destination, Transform.Position.Z);
        }
    }

    public override void Fade(float dstOpacity, TimeSpan duration, NsEaseFunction easeFunction)
    {
        if (duration > TimeSpan.Zero)
        {
            _fadeAnimation = new OpacityAnimation(this, Color.A, dstOpacity, duration, easeFunction);
        }
        else
        {
            _fadeAnimation = null;
            Color.SetAlpha(dstOpacity);
        }
    }

    public void SetPivot(RenderContext ctx, NsCoordinate x, NsCoordinate y)
    {
        Vector2 current = Transform.Pivot ?? GetSize(ctx).ToVector2() * .5f;
        Vector2 size = GetSize(ctx).ToVector2();
        Transform.Pivot = new Vector2(Coordinate(x, current.X, size.X), Coordinate(y, current.Y, size.Y));

        static float Coordinate(NsCoordinate coordinate, float current, float size) => coordinate switch
        {
            { Kind: NsCoordinateKind.Value, Value: var value } => value.isRelative ? current + value.pos : value.pos,
            { Kind: NsCoordinateKind.Inherit } => current,
            { Kind: NsCoordinateKind.Alignment, Alignment: NsAlignment.Center } => size * .5f,
            { Kind: NsCoordinateKind.Alignment, Alignment: NsAlignment.Right or NsAlignment.Bottom } => size,
            _ => 0
        };
    }

    public override void Rotate(NsNumeric dstRotationX, NsNumeric dstRotationY, NsNumeric dstRotationZ,
        TimeSpan duration, NsEaseFunction easeFunction)
    {
        Vector3 destination = Transform.Rotation;
        dstRotationX.AssignTo(ref destination.X);
        dstRotationY.AssignTo(ref destination.Y);
        dstRotationZ.AssignTo(ref destination.Z);
        _rotationAnimation = null;
        if (duration > TimeSpan.Zero)
            _rotationAnimation = new RotationAnimation(this, Transform.Rotation, destination, duration, easeFunction);
        else
            Transform.Rotation = destination;
    }

    public override void Scale(in Vector3 dstScale, TimeSpan duration, NsEaseFunction easeFunction)
    {
        if (duration > TimeSpan.Zero)
        {
            _scaleAnimation = new ScaleAnimation(this, Transform.Scale, dstScale, duration, easeFunction);
        }
        else
        {
            _scaleAnimation = null;
            Transform.Scale = dstScale;
        }
    }

    public Vector3 Point(RenderContext ctx, NsCoordinate x, NsCoordinate y)
    {
        Vector3 pos = Transform.Position;
        DesignSizeU designResolution = ctx.DesignResolution;
        Vector2 size = GetSize(ctx).ToVector2();
        DesignSize parentBounds = Parent is RenderItem parentVisual and not SceneCamera
            ? parentVisual.GetSize(ctx)
            : designResolution.ToFloatSize();
        Vector3 parentPosition = Parent is RenderItem parent and not SceneCamera ? parent.Transform.Position : Vector3.Zero;
        Vector3 origin = Parent is ConstraintBox { IsContainer: false } ? Vector3.Zero : parentPosition;
        pos.X = x switch
        {
            { Kind: NsCoordinateKind.Value, Value: var val }
                => val.isRelative ? pos.X + val.pos : origin.X + val.pos,
            { Kind: NsCoordinateKind.Inherit } => InheritPosition(parentPosition.X, parentBounds.Width, size.X),
            { Kind: NsCoordinateKind.Alignment, Alignment: var align } => align switch
                {
                    NsAlignment.Left => origin.X,
                    NsAlignment.Center => designResolution.Width / 2.0f,
                    NsAlignment.Right => origin.X + parentBounds.Width,
                    _ => throw ThrowHelper.ArgumentInvalid(nameof(x))
                },
            _ => 0.0f
        };
        pos.Y = y switch
        {
            { Kind: NsCoordinateKind.Value, Value: var val }
                => val.isRelative ? pos.Y + val.pos : origin.Y + val.pos,
            { Kind: NsCoordinateKind.Inherit } => InheritPosition(parentPosition.Y, parentBounds.Height, size.Y),
            { Kind: NsCoordinateKind.Alignment, Alignment: var align } => align switch
                {
                    NsAlignment.Top => origin.Y,
                    NsAlignment.Center => designResolution.Height / 2.0f,
                    NsAlignment.Bottom => origin.Y + parentBounds.Height,
                    _ => throw ThrowHelper.ArgumentInvalid(nameof(y))
                },
            _ => 0.0f
        };
        var anchorPoint = new Vector2(x.AnchorPoint, y.AnchorPoint);
        // N2: actual size of a dialogue box is ignored when computing its final position.
        if (this is DialogueBox)
        {
            size = ctx.DesignResolution.ToVector2();
        }

        pos -= new Vector3(anchorPoint * size, 0);
        return pos;

        // N2 takes each integer half-extent before aligning the two centers.
        static float InheritPosition(float parentPosition, float parentSize, float childSize)
            => parentPosition + MathF.Floor(parentSize / 2) - MathF.Floor(childSize / 2);
    }

    public int CompareTo(RenderItem? other) => _key.CompareTo(other.NotNull()._key);
}

internal static class RenderItemExt
{
    public static T WithPosition<T>(
        this T renderItem,
        RenderContext ctx,
        NsCoordinate x,
        NsCoordinate y)
        where T : RenderItem
    {
        renderItem.Transform.Position = renderItem.Point(ctx, x, y);
        return renderItem;
    }
}
