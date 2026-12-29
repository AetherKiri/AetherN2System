using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using NitroSharp.Common;
using NitroSharp.Content;
using NitroSharp.Graphics;
using NitroSharp.Input;
using NitroSharp.Media;
using NitroSharp.NsScript;
using NitroSharp.NsScript.Primitives;
using NitroSharp.NsScript.VM;
using NitroSharp.Text;
using Veldrid;
using ZeroLog;

namespace NitroSharp;

internal sealed partial class Builtins : BuiltInFunctions
{
    private static readonly string[] s_mouseStates = ["MouseUsual", "MouseClick", "MouseOver", "MouseLeave"];

    private readonly GameContext _ctx;
    private readonly World _world;
    private readonly Log _log;
    private readonly Dictionary<Thread, ChoiceInputState> _choiceInputs = [];
    private Scrollbar? _focusedScrollbar;
    private Scrollbar? _draggedScrollbar;
    private bool _twitterUnavailableReported;

    private sealed class ChoiceInputState
    {
        public ChoiceEntity? Focused;
        public readonly Dictionary<ChoiceEntity, long> LastSeen = [];
    }

    public Builtins(GameContext gameContext)
    {
        _ctx = gameContext;
        _world = gameContext.World;
        _log = gameContext.RootLog;
    }

    public override void LockVideo(bool locked) => _world.CurrentProcess.VideoLocked = locked;

    public override bool Conquest(string file, string? scene, bool? value)
    {
        var routines = VM.GetReadRoutines(file, out string module);
        return _ctx.Saves.History.Conquest(module, routines, scene, value);
    }

    public override void CompleteTextlessRoutine(string module, string routine)
    {
        if (!_world.IsSystemMenu) _ctx.ReadHistory?.CompleteTextlessRoutine(module, routine);
    }

    private Thread CurrentThread => _world.CurrentProcess.CurrentThread;
    private Stopwatch Clock => _ctx.Clock;

    private SmallList<Entity> Query(in EntityQuery query) => _world.Query(query);

    private bool ResolveEntityPath(in EntityPath path, out EntityName name, out Entity? parent)
    {
        if (_world.TryResolvePath(path, out name, out parent)) { return true; }

        _log.Warn($"Failed to resolve entity path: \"{path.ToString()}\"");
        return false;
    }

    protected override void NotImplemented(string functionName = "")
    {
        _log.Warn($"Thread '{CurrentThread.Name.ToString()}' | {functionName} is not implemented");
    }

    protected override T NotImplemented<T>(string functionName = "")
    {
        NotImplemented(functionName);
        return default!;
    }

    public override void ReportInvalidArgument(string functionName, string argumentName, in ConstantValue value)
        => _log.Warn($"Thread '{CurrentThread.Name.ToString()}' | {functionName}: invalid {argumentName} argument {value.ToString()}; retaining the current value");

    public override void EnterCallScope() => CurrentThread.EnterCallScope();
    public override void LeaveCallScope() => CurrentThread.LeaveCallScope();

    public override void Exit() => _ctx.ShutdownSignal.Cancel();

    public override void Reset()
    {
        NsScriptThreadState startup = VM.CreateThread(_ctx.Profile.SysScripts.Startup, "main")
            ?? throw new InvalidOperationException("The startup script has no main entry point.");
        _choiceInputs.Clear();
        _focusedScrollbar = null;
        _draggedScrollbar = null;
        _world.RequestReset(startup);
    }

    public override int GetPlatformId() => 100;

    public override string GetCurrentModuleName()
        => CurrentModule.Name.EndsWith(".nss", StringComparison.OrdinalIgnoreCase)
            ? CurrentModule.Name : CurrentModule.Name + ".nss";

    public override int GetSecondsElapsed() => (int)Clock.Elapsed.TotalSeconds;

    public override void InitializeTwitter(string writablePath)
    {
        if (_twitterUnavailableReported) return;
        _twitterUnavailableReported = true;
        _log.Info("Twitter integration is unavailable; account and tweet operations stay offline.");
    }

    public override void CreateEntity(in EntityPath entityPath)
    {
        if (ResolveEntityPath(entityPath, out EntityName name, out Entity? parent))
        {
            _world.AddEntity(new BlankEntity(name, parent));
        }
    }

    public override void LoadColor(in EntityPath entityPath, uint width, uint height, NsColor color)
    {
        if (ResolveEntityPath(entityPath, out EntityName name, out Entity? parent))
            _world.AddEntity(new Image(name, parent, SpriteTexture.SolidColor(color.ToRgbaFloat(), new DesignSizeU(width, height))));
    }

    public override void LoadImage(in EntityPath entityPath, string source)
    {
        if (ResolveEntityPath(entityPath, out EntityName name, out Entity? parent))
        {
            _world.AddEntity(new Image(name, parent, GetSpriteTexture(source)));
        }
    }

    public override void CreateSprite(in EntityPath entityPath, int priority, NsCoordinate x, NsCoordinate y, string source)
    {
        if (ResolveEntityPath(entityPath, out EntityName name, out Entity? parent))
        {
            _world.AddEntity(new Sprite(name, parent, priority, GetSpriteTexture(source)))
                .WithPosition(_ctx.RenderContext, x, y);
        }
    }

    public override void CreateAlphaMask(in EntityPath entityPath, int priority, NsCoordinate x, NsCoordinate y,
        string imagePath, bool inheritTransform)
    {
        if (!ResolveEntityPath(entityPath, out EntityName name, out Entity? parent)) return;
        var texture = _ctx.Content.RequestTexture(imagePath) ?? throw new FileNotFoundException("Alpha mask was not found.", imagePath);
        _world.AddEntity(new AlphaMask(name, parent, priority, texture, inheritTransform)).WithPosition(_ctx.RenderContext, x, y);
    }

    public override void CreateStencil(in EntityPath path, int priority, NsCoordinate x, NsCoordinate y,
        int level, string image, bool inheritTransform)
    {
        if (!ResolveEntityPath(path, out EntityName name, out Entity? parent)) return;
        // The PC handler returns without creating a mask if its source cannot be opened.
        if (_ctx.Content.RequestTexture(image, stencil: level) is not { } texture) return;
        _world.AddEntity(new AlphaMask(name, parent, priority, texture, inheritTransform, level))
            .WithPosition(_ctx.RenderContext, x, y);
    }

    public override void CreateCamera(in EntityPath path, NsCoordinate x, NsCoordinate y, int depth)
    {
        if (ResolveEntityPath(path, out EntityName name, out Entity? parent))
            _world.AddEntity(new SceneCamera(name, parent, depth)).WithPosition(_ctx.RenderContext, x, y);
    }

    public override void MoveCamera(in EntityQuery query, TimeSpan duration, NsNumeric x, NsNumeric y,
        NsNumeric depth, NsEaseFunction ease, TimeSpan wait)
    {
        foreach (Entity entity in Query(query))
        {
            if (entity is not SceneCamera camera) continue;
            Vector3 position = camera.Transform.Position;
            x.AssignTo(ref position.X);
            y.AssignTo(ref position.Y);
            depth.AssignTo(ref position.Z);
            camera.MoveTo(position, AdjustDuration(duration), ease);
        }
        WaitOpt(Thread.WaitCondition.MoveCompleted, query, AdjustDuration(wait));
    }

    public override void CreateEffect(in EntityPath entityPath, int priority, NsCoordinate x, NsCoordinate y,
        uint width, uint height, string effectName)
    {
        if (!ResolveEntityPath(entityPath, out EntityName name, out Entity? parent)) return;
        RenderContext render = _ctx.RenderContext;
        var size = new DesignSizeU(width, height);
        string kind = effectName.Trim().ToLowerInvariant();
        float Parameter(string key, float fallback) => _ctx.VM.GetHostVariable(key).AsNumber() ?? fallback;
        if (kind == "lens")
        {
            var lens = new LensEffect(name, parent, priority, size,
                Parameter("SYSTEM_effect_lens_curvature", 1000), Parameter("SYSTEM_effect_lens_distance", 1));
            _world.AddEntity(lens.WithPosition(render, x, y));
            return;
        }
        if (kind is "rain" or "drop")
        {
            AssetRef<Texture>? image = null;
            if (kind == "drop")
            {
                string? path = _ctx.VM.GetHostVariable("SYSTEM_effect_drop_image").AsString();
                if (string.IsNullOrEmpty(path) || (image = _ctx.Content.RequestTexture(path)) is null)
                {
                    _log.Warn($"Drop effect image '{path}' was not found.");
                    return;
                }
            }
            // The script interface uses the spelling "dencity".
            var weather = new WeatherEffect(name, parent, priority, size, image,
                (int)Parameter($"SYSTEM_effect_{kind}_dencity", kind == "rain" ? 128 : 256),
                Parameter($"SYSTEM_effect_{kind}_speed", kind == "rain" ? 152 : 1),
                Parameter("SYSTEM_effect_drop_swing", 0));
            _world.AddEntity(weather.WithPosition(render, x, y));
            return;
        }
        NsTone tone = kind switch
        {
            "monochrome" => NsTone.Monochrome,
            "sepia" => NsTone.Sepia,
            "negaposi" => NsTone.NegaPosi,
            "kitanoblue" => NsTone.KitanoBlue,
            _ => NsTone.None
        };
        if (tone == NsTone.None && kind != "plain")
        {
            _log.Warn($"Thread '{CurrentThread.Name.Value}' | CreateEffect '{effectName}' is not implemented");
            return;
        }
        var effect = new PlainEffect(name, parent, priority, size,
            rectangle => render.CapturePresentedFrame(rectangle),
            texture => GraphicsUtils.DisposeAfterIdle(render.GraphicsDevice, texture), tone)
            .WithPosition(render, x, y);
        effect.RefreshSnapshot();
        _world.AddEntity(effect);
    }

    public override void DrawEffect(in EntityQuery query, TimeSpan duration, string effect, int start, int end, NsEaseFunction ease)
    {
        if (!Enum.TryParse(effect.Trim(), true, out DistortionKind kind) || !Enum.IsDefined(kind))
        {
            _log.Warn($"Unknown DrawEffect '{effect}'.");
            return;
        }
        foreach (Entity entity in Query(query))
            if (entity is RenderItem item)
                item.Distortion = new SpriteDistortion(kind, start, end, AdjustDuration(duration), ease);
    }

    public override void CreateSurface(in EntityPath path, int priority, uint width, uint height, bool transparent)
    {
        RenderContext render = _ctx.RenderContext;
        if (width == 0) width = render.DesignResolution.Width;
        if (height == 0) height = render.DesignResolution.Height;
        if (width > render.DesignResolution.Width || height > render.DesignResolution.Height)
            throw new ArgumentOutOfRangeException(nameof(width), "The drawing surface exceeds the design resolution.");
        if (ResolveEntityPath(path, out EntityName name, out Entity? parent))
        {
            var texture = SpriteTexture.SolidColor(RgbaFloat.Clear, new DesignSizeU(width, height));
            _world.AddEntity(new Sprite(name, parent, priority, texture) { TransparentSurface = transparent });
        }
    }

    public override void SetSurface(in EntityQuery effect, string target)
    {
        Sprite? surface = null;
        if (target.Length != 0 && !target.Equals("null", StringComparison.OrdinalIgnoreCase))
        {
            var targets = Query(EntityQuery.Parse(target));
            if (targets.AsSpan() is not [Sprite sprite])
                throw new InvalidOperationException($"Drawing surface '{target}' was not found or is ambiguous.");
            surface = sprite;
        }
        foreach (Entity entity in Query(effect))
        {
            if (entity is PlainEffect plain) plain.Surface = surface;
        }
    }

    public override void Draw()
    {
        Process process = _world.CurrentProcess;
        RenderContext render = _ctx.RenderContext;
        foreach (Entity entity in process.DescendantsAndSelf())
        {
            if (entity is not PlainEffect { Surface: { IsPendingDestruction: false } surface } effect) continue;
            // Draw records the current composition before the script changes its layers.
            long started = Stopwatch.GetTimestamp();
            var wait = new System.Threading.SpinWait();
            while (!_ctx.Content.ResolveAssets())
            {
                if (Stopwatch.GetElapsedTime(started) >= TimeSpan.FromSeconds(5))
                    throw new TimeoutException("Textures for the drawing surface did not finish loading.");
                wait.SpinOnce();
            }
            Vector3 origin = effect.Transform.Position;
            DesignSize size = surface.GetSize(render);
            if (!float.IsFinite(origin.X) || !float.IsFinite(origin.Y)
                || origin.X < 0 || origin.Y < 0 || origin.X + size.Width > render.DesignResolution.Width
                || origin.Y + size.Height > render.DesignResolution.Height)
                throw new ArgumentOutOfRangeException(nameof(origin), "The effect capture is outside the design resolution.");
            var rectangle = new DesignRectU((uint)origin.X, (uint)origin.Y, (uint)size.Width, (uint)size.Height);
            surface.ReplaceTexture(render.GraphicsDevice, process.CaptureBelow(_ctx, effect, surface, rectangle));
        }
    }

    public override void CreateFrameAnimation(in EntityPath path, int priority, NsCoordinate x, NsCoordinate y,
        ReadOnlySpan<string> frames, int ticksPerFrame, string finalFrame, bool removeOnCompletion, bool loop, bool wait)
    {
        if (!ResolveEntityPath(path, out EntityName name, out Entity? parent)) return;
        var assets = new List<AssetRef<Texture>>();
        var sequence = new FrameSequence(name, parent, priority, frames, ticksPerFrame, finalFrame,
            removeOnCompletion, loop,
            source =>
            {
                if (_ctx.Content.RequestTexture(source) is not { } asset) return null;
                assets.Add(asset);
                return SpriteTexture.FromAsset(asset);
            },
            completed => { if (completed.RemoveOnCompletion) _world.DestroyEntity(completed); },
            ready: () =>
            {
                foreach (AssetRef<Texture> asset in assets)
                    if (_ctx.Content.TryGet(asset) is null) return false;
                return true;
            });
        try { sequence.WithPosition(_ctx.RenderContext, x, y); }
        catch { sequence.Dispose(); throw; }
        _world.AddEntity(sequence);
        if (wait) WaitFrameAnimation(EntityQuery.Parse(path.ToString()));
    }

    public override void WaitFrameAnimation(in EntityQuery query)
        => CurrentThread.WaitForFrameSequence(query);

    public override string? FinishFrameAnimation(in EntityQuery query)
    {
        foreach (Entity entity in Query(query))
            if (entity is FrameSequence sequence)
            {
                sequence.Request(NsEntityAction.Stop);
                return sequence.CurrentSource;
            }
        return null;
    }

    public override void PlayVideo(in EntityPath path, int priority, NsCoordinate x, NsCoordinate y,
        bool loop, bool alpha, string source)
    {
        if (!ResolveEntityPath(path, out EntityName name, out Entity? parent)) return;
        Video? video = OpenMovie(source, name, parent, priority, loop, alpha);
        if (video is null) return;
        try { video.WithPosition(_ctx.RenderContext, x, y); video.Start(); }
        catch { video.Dispose(); throw; }
        _world.AddEntity(video);
    }

    public override void MoviePlay(string source, bool allowSkip)
    {
        Video? video = OpenMovie(source, EntityName.Parse("fullscreen-movie"), CurrentThread.EntityContext,
            int.MaxValue, false, false, fullscreen: true, allowSkip: allowSkip);
        if (video is null) return;
        try { video.Start(); }
        catch { video.Dispose(); throw; }
        _world.AddEntity(video);
        CurrentThread.WaitForFullscreenMovie(video, allowSkip);
    }

    private Video? OpenMovie(string source, EntityName name, Entity? parent, int priority,
        bool loop, bool alpha, bool fullscreen = false, bool allowSkip = false)
    {
        try
        {
            Stream? input = _ctx.Content.TryOpenStream(source);
            // Retail scripts also reference optional promotional movies from other editions.
            if (input is null && fullscreen && _ctx.Profile.NpaScheme == "muramasa"
                && source.Equals("dx/mv_smg_PV.ngs", StringComparison.OrdinalIgnoreCase))
            {
                source = "dx/mvPV.ngs";
                input = _ctx.Content.TryOpenStream(source);
            }
            if (input is null)
            {
                _log.Warn($"Movie file '{source}' is missing.");
                return null;
            }
            return new Video(name, parent, priority, input, _ctx.RenderContext.GraphicsDevice,
                _ctx.AudioContext, loop, alpha)
                { SourcePath = source, Fullscreen = fullscreen, AllowFullscreenSkip = allowSkip };
        }
        catch (Exception error) when (error is IOException or InvalidDataException or FFmpegException)
        {
            _log.Warn($"Could not open movie '{source}': {error.Message}");
            return null;
        }
    }

    public override void WaitPlay(in EntityQuery query, bool allowSkip = false) => CurrentThread.WaitForMedia(query, allowSkip);
    public override void WaitPlay(in EntityQuery query, TimeSpan timeout)
        => CurrentThread.WaitForMedia(query, deadline: Clock.Elapsed + AdjustDuration(timeout));

    public override void WaitMove(in EntityQuery query)
        => WaitForAnimation(query, Thread.WaitCondition.MoveCompleted, null);
    public override void WaitFade(in EntityQuery query, TimeSpan? timeout)
        => WaitForAnimation(query, Thread.WaitCondition.FadeCompleted, timeout);
    public override void WaitZoom(in EntityQuery query, TimeSpan? timeout)
        => WaitForAnimation(query, Thread.WaitCondition.ZoomCompleted, timeout);

    private void WaitForAnimation(in EntityQuery query, Thread.WaitCondition condition, TimeSpan? timeout)
    {
        if (timeout != TimeSpan.Zero && !CurrentThread.HasAnimationCompleted(query, condition))
            CurrentThread.Wait(new Thread.WaitOperation(condition, query, Clock.Elapsed + timeout));
    }

    public override void Shake(in EntityQuery query, TimeSpan duration, NsCoordinate startX, NsCoordinate startY,
        NsCoordinate endX, NsCoordinate endY, uint freq, NsEaseFunction easeFunction, TimeSpan waitTimeout)
    {
        duration = AdjustDuration(duration);
        foreach (Entity entity in Query(query))
            foreach (Entity node in entity.DescendantsAndSelf())
                if (node is RenderItem visual)
                    visual.Shake(new Vector2(startX.Value.pos, startY.Value.pos), new Vector2(endX.Value.pos, endY.Value.pos),
                        freq, duration, easeFunction);
        WaitOpt(Thread.WaitCondition.ShakeCompleted, query, AdjustDuration(waitTimeout));
    }

    public override void WaitAction(in EntityQuery query, TimeSpan? timeout)
        => CurrentThread.WaitForEntityActions(query,
            timeout is { } duration ? Clock.Elapsed + AdjustDuration(duration) : null);

    public override void CreateSpriteEx(in EntityPath entityPath, int priority, NsCoordinate x, NsCoordinate y, uint srcX, uint srcY, uint width, uint height, string source)
    {
        if (ResolveEntityPath(entityPath, out EntityName name, out Entity? parent))
        {
            SpriteTexture texture = GetSpriteTexture(source, new DesignRectU(srcX, srcY, width, height));
            _world.AddEntity(new Sprite(name, parent, priority, texture))
                .WithPosition(_ctx.RenderContext, x, y);
        }
    }

    private SpriteTexture GetSpriteTexture(string source, DesignRectU? sourceRect = null)
    {
        if (source.Equals("SCREEN", StringComparison.OrdinalIgnoreCase)
            || source.Equals("VIDEO", StringComparison.OrdinalIgnoreCase))
        {
            return _ctx.RenderContext.CapturePresentedFrame(sourceRect);
        }
        if (Path.GetFileName(source).Equals("thum.npf", StringComparison.OrdinalIgnoreCase)
            && _ctx.Saves.OpenThumbnail(source) is { } thumbnail)
            return SpriteTexture.FromOwnedTexture(_ctx.Content.LoadTexture(thumbnail), sourceRectangle: sourceRect);
        if (_ctx.Content.RequestTexture(source) is { } assetRef)
        {
            return SpriteTexture.FromAsset(assetRef, sourceRect);
        }
        if (EntityPath.TryParse(source) is { } sourcePath && _world.Get(sourcePath) is Image sourceImage)
        {
            return sourceImage.Texture.WithSourceRectangle(sourceRect);
        }

        return SpriteTexture.SolidColor(RgbaFloat.CornflowerBlue, new DesignSizeU(50, 50));
    }

    public override void CreateTextBlock(
        in EntityPath entityPath,
        int priority,
        NsCoordinate x,
        NsCoordinate y,
        NsTextDimension width,
        NsTextDimension height,
        string markup)
    {
        if (ResolveEntityPath(entityPath, out EntityName name, out Entity? parent))
        {
            uint maxWidth = width.Value is { } w ? (uint)Math.Max(0, w) : uint.MaxValue;
            uint maxHeight = height.Value is { } h ? (uint)Math.Max(0, h) : uint.MaxValue;
            FontSettings font = _world.CurrentProcess.FontSettings;
            var margin = new Vector4(0, 15, 34, 28);
            if (_ctx.Profile.NpaScheme == "muramasa" && CurrentModule.Name is "sys_save" or "sys_load"
                && parent?.Name.Value is "MouseOver" or "MouseClick"
                && name.Value is "date" or "tm" or "cmt" or "cpt")
            {
                // The save panels already place their text next to the frame edges.
                margin.Y = 3;
                if (name.Value is "cmt" or "cpt")
                {
                    // The light panel provides contrast for solid dark glyphs.
                    font = font with { DefaultOutlineColor = null };
                }
            }
            _world.AddEntity(new TextBlock(name, parent, priority, markup, _ctx,
                new DesignSizeU(maxWidth, maxHeight), font, margin))
                .WithPosition(_ctx.RenderContext, x, y);
        }
    }

    public override void SetFont(string family, uint size, NsColor color, NsColor outlineColor,
        NsFontWeight weight, NsOutlineOffset outlineOffset)
    {
        // Keep the loaded profile font when the script names a platform-specific font.
        _world.CurrentProcess.FontSettings = _world.CurrentProcess.FontSettings with
        {
            DefaultFontSize = new PtFontSize(size),
            VerticalGlyphs = family.StartsWith('@'),
            DefaultTextColor = color.ToRgbaFloat().ToVector4(),
            DefaultOutlineColor = outlineOffset != NsOutlineOffset.Unspecified
                ? outlineColor.ToRgbaFloat().ToVector4() : null
        };
    }

    public override void SetTextOrientation(bool vertical)
        => _world.CurrentProcess.FontSettings = _world.CurrentProcess.FontSettings with { VerticalGlyphs = vertical };

    public override int GetMediaDuration(in EntityQuery query)
        => ToMediaMilliseconds(GetMediaTimes(query).Duration);

    public override int GetTimeElapsed(in EntityQuery query)
        => ToMediaMilliseconds(GetMediaTimes(query).Elapsed);

    public override int GetTimeRemaining(in EntityQuery query)
    {
        var (duration, elapsed) = GetMediaTimes(query);
        return ToMediaMilliseconds(duration - elapsed);
    }

    private (TimeSpan Duration, TimeSpan Elapsed) GetMediaTimes(in EntityQuery query)
    {
        foreach (Entity entity in Query(query))
        {
            if (entity is AudioEntity audio) return (audio.Duration, audio.Elapsed);
            if (entity is Video video) return (video.Duration, video.Elapsed);
        }
        return default;
    }

    private static int ToMediaMilliseconds(TimeSpan value)
        => (int)Math.Clamp(value.TotalMilliseconds, 0, int.MaxValue);

    public override void CreateDialogueBox(in EntityPath entityPath, int priority,
        NsCoordinate x, NsCoordinate y, uint width, uint height, bool inheritTransform)
    {
        if (ResolveEntityPath(entityPath, out EntityName name, out Entity? parent))
        {
            _world.AddEntity(new DialogueBox(name, parent, priority,
                new DesignSize(width, height), inheritTransform))
                .WithPosition(_ctx.RenderContext, x, y);
        }
    }

    public override void LoadDialogueBlock(in DialogueBlockToken blockToken,
        uint maxWidth, uint maxHeight, int letterSpacing, int lineSpacing)
    {
        EntityPath path = EntityPath.Parse($"{blockToken.BoxName}/{blockToken.BlockName}");
        if (ResolveEntityPath(path, out EntityName name, out Entity? parent) && parent is RenderItem box)
        {
            var page = _world.AddEntity(new DialoguePage(name, parent, box.Priority,
                blockToken.WithCallerArguments(CurrentThread.State), maxWidth, maxHeight, lineSpacing, _ctx.Profile.DialogueFontScale));
            page.ScriptScope = CurrentThread.EntityContext;
            page.Transform.Position = box.Transform.Position;
            page.SetAlias(EntityAlias.Parse(blockToken.BlockName));
        }
    }

    public override void WaitText(in EntityQuery query, TimeSpan timeout)
    {
        CurrentThread.Wait(new Thread.WaitOperation(Thread.WaitCondition.EntityIdle, query,
            timeout > TimeSpan.Zero ? Clock.Elapsed + timeout : null));
    }

    public override int GetWidth(in EntityQuery query)
    {
        return _world.Query(query) is [RenderItem renderItem, ..]
            ? (int)renderItem.GetSize(_ctx.RenderContext).Width
            : 0;
    }

    public override int GetHeight(in EntityQuery query)
    {
        return _world.Query(query) is [RenderItem renderItem, ..]
            ? (int)renderItem.GetSize(_ctx.RenderContext).Height
            : 0;
    }

    public override Vector2 GetPosition(in EntityQuery query)
    {
        foreach (Entity entity in Query(query))
            if (entity is RenderItem visual)
                return new Vector2(visual.Transform.Position.X, visual.Transform.Position.Y);
        return Vector2.Zero;
    }

    public override Vector2 GetCursorPosition()
        => Scrollbar.ToDesignPosition(_ctx.RenderContext, _ctx.InputContext.MousePosition);

    public override void MoveCursor(int x, int y)
    {
        var matrix = _ctx.RenderContext.GetTransformMatrix(NitroSharp.Graphics.Transform.Default, default, true, false);
        _ctx.Window.SetMousePosition(Vector2.Transform(new Vector2(x, y), matrix));
    }

    public override void CreateScrollbar(in EntityPath path, int priority, int x1, int y1,
        int x2, int y2, NsRational initialValue, NsScrollDirection scrollDirection, string knobImage)
    {
        if (ResolveEntityPath(path, out EntityName name, out Entity? parent))
            _world.AddEntity(new Scrollbar(name, parent, priority, GetSpriteTexture(knobImage),
                new Vector2(x1, y1), new Vector2(x2, y2), scrollDirection, initialValue.Rebase(1)));
    }

    public override float GetScrollbarValue(in EntityQuery scrollbarEntity)
    {
        foreach (Entity entity in Query(scrollbarEntity))
            if (entity is Scrollbar scrollbar) return scrollbar.Value;
        return 0;
    }

    public override void SetScrollbar(in EntityQuery scrollbar, in EntityQuery parent)
    {
        Entity? target = null;
        foreach (Entity entity in Query(parent)) { target = entity; break; }
        foreach (Entity entity in Query(scrollbar))
            if (entity is Scrollbar bar) bar.ScrollTarget = target;
    }

    public override void SetScrollSpeed(in EntityQuery query, float speed)
    {
        foreach (Entity entity in Query(query))
            if (entity is Scrollbar scrollbar)
                scrollbar.ScrollSpeed = float.IsFinite(speed) ? Math.Max(0, speed) : 0;
    }

    public override int GetSoundAmplitude(string characterName)
    {
        return 0;
    }

    public override void CreateChoice(in EntityPath entityPath)
        => CreateChoice(entityPath, preserveOpacity: false);

    public override void CreateChoice(in EntityPath entityPath, bool preserveOpacity = false)
    {
        if (!ResolveEntityPath(entityPath, out EntityName name, out Entity? parent))
            return;

        var choice = _world.AddEntity(new ChoiceEntity(name, parent, preserveOpacity));
        foreach (string mouseState in s_mouseStates)
            _world.AddEntity(new MouseStateEntity(EntityName.Parse(mouseState), choice));
    }

    public override void SetShortcut(string key, string? module) => _world.SetShortcut(key, module);

    public override void SetNextFocus(in EntityQuery first, in EntityQuery second, NsFocusDirection focusDirection)
    {
        ChoiceEntity? destination = ResolveChoice(second);
        if (destination is null) return;
        foreach (Entity entity in Query(first))
        {
            ChoiceEntity? source = ChoiceEntity.FindOwner(entity);
            if (source is null) continue;
            source.SetNextFocus(focusDirection, destination);
            if (source.IsClickable && (!_choiceInputs.TryGetValue(CurrentThread, out ChoiceInputState? input)
                || input.Focused is null))
            {
                _choiceInputs.TryAdd(CurrentThread, input = new ChoiceInputState());
                FocusChoice(input!, source);
            }
        }
    }

    public override void SelectEnd()
    {
        if (!_choiceInputs.TryGetValue(CurrentThread, out ChoiceInputState? input)) return;
        input.Focused?.ShowState(MouseState.Normal);
        input.Focused = null;
    }

    public override bool HandleInputEvents(in EntityQuery uiElementPath)
    {
        if (!_choiceInputs.TryGetValue(CurrentThread, out ChoiceInputState? input))
            _choiceInputs.Add(CurrentThread, input = new ChoiceInputState());

        long frame = _ctx.FrameStamp.FrameId;
        foreach (Entity entity in Query(uiElementPath))
        {
            if (entity is Scrollbar scrollbar)
            {
                if (scrollbar.ScrollTarget is not BacklogView && HandleScrollbar(scrollbar)) return true;
                continue;
            }
            ChoiceEntity? choice = ChoiceEntity.FindOwner(entity);
            if (choice is null || !choice.IsAttached || !choice.IsClickable
                || choice.GetHitTarget() is not { } hitTarget) continue;

            input.LastSeen[choice] = frame;
            // Nested menus share a script thread. Reconcile focus with the choices
            // being polled, instead of retaining a disabled or outer menu choice.
            if (input.Focused is not { IsAttached: true, IsClickable: true } focused
                || input.LastSeen.TryGetValue(focused, out long seen) && seen < frame - 1)
                FocusChoice(input, choice);

            bool hovered = HitTest(hitTarget, _ctx.InputContext.MousePosition);
            bool pointerEntered = hovered && !choice.PointerInside;
            choice.PointerInside = hovered;
            if (hovered && (pointerEntered || _ctx.InputContext.PointerMoved))
                FocusChoice(input, choice);

            bool pointerPress = hovered && _ctx.InputContext.ChoicePointerPressed;
            bool confirmPress = !_ctx.InputContext.ChoicePointerPressed
                && ReferenceEquals(input.Focused, choice)
                && _ctx.InputContext.WasActionTriggered(InputAction.Enter);
            if ((pointerPress || confirmPress)
                && _ctx.InputContext.ConsumeChoicePress(pointerPress))
            {
                _focusedScrollbar = null;
                FocusChoice(input, choice);
                choice.ShowState(MouseState.Down);
                return true;
            }

            if (ReferenceEquals(input.Focused, choice))
            {
                foreach ((InputAction action, NsFocusDirection direction) in s_focusDirections)
                {
                    if (_ctx.InputContext.WasActionTriggered(action)
                        && choice.GetNextFocus(direction) is { } next)
                    {
                        _ctx.InputContext.Consume(action);
                        FocusChoice(input, next);
                        break;
                    }
                }
            }
            choice.ShowState(ReferenceEquals(input.Focused, choice) ? MouseState.Over : MouseState.Normal);
        }
        return false;
    }

    private bool HandleScrollbar(Scrollbar scrollbar)
    {
        if (!scrollbar.IsAttached) return false;
        if (_draggedScrollbar is not { IsAttached: true, IsDragging: true })
            _draggedScrollbar = null;
        Vector2 pointer = Scrollbar.ToDesignPosition(_ctx.RenderContext, _ctx.InputContext.MousePosition);
        DesignSize size = scrollbar.GetSize(_ctx.RenderContext);
        bool hovered = scrollbar.ContainsTrack(pointer, size.ToVector2());
        for (Entity? parent = scrollbar.Parent; hovered && parent is not null; parent = parent.Parent)
            if (parent is ConstraintBox constraint && !ContainsPoint(constraint, _ctx.InputContext.MousePosition))
                hovered = false;
        if (hovered && _ctx.InputContext.ChoicePointerPressed && _draggedScrollbar is null
            && _ctx.InputContext.ConsumeChoicePress(pointer: true))
        {
            _focusedScrollbar = _draggedScrollbar = scrollbar;
            scrollbar.BeginDrag(pointer, size.ToVector2());
            if (!_ctx.InputContext.PointerHeld) scrollbar.EndDrag();
            return true;
        }
        if (ReferenceEquals(_draggedScrollbar, scrollbar))
        {
            scrollbar.Drag(pointer);
            return true;
        }
        if (hovered || ReferenceEquals(_focusedScrollbar, scrollbar))
        {
            int direction = 0;
            if (_ctx.InputContext.Consume(InputAction.Up) || _ctx.InputContext.Consume(InputAction.Left)) direction--;
            if (_ctx.InputContext.Consume(InputAction.Down) || _ctx.InputContext.Consume(InputAction.Right)) direction++;
            if (direction != 0)
            {
                _focusedScrollbar = scrollbar;
                scrollbar.Step(direction);
                return true;
            }
        }
        return false;
    }

    private static readonly (InputAction, NsFocusDirection)[] s_focusDirections =
    [
        (InputAction.Left, NsFocusDirection.Left),
        (InputAction.Up, NsFocusDirection.Up),
        (InputAction.Right, NsFocusDirection.Right),
        (InputAction.Down, NsFocusDirection.Down)
    ];

    private ChoiceEntity? ResolveChoice(in EntityQuery query)
    {
        foreach (Entity entity in Query(query))
            if (ChoiceEntity.FindOwner(entity) is { } choice) return choice;
        return null;
    }

    private static void FocusChoice(ChoiceInputState input, ChoiceEntity choice)
    {
        if (ReferenceEquals(input.Focused, choice)) return;
        input.Focused?.ShowState(MouseState.Normal);
        input.Focused = choice;
        choice.ShowState(MouseState.Over);
    }

    private bool HitTest(RenderItem target, Vector2 position)
    {
        if (!ContainsPoint(target, position)) return false;
        // A hidden usual sprite still supplies geometry. Enclosing windows,
        // rather than visual alpha, constrain which part can receive input.
        for (Entity? parent = target.Parent; parent is not null; parent = parent.Parent)
            if (parent is ConstraintBox constraint && !ContainsPoint(constraint, position)) return false;
        return true;
    }

    private bool ContainsPoint(RenderItem target, Vector2 position)
    {
        DesignSize size = target.GetSize(_ctx.RenderContext);
        Matrix4x4 matrix = _ctx.RenderContext.GetTransformMatrix(
            target.Transform, size, useScaling: true, aligned: false);
        if (!Matrix4x4.Invert(matrix, out Matrix4x4 inverse)) return false;
        Vector3 local = Vector3.Transform(new Vector3(position, 0), inverse);
        return local.X >= 0 && local.Y >= 0 && local.X < size.Width && local.Y < size.Height;
    }

    public override void LoadAudio(in EntityPath entityPath, NsAudioKind kind, string fileName)
    {
        if (!ResolveEntityPath(entityPath, out EntityName name, out Entity? parent))
            return;

        CreateAudio(name, parent, kind, fileName);
    }

    internal void ApplyDialogueVoice(Process process, VoiceSegment voice, bool skipping)
    {
        // All pages in a process share the dialogue channel and replace its previous line.
        EntityName name = EntityName.Parse("dialogue-voice");
        if (process.TryGetChild(name) is AudioEntity previous)
        {
            previous.Request(NsEntityAction.Stop);
            _world.DestroyEntity(previous);
        }
        if (voice.Action == NsVoiceAction.Play && !skipping)
            CreateAudio(name, process, NsAudioKind.Voice, voice.FileName)?.Request(NsEntityAction.Play);
    }

    private AudioEntity? CreateAudio(EntityName name, Entity? parent, NsAudioKind kind, string fileName)
    {
        string sourcePath = fileName;
        if (!_ctx.Content.Contains(sourcePath))
        {
            string? resolved = Path.HasExtension(fileName) ? null : s_audioExtensions
                .Select(extension => fileName + extension).FirstOrDefault(_ctx.Content.Contains);
            if (resolved is null)
            {
                _log.Warn($"Audio file could not be opened: '{fileName}'");
                return null;
            }
            sourcePath = resolved;
        }

        return _world.AddEntity(new AudioEntity(
            name,
            parent,
            () => _ctx.Content.TryOpenStream(sourcePath)
                ?? throw new FileNotFoundException("Audio file could not be opened.", sourcePath),
            _ctx.AudioContext,
            kind,
            _ctx.VM
        ) { SourcePath = sourcePath });
    }

    private static readonly string[] s_audioExtensions = [".ogg", ".wav", ".mp3", ".flac", ".opus"];

    public override void ToggleLooping(in EntityQuery query, bool enable)
    {
        foreach (Entity entity in Query(query))
            if (entity is AudioEntity audio)
                audio.SetLooping(enable);
    }

    public override void SetStream(in EntityQuery query, TimeSpan position)
    {
        foreach (Entity entity in Query(query))
            if (entity is AudioEntity audio) audio.SetPosition(position);
    }

    public override void SetLoopRegion(in EntityQuery query, TimeSpan loopStart, TimeSpan loopEnd)
    {
        foreach (Entity entity in Query(query))
            if (entity is AudioEntity audio)
                audio.SetLoopRegion(loopStart, loopEnd);
    }

    public override void SetPan(in EntityQuery query, TimeSpan duration, NsRational pan, NsEaseFunction ease)
    {
        foreach (Entity entity in Query(query))
            if (entity is AudioEntity audio)
                audio.SetPan(pan, AdjustDuration(duration), ease);
    }

    public override void SetFrequency(in EntityQuery query, TimeSpan duration, NsRational rate, NsEaseFunction ease)
    {
        foreach (Entity entity in Query(query))
            if (entity is AudioEntity audio)
                audio.SetFrequency(rate, AdjustDuration(duration), ease);
    }

    public override void SetVolume(in EntityQuery query, TimeSpan duration, NsRational volume)
    {
        foreach (Entity entity in Query(query))
            if (entity is AudioEntity audio)
                audio.SetVolume(volume.Rebase(1.0f), AdjustDuration(duration));
    }

    public override void CreateThread(in EntityPath entityPath, string target, NsCoordinate x, NsCoordinate y)
    {
        if (ResolveEntityPath(entityPath, out EntityName name, out Entity? parent))
        {
            NsScriptThreadState? vmState = VM.CreateThread(CurrentModule.Name, target);
            if (vmState.HasValue)
            {
                _world.AddEntity(new Thread(name, parent, vmState.Value, isMain: false));
            }
        }
    }

    public override void CreateRectangle(in EntityPath entityPath, int priority, NsCoordinate x, NsCoordinate y, uint width, uint height, NsColor color)
    {
        if (ResolveEntityPath(entityPath, out EntityName entityName, out Entity? parent))
        {
            var size = new DesignSize(width, height);
            _world.AddEntity(new SolidColorRect(entityName, parent, priority, color.ToRgbaFloat(), size))
                .WithPosition(_ctx.RenderContext, x, y);
        }
    }

    public override void Move(in EntityQuery query, TimeSpan duration, NsCoordinate dstX, NsCoordinate dstY, NsEaseFunction easeFunction, TimeSpan waitTimeout)
    {
        duration = AdjustDuration(duration);
        waitTimeout = AdjustDuration(waitTimeout);
        foreach (Entity entity in Query(query))
        {
            foreach (Entity node in entity.DescendantsAndSelf(selfFirst: false))
            {
                node.Move(_ctx.RenderContext, dstX, dstY, duration, easeFunction);
            }
        }

        WaitOpt(Thread.WaitCondition.MoveCompleted, query, waitTimeout);
    }

    public override void Fade(in EntityQuery query, TimeSpan duration, NsRational dstOpacity, NsEaseFunction easeFunction, TimeSpan waitTimeout)
    {
        duration = AdjustDuration(duration);
        waitTimeout = AdjustDuration(waitTimeout);
        foreach (Entity entity in Query(query))
        {
            // Choice roots own independent visuals (including direct, always-visible icons).
            if (entity is ChoiceEntity) continue;
            foreach (Entity node in entity.DescendantsAndSelf(selfFirst: false))
            {
                node.Fade(dstOpacity, duration, easeFunction);
            }
        }

        WaitOpt(Thread.WaitCondition.FadeCompleted, query, waitTimeout);
    }

    public override void Zoom(in EntityQuery query, TimeSpan duration, NsRational dstScaleX, NsRational dstScaleY, NsEaseFunction easeFunction, TimeSpan waitTimeout)
    {
        duration = AdjustDuration(duration);
        waitTimeout = AdjustDuration(waitTimeout);
        foreach (Entity entity in Query(query))
        {
            Vector3 current = entity is RenderItem item ? item.Transform.Scale : Vector3.One;
            var dstScale = new Vector3(dstScaleX + (dstScaleX.IsDelta ? current.X : 0),
                dstScaleY + (dstScaleY.IsDelta ? current.Y : 0), 1);
            entity.Scale(dstScale, duration, easeFunction);
        }

        WaitOpt(Thread.WaitCondition.ZoomCompleted, query, waitTimeout);
    }

    public override void SetVertex(in EntityQuery query, NsCoordinate x, NsCoordinate y)
    {
        foreach (Entity entity in Query(query))
            if (entity is RenderItem visual)
                visual.SetPivot(_ctx.RenderContext, x, y);
    }

    public override void Rotate(in EntityQuery query, TimeSpan duration,
        NsNumeric dstRotationX, NsNumeric dstRotationY, NsNumeric dstRotationZ,
        NsEaseFunction easeFunction, TimeSpan waitTimeout)
    {
        duration = AdjustDuration(duration);
        waitTimeout = AdjustDuration(waitTimeout);
        foreach (Entity entity in Query(query))
            foreach (Entity node in entity.DescendantsAndSelf(selfFirst: false))
                node.Rotate(dstRotationX, dstRotationY, dstRotationZ, duration, easeFunction);
        WaitOpt(Thread.WaitCondition.RotateCompleted, query, waitTimeout);
    }

    public override void BezierMove(in EntityQuery query, TimeSpan duration,
        CompositeBezier curve, NsEaseFunction easeFunction, bool wait)
    {
        duration = AdjustDuration(duration);
        foreach (Entity entity in Query(query))
        {
            foreach (Entity child in entity.DescendantsAndSelf())
            {
                if (child is not RenderItem visual) continue;
                var segments = ImmutableArray.CreateBuilder<ProcessedBezierSegment>(curve.Segments.Length);
                foreach (CubicBezierSegment segment in curve.Segments)
                    segments.Add(new ProcessedBezierSegment(
                        Point(segment.P0), Point(segment.P1), Point(segment.P2), Point(segment.P3)));
                visual.BezierMove(new ProcessedBezierCurve(segments.MoveToImmutable()), duration, easeFunction);

                Vector2 Point(BezierControlPoint point)
                {
                    Vector3 position = visual.Point(_ctx.RenderContext, point.X, point.Y);
                    return new Vector2(position.X, position.Y);
                }
            }
        }
        WaitOpt(Thread.WaitCondition.BezierMoveCompleted, query, wait ? duration : TimeSpan.Zero);
    }

    public override void SetMotionTrail(in EntityQuery query, int count, int opacity, int interval, bool behind)
    {
        foreach (Entity entity in Query(query))
            foreach (Entity node in entity.DescendantsAndSelf())
                if (node is RenderItem item and (Sprite or PlainEffect or SolidColorRect or FrameSequence))
                    item.Trail = count == 0 ? null : new MotionTrail(count, opacity, interval, behind);
    }

    public override void SetTone(in EntityQuery query, NsTone tone)
    {
        foreach (Entity entity in Query(query))
            foreach (Entity node in entity.DescendantsAndSelf())
                if (node is Sprite sprite) sprite.SetTone(tone);
    }

    public override void BoxBlur(in EntityQuery query, uint nbPasses)
    {
        if (nbPasses > 32) throw new ArgumentOutOfRangeException(nameof(nbPasses));
        foreach (Entity entity in Query(query))
            foreach (Entity node in entity.DescendantsAndSelf())
                if (node is PlainEffect plain) plain.SetBlur(nbPasses);
                else if (node is AlphaMask mask) mask.BlurPasses = nbPasses;
                else if (node is Sprite sprite) sprite.SetBlur(nbPasses);
                // Uniform fills retain their color. Other non-image nodes have no bitmap to shade.
    }

    private int _legacyTransitionId;

    public override void BeginLegacyTransition(in EntityQuery query, TimeSpan duration,
        string maskFileName, bool masked, TimeSpan waitTimeout, bool dynamic = false)
    {
        duration = LegacyTransitionCoverage.QuantizeDuration(duration);
        if (duration <= TimeSpan.Zero) return;
        if (dynamic && masked) throw new ArgumentException("Dynamic legacy transitions require a uniform fade.");
        var sources = new HashSet<RenderItem>();
        foreach (Entity entity in Query(query))
            foreach (Entity node in entity.DescendantsAndSelf())
                if (node is RenderItem { IsHidden: false, IsPendingDestruction: false } visual)
                {
                    if (visual is LegacySceneTransition)
                        throw new InvalidOperationException("A scene already being transitioned cannot be captured again.");
                    sources.Add(visual);
                }
        if (sources.Count == 0) return;
        var ordered = sources.ToArray();
        Array.Sort(ordered);
        AssetRef<Texture>? mask = masked
            ? _ctx.Content.RequestTexture(maskFileName)
                ?? throw new FileNotFoundException("Legacy transition mask was not found.", maskFileName)
            : null;
        string name = "__legacy_transition_" + ++_legacyTransitionId;
        var transition = new LegacySceneTransition(EntityName.Parse(name), CurrentThread.EntityContext,
            checked(ordered[^1].Priority + 1), ordered, mask, AdjustDuration(duration), dynamic);
        _world.AddEntity(transition);
        // Wait for the captured scene's animation, including asynchronous asset
        // preparation, rather than expiring while its first frame is still loading.
        if (waitTimeout != TimeSpan.Zero)
            CurrentThread.Wait(new Thread.WaitOperation(Thread.WaitCondition.TransitionCompleted,
                EntityQuery.Parse(name), null));
        else if (dynamic)
            CurrentThread.Wait(new Thread.WaitOperation(Thread.WaitCondition.LegacyTransitionReady, null, null)
                { ActionTargets = [transition] });
    }

    public override void BeginTransition(in EntityQuery query, TimeSpan duration, NsRational srcFadeAmount,
        NsRational dstFadeAmount, NsRational feather, NsEaseFunction easeFunction, string maskFileName, TimeSpan waitTimeout)
    {
        float source = srcFadeAmount, destination = dstFadeAmount, softness = feather;
        if (!float.IsFinite(source) || !float.IsFinite(destination) || !float.IsFinite(softness))
            throw new ArgumentOutOfRangeException(nameof(srcFadeAmount), "Transition amounts and feather must be finite.");
        // Battle scripts can request more than 1000 per mille at full coverage.
        source = Math.Clamp(source, 0f, 1f);
        destination = Math.Clamp(destination, 0f, 1f);
        softness = Math.Clamp(softness, 0f, 1f);
        var targets = new HashSet<RenderItem>();
        foreach (Entity entity in Query(query))
            foreach (Entity node in entity.DescendantsAndSelf())
                // The native transition visits bitmap targets. A group can also
                // contain text and other nodes that have no transition bitmap.
                if (node is RenderItem visual and (Sprite or SolidColorRect or PlainEffect or WeatherEffect or LensEffect or FrameSequence))
                    targets.Add(visual);
        if (targets.Count == 0)
        {
            _log.Warn($"Mask transition query '{query.ToString()}' matched no renderable entities.");
            return;
        }
        using var mask = _ctx.Content.RequestTransitionMask(maskFileName);
        if (mask is null) _log.Warn($"Transition mask '{maskFileName}' is unavailable. Using a uniform fade.");
        foreach (RenderItem target in targets)
            target.BeginMaskTransition(mask?.Clone(), source, destination, softness, AdjustDuration(duration), easeFunction);
        WaitOpt(Thread.WaitCondition.TransitionCompleted, query, AdjustDuration(waitTimeout));
    }

    private void WaitOpt(Thread.WaitCondition condition, in EntityQuery query, TimeSpan timeout)
    {
        if (timeout != TimeSpan.Zero && !query.Parts.IsEmpty)
        {
            TimeSpan deadline = Clock.Elapsed + timeout;
            CurrentThread.Wait(new Thread.WaitOperation(condition, query, deadline));
        }
    }

    private TimeSpan AdjustDuration(TimeSpan duration)
    {
        return duration == TimeSpan.Zero || _ctx.StorySkipping ? TimeSpan.Zero : duration;
    }

    public override void SetAlias(in EntityQuery query, in EntityAlias alias)
    {
        if (_world.IsValidAlias(alias))
        {
            foreach (Entity entity in Query(query))
            {
                entity.SetAlias(alias);
            }
        }
    }

    public override void Request(in EntityQuery query, NsEntityAction action)
    {
        foreach (Entity entity in Query(query))
        {
            // Save screens send PushText to mixed rows of text, thumbnails and
            // mouse states. Only text objects have a reveal animation to finish.
            if (action == NsEntityAction.NoTextAnimation && entity is not (DialoguePage or TextBlock))
                continue;
            if (!entity.Request(action))
            {
                _log.Warn(
                    $"Thread {CurrentThread.Name.ToString()} | " +
                    $"Action '{action.ToString()}' not implemented for entity '{entity.GetAbsolutePath()}'"
                );
            }
        }
    }

    public override void Wait(TimeSpan delay)
    {
        CurrentThread.Wait(Thread.WaitOperation.Suspend(Clock.Elapsed + delay));
    }

    public override void WaitForInput()
    {
        CurrentThread.Wait(Thread.WaitOperation.UserInput(deadline: null));
    }

    public override void WaitForInput(TimeSpan timeout)
    {
        CurrentThread.Wait(Thread.WaitOperation.UserInput(deadline: Clock.Elapsed + timeout));
    }

    public override void DestroyEntities(in EntityQuery query)
    {
        foreach (Entity entity in Query(query))
        {
            if (!entity.IsLocked)
                _world.DestroyEntity(entity);
        }
    }
}
