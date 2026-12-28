using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using NitroSharp.Graphics;
using NitroSharp.Graphics.Core;
using NitroSharp.NsScript;
using NitroSharp.Text;

namespace NitroSharp;

internal sealed partial class Process : Entity
{
    public bool VideoLocked { get; set; }

    public FontSettings FontSettings { get; set; }
    private readonly List<Entity> _updateList = [];
    private readonly List<RenderItem> _renderList = [];

    public Process(EntityName name, Entity? parent, FontSettings fontSettings)
        : base(name, parent)
    {
        FontSettings = fontSettings;
        Aliases = new AliasMap(this);
    }

    public AliasMap Aliases { get; }

    public Thread MainThread
    {
        get
        {
            foreach (Thread thread in GetChildren<Thread>())
            {
                if (thread.IsMain)
                {
                    return thread;
                }
            }

            throw new InvalidOperationException("Main thread does not exist.");
        }
    }

    public Thread CurrentThread
    {
        get => field ?? MainThread;
        private set;
    }

    public void RenderAll(GameContext ctx)
    {
        CollectRenderItems(ctx, int.MaxValue);
        var items = CollectionsMarshal.AsSpan(_renderList);
        for (int i = 0; i < items.Length; i++)
        {
            if (items[i] is PlainEffect { Tone: not NsTone.None } effect)
                effect.PrepareColorFrame(ctx, items[..i]);
            else if (items[i] is LensEffect lens)
                lens.Capture(ctx, items[..i]);
            items[i].Render(ctx);
        }
    }

    internal SpriteTexture CaptureBelow(GameContext ctx, PlainEffect effect, Sprite surface, DesignRectU rectangle)
    {
        CollectRenderItems(ctx, effect.Priority);
        _renderList.Remove(surface);
        return ctx.RenderContext.CaptureScene(ctx, CollectionsMarshal.AsSpan(_renderList), rectangle, surface.TransparentSurface);
    }

    internal void CaptureWithoutText(GameContext ctx, RenderTarget target)
    {
        CollectRenderItems(ctx, int.MaxValue, hideText: true);
        ctx.RenderContext.CaptureScene(ctx, CollectionsMarshal.AsSpan(_renderList), target);
    }

    private void CollectRenderItems(GameContext ctx, int maximumPriority, bool hideText = false)
    {
        _renderList.Clear();

        bool eraseText = hideText || ctx.VM.SystemVariables.IsTextErased;
        foreach (RenderItem renderItem in GetDescendants<RenderItem>())
        {
            if (renderItem.Priority > maximumPriority || renderItem.IsHidden
                || (eraseText && (renderItem.HidesWithText || renderItem is DialoguePage))
                || !AreMouseStatesVisible(renderItem))
                continue;
            _renderList.Add(renderItem);
        }

        _renderList.Sort();
    }

    private static bool AreMouseStatesVisible(Entity entity)
    {
        for (Entity? parent = entity.Parent; parent is not null; parent = parent.Parent)
            if (parent is MouseStateEntity { IsVisible: false })
                return false;
        return true;
    }

    public override void Update(GameContext ctx)
    {
        _updateList.Clear();

        foreach (Entity node in GetDescendants())
        {
            _updateList.Add(node);
        }

        foreach (Entity node in _updateList)
        {
            if (node is Thread thread)
            {
                CurrentThread = thread;
            }

            node.Update(ctx);
            if (World.InFullscreenMovie) break;
        }
    }
}
