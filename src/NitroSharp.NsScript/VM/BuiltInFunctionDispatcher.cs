using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using NitroSharp.NsScript.Compiler;
using NitroSharp.NsScript.Primitives;

namespace NitroSharp.NsScript.VM;

internal sealed class BuiltInFunctionDispatcher
{
    private ConstantValue[] _variables;
    private ConstantValue[] _flags;
    private BuiltInFunctions _impl;
    private ConstantValue? _result;

    public BuiltInFunctionDispatcher(ConstantValue[] variables, ConstantValue[] flags)
    {
        _variables = variables;
        _flags = flags;
        _impl = null!;
    }

    private ref ConstantValue Reference(short slot)
        => ref (slot >= 0 ? ref _variables[slot] : ref _flags[-slot - 2]);

    internal void UpdateGlobals(ConstantValue[] variables, ConstantValue[] flags)
    {
        _variables = variables;
        _flags = flags;
    }

    private void SetResult(in ConstantValue value)
    {
        Debug.Assert(_result is null);
        _result = value;
    }

    public ConstantValue? Dispatch(
        BuiltInFunctions impl,
        BuiltInFunction function,
        ReadOnlySpan<ConstantValue> arguments)
    {
        _impl = impl;
        var args = new ArgConsumer(arguments);
        switch (function)
        {
            case BuiltInFunction.ReadFile:
                SetResult(ConstantValue.String(_impl.ReadFile(args.TakeString())));
                break;
            case BuiltInFunction.WriteFile:
                _impl.WriteFile(args.TakeString(), args.TakeString(), args.Count > 2 && args.TakeBool());
                break;
            case BuiltInFunction.OpenSaveMenu:
                _impl.OpenSaveMenu(args.TakeBool());
                break;
            case BuiltInFunction.EnableDirect3DHAL:
                // The runtime does not expose the original Direct3D HAL.
                SetResult(ConstantValue.False);
                break;
            case BuiltInFunction.CreateSurface:
                _impl.CreateSurface(args.TakeEntityPath(), args.TakeInt(), args.TakeUInt(), args.TakeUInt(), args.TakeBool());
                break;
            case BuiltInFunction.SetSurface:
                _impl.SetSurface(args.TakeEntityQuery(), args.TakeString());
                break;
            case BuiltInFunction.DrawLegacyTransition:
                EntityQuery legacyQuery = args.TakeEntityQuery();
                TimeSpan legacyDuration = args.TakeTimeSpan();
                _impl.BeginLegacyTransition(legacyQuery, legacyDuration, args.TakeString(), args.TakeBool(),
                    args.TakeAnimWaitTimeout(legacyDuration), args.Count > 5 && args.TakeBool());
                break;
            case BuiltInFunction.CreateFrameAnimation:
                CreateFrameAnimation(ref args);
                break;
            case BuiltInFunction.WaitFrameAnimation:
                _impl.WaitFrameAnimation(args.TakeEntityQuery());
                break;
            case BuiltInFunction.FinishFrameAnimation:
                SetResult(_impl.FinishFrameAnimation(args.TakeEntityQuery()) is { } frame
                    ? ConstantValue.String(frame) : ConstantValue.Null);
                break;
            case BuiltInFunction.SetTextOrientation:
                _impl.SetTextOrientation(args.TakeBool());
                break;
            case BuiltInFunction.Twitter_Init:
                _impl.InitializeTwitter(args.TakeString());
                break;
            case BuiltInFunction.Twitter_CheckAcount:
                SetResult(ConstantValue.Number(_impl.CheckTwitterAccount()));
                break;
            case BuiltInFunction.Twitter_InputAcount:
                SetResult(ConstantValue.Boolean(_impl.InputTwitterAccount()));
                break;
            case BuiltInFunction.Twitter_SetAcount:
                SetResult(ConstantValue.Number(_impl.SetTwitterAccount()));
                break;
            case BuiltInFunction.Twitter_InputTweet:
                SetResult(ConstantValue.Boolean(_impl.InputTwitterTweet()));
                break;
            case BuiltInFunction.Twitter_Tweet:
                SetResult(ConstantValue.Boolean(_impl.SendTwitterTweet(args.Count > 0 ? args.TakeString() : null)));
                break;
            case BuiltInFunction.LegacyUnsupported:
                _impl.LegacyUnsupported(args.TakeString(), args.TakeInt(), args.TakeString());
                break;
            case BuiltInFunction.SetVertex:
                SetVertex(ref args);
                break;
            case BuiltInFunction.SetScrollSpeed:
                _impl.SetScrollSpeed(args.TakeEntityQuery(), args.Take().AsNumber()
                    ?? throw ThrowHelper.ArgumentInvalid("speed"));
                break;
            case BuiltInFunction.Position:
                Position(ref args);
                break;
            case BuiltInFunction.CursorPosition:
                CursorPosition(ref args);
                break;

            case BuiltInFunction.MoveCursor:
                MoveCursor(ref args);
                break;

            case BuiltInFunction.CreateBacklog:
                CreateBacklog(ref args);
                break;
            case BuiltInFunction.SetBacklog:
                SetBacklog(ref args);
                break;
            case BuiltInFunction.ClearBacklog:
                ClearBacklog();
                break;
            case BuiltInFunction.EnableBacklog:
                SetResult(ConstantValue.Boolean(_impl.IsBacklogEnabled));
                break;
            case BuiltInFunction.SetEnableBacklog:
                _impl.SetBacklogEnabled(args.TakeBool());
                break;

            case BuiltInFunction.CreateName:
                CreateName(ref args);
                break;
            case BuiltInFunction.SetAlias:
                SetAlias(ref args);
                break;
            case BuiltInFunction.Request:
                Request(ref args);
                break;
            case BuiltInFunction.Delete:
                Delete(ref args);
                break;
            case BuiltInFunction.CreateProcess:
                CreateProcess(ref args);
                break;
            case BuiltInFunction.Wait:
                Wait(ref args);
                break;
            case BuiltInFunction.WaitKey:
                WaitKey(ref args);
                break;
            case BuiltInFunction.Reset:
                Reset();
                break;

            case BuiltInFunction.CreateCube:
                CreateCube(ref args);
                break;
            case BuiltInFunction.CreateChoice:
                CreateChoice(ref args);
                break;
            case BuiltInFunction.SetNextFocus:
                SetNextFocus(ref args);
                break;
            case BuiltInFunction.SetShortcut:
                _impl.SetShortcut(args.TakeString(), args.TakeOpt(ConstantValue.Null).AsString());
                break;
            case BuiltInFunction.CreateStencil:
                _impl.CreateStencil(args.TakeEntityPath(), args.TakeInt(), args.TakeCoordinate(), args.TakeCoordinate(),
                    args.TakeInt(), args.TakeString(), args.TakeBool());
                break;
            case BuiltInFunction.CreateCamera:
                _impl.CreateCamera(args.TakeEntityPath(), args.TakeCoordinate(), args.TakeCoordinate(), args.TakeInt());
                break;
            case BuiltInFunction.MoveCamera:
                EntityQuery camera = args.TakeEntityQuery();
                TimeSpan cameraDuration = args.TakeTimeSpan();
                _impl.MoveCamera(camera, cameraDuration, args.TakeNumeric(), args.TakeNumeric(), args.TakeNumeric(),
                    args.TakeEaseFunction(), args.TakeAnimWaitTimeout(cameraDuration));
                break;
            case BuiltInFunction.LoadColor:
                LoadColor(ref args);
                break;
            case BuiltInFunction.LoadImage:
                LoadImage(ref args);
                break;
            case BuiltInFunction.CreateColor:
                CreateColor(ref args);
                break;
            case BuiltInFunction.CreateTexture:
                CreateTexture(ref args);
                break;
            case BuiltInFunction.CreateClipTexture:
                CreateClipTexture(ref args);
                break;
            case BuiltInFunction.DrawTransition:
                DrawTransition(ref args);
                break;
            case BuiltInFunction.CreateMask:
                CreateMask(ref args);
                break;
            case BuiltInFunction.CreateWindow:
                CreateWindow(ref args);
                break;
            case BuiltInFunction.SetShade:
                SetShade(ref args);
                break;
            case BuiltInFunction.SetBlur:
                SetBlur(ref args);
                break;
            case BuiltInFunction.SetTone:
                SetTone(ref args);
                break;

            case BuiltInFunction.CreateEffect:
                CreateEffect(ref args);
                break;

            case BuiltInFunction.Fade:
                Fade(ref args);
                break;
            case BuiltInFunction.Move:
                Move(ref args);
                break;
            case BuiltInFunction.Zoom:
                Zoom(ref args);
                break;
            case BuiltInFunction.Rotate:
                Rotate(ref args);
                break;
            case BuiltInFunction.BezierMove:
                BezierMove(ref args);
                break;
            case BuiltInFunction.Shake:
                Shake(ref args);
                break;
            case BuiltInFunction.WaitAction:
                WaitAction(ref args);
                break;
            case BuiltInFunction.WaitMove:
                WaitMove(ref args);
                break;
            case BuiltInFunction.WaitFade:
                _impl.WaitFade(args.TakeEntityQuery(), args.TakeCompletionTimeout());
                break;
            case BuiltInFunction.WaitZoom:
                _impl.WaitZoom(args.TakeEntityQuery(), args.TakeCompletionTimeout());
                break;
            case BuiltInFunction.CreateText:
                CreateText(ref args);
                break;
            case BuiltInFunction.LoadText:
                LoadText(ref args);
                break;
            case BuiltInFunction.SetFont:
                SetFont(ref args);
                break;
            case BuiltInFunction.WaitText:
                WaitText(ref args);
                break;
            case BuiltInFunction.Draw:
                Draw();
                break;

            case BuiltInFunction.CreateSound:
                CreateSound(ref args);
                break;
            case BuiltInFunction.CreateMovie:
                CreateMovie(ref args);
                break;
            case BuiltInFunction.DrawEffect:
                _impl.DrawEffect(args.TakeEntityQuery(), args.TakeTimeSpan(), args.TakeString(),
                    args.TakeInt(), args.TakeInt(), args.TakeEaseFunction());
                break;
            case BuiltInFunction.MoviePlay:
                _impl.MoviePlay(args.TakeString(), args.TakeBool());
                break;
            case BuiltInFunction.SetPan:
                _impl.SetPan(args.TakeEntityQuery(), args.TakeTimeSpan(), args.TakeRational(), args.TakeEaseFunction());
                break;
            case BuiltInFunction.SetFrequency:
                _impl.SetFrequency(args.TakeEntityQuery(), args.TakeTimeSpan(), args.TakeRational(), args.TakeEaseFunction());
                break;
            case BuiltInFunction.SetVolume:
                SetVolume(ref args);
                break;
            case BuiltInFunction.SetLoop:
                SetLoop(ref args);
                break;
            case BuiltInFunction.SetLoopPoint:
                SetLoopPoint(ref args);
                break;
            case BuiltInFunction.SetStream:
                _impl.SetStream(args.TakeEntityQuery(), args.TakeTimeSpan());
                break;
            case BuiltInFunction.WaitPlay:
                WaitPlay(ref args);
                break;

            case BuiltInFunction.DurationTime:
                DurationTime(ref args);
                break;
            case BuiltInFunction.PassageTime:
                PassageTime(ref args);
                break;
            case BuiltInFunction.RemainTime:
                RemainTime(ref args);
                break;
            case BuiltInFunction.ImageHorizon:
                ImageHorizon(ref args);
                break;
            case BuiltInFunction.ImageVertical:
                ImageVertical(ref args);
                break;
            case BuiltInFunction.Random:
                Random(ref args);
                break;
            case BuiltInFunction.SoundAmplitude:
                SoundAmplitude(ref args);
                break;
            case BuiltInFunction.Platform:
                Platform();
                break;
            case BuiltInFunction.Count:
                SetResult(ConstantValue.Number(_impl.Count(args.TakeOpt(ConstantValue.Null))));
                break;
            case BuiltInFunction.ModuleFileName:
                ModuleFileName();
                break;
            case BuiltInFunction.String:
                String(ref args);
                break;
            case BuiltInFunction.Strstr:
                SetResult(ConstantValue.Boolean(_impl.ContainsString(args.TakeString(), args.TakeString())));
                break;
            case BuiltInFunction.Integer:
                Integer(ref args);
                break;
            case BuiltInFunction.Time:
                Time();
                break;
            case BuiltInFunction.DateTime:
                DateTime(ref args);
                break;

            case BuiltInFunction.CreateScrollbar:
                CreateScrollbar(ref args);
                break;
            case BuiltInFunction.SetScrollbar:
                SetScrollbar(ref args);
                break;
            case BuiltInFunction.ScrollbarValue:
                ScrollbarValue(ref args);
                break;

            case BuiltInFunction.MountSavedata:
                MountSavedata(ref args);
                break;
            case BuiltInFunction.ExistSave:
                ExistSave(ref args);
                break;
            case BuiltInFunction.Save:
                Save(ref args);
                break;
            case BuiltInFunction.Load:
                Load(ref args);
                break;
            case BuiltInFunction.DeleteSaveFile:
                DeleteSaveFile(ref args);
                break;
            case BuiltInFunction.AvailableFile:
                AvailableFile(ref args);
                break;

            case BuiltInFunction.assert:
                Assert(ref args);
                break;
            case BuiltInFunction.assert_eq:
                AssertEqual(ref args);
                break;

            case BuiltInFunction.XBOX360_LockVideo:
                _impl.LockVideo(args.TakeOptionalSwitch() ?? false);
                break;
            case BuiltInFunction.Conquest:
                string file = args.TakeString();
                ConstantValue target = args.TakeOpt(ConstantValue.Null);
                string? scene = target.IsNull ? null : target.ConvertToString();
                if (string.Equals(scene, "null", StringComparison.OrdinalIgnoreCase)) scene = null;
                SetResult(ConstantValue.Boolean(_impl.Conquest(file, scene, args.TakeOptionalSwitch())));
                break;
            case BuiltInFunction.XBOX360_IsSignin:
                XBOX360_IsSignin(ref args);
                break;
            case BuiltInFunction.XBOX360_Presence:
                XBOX360_Presence(ref args);
                break;
            case BuiltInFunction.XBOX360_Achieved:
                XBOX360_Achieved(ref args);
                break;
            case BuiltInFunction.XBOX360_IsAchieved:
                XBOX360_IsAchieved(ref args);
                break;
            case BuiltInFunction.XBOX360_CheckStorage:
                XBOX360_CheckStorage(ref args);
                break;
            case BuiltInFunction.XBOX360_UserIndex:
                XBOX360_UserIndex(ref args);
                break;
            case BuiltInFunction.XBOX360_CurrentStorage:
                XBOX360_CurrentStorage(ref args);
                break;
            case BuiltInFunction.XBOX360_StorageSize:
                XBOX360_StorageSize(ref args);
                break;
            case BuiltInFunction.XBOX360_ExistContent:
                XBOX360_ExistContent(ref args);
                break;
            case BuiltInFunction.XBOX360_PadTrigger:
                XBOX360_PadTrigger(ref args);
                break;
            case BuiltInFunction.XBOX360_SelectStorage:
                XBOX360_SelectStorage(ref args);
                break;
            case BuiltInFunction.XBOX360_InitUser:
                XBOX360_InitUser();
                break;
            case BuiltInFunction.XBOX360_AwardGameIcon:
                XBOX360_AwardGameIcon();
                break;

            case BuiltInFunction.Exit:
                Exit();
                break;
        }

        ConstantValue? result = _result;
        _result = null;
        return result;
    }

    private void Draw()
    {
        _impl.Draw();
    }

    private void Shake(ref ArgConsumer args)
    {
        EntityQuery query = args.TakeEntityQuery();
        TimeSpan duration = args.TakeTimeSpan();
        _impl.Shake(
            query,
            duration,
            startX: args.TakeCoordinate(),
            startY: args.TakeCoordinate(),
            endX: args.TakeCoordinate(),
            endY: args.TakeCoordinate(),
            freq: args.TakeUInt(),
            args.TakeEaseFunction(),
            args.TakeAnimWaitTimeout(duration)
        );
    }

    private void Reset()
    {
        _impl.Reset();
    }

    private void CreateMovie(ref ArgConsumer args)
    {
        _impl.PlayVideo(
            args.TakeEntityPath(),
            priority: args.TakeInt(),
            x: args.TakeCoordinate(),
            y: args.TakeCoordinate(),
            loop: args.TakeBool(),
            alpha: args.TakeBool(),
            source: args.TakeString()
        );
    }

    private void WaitPlay(ref ArgConsumer args)
    {
        EntityQuery query = args.TakeEntityQuery();
        ConstantValue argument = args.TakeOpt(ConstantValue.Null);
        if (argument.Type == BuiltInType.Numeric && argument.AsNumber() is { } ms && ms >= 0)
            _impl.WaitPlay(query, TimeSpan.FromMilliseconds(ms));
        else
            _impl.WaitPlay(query, argument.Type == BuiltInType.Boolean && argument.AsBool() == true);
    }

    private void Load(ref ArgConsumer args)
    {
        _impl.LoadGame(slot: args.TakeUInt());
    }

    private void AvailableFile(ref ArgConsumer args)
    {
        _result = ConstantValue.Boolean(_impl.FileExists(path: args.TakeString()));
    }

    private void MountSavedata(ref ArgConsumer args)
    {
        _result = ConstantValue.Boolean(_impl.MountSaveData(slot: args.TakeUInt()));
    }

    private void ExistSave(ref ArgConsumer args)
    {
        _result = ConstantValue.Boolean(_impl.SaveExists(slot: args.TakeUInt()));
    }

    private void Save(ref ArgConsumer args)
    {
        _impl.SaveGame(slot: args.TakeUInt());
    }

    private void DeleteSaveFile(ref ArgConsumer args)
    {
        _impl.DeleteSave(slot: args.TakeUInt());
    }

    private void CreateCube(ref ArgConsumer args)
    {
        _impl.CreateCube(
            args.TakeEntityPath(),
            priority: args.TakeInt(),
            args.TakeString(),
            args.TakeString(),
            args.TakeString(),
            args.TakeString(),
            args.TakeString(),
            args.TakeString()
        );
    }

    private void SetVertex(ref ArgConsumer args)
    {
        EntityQuery query = args.TakeEntityQuery();
        NsCoordinate x = vertexAxis(args.Take(), "x");
        NsCoordinate y = vertexAxis(args.Take(), "y");
        _impl.SetVertex(query, x, y);

        NsCoordinate vertexAxis(ConstantValue value, string name)
        {
            try { return NsCoordinate.FromValue(value); }
            catch (ArgumentException)
            {
                // Some scripts contain misspelled pivot labels; preserve only that axis.
                _impl.ReportInvalidArgument("SetVertex", name, value);
                return NsCoordinate.Inherit();
            }
        }
    }

    private void CursorPosition(ref ArgConsumer args)
    {
        short xSlot = args.TakeRef();
        short ySlot = args.TakeRef();
        Vector2 position = _impl.GetCursorPosition();
        Reference(xSlot) = ConstantValue.Number((int)position.X);
        Reference(ySlot) = ConstantValue.Number((int)position.Y);
    }

    private void Position(ref ArgConsumer args)
    {
        EntityQuery query = args.TakeEntityQuery();
        short xSlot = args.TakeRef();
        short ySlot = args.TakeRef();
        Vector2 position = _impl.GetPosition(query);
        Reference(xSlot) = ConstantValue.Number((int)position.X);
        Reference(ySlot) = ConstantValue.Number((int)position.Y);
    }

    private void SetScrollbar(ref ArgConsumer args)
    {
        _impl.SetScrollbar(scrollbar: args.TakeEntityQuery(), parent: args.TakeEntityQuery());
    }

    private void CreateBacklog(ref ArgConsumer args)
    {
        _impl.CreateBacklog(args.TakeEntityPath(), priority: args.TakeInt());
    }

    private void SetBacklog(ref ArgConsumer args)
    {
        string text = args.TakeString();
        args.Take();
        args.Take();
        _impl.SetBacklog(text);
    }

    private void ClearBacklog()
    {
        _impl.ClearBacklog();
    }

    private void MoveCursor(ref ArgConsumer args)
    {
        _impl.MoveCursor(x: args.TakeInt(), y: args.TakeInt());
    }

    private void XBOX360_IsAchieved(ref ArgConsumer args)
    {
        args.TakeInt();
        _result = ConstantValue.True;
    }

    private void Exit()
    {
        _impl.Exit();
    }

    private void SetFont(ref ArgConsumer args)
    {
        _impl.SetFont(
            family: args.TakeString(),
            size: args.TakeUInt(),
            color: args.TakeColor(),
            outlineColor: args.TakeColor(),
            weight: NsFontWeight.From(args.Take()),
            outlineOffset: args.TakeOutlineOffset()
        );
    }

    private void CreateScrollbar(ref ArgConsumer args)
    {
        _impl.CreateScrollbar(
            args.TakeEntityPath(),
            priority: args.TakeInt(),
            x1: args.TakeInt(),
            y1: args.TakeInt(),
            x2: args.TakeInt(),
            y2: args.TakeInt(),
            initialValue: args.TakeRational(),
            scrollDirection: EnumConversions.ToScrollDirection(args.TakeConstant()),
            knobImage: args.TakeString()
        );
    }

    private void ScrollbarValue(ref ArgConsumer args)
    {
        EntityQuery scrollbarEntity = args.TakeEntityQuery();
        SetResult(ConstantValue.Number(_impl.GetScrollbarValue(scrollbarEntity)));
    }

    private void WaitMove(ref ArgConsumer args)
    {
        _impl.WaitMove(args.TakeEntityQuery());
    }

    private void WaitAction(ref ArgConsumer args)
    {
        EntityQuery query = args.TakeEntityQuery();
        // Shipped character-selection helpers use this exact null typo.
        if (args.NextIsString("nulll")) args.Take();
        _impl.WaitAction(query, args.TakeCompletionTimeout());
    }

    private void CreateName(ref ArgConsumer args)
    {
        _impl.CreateEntity(args.TakeEntityPath());
    }

    private void BezierMove(ref ArgConsumer args)
    {
        _impl.BezierMove(
            args.TakeEntityQuery(),
            duration: args.TakeTimeSpan(),
            args.TakeBezierCurve(),
            args.TakeEaseFunction(),
            wait: args.TakeBool()
        );
    }

    private void CreateMask(ref ArgConsumer args)
    {
        _impl.CreateAlphaMask(
            args.TakeEntityPath(),
            priority: args.TakeInt(),
            x: args.TakeCoordinate(),
            y: args.TakeCoordinate(),
            imagePath: args.TakeString(),
            inheritTransform: args.TakeBool()
        );
    }

    private void CreateEffect(ref ArgConsumer args)
    {
        _impl.CreateEffect(
            args.TakeEntityPath(),
            priority: args.TakeInt(),
            x: args.TakeCoordinate(),
            y: args.TakeCoordinate(),
            width: args.TakeUInt(),
            height: args.TakeUInt(),
            effectName: args.TakeString()
        );
    }

    private void CreateFrameAnimation(ref ArgConsumer args)
    {
        EntityPath path = args.TakeEntityPath();
        int priority = args.TakeInt();
        NsCoordinate x = args.TakeCoordinate(), y = args.TakeCoordinate();
        ConstantValue value = args.Take();
        NsArray array = value.Array ?? throw ThrowHelper.ArgumentInvalid("frames");
        var frames = new string[array.Count];
        for (int i = 0; i < frames.Length; i++)
            frames[i] = array.Get(ConstantValue.Number(i)).Scalar.ConvertToString();
        _impl.CreateFrameAnimation(path, priority, x, y, frames, args.TakeInt(), args.TakeString(),
            args.TakeBool(), args.TakeBool(), args.TakeBool());
    }

    private void SetBlur(ref ArgConsumer args)
    {
        EntityQuery query = args.TakeEntityQuery();
        // SetBlur is a trail of transformed copies. SetShade controls the blur filter.
        if (!string.Equals(args.TakeString(), "true", StringComparison.OrdinalIgnoreCase))
        {
            _impl.SetMotionTrail(query, 0, 0, 0, false);
            return;
        }
        if (args.Count < 5) return;
        int count = args.TakeInt(), opacity = args.TakeInt(), interval = args.TakeInt();
        bool behind = args.TakeBool();
        if (count is > 0 and <= 128 && opacity is > 0 and <= 1000 && interval > 0)
            _impl.SetMotionTrail(query, count, opacity, interval, behind);
    }

    private void SetTone(ref ArgConsumer args)
    {
        EntityQuery query = args.TakeEntityQuery();
        ConstantValue value = args.Take();
        switch (value.ConvertToString().ToUpperInvariant())
        {
            case "NULL": _impl.SetTone(query, NsTone.None); break;
            case "MONOCHROME": _impl.SetTone(query, NsTone.Monochrome); break;
            case "SEPIA": _impl.SetTone(query, NsTone.Sepia); break;
            case "NEGAPOSI": _impl.SetTone(query, NsTone.NegaPosi); break;
            case "KITANOBLUE": _impl.SetTone(query, NsTone.KitanoBlue); break;
            default: _impl.ReportInvalidArgument("SetTone", "tone", value); break;
        }
    }

    private void SetShade(ref ArgConsumer args)
    {
        EntityQuery query = args.TakeEntityQuery();
        // The native command hashes the letters, then retains the current shade
        // if the strength is unrecognized (including the shipped NORMAL).
        string strength = args.TakeString();
        int key = 0;
        foreach (char letter in strength) key += char.ToUpperInvariant(letter);
        int passes = key switch
        {
            315 or 592 => 0,
            764 => 1, // EXTRALIGHT
            376 => 2, // LIGHT
            449 => 4, // MEDIUM
            683 => 8, // SEMIHEAVY
            381 => 16, // HEAVY
            769 => 24, // EXTRAHEAVY
            464 => 32, // NOMORE
            _ => -1
        };
        if (passes >= 0) _impl.BoxBlur(query, (uint)passes);
    }

    private void CreateText(ref ArgConsumer args)
    {
        _impl.CreateTextBlock(
            args.TakeEntityPath(),
            priority: args.TakeInt(),
            x: args.TakeCoordinate(),
            y: args.TakeCoordinate(),
            width: args.TakeDimension(),
            height: args.TakeDimension(),
            markup: args.TakeString()
        );
    }

    private void Integer(ref ArgConsumer args)
    {
        ConstantValue value = args.TakeOpt(ConstantValue.Null);
        switch (value.Type)
        {
            case BuiltInType.Numeric:
                value = ConstantValue.Number((int)value.AsNumber()!.Value);
                break;
            //default:
            //    UnexpectedArgType<ConstantValue>(0, BuiltInType.Integer, value.Type);
            //    break;
        }

        SetResult(value);
    }

    private void CreateWindow(ref ArgConsumer args)
    {
        _impl.CreateDialogueBox(
            args.TakeEntityPath(),
            priority: args.TakeInt(),
            x: args.TakeCoordinate(),
            y: args.TakeCoordinate(),
            width: args.TakeUInt(),
            height: args.TakeUInt(),
            inheritTransform: args.TakeBool()
        );
    }

    private void LoadText(ref ArgConsumer args)
    {
        string subroutineName = args.TakeString();
        string boxName = args.TakeString();
        string blockName = args.TakeString().TrimStart('@');
        uint maxWidth = args.TakeUInt();
        uint maxHeight = args.TakeUInt();
        int letterSpacing = args.TakeInt();
        int lineSpacing = args.TakeInt();

        NsxModule module = _impl.DialogueCallerModule ?? _impl.CurrentModule;
        if (!module.TryLookupSubroutineIndex(subroutineName, out int sub))
        {
            module = _impl.CurrentModule;
            if (!module.TryLookupSubroutineIndex(subroutineName, out sub))
            {
                throw new InvalidOperationException($"Dialogue subroutine '{subroutineName}' was not found.");
            }
        }
        int blockIndex = module.GetSubroutineRuntimeInfo(sub).LookupDialogueBlockIndex(blockName);
        var token = new DialogueBlockToken(boxName, blockName, module, sub, blockIndex);
        _impl.LoadDialogueBlock(token, maxWidth, maxHeight, letterSpacing, lineSpacing);
    }

    private void WaitText(ref ArgConsumer args)
    {
        _impl.WaitText(args.TakeEntityQuery(), args.TakeCompletionTimeout() ?? TimeSpan.Zero);
    }

    private void SetVolume(ref ArgConsumer args)
    {
        _impl.SetVolume(
            args.TakeEntityQuery(),
            duration: args.TakeTimeSpan(),
            volume: args.TakeRational()
        );
    }

    private void CreateSound(ref ArgConsumer args)
    {
        _impl.LoadAudio(
            args.TakeEntityPath(),
            kind: args.TakeAudioKind(),
            fileName: args.TakeString()
        );
    }

    private void WaitKey(ref ArgConsumer args)
    {
        if (args.Count > 0)
        {
            TimeSpan timeout = args.TakeTimeSpan();
            _impl.WaitForInput(timeout);
        }
        else
        {
            _impl.WaitForInput();
        }
    }

    private void Wait(ref ArgConsumer args)
    {
        _impl.Wait(args.TakeTimeSpan());
    }

    private void SetLoopPoint(ref ArgConsumer args)
    {
        _impl.SetLoopRegion(
            args.TakeEntityQuery(),
            loopStart: args.TakeTimeSpan(),
            loopEnd: args.TakeTimeSpan()
        );
    }

    private void SetLoop(ref ArgConsumer args)
    {
        _impl.ToggleLooping(
            args.TakeEntityQuery(),
            enable: args.TakeBool()
        );
    }

    private void Zoom(ref ArgConsumer args)
    {
        EntityQuery query = args.TakeEntityQuery();
        TimeSpan duration = args.TakeTimeSpan();
        _impl.Zoom(
            query,
            duration,
            dstScaleX: args.TakeRational(),
            dstScaleY: args.TakeRational(),
            easeFunction: args.TakeEaseFunction(),
            args.TakeAnimWaitTimeout(duration)
        );
    }

    private void Rotate(ref ArgConsumer args)
    {
        EntityQuery query = args.TakeEntityQuery();
        TimeSpan duration = args.TakeTimeSpan();
        _impl.Rotate(
            query,
            duration,
            dstRotationX: args.TakeNumeric(),
            dstRotationY: args.TakeNumeric(),
            dstRotationZ: args.TakeNumeric(),
            args.TakeEaseFunction(),
            args.TakeAnimWaitTimeout(duration)
        );
    }

    private void Move(ref ArgConsumer args)
    {
        EntityQuery query = args.TakeEntityQuery();
        TimeSpan duration = args.TakeTimeSpan();
        NsCoordinate dstX = args.TakeMoveCoordinate();
        NsCoordinate dstY = args.TakeMoveCoordinate();
        NsEaseFunction easeFunction = NsEaseFunction.Linear;
        TimeSpan waitTimeout = TimeSpan.Zero;
        if (args.Count == 6)
        {
            // Some scripts put null (no wait) before the easing constant.
            if (args.AsSpan(4)[1].Type == BuiltInType.BuiltInConstant && args.AsSpan(4)[0].IsNull)
            {
                waitTimeout = args.TakeAnimWaitTimeout(duration);
                easeFunction = args.TakeEaseFunction();
            }
            else
            {
                easeFunction = args.TakeEaseFunction();
                waitTimeout = args.TakeAnimWaitTimeout(duration);
            }
        }
        _impl.Move(
            query,
            duration,
            dstX, dstY,
            easeFunction,
            waitTimeout
        );
    }

    private void Fade(ref ArgConsumer args)
    {
        EntityQuery query = args.TakeEntityQuery();
        if (args.Count == 3)
        {
            _impl.Fade(
                query,
                duration: TimeSpan.Zero,
                dstOpacity: args.TakeRational(),
                NsEaseFunction.Linear,
                TimeSpan.Zero
            );
        }
        else
        {
            TimeSpan duration = args.TakeTimeSpan();
            NsRational dstOpacity = args.TakeRational();
            NsEaseFunction easeFunction = NsEaseFunction.Linear;
            TimeSpan waitTimeout;
            if (args.Count == 4)
            {
                waitTimeout = args.TakeAnimWaitTimeout(duration);
            }
            else
            {

                if (args.AsSpan(0)[^1].AsBuiltInConstant() is null)
                {
                    easeFunction = args.TakeEaseFunction();
                    waitTimeout = args.TakeAnimWaitTimeout(duration);
                }
                else
                {
                    // Sometimes the order is switched.
                    waitTimeout = args.TakeAnimWaitTimeout(duration);
                    easeFunction = args.TakeEaseFunction();
                }
            }

            _impl.Fade(
                query,
                duration,
                dstOpacity,
                easeFunction,
                waitTimeout
            );
        }
    }

    private void DrawTransition(ref ArgConsumer args)
    {
        EntityQuery query = args.TakeEntityQuery();
        TimeSpan duration = args.TakeTimeSpan();
        _impl.BeginTransition(
            query,
            duration,
            srcFadeAmount: args.TakeRational(),
            dstFadeAmount: args.TakeRational(),
            feather: args.TakeRational(),
            args.TakeEaseFunction(),
            maskFileName: args.TakeString(),
            waitTimeout: args.TakeAnimWaitTimeout(duration)
        );
    }

    private void SetAlias(ref ArgConsumer args)
    {
        _impl.SetAlias(args.TakeEntityQuery(), alias: args.TakeEntityAlias());
    }

    private void Request(ref ArgConsumer args)
    {
        _impl.Request(args.TakeEntityQuery(), args.TakeEntityAction());
    }

    private void Delete(ref ArgConsumer args)
    {
        _impl.DestroyEntities(args.TakeEntityQuery());
    }

    private void CreateProcess(ref ArgConsumer args)
    {
        EntityPath entityPath = args.TakeEntityPath();
        args.Skip();
        NsCoordinate x = args.TakeCoordinate();
        NsCoordinate y = args.TakeCoordinate();
        string target = args.TakeString();
        _impl.CreateThread(entityPath, target, x, y);
    }

    private void CreateChoice(ref ArgConsumer args)
    {
        _impl.CreateChoice(args.TakeEntityPath(), args.TakeBool());
    }

    private void SetNextFocus(ref ArgConsumer args)
    {
        _impl.SetNextFocus(
            first: args.TakeEntityQuery(),
            second: args.TakeEntityQuery(),
            args.TakeFocusDirection()
        );
    }

    private void LoadColor(ref ArgConsumer args)
    {
        _impl.LoadColor(
            args.TakeEntityPath(),
            width: args.TakeUInt(),
            height: args.TakeUInt(),
            args.TakeColor()
        );
    }

    private void LoadImage(ref ArgConsumer args)
    {
        _impl.LoadImage(
            args.TakeEntityPath(),
            source: args.TakeString()
        );
    }

    private void CreateColor(ref ArgConsumer args)
    {
        static NsColor takeColor(ref ArgConsumer args)
        {
            // Special case:
            // CreateColor("back05", 100, 0, 0, 1280, 720, null, "Black");
            //                                             ^^^^
            if (args.Count == 8)
            {
                args.Skip();
            }

            return args.TakeColor();
        }

        _impl.CreateRectangle(
            args.TakeEntityPath(),
            priority: args.TakePriority(),
            x: args.TakeCoordinate(),
            y: args.TakeCoordinate(),
            width: args.TakeUInt(),
            height: args.TakeUInt(),
            color: takeColor(ref args)
        );
    }

    private void CreateTexture(ref ArgConsumer args)
    {
        EntityPath entityPath = args.TakeEntityPath();
        int priority = args.TakeInt();
        NsCoordinate x = args.TakeCoordinate();
        NsCoordinate y = args.TakeCoordinate();

        ConstantValue arg4 = args.TakeOpt(ConstantValue.Null);
        string fileOrEntityName = arg4.Type switch
        {
            BuiltInType.String => arg4.AsString()!,
            BuiltInType.BuiltInConstant => arg4.ConvertToString(),
            _ => args.UnexpectedType<string>(arg4.Type)
        };

        _impl.CreateSprite(entityPath, priority, x, y, fileOrEntityName);
    }

    private void CreateClipTexture(ref ArgConsumer args)
    {
        _impl.CreateSpriteEx(
            args.TakeEntityPath(),
            priority: args.TakeInt(),
            x: args.TakeCoordinate(),
            y: args.TakeCoordinate(),
            srcX: args.TakeUInt(),
            srcY: args.TakeUInt(),
            width: args.TakeUInt(),
            height: args.TakeUInt(),
            source: args.TakeString()
        );
    }

    private void Time()
    {
        SetResult(ConstantValue.Number(_impl.GetSecondsElapsed()));
    }

    private void DateTime(ref ArgConsumer args)
    {
        short yearSlot = args.TakeRef();
        short monthSlot = args.TakeRef();
        short daySlot = args.TakeRef();
        short hourSlot = args.TakeRef();
        short minuteSlot = args.TakeRef();
        short secondSlot = args.TakeRef();
        DateTime now = _impl.GetDateTime();
        Reference(yearSlot) = ConstantValue.Number(now.Year);
        Reference(monthSlot) = ConstantValue.Number(now.Month);
        Reference(daySlot) = ConstantValue.Number(now.Day);
        Reference(hourSlot) = ConstantValue.Number(now.Hour);
        Reference(minuteSlot) = ConstantValue.Number(now.Minute);
        Reference(secondSlot) = ConstantValue.Number(now.Second);
    }

    private void String(ref ArgConsumer args)
    {
        string format = args.TakeString();
        var list = new List<object>();
        foreach (ref readonly ConstantValue arg in args.AsSpan(1))
        {
            float? num = arg.AsNumber();
            if (num is not null)
            {
                list.Add(num.Value);
            }
            else
            {
                list.Add(arg.ConvertToString());
            }
        }

        SetResult(_impl.FormatString(format, list.ToArray()));
    }

    private void ModuleFileName()
    {
        SetResult(ConstantValue.String(_impl.GetCurrentModuleName()));
    }

    private void Platform()
    {
        SetResult(ConstantValue.Number(_impl.GetPlatformId()));
    }

    private void SoundAmplitude(ref ArgConsumer args)
    {
        string something = args.TakeString();
        string characterName = args.TakeString();
        SetResult(ConstantValue.Number(_impl.GetSoundAmplitude(characterName)));
    }

    private void Random(ref ArgConsumer args)
    {
        int max = args.TakeInt();
        SetResult(ConstantValue.Number(_impl.GetRandomNumber(max)));
    }

    private void ImageHorizon(ref ArgConsumer args)
    {
        EntityQuery query = args.TakeEntityQuery();
        SetResult(ConstantValue.Number(_impl.GetWidth(query)));
    }

    private void ImageVertical(ref ArgConsumer args)
    {
        EntityQuery query = args.TakeEntityQuery();
        SetResult(ConstantValue.Number(_impl.GetHeight(query)));
    }

    private void RemainTime(ref ArgConsumer args)
    {
        EntityQuery query = args.TakeEntityQuery();
        SetResult(ConstantValue.Number(_impl.GetTimeRemaining(query)));
    }

    private void PassageTime(ref ArgConsumer args)
    {
        EntityQuery query = args.TakeEntityQuery();
        SetResult(ConstantValue.Number(_impl.GetTimeElapsed(query)));
    }

    private void DurationTime(ref ArgConsumer args)
    {
        EntityQuery query = args.TakeEntityQuery();
        SetResult(ConstantValue.Number(_impl.GetMediaDuration(query)));
    }

    private void XBOX360_AwardGameIcon()
    {
    }

    private void XBOX360_InitUser()
    {
    }

    private void XBOX360_SelectStorage(ref ArgConsumer args)
    {
        int storage = args.TakeInt();
        _result = ConstantValue.True;
    }

    private void XBOX360_PadTrigger(ref ArgConsumer args)
    {
        XboxTrigger trigger = args.TakeInt() switch
        {
            0 => XboxTrigger.Left,
            1 => XboxTrigger.Right,
            _ => XboxTrigger.Unknown
        };
        _result = ConstantValue.Number(_impl.X360_GetTriggerAxis(trigger));
    }

    private void XBOX360_ExistContent(ref ArgConsumer args)
    {
        _result = ConstantValue.Boolean(_impl.X360_UserDataExists());
    }

    private void XBOX360_StorageSize(ref ArgConsumer args)
    {
        _result = ConstantValue.Number(int.MaxValue);
    }

    private void XBOX360_CurrentStorage(ref ArgConsumer args)
    {
        _result = ConstantValue.Number(0);
    }

    private void XBOX360_UserIndex(ref ArgConsumer args)
    {
        _result = ConstantValue.Number(0);
    }

    private void XBOX360_CheckStorage(ref ArgConsumer args)
    {
        _result = ConstantValue.Boolean(_impl.X360_CheckStorage());
    }

    private void XBOX360_Achieved(ref ArgConsumer args)
    {
        int unk = args.TakeInt();
    }

    private void XBOX360_Presence(ref ArgConsumer args)
    {
        int unk = args.TakeInt();
    }

    private void XBOX360_IsSignin(ref ArgConsumer args)
    {
        _result = ConstantValue.Boolean(_impl.X360_IsSignedIn());
    }

    private void Fail()
    {
        throw new NotImplementedException();
    }

    private void AssertEqual(ref ArgConsumer args)
    {
        _impl.AssertTrue(args.Take().Equals(args.Take()));
    }

    private void Assert(ref ArgConsumer args)
    {
        _impl.AssertTrue(args.TakeBool());
    }

    private void Log(ref ArgConsumer args)
    {
    }

    private ref struct ArgConsumer
    {
        private readonly ReadOnlySpan<ConstantValue> _args;
        private int _pos;

        public ArgConsumer(ReadOnlySpan<ConstantValue> args)
        {
            _args = args;
            _pos = 0;
        }

        private static TimeSpan Time(float ms) => TimeSpan.FromMilliseconds(ms);

        public int Count => _args.Length;

        public ReadOnlySpan<ConstantValue> AsSpan(int start) => _args.Slice(start);
        public void Skip() => _pos++;

        public ConstantValue Take()
        {
            return _pos < _args.Length
                ? _args[_pos++]
                : throw new InvalidOperationException("Argument not provided.");
        }

        public ConstantValue TakeOpt(scoped in ConstantValue defaultValue)
        {
            return _pos < _args.Length
                ? _args[_pos++]
                : defaultValue;
        }

        public EntityPath TakeEntityPath() => EntityPath.Parse(TakeString());
        public EntityAlias TakeEntityAlias() => EntityAlias.Parse(TakeString());
        public EntityQuery TakeEntityQuery() => EntityQuery.TryParse(TakeString()) ?? default;

        public string TakeString()
        {
            ConstantValue arg = TakeOpt(ConstantValue.EmptyString);
            return arg.IsString ? arg.AsString()! : arg.ConvertToString();
        }

        public uint TakeUInt()
        {
            int value = TakeInt();
            Debug.Assert(value >= 0);
            return (uint)value;
        }

        public int TakeInt()
        {
            ConstantValue arg = Take();
            return arg.Type switch
            {
                BuiltInType.Numeric => (int)arg.AsNumber()!.Value,
                BuiltInType.String when int.TryParse(arg.AsString()!, out int val) => val,
                BuiltInType.Null => 0,
                _ => UnexpectedType<int>(arg.Type)
            };
        }

        public int TakePriority()
        {
            if (_pos >= _args.Length || !_args[_pos].IsString) return TakeInt();
            ConstantValue arg = Take();
            ReadOnlySpan<char> text = arg.AsString().AsSpan().TrimStart();
            int digitsStart = text.Length > 0 && text[0] is '+' or '-' ? 1 : 0;
            int end = digitsStart;
            while (end < text.Length && text[end] is >= '0' and <= '9') end++;
            // Native CreateColor reads priority with atol, including a shipped 20000i token.
            // Keep this conversion local and reject missing digits or overflow.
            return end > digitsStart && int.TryParse(text[..end], NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out int value)
                ? value
                : UnexpectedType<int>(arg.Type);
        }

        public bool NextIsString(string text)
            => _pos < _args.Length && _args[_pos].AsString() == text;

        public TimeSpan TakeTimeSpan()
        {
            ConstantValue val = TakeOpt(ConstantValue.Number(0));
            float num = val.Type switch
            {
                BuiltInType.Numeric or BuiltInType.Boolean => val.AsNumber()!.Value,
                BuiltInType.String => int.Parse(val.AsString()!),
                BuiltInType.Null => 0,
                _ => UnexpectedType<int>(val.Type)
            };
            return Time(num);
        }

        public TimeSpan? TakeCompletionTimeout()
        {
            ConstantValue value = TakeOpt(ConstantValue.Null);
            if (value.IsNull || (value.Type == BuiltInType.Boolean && value.AsBool() == true)) return null;
            string? text = value.AsString();
            if (string.Equals(text, "true", StringComparison.OrdinalIgnoreCase)
                || string.Equals(text, "null", StringComparison.OrdinalIgnoreCase)) return null;
            int milliseconds = text is null ? (int)(value.AsNumber() ?? 0)
                : int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : 0;
            return milliseconds == -1 ? null : TimeSpan.FromMilliseconds(unchecked((uint)milliseconds));
        }

        public bool? TakeOptionalSwitch()
        {
            ConstantValue value = TakeOpt(ConstantValue.Null);
            if (value.IsNull) return null;
            if (value.IsString)
            {
                string text = value.AsString()!;
                if (text.Length == 0 || text.Equals("null", StringComparison.OrdinalIgnoreCase)) return null;
                return text.Equals("true", StringComparison.OrdinalIgnoreCase);
            }
            return value.AsBool() ?? UnexpectedType<bool>(value.Type);
        }

        public bool TakeBool()
        {
            ConstantValue arg = TakeOpt(ConstantValue.False);
            return arg.IsNull ? false : arg.AsBool() ?? UnexpectedType<bool>(arg.Type);
        }

        public NsColor TakeColor()
        {
            ConstantValue val = TakeOpt(ConstantValue.Null);
            return val.Type switch
            {
                BuiltInType.String => NsColor.FromString(val.AsString()!),
                BuiltInType.Numeric => NsColor.FromRgb((int)val.AsNumber()!.Value),
                BuiltInType.BuiltInConstant => NsColor.FromConstant(val.AsBuiltInConstant()!.Value),
                _ => UnexpectedType<NsColor>(val.Type)
            };
        }

        public NsCoordinate TakeMoveCoordinate()
        {
            ConstantValue arg = TakeOpt(ConstantValue.Number(0));
            if (arg.AsString() is not { } text) return NsCoordinate.FromValue(arg);
            try { return NsCoordinate.FromValue(arg); }
            catch (ArgumentException)
            {
                // Native Move uses atol for unresolved coordinate strings; it does not correct pivot spellings.
                bool relative = text.StartsWith('@');
                ReadOnlySpan<char> number = (relative ? text.AsSpan(1) : text.AsSpan()).TrimStart();
                int digitsStart = number.Length > 0 && number[0] is '+' or '-' ? 1 : 0;
                int end = digitsStart;
                while (end < number.Length && number[end] is >= '0' and <= '9') end++;
                int value = 0;
                if (end > digitsStart && !int.TryParse(number[..end], NumberStyles.AllowLeadingSign,
                    CultureInfo.InvariantCulture, out value)) return UnexpectedType<NsCoordinate>(arg.Type);
                return NsCoordinate.FromValue(relative ? ConstantValue.Delta(value) : ConstantValue.Number(value));
            }
        }

        public NsCoordinate TakeCoordinate()
        {
            ConstantValue val = TakeOpt(ConstantValue.Number(0));
            NsCoordinate? ret = NsCoordinate.FromValue(val);
            return ret ?? UnexpectedType<NsCoordinate>(val.Type);
        }

        public NsTextDimension TakeDimension()
        {
            ConstantValue val = TakeOpt(ConstantValue.Number(0));
            return val.Type switch
            {
                BuiltInType.Numeric
                    => NsTextDimension.WithValue((int)val.AsNumber()!.Value),
                BuiltInType.BuiltInConstant
                    => NsTextDimension.FromConstant(val.AsBuiltInConstant()!.Value),
                _ => UnexpectedType<NsTextDimension>(val.Type)
            };
        }

        public NsEaseFunction TakeEaseFunction()
        {
            ConstantValue val = TakeOpt(ConstantValue.Null);
            return val.Type switch
            {
                BuiltInType.BuiltInConstant
                    => EnumConversions.ToEaseFunction(val.AsBuiltInConstant()!.Value),
                BuiltInType.Null => NsEaseFunction.Linear,
                BuiltInType.String when val.AsString() is "nul" or "nulll" => NsEaseFunction.Linear,
                // Native easing selects its linear default for an unset numeric variable (zero).
                BuiltInType.Numeric when val.AsNumber() == 0 => NsEaseFunction.Linear,
                _ => UnexpectedType<NsEaseFunction>(val.Type)
            };
        }

        public NsAudioKind TakeAudioKind()
        {
            ConstantValue val = TakeOpt(ConstantValue.Null);
            return val.Type == BuiltInType.BuiltInConstant
                ? EnumConversions.ToAudioKind(val.AsBuiltInConstant()!.Value)
                : UnexpectedType<NsAudioKind>(val.Type);
        }

        public NsEntityAction TakeEntityAction()
        {
            ConstantValue val = TakeOpt(ConstantValue.Null);
            if (val.Type == BuiltInType.BuiltInConstant)
                return EnumConversions.ToEntityAction(val.AsBuiltInConstant()!.Value);
            if (val.Type == BuiltInType.String &&
                WellKnownSymbols.LookupBuiltInConstant(val.AsString()!) is { } constant)
                return EnumConversions.ToEntityAction(constant);
            return UnexpectedType<NsEntityAction>(val.Type);
        }

        public NsOutlineOffset TakeOutlineOffset()
        {
            ConstantValue val = Take();
            return val.Type switch
            {
                BuiltInType.BuiltInConstant
                    => EnumConversions.ToOutlineOffset(val.AsBuiltInConstant()!.Value),
                BuiltInType.Null => NsOutlineOffset.Unspecified,
                _ => UnexpectedType<NsOutlineOffset>(val.Type)
            };
        }

        public NsRational TakeRational(float denominator = 1000.0f)
        {
            if (_pos < _args.Length && _args[_pos].AsDeltaNumber() is { } delta)
            {
                _pos++;
                return new NsRational(delta, denominator, isDelta: true);
            }
            return new(TakeInt(), denominator);
        }

        public NsNumeric TakeNumeric()
        {
            ConstantValue val = Take();
            return val.Type switch
            {
                BuiltInType.Numeric => new NsNumeric(val.AsNumber()!.Value, isDelta: false),
                BuiltInType.DeltaNumeric => new NsNumeric(val.AsDeltaNumber()!.Value, isDelta: true),
                _ => UnexpectedType<NsNumeric>(val.Type)
            };
        }

        public TimeSpan TakeAnimWaitTimeout(TimeSpan animDuration)
        {
            ConstantValue val = Take();
            return (val.Type, val.AsNumber()) switch
            {
                (BuiltInType.Numeric or BuiltInType.Boolean, { } timeout) =>
                    (int)timeout == 1 ? animDuration : TimeSpan.FromMilliseconds(timeout),
                (BuiltInType.Null, _) => TimeSpan.FromSeconds(0),
                (BuiltInType.String, _) when val.AsString() == "faslse" => TimeSpan.Zero,
                _ => UnexpectedType<TimeSpan>(val.Type)
            };
        }

        public BuiltInConstant TakeConstant()
        {
            ConstantValue val = TakeOpt(ConstantValue.Null);
            return val.Type == BuiltInType.BuiltInConstant
                ? val.AsBuiltInConstant()!.Value
                : UnexpectedType<BuiltInConstant>(val.Type);
        }

        public CompositeBezier TakeBezierCurve()
        {
            ConstantValue val = TakeOpt(ConstantValue.Null);
            return val.Type == BuiltInType.BezierCurve
                ? val.AsBezierCurve()!.Value
                : UnexpectedType<CompositeBezier>(val.Type);
        }

        public T UnexpectedType<T>(BuiltInType type)
            => throw new NsxCallDispatchException(_pos - 1, type);

        public NsFocusDirection TakeFocusDirection()
        {
            ConstantValue val = Take();
            return val.Type == BuiltInType.BuiltInConstant
                ? EnumConversions.ToFocusDirection(val.AsBuiltInConstant()!.Value)
                : UnexpectedType<NsFocusDirection>(val.Type);
        }

        public short TakeRef()
        {
            ConstantValue val = Take();
            return val.GetSlotInfo(out short slot)
                ? slot
                : throw new Exception("ConstantValue doesn't contain slot information. TODO: better error handling");
        }
    }
}
