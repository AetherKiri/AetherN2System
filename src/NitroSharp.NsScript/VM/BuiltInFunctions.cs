using System;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using NitroSharp.NsScript.Primitives;

namespace NitroSharp.NsScript.VM;

public abstract class BuiltInFunctions
{
    internal NsScriptVM? _vm;
    private readonly Random _randomGen = new();

    protected NsScriptVM VM => _vm!;

    [NotNull] public NsxModule? CurrentModule { get; internal set; }
    internal NsxModule? DialogueCallerModule { get; set; }

    protected virtual void NotImplemented([CallerMemberName] string functionName = "")
        => throw new NotImplementedException();

    protected virtual T NotImplemented<T>([CallerMemberName] string functionName = "")
        => throw new NotImplementedException();

    /// <summary>
    /// Original name: Random.
    /// </summary>
    // The original takes the signed remainder of a nonnegative 15-bit CRT rand().
    public virtual int GetRandomNumber(int max) => max == 0 ? 0 : _randomGen.Next(32768) % max;

    /// <summary>
    /// Original name: Platform.
    /// </summary>
    public virtual int GetPlatformId() => NotImplemented<int>();

    public virtual string GetCurrentModuleName() => NotImplemented<string>();
    public virtual int GetSoundAmplitude(string characterName) => NotImplemented<int>();
    public virtual void LegacyUnsupported(string source, int line, string command)
        => throw new NotSupportedException($"{source}:{line}: unsupported legacy NPS command {command}.");

    // The hosted runtime has no Twitter client or account dialogs. A negative
    // account status means unavailable; false means canceled input or failed send.
    // Keep these typed results so the game's own offline/error branches can run.
    public virtual void InitializeTwitter(string writablePath) { }
    public virtual int CheckTwitterAccount() => -1;
    public virtual bool InputTwitterAccount() => false;
    public virtual int SetTwitterAccount() => -1;
    public virtual bool InputTwitterTweet() => false;
    public virtual bool SendTwitterTweet(string? text) => false;

    public virtual int Count(in ConstantValue value) => value.Array?.Count ?? 0;
    public virtual bool ContainsString(string text, string value) => text.Contains(value, StringComparison.Ordinal);
    public virtual int GetHeight(in EntityQuery query) => NotImplemented<int>();
    public virtual int GetWidth(in EntityQuery query) => NotImplemented<int>();
    public virtual int GetMediaDuration(in EntityQuery query) => NotImplemented<int>();
    public virtual int GetTimeRemaining(in EntityQuery query) => NotImplemented<int>();
    public virtual int GetTimeElapsed(in EntityQuery query) => NotImplemented<int>();

    public virtual ConstantValue FormatString(string format, object[] args)
    {
        string result = PrintfFormatter.Format(format, args, out bool invalid);
        if (invalid) ReportInvalidArgument("String", "format", ConstantValue.String(format));
        return ConstantValue.String(result);
    }

    /// <summary>Starts the entity context for a synchronous chapter or scene call.</summary>
    public virtual void EnterCallScope() { }
    /// <summary>Releases that context before execution resumes in its caller.</summary>
    public virtual void LeaveCallScope() { }

    public virtual void CreateEntity(in EntityPath entityPath) { NotImplemented(); }
    public virtual void CreateThread(in EntityPath entityPath, string target, NsCoordinate x, NsCoordinate y) { NotImplemented(); }
    public virtual void SetAlias(in EntityQuery query, in EntityAlias alias) { NotImplemented(); }
    public virtual void Request(in EntityQuery query, NsEntityAction action) { NotImplemented(); }
    public virtual void DestroyEntities(in EntityQuery query) { NotImplemented(); }

    public virtual void Wait(TimeSpan delay) { NotImplemented(); }
    public virtual void SetVertex(in EntityQuery query, NsCoordinate x, NsCoordinate y) { NotImplemented(); }
    public virtual void ReportInvalidArgument(string functionName, string argumentName, in ConstantValue value) { }

    /// <summary>
    /// Original name: WaitKey.
    /// </summary>
    public virtual void WaitForInput() { NotImplemented(); }

    /// <summary>
    /// Original name: WaitKey.
    /// </summary>
    public virtual void WaitForInput(TimeSpan timeout) { NotImplemented(); }

    public virtual void LoadImage(in EntityPath entityPath, string source) { NotImplemented(); }
    public virtual void LoadColor(in EntityPath entityPath, uint width, uint height, NsColor color) { NotImplemented(); }

    /// <summary>
    /// Original name: CreateColor.
    /// </summary>
    public virtual void CreateRectangle(in EntityPath entityPath, int priority, NsCoordinate x, NsCoordinate y, uint width, uint height, NsColor color) { NotImplemented(); }

    /// <summary>
    /// Original name: CreateTexture.
    /// </summary>
    public virtual void CreateSprite(in EntityPath entityPath, int priority, NsCoordinate x, NsCoordinate y, string source) { NotImplemented(); }

    public virtual void CreateSpriteEx(in EntityPath entityPath, int priority, NsCoordinate x, NsCoordinate y, uint srcX, uint srcY, uint width, uint height, string source) { NotImplemented(); }

    public virtual void CreateAlphaMask(in EntityPath entityPath, int priority, NsCoordinate x, NsCoordinate y, string imagePath, bool inheritTransform) { NotImplemented(); }

    /// <summary>
    /// Original name: CreateWindow.
    /// </summary>
    public virtual void CreateDialogueBox(in EntityPath entityPath, int priority, NsCoordinate x, NsCoordinate y, uint width, uint height, bool inheritTransform) { NotImplemented(); }

    /// <summary>
    /// Original name: CreateText.
    /// </summary>
    public virtual void CreateTextBlock(in EntityPath entityPath, int priority, NsCoordinate x, NsCoordinate y, NsTextDimension width, NsTextDimension height, string markup) { NotImplemented(); }

    public virtual void SetFont(string family, uint size, NsColor color, NsColor outlineColor, NsFontWeight weight, NsOutlineOffset outlineOffset) { NotImplemented(); }
    public virtual void LoadDialogueBlock(in DialogueBlockToken blockToken, uint maxWidth, uint maxHeight, int letterSpacing, int lineSpacing) { NotImplemented(); }
    public virtual void WaitText(in EntityQuery query, TimeSpan timeout) { NotImplemented(); }

    public virtual void BoxBlur(in EntityQuery query, uint nbPasses) { NotImplemented(); }
    public virtual void SetMotionTrail(in EntityQuery query, int count, int opacity, int interval, bool behind) { NotImplemented(); }
    public virtual void SetTone(in EntityQuery query, NsTone tone)
    {
        if (tone == NsTone.Monochrome) Grayscale(query);
        else NotImplemented();
    }

    public virtual void Grayscale(in EntityQuery query) { NotImplemented(); }

    public virtual void CreateEffect(in EntityPath entityPath, int priority, NsCoordinate x, NsCoordinate y, uint width, uint height, string effectName) { NotImplemented(); }
    public virtual void CreateSurface(in EntityPath entityPath, int priority, uint width, uint height, bool transparent) { NotImplemented(); }
    public virtual void SetSurface(in EntityQuery effect, string target) { NotImplemented(); }

    public virtual void CreateCube(in EntityPath entityPath, int priority, string front, string back, string right, string left, string top, string bottom) { NotImplemented(); }
    public virtual void SetFieldOfView(string unk1, double unk2) { NotImplemented(); }
    public virtual void MoveCube(in EntityQuery query, TimeSpan duration, NsNumeric dstX, NsNumeric dstY, NsNumeric dstZ, NsEaseFunction easeFunction, TimeSpan delay) { NotImplemented(); }

    public virtual void PlayVideo(in EntityPath entityPath, int priority, NsCoordinate x, NsCoordinate y, bool loop, bool alpha, string source) { NotImplemented(); }
    public virtual void WaitPlay(in EntityQuery query, bool allowSkip = false) { NotImplemented(); }
    public virtual void WaitPlay(in EntityQuery query, TimeSpan timeout) => WaitPlay(query);

    /// <summary>
    /// Original name: CreateSound.
    /// </summary>
    public virtual void LoadAudio(in EntityPath entityPath, NsAudioKind kind, string fileName) { NotImplemented(); }

    /// <summary>
    /// Original name: SetLoop.
    /// </summary>
    public virtual void ToggleLooping(in EntityQuery query, bool enable) { NotImplemented(); }

    public virtual void SetLoopRegion(in EntityQuery query, TimeSpan loopStart, TimeSpan loopEnd) { NotImplemented(); }
    public virtual void SetStream(in EntityQuery query, TimeSpan position) { NotImplemented(); }
    public virtual void SetVolume(in EntityQuery query, TimeSpan duration, NsRational volume) { NotImplemented(); }

    public virtual void Fade(in EntityQuery query, TimeSpan duration, NsRational dstOpacity, NsEaseFunction easeFunction, TimeSpan waitTimeout) { NotImplemented(); }
    public virtual void Move(in EntityQuery query, TimeSpan duration, NsCoordinate dstX, NsCoordinate dstY, NsEaseFunction easeFunction, TimeSpan waitTimeout) { NotImplemented(); }
    public virtual void Zoom(in EntityQuery query, TimeSpan duration, NsRational dstScaleX, NsRational dstScaleY, NsEaseFunction easeFunction, TimeSpan waitTimeout) { NotImplemented(); }
    public virtual void Rotate(in EntityQuery query, TimeSpan duration, NsNumeric dstRotationX, NsNumeric dstRotationY, NsNumeric dstRotationZ, NsEaseFunction easeFunction, TimeSpan waitTimeout) { NotImplemented(); }
    public virtual void BezierMove(in EntityQuery query, TimeSpan duration, CompositeBezier curve, NsEaseFunction easeFunction, bool wait) { NotImplemented(); }
    public virtual void BeginTransition(in EntityQuery query, TimeSpan duration, NsRational srcFadeAmount, NsRational dstFadeAmount, NsRational feather, NsEaseFunction easeFunction, string maskFileName, TimeSpan waitTimeout) { NotImplemented(); }
    public virtual void Shake(in EntityQuery query, TimeSpan duration, NsCoordinate startX, NsCoordinate startY, NsCoordinate endX, NsCoordinate endY, uint freq, NsEaseFunction easeFunction, TimeSpan waitTimeout) { NotImplemented(); }

    public virtual void WaitAction(in EntityQuery query, TimeSpan? timeout) { NotImplemented(); }
    public virtual void WaitMove(in EntityQuery query) { NotImplemented(); }
    public virtual void WaitFade(in EntityQuery query, TimeSpan? timeout) { NotImplemented(); }
    public virtual void WaitZoom(in EntityQuery query, TimeSpan? timeout) { NotImplemented(); }

    public virtual void CreateChoice(in EntityPath entityPath) { NotImplemented(); }
    public virtual void CreateChoice(in EntityPath entityPath, bool preserveOpacity = false) => CreateChoice(entityPath);
    public virtual void SetNextFocus(in EntityQuery first, in EntityQuery second, NsFocusDirection focusDirection) { NotImplemented(); }
    public virtual void SetShortcut(string key, string? module) { NotImplemented(); }
    public virtual void CreateStencil(in EntityPath path, int priority, NsCoordinate x, NsCoordinate y,
        int level, string image, bool inheritTransform) { NotImplemented(); }
    public virtual void CreateCamera(in EntityPath path, NsCoordinate x, NsCoordinate y, int depth) { NotImplemented(); }
    public virtual void MoveCamera(in EntityQuery query, TimeSpan duration, NsNumeric x, NsNumeric y,
        NsNumeric depth, NsEaseFunction ease, TimeSpan wait) { NotImplemented(); }
    public virtual void SelectEnd() { NotImplemented(); }

    public virtual void CreateScrollbar(in EntityPath path, int priority, int x1, int y1, int x2, int y2, NsRational initialValue, NsScrollDirection scrollDirection, string knobImage) { NotImplemented(); }
    public virtual void SetScrollbar(in EntityQuery scrollbar, in EntityQuery parent) { NotImplemented(); }
    public virtual float GetScrollbarValue(in EntityQuery scrollbarEntity) => 0;
    public virtual void SetScrollSpeed(in EntityQuery query, float speed) { NotImplemented(); }

    public virtual void Exit() { NotImplemented(); }

    public virtual void MoveCursor(int x, int y) { NotImplemented(); }
    public virtual Vector2 GetCursorPosition() => Vector2.Zero;

    public virtual void CreateBacklog(in EntityPath path, int priority) { NotImplemented(); }
    public virtual void SetBacklog(string text) { NotImplemented(); }
    public virtual void ClearBacklog() { NotImplemented(); }
    public virtual bool IsBacklogEnabled => true;
    public virtual void SetBacklogEnabled(bool enabled) { NotImplemented(); }

    public virtual Vector2 GetPosition(in EntityQuery query) => Vector2.Zero;

    // --- NitroSharp only ---
    public virtual bool HandleInputEvents(in EntityQuery uiElementPath) => false;
    public virtual void AssertTrue(bool value) { }

    public virtual bool SaveExists(uint slot) => NotImplemented<bool>();
    public virtual bool MountSaveData(uint slot) => NotImplemented<bool>();
    public virtual void SaveGame(uint slot) { NotImplemented(); }
    public virtual void LoadGame(uint slot) { NotImplemented(); }
    public virtual void DeleteSave(uint slot) { NotImplemented(); }
    public virtual string ReadFile(string path) => NotImplemented<string>();
    public virtual void WriteFile(string path, string text, bool append = false) { NotImplemented(); }
    public virtual void OpenSaveMenu(bool saving) { NotImplemented(); }

    public virtual int GetSecondsElapsed() => NotImplemented<int>();

    public virtual bool FileExists(string path) => NotImplemented<bool>();

    public virtual DateTime GetDateTime() => DateTime.Now;

    public virtual bool X360_IsSignedIn() => true;
    public virtual bool X360_UserDataExists() => false;
    public virtual bool X360_CheckStorage() => true;

    public virtual float X360_GetTriggerAxis(XboxTrigger trigger) => 0;
    public virtual void Reset() { NotImplemented(); }

    public virtual void DrawEffect(in EntityQuery query, TimeSpan duration, string effect, int start, int end, NsEaseFunction ease) { NotImplemented(); }
    public virtual void LockVideo(bool locked) { NotImplemented(); }
    public virtual bool Conquest(string file, string? scene, bool? value) => NotImplemented<bool>();
    public virtual void CompleteTextlessRoutine(string module, string routine) { }
    public virtual void MoviePlay(string source, bool allowSkip) { NotImplemented(); }
    public virtual void SetPan(in EntityQuery query, TimeSpan duration, NsRational pan, NsEaseFunction ease) { NotImplemented(); }
    public virtual void SetFrequency(in EntityQuery query, TimeSpan duration, NsRational rate, NsEaseFunction ease) { NotImplemented(); }
    public virtual void Draw() { NotImplemented(); }

    public virtual void CreateFrameAnimation(in EntityPath path, int priority, NsCoordinate x, NsCoordinate y,
        ReadOnlySpan<string> frames, int ticksPerFrame, string finalFrame, bool removeOnCompletion, bool loop, bool wait) { NotImplemented(); }
    public virtual void WaitFrameAnimation(in EntityQuery query) { NotImplemented(); }
    public virtual string? FinishFrameAnimation(in EntityQuery query) => null;
    public virtual void SetTextOrientation(bool vertical) { NotImplemented(); }
    public virtual void BeginLegacyTransition(in EntityQuery query, TimeSpan duration,
        string maskFileName, bool masked, TimeSpan waitTimeout, bool dynamic = false) { NotImplemented(); }
}
