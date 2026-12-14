using System;
using System.Collections.Generic;
using System.Numerics;
using NitroSharp.Content;
using NitroSharp.Graphics.Core;
using Veldrid;

namespace NitroSharp.Graphics;

// Only replace the presented picture. The script, input and save thumbnails still
// use the live story, including the frame on which skip is interrupted.
internal sealed class ExpressSkipDisplay : IDisposable
{
    private readonly List<AssetRef<Texture>> _frames = [];
    private string? _source;
    private double _frame;

    public void Update(GameContext ctx)
    {
        string? source = ctx.VM.SystemVariables.IsExpressSkipping && ctx.StorySkipping && !ctx.World.InFullscreenMovie
            ? ctx.VM.GetHostFlag("SYSTEM_skip_express_image").AsString() : null;
        if (_source != source)
        {
            ReleaseFrames();
            _source = source;
            _frame = 0;
            if (!string.IsNullOrEmpty(source)) LoadFrames(ctx.Content, source);
        }
        else if (_frames.Count > 1)
        {
            float fps = ctx.VM.GetHostFlag("SYSTEM_express_skip_animation_fps").AsNumber() ?? 0;
            if (!float.IsFinite(fps) || fps <= 0) fps = 10;
            _frame = (_frame + ctx.DeltaTime * (double)fps / 1000) % _frames.Count;
        }
    }

    private void LoadFrames(ContentManager content, string source)
    {
        int separator = source.IndexOf('#');
        if (separator < 0)
        {
            if (content.RequestTexture(source) is { } image) _frames.Add(image);
            return;
        }

        if (!uint.TryParse(source.AsSpan(separator + 1), out uint count) || count is 0 or > 256) return;
        foreach (string path in new IconPathPattern(source).EnumeratePaths())
        {
            if (content.RequestTexture(path) is not { } frame)
            {
                ReleaseFrames();
                return;
            }
            _frames.Add(frame);
        }
    }

    public bool TryRender(RenderContext render)
    {
        if (_frames.Count == 0) return false;
        if (render.Content.TryGet(_frames[(int)_frame]) is not { } texture)
        {
            // A failed decode must not alternate the skip image with the story.
            ReleaseFrames();
            return false;
        }
        var size = render.DesignResolution.ToFloatSize();
        var viewport = render.GetTransformMatrix(Transform.Default, size, true, false);
        var quad = QuadPrimitive.Create(size, viewport, Vector2.Zero, Vector2.One, Vector4.One);
        render.MainBatch.PushQuad(quad, texture, render.WhiteTexture, BlendMode.Alpha, FilterMode.Linear, null);
        return true;
    }

    private void ReleaseFrames()
    {
        foreach (var frame in _frames) frame.Dispose();
        _frames.Clear();
    }

    public void Dispose() => ReleaseFrames();
}
