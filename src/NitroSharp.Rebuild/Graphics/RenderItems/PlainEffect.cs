using System;
using System.Numerics;
using NitroSharp.Graphics.Core;
using NitroSharp.NsScript;
using Veldrid;

namespace NitroSharp.Graphics;

// Plain reads the last completed frame. Passive retains that frame while the
// entity's move, opacity and other outer animations continue independently.
internal sealed partial class PlainEffect : RenderItem
{
    private readonly DesignSizeU _size;
    private readonly Func<DesignRectU, SpriteTexture> _capture;
    private readonly Action<SpriteTexture> _release;
    private SpriteTexture? _snapshot;
    private DesignRectU? _sourceRectangle;
    private bool _disposed;
    private uint _blurPasses;
    private bool _blurDirty;
    private SpriteTexture? _blurredSnapshot;
    private RenderTarget? _colorInput, _colorOutput;
    private GraphicsDevice? _colorDevice;

    public PlainEffect(EntityName name, Entity? parent, int priority, DesignSizeU size,
        Func<DesignRectU, SpriteTexture> capture, Action<SpriteTexture>? release = null, NsTone tone = NsTone.None)
        : base(name, parent, priority)
    {
        _size = size;
        _capture = capture;
        _release = release ?? (texture => texture.Dispose());
        Tone = tone;
    }

    internal NsTone Tone { get; }
    public bool IsPassive { get; private set; }
    internal Sprite? Surface { get; set; }
    internal SpriteTexture? Snapshot => _snapshot;

    public override DesignSize GetSize(RenderContext ctx) => _size.ToFloatSize();

    internal void RefreshSnapshot()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsPassive || Surface is not null) return;
        if (_sourceRectangle is null)
        {
            Vector3 position = Transform.Position;
            if (!float.IsFinite(position.X) || !float.IsFinite(position.Y)
                || position.X < 0 || position.Y < 0)
                throw new NotSupportedException("Plain effect capture requires a nonnegative finite source position.");
            _sourceRectangle = new DesignRectU((uint)position.X, (uint)position.Y, _size.Width, _size.Height);
        }
        if (Tone != NsTone.None) return;
        SpriteTexture next = _capture(_sourceRectangle.Value);
        if (_snapshot is { } previous) _release(previous);
        _snapshot = next;
        _blurDirty = true;
    }

    public override bool Request(NsEntityAction action)
    {
        if (action != NsEntityAction.Passive) return base.Request(action);
        if (!IsPassive)
        {
            RefreshSnapshot();
            IsPassive = true;
        }
        return true;
    }

    public override void Update(GameContext ctx)
    {
        base.Update(ctx);
        if (!IsPendingDestruction) RefreshSnapshot();
    }

    public void SetBlur(uint passes)
    {
        _blurPasses = passes;
        _blurDirty = true;
    }

    internal void PrepareColorFrame(GameContext ctx, ReadOnlySpan<RenderItem> below)
    {
        if (Surface is not null || (IsPassive && _snapshot.HasValue)) return;
        RenderContext render = ctx.RenderContext;
        if (_colorInput?.Size != render.RenderResolution)
        {
            ReleaseColorTargets();
            _colorDevice = render.GraphicsDevice;
            _colorInput = render.CreateSceneTarget();
        }
        _colorOutput ??= render.CreateSceneTarget();
        RenderTarget source = _colorInput!, target = _colorOutput;
        render.CaptureScene(ctx, below, source);
        for (uint pass = 0; pass < _blurPasses; pass++)
        {
            render.FilterScene(source, target, EffectKind.BoxBlur);
            (source, target) = (target, source);
        }
        render.FilterScene(source, target, Tone == NsTone.Sepia ? EffectKind.Sepia : EffectKind.Grayscale);
        if (_snapshot is { Kind: not SpriteTextureKind.Borrowed } previous) _release(previous);
        _snapshot = render.SceneTexture(target, _sourceRectangle, borrowed: true);
    }

    private void ReleaseColorTargets()
    {
        if (_colorInput is not null) GraphicsUtils.DisposeAfterIdle(_colorDevice!, _colorInput);
        if (_colorOutput is not null) GraphicsUtils.DisposeAfterIdle(_colorDevice!, _colorOutput);
        _colorInput = _colorOutput = null;
    }

    public override void Render(GameContext ctx)
    {
        if (Surface is not null || _snapshot is not { } texture) return;
        if (_blurDirty && Tone == NsTone.None)
        {
            _blurredSnapshot?.Dispose();
            _blurredSnapshot = _blurPasses > 0 ? SnapshotEffects.Apply(ctx.RenderContext, texture, _blurPasses) : null;
            _blurDirty = false;
        }
        texture = _blurredSnapshot ?? texture;
        RenderContext render = ctx.RenderContext;
        (Vector2 topLeft, Vector2 bottomRight) = texture.GetTexCoords(render);
        var quad = QuadPrimitive.Create(GetSize(render),
            GetVisualMatrix(render, GetSize(render), useScaling: true, aligned: false),
            topLeft, bottomRight, Color.ToVector4());
        PushQuad(render, render.MainBatch, quad, texture.Resolve(render), null);
    }

    public override void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_snapshot is { } texture) _release(texture);
        _snapshot = null;
        ReleaseColorTargets();
        _blurredSnapshot?.Dispose();
        _blurredSnapshot = null;
        base.Dispose();
    }
}
