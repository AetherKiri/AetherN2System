using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using MessagePack;
using NitroSharp.NsScript;
using NitroSharp.NsScript.Compiler;
using NitroSharp.NsScript.VM;
using NitroSharp.Saving;
using NitroSharp.Text;
using Xunit;

namespace NitroSharp.Tests;

public sealed class SaveThreadTests
{
    [Fact]
    public void AColdLoadRestoresEachQuotedTargetAfterNestedCalls()
    {
        using var script = new Script("""
            chapter main { Capture("outer"); }
            function Capture("target") {
                if ("target" == "outer") {
                    Capture("inner");
                    assert("target" == "outer");
                } else {
                    $target = "temporary";
                    assert("target" == "inner");
                }
            }
            """);
        var vm = script.CreateVm();
        var state = vm.CreateThread("test", "main")!.Value;
        var builtins = new TestBuiltins();
        for (int tick = 0; tick < 50 && builtins.Assertions == 0; tick++) vm.Tick(ref state, builtins);
        Assert.Equal(1, builtins.Assertions);
        using var bytes = new MemoryStream();
        using (var writer = new BinaryWriter(bytes, Encoding.UTF8, leaveOpen: true)) vm.WriteThreadState(writer, state);
        var restored = script.CreateVm();
        RestoreGlobals(restored, SaveGlobals(vm));
        bytes.Position = 0;
        using var reader = new BinaryReader(bytes);
        var copy = restored.ReadThreadState(reader);
        Assert.Equal(bytes.Length, bytes.Position);
        for (int tick = 0; tick < 50 && !copy.DoneExecuting; tick++) restored.Tick(ref copy, builtins);
        Assert.True(copy.DoneExecuting);
        Assert.Equal(2, builtins.Assertions);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void SaveMadeBeforeNewCallsResumesAfterTheSameCall(bool legacyMedia, bool legacyProgress)
    {
        const string source = """
            chapter main {
                MoviePlay("first", true);
                LockVideo(true);
                $previous = Conquest("test.nss", "main", null);
                assert(true);
                LockVideo(false);
                DrawEffect("actor", 500, "LowWave", 0, 100, null);
                MoviePlay("second", false);
                assert(true);
            }
            """;
        using var oldScript = new Script(source, legacyMedia: legacyMedia, legacyProgress: legacyProgress);
        var oldVm = oldScript.CreateVm();
        var state = oldVm.CreateThread("test", "main")!.Value;
        var before = new TestBuiltins();
        for (int tick = 0; tick < 20 && before.Assertions == 0; tick++)
            oldVm.Tick(ref state, before);
        Assert.Equal(1, before.Assertions);
        using var bytes = new MemoryStream();
        using (var writer = new BinaryWriter(bytes, Encoding.UTF8, leaveOpen: true))
            oldVm.WriteThreadState(writer, state);

        using var newScript = new Script(source);
        var newVm = newScript.CreateVm();
        bytes.Position = 0;
        using var reader = new BinaryReader(bytes);
        state = newVm.ReadThreadState(reader);
        var after = new TestBuiltins();
        for (int tick = 0; tick < 20 && !state.DoneExecuting; tick++)
            newVm.Tick(ref state, after);
        Assert.True(state.DoneExecuting);
        Assert.Equal(1, after.Assertions);
        Assert.Equal(new[] { "LowWave", "second" }, after.Media);
        Assert.Equal(new[] { false }, after.VideoLocks);
    }

    [Fact]
    public void ConquestReadsUnloadedSourcesAndDistinguishesFalseFromNull()
    {
        const string source = """
            chapter main {
                LockVideo(true);
                XBOX360_LockVideo(false);
                assert(!Conquest("nss/other.nss", "first", null));
                assert(!Conquest("file:nss/other.nss", "first", true));
                assert(Conquest("other", "first", null));
                assert(!Conquest("other", "second", null));
                assert(Conquest("NSS/OTHER.NSS", "first", "NULL"));
                assert(Conquest("other", "first", false));
                assert(!Conquest("other", "first", null));
                assert(Conquest("other", null, true));
                assert(Conquest("other", "second", null));
                assert(!Conquest("other", "missing", true));
                assert(!Conquest("missing.nss", null, true));
                assert(!Conquest("../other.nss", null, true));
                assert(Conquest("other", null, false));
                assert(!Conquest("other", "second", null));
            }
            """;
        using var script = new Script(source, new() { ["other.nss"] = "scene first { } scene second { }" });
        var vm = script.CreateVm();
        var state = vm.CreateThread("test", "main")!.Value;
        var builtins = new TestBuiltins { History = script.OpenHistory() };
        for (int i = 0; i < 100 && !state.DoneExecuting; i++) vm.Tick(ref state, builtins);
        Assert.True(state.DoneExecuting);
        Assert.Equal(14, builtins.Assertions);
        Assert.Equal(new[] { true, false }, builtins.VideoLocks);
        Assert.True(script.OpenHistory().Conquest("test", [new("main", [])], "main", null));
    }

    [Fact]
    public void ScriptReadHistoryPreservesPartialRoutesAndPersistsExplicitClears()
    {
        using var script = new Script("chapter main { }");
        var history = script.OpenHistory();
        ScriptRoutine[] routes = [new("left", ["a", "b"]), new("right", ["a"]), new("empty", [])];
        string first = ScriptReadHistory.Key("test", "left", "a");
        string second = ScriptReadHistory.Key("test", "left", "b");
        history.MarkRead(first);
        Assert.False(history.Conquest("test", routes, "left", null));
        Assert.False(history.HasRead(second));
        history.MarkRead(second);
        Assert.True(history.Conquest("test", routes, "left", null));
        Assert.False(history.Conquest("test", routes, "right", true));
        history.CompleteTextlessRoutine("test", "empty");
        Assert.True(script.OpenHistory().Conquest("test", routes, null, null));
        Assert.True(history.Conquest("test", routes, "left", false));
        Assert.False(script.OpenHistory().HasRead(first));
        Assert.True(script.OpenHistory().Conquest("test", routes, "right", null));
        Assert.True(history.Conquest("test", routes, null, false));
        Assert.False(script.OpenHistory().Conquest("test", routes, "empty", null));
        history.CompleteTextlessRoutine("test", "empty");
        Assert.True(script.OpenHistory().Conquest("test", routes, "empty", null));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(8)]
    public void RestoredVmContinuesPartialExpressionAndOutputReferences(int instructions)
    {
        using var script = new Script("""
            chapter main {
                CursorPosition($x, #y);
                assert($x == 12);
                assert(#y == 34);
                helper();
                assert($after == 9);
            }
            function helper() { $after = 9; }
            """);
        var original = script.CreateVm();
        var state = original.CreateThread("test", "main")!.Value;
        var builtins = new TestBuiltins();
        original.InstructionBudget = instructions;
        original.Tick(ref state, builtins);
        byte[] globals = SaveGlobals(original);
        using var bytes = new MemoryStream();
        using (var writer = new BinaryWriter(bytes, Encoding.UTF8, leaveOpen: true)) original.WriteThreadState(writer, state);
        var restored = script.CreateVm();
        RestoreGlobals(restored, globals);
        bytes.Position = 0;
        using var reader = new BinaryReader(bytes, Encoding.UTF8, leaveOpen: true);
        state = restored.ReadThreadState(reader);
        Assert.Equal(bytes.Length, bytes.Position);
        for (int i = 0; i < 100 && !state.DoneExecuting; i++) restored.Tick(ref state, builtins);
        Assert.True(state.DoneExecuting);
        Assert.Equal(3, builtins.Assertions);
    }

    [Fact]
    public void EveryArrayInstructionCheckpointRestoresCanonicalNestedAndAliasedNodes()
    {
        using var script = new Script("""
            chapter main {
                Array($rows, "first", "second");
                AssocArray($rows, "first", "second");
                Array($rows[first], 10, 20);
                $alias = $rows;
                $child = $rows[first];
                Array($rows, "updated", "second");
                Array($rows[0], 30, 40);
                $child = $rows[0];
                $alias[0][1] += 2;
                $child[0] = 31;
                assert($rows[0][0] == 31);
                assert($rows[0][1] == 42);
                Array($child, 50, 60);
                assert($rows[0][1] == 60);
            }
            """);
        var vm = script.CreateVm();
        var state = vm.CreateThread("test", "main")!.Value;
        var originalBuiltins = new TestBuiltins();
        vm.InstructionBudget = 1;
        int checkpoints = 0;
        while (!state.DoneExecuting && checkpoints++ < 300)
        {
            vm.Tick(ref state, originalBuiltins);
            byte[] globals = SaveGlobals(vm);
            using var bytes = new MemoryStream();
            using (var writer = new BinaryWriter(bytes, Encoding.UTF8, leaveOpen: true)) vm.WriteThreadState(writer, state);
            var restored = script.CreateVm();
            RestoreGlobals(restored, globals);
            bytes.Position = 0;
            using var reader = new BinaryReader(bytes, Encoding.UTF8, leaveOpen: true);
            var copy = restored.ReadThreadState(reader);
            var builtins = new TestBuiltins();
            for (int i = 0; i < 300 && !copy.DoneExecuting; i++) restored.Tick(ref copy, builtins);
            Assert.True(copy.DoneExecuting, $"Checkpoint {checkpoints} did not terminate.");
        }
        Assert.True(state.DoneExecuting);
        Assert.Equal(3, originalBuiltins.Assertions);
        Assert.True(checkpoints > 20);
    }

    [Fact]
    public void ScopedSceneRoundtripRetainsTheCallersInheritedFunctions()
    {
        using var script = new Script("""
            chapter main {
                $target = "episode.nss->entry";
                call_scene $target;
                assert($seen == 7);
            }
            function SharedHelper() { $seen = 7; }
            """, new Dictionary<string, string> { ["episode.nss"] = "scene entry { #scoped_flag = true; SharedHelper(); }" });
        var vm = script.CreateVm();
        var state = vm.CreateThread("test", "main")!.Value;
        var builtins = new TestBuiltins();
        for (int i = 0; i < 20 && state.CurrentFrame.Module.SourceScopes.Length == 0; i++) vm.Tick(ref state, builtins);
        Assert.NotEmpty(state.CurrentFrame.Module.SourceScopes);
        byte[] globals = SaveGlobals(vm);
        using var bytes = new MemoryStream();
        using (var writer = new BinaryWriter(bytes, Encoding.UTF8, leaveOpen: true)) vm.WriteThreadState(writer, state);
        var restored = script.CreateVm();
        restored.SetHostFlag("new_dynamic_flag", ConstantValue.True);
        RestoreGlobals(restored, globals);
        bytes.Position = 0;
        using var reader = new BinaryReader(bytes, Encoding.UTF8, leaveOpen: true);
        state = restored.ReadThreadState(reader);
        Assert.NotEqual(vm.GlobalsLookup.Flags["scoped_flag"], restored.GlobalsLookup.Flags["scoped_flag"]);
        for (int i = 0; i < 100 && !state.DoneExecuting; i++) restored.Tick(ref state, builtins);
        Assert.True(state.DoneExecuting);
        Assert.Equal(1, builtins.Assertions);
    }

    [Fact]
    public void VmRoundtripRetainsBoundedFramesScopesAndNamedReferenceSlots()
    {
        using var script = new Script("chapter main { Wait(1); }");
        var vm = script.CreateVm();
        vm.SetHostFlag("dynamic-reference", ConstantValue.Number(42));
        var state = vm.CreateThread("test", "main")!.Value;
        state.CurrentFrame.EndPosition = state.CurrentFrame.ProgramCounter;
        state.CurrentFrame.HasCallScope = true;
        state.SelectResult = true;
        int slot = vm.GlobalsLookup.Flags["dynamic-reference"];
        state.EvalStack.Push(ConstantValue.Number(42).WithSlot((short)(-slot - 2)));
        using var bytes = new MemoryStream();
        using (var writer = new BinaryWriter(bytes, Encoding.UTF8, leaveOpen: true)) vm.WriteThreadState(writer, state);
        var restored = script.CreateVm();
        restored.SetHostFlag("different-dynamic-flag", ConstantValue.True);
        bytes.Position = 0;
        using var reader = new BinaryReader(bytes, Encoding.UTF8, leaveOpen: true);
        var copy = restored.ReadThreadState(reader);
        Assert.True(copy.SelectResult);
        Assert.True(copy.EvalStack.Peek().GetSlotInfo(out short restoredSlot));
        Assert.Equal(-restored.GlobalsLookup.Flags["dynamic-reference"] - 2, restoredSlot);
        Assert.Equal(42, copy.EvalStack.Peek().AsNumber());
        var builtins = new TestBuiltins();
        restored.Tick(ref copy, builtins);
        Assert.True(copy.DoneExecuting);
        Assert.Equal(1, builtins.ScopeExits);
    }

    [Fact]
    public void ThreadRoundtripRebindsWaitAndCallScopeReferencesAndPreservesRemainingTime()
    {
        using var script = new Script("chapter main { }");
        var vm = script.CreateVm();
        var process = new Process(EntityName.Parse("process"), null, new FontSettings());
        var thread = new Thread(EntityName.Parse("main"), process, vm.CreateThread("test", "main")!.Value, true);
        var world = new World(process, thread);
        thread.EnterCallScope();
        Entity scope = thread.EntityContext;
        var target = world.AddEntity(new Thread(EntityName.Parse("target"), scope, vm.CreateThread("test", "main")!.Value, false));
        thread.Wait(new Thread.WaitOperation(Thread.WaitCondition.EntityActionCompleted, EntityQuery.Parse("*"), TimeSpan.FromSeconds(12))
        {
            ActionTargets = [target], AllowMovieSkip = true
        });
        thread.Request(NsEntityAction.Pause);
        Entity[] entities = [scope, target];
        using var bytes = new MemoryStream();
        using (var writer = new BinaryWriter(bytes, Encoding.UTF8, leaveOpen: true))
            thread.WriteSave(writer, vm, entity => Array.IndexOf(entities, entity), TimeSpan.FromSeconds(10));
        bytes.Position = 0;
        using var reader = new BinaryReader(bytes, Encoding.UTF8, leaveOpen: true);
        var copy = Thread.ReadSave(EntityName.Parse("copy"), process, reader, vm, TimeSpan.FromSeconds(30), new SaveDialoguePositions(), out var resolve);
        resolve(entities);
        Assert.Same(scope, copy.EntityContext);
        Assert.Equal(0, copy.AdvanceScript(vm, new TestBuiltins()));
        using var savedAgain = new MemoryStream();
        using (var writer = new BinaryWriter(savedAgain, Encoding.UTF8, leaveOpen: true))
            copy.WriteSave(writer, vm, entity => Array.IndexOf(entities, entity), TimeSpan.FromSeconds(30));
        Assert.Equal(bytes.ToArray(), savedAgain.ToArray());
        world.DisposeAll();
    }

    [Fact]
    public void RestoreGlobalsClearsValuesCreatedAfterTheSnapshot()
    {
        using var script = new Script("chapter main { }");
        var vm = script.CreateVm();
        byte[] saved = SaveGlobals(vm);
        vm.RestoreVariables(new GlobalsDump { Globals = [("later-variable", ConstantValue.Number(9))] });
        vm.SetHostFlag("later-flag", ConstantValue.True);
        RestoreGlobals(vm, saved);
        Assert.Equal(BuiltInType.Uninitialized, vm.GetHostVariable("later-variable").Type);
        Assert.Equal(BuiltInType.Uninitialized, vm.GetHostFlag("later-flag").Type);
    }

    [Fact]
    public void VmRejectsOffsetsWhenTheSavedSourceChanges()
    {
        using var script = new Script("chapter main { Wait(1); }");
        var vm = script.CreateVm();
        var state = vm.CreateThread("test", "main")!.Value;
        using var bytes = new MemoryStream();
        using (var writer = new BinaryWriter(bytes, Encoding.UTF8, leaveOpen: true)) vm.WriteThreadState(writer, state);
        script.ReplaceSource("chapter main { Wait(7); }");
        bytes.Position = 0;
        using var reader = new BinaryReader(bytes, Encoding.UTF8, leaveOpen: true);
        Assert.Throws<InvalidDataException>(() => script.CreateVm().ReadThreadState(reader));
    }

    [Fact]
    public void LegacyThreadRejectsOffsetsShiftedByASkippedWideDispatch()
    {
        string labels = string.Join(", ", Enumerable.Range(0, 256));
        using var script = new Script($$"""
            chapter main {
                $run = false;
                if ($run) { Array($items, {{labels}}); }
                $value = 42;
                assert($value == 42);
            }
            """);
        var vm = script.CreateVm();
        var state = vm.CreateThread("test", "main")!.Value;
        using (BinaryReader beforeBranch = LegacyThreadReader(vm, state))
        {
            var restored = script.CreateVm();
            var copy = restored.ReadThreadState(beforeBranch);
            var builtins = new TestBuiltins();
            for (int i = 0; i < 20 && !copy.DoneExecuting; i++) restored.Tick(ref copy, builtins);
            Assert.True(copy.DoneExecuting);
            Assert.Equal(1, builtins.Assertions);
        }

        var originalBuiltins = new TestBuiltins();
        for (int i = 0; i < 20 && originalBuiltins.Assertions == 0; i++) vm.Tick(ref state, originalBuiltins);
        Assert.Equal(1, originalBuiltins.Assertions);
        // Format 2 used a one-byte shorter dispatch for the skipped Array call.
        state.CurrentFrame.ProgramCounter--;
        using BinaryReader afterBranch = LegacyThreadReader(vm, state);
        var error = Assert.Throws<InvalidDataException>(() => script.CreateVm().ReadThreadState(afterBranch));
        Assert.Contains("older save cannot verify the bytecode position", error.Message);
    }

    [Fact]
    public void VersionOneThreadRemapsTheResumePositionAndBoundPastNamedChapters()
    {
        using var script = new Script("""
            chapter main {
                $run = false;
                if ($run) {
                    call_chapter extra.nss->entry;
                    call_chapter extra.nss->entry;
                }
                assert(1 == 1);
                $value = 42;
                assert($value == 42);
                $value = 0;
            }
            """, new Dictionary<string, string> { ["extra.nss"] = "chapter entry { $value = 100; }" });
        var vm = script.CreateVm();
        var state = vm.CreateThread("test", "main")!.Value;
        var builtins = new TestBuiltins();
        for (int i = 0; i < 20 && builtins.Assertions == 0; i++) vm.Tick(ref state, builtins);
        Assert.Equal(1, builtins.Assertions);
        int resumePosition = state.CurrentFrame.ProgramCounter;

        var original = vm.CreateThread("test", "main")!.Value;
        for (int i = 0; i < 20 && builtins.Assertions < 3; i++) vm.Tick(ref original, builtins);
        Assert.Equal(3, builtins.Assertions);
        int endPosition = original.CurrentFrame.ProgramCounter;
        int shift = 2 * NsxConstants.ChapterCallSize;
        state.CurrentFrame.ProgramCounter = resumePosition - shift;
        state.CurrentFrame.EndPosition = endPosition - shift;

        var restored = script.CreateVm();
        using BinaryReader reader = LegacyThreadReader(vm, state, version: 1);
        var copy = restored.ReadThreadState(reader);
        Assert.Equal(resumePosition, copy.CurrentFrame.ProgramCounter);
        Assert.Equal(endPosition, copy.CurrentFrame.EndPosition);
        for (int i = 0; i < 20 && !copy.DoneExecuting; i++) restored.Tick(ref copy, builtins);
        Assert.True(copy.DoneExecuting);
        Assert.Equal(4, builtins.Assertions);
        Assert.Equal(42, restored.GetHostVariable("value").AsNumber());

        using BinaryReader ambiguous = LegacyThreadReader(vm, state);
        Assert.Throws<InvalidDataException>(() => script.CreateVm().ReadThreadState(ambiguous));
    }

    [Fact]
    public void LegacyThreadCanResumeAfterAReorderedExpression()
    {
        using var script = new Script("""
            chapter main {
                $value = 1 + 1 + 1;
                assert($value == 3);
                assert($value == 3);
            }
            """);
        var vm = script.CreateVm();
        var state = vm.CreateThread("test", "main")!.Value;
        var builtins = new TestBuiltins();
        vm.InstructionBudget = 1;
        vm.Tick(ref state, builtins);
        using (BinaryReader withinExpression = LegacyThreadReader(vm, state))
            Assert.Throws<InvalidDataException>(() => script.CreateVm().ReadThreadState(withinExpression));

        for (int i = 0; i < 20 && builtins.Assertions == 0; i++) vm.Tick(ref state, builtins);
        Assert.Equal(1, builtins.Assertions);
        using BinaryReader afterExpression = LegacyThreadReader(vm, state);
        var restored = script.CreateVm();
        RestoreGlobals(restored, SaveGlobals(vm));
        var copy = restored.ReadThreadState(afterExpression);
        for (int i = 0; i < 20 && !copy.DoneExecuting; i++) restored.Tick(ref copy, builtins);
        Assert.True(copy.DoneExecuting);
        Assert.Equal(2, builtins.Assertions);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void VersionTwoUsesTheSuspendedChapterToVerifyItsCaller(bool beforeInsertions)
    {
        using var script = new Script("""
            chapter main {
                if (false) { call_chapter first.nss->spare; }
                $padding = 7;
                call_chapter first.nss;
                call_chapter second.nss;
                assert(true);
            }
            """, new Dictionary<string, string> {
                ["first.nss"] = "chapter main { } chapter spare { }",
                ["second.nss"] = "chapter main { }"
            });
        var vm = script.CreateVm();
        var state = vm.CreateThread("test", "main")!.Value;
        var builtins = new TestBuiltins();
        for (int i = 0; i < 20 && state.CallFrameStack.Count < 2; i++) vm.Tick(ref state, builtins);
        Assert.Equal(2, state.CallFrameStack.Count);
        Assert.Equal("first", state.CurrentFrame.Module.Name);
        int returnAddress = state.CallFrameStack[0].ProgramCounter;
        if (beforeInsertions) state.CallFrameStack[0].ProgramCounter -= NsxConstants.ChapterCallSize;
        using BinaryReader reader = LegacyThreadReader(vm, state);
        var restored = script.CreateVm();
        var copy = restored.ReadThreadState(reader);
        Assert.Equal(returnAddress, copy.CallFrameStack[0].ProgramCounter);
        for (int i = 0; i < 30 && !copy.DoneExecuting; i++) restored.Tick(ref copy, builtins);
        Assert.True(copy.DoneExecuting);
        Assert.Equal(1, builtins.Assertions);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OldBlankLinesRelocateRoutineInlineCodeAndPageWithoutChangingNewSaves(bool withCalls)
    {
        const string source = """
            chapter main {
            <PRE dialogue>
            [speakers]
            First.


            { assert(true); }
            Second.

            Third.
            </PRE>
            }
            chapter later { assert(true); }
            """;
        string input = withCalls ? source.Replace("chapter main {", "chapter main { LockVideo(true);") : source;
        using var original = new Script(input, legacyBreaks: true, legacyProgress: withCalls);
        using var current = new Script(input);
        var oldVm = original.CreateVm();
        var vm = current.CreateVm();
        var positions = new SaveDialoguePositions();
        var later = oldVm.CreateThread("test", "later")!.Value;
        var restored = RoundTrip(oldVm, vm, later, positions);
        Assert.NotEqual(later.CurrentFrame.ProgramCounter, restored.CurrentFrame.ProgramCounter);
        Assert.Equal(vm.CreateThread("test", "later")!.Value.CurrentFrame.ProgramCounter, restored.CurrentFrame.ProgramCounter);

        var oldModule = oldVm.GetSaveModule("test");
        var module = vm.GetSaveModule("test");
        var oldToken = new DialogueBlockToken("dialogue", "speakers", oldModule, 0, 0);
        var token = new DialogueBlockToken("dialogue", "speakers", module, 0, 0);
        var oldParts = oldModule.GetSubroutine(0).DialogueBlocks[0].Parts;
        var parts = module.GetSubroutine(0).DialogueBlocks[0].Parts;
        var code = oldParts.OfType<CompiledDialogueBlockPart.CodeBlock>().Single();
        var updated = parts.OfType<CompiledDialogueBlockPart.CodeBlock>().Single();
        int consumed = oldParts.IndexOf(code) + 1;
        int mapped = parts.IndexOf(updated) + 1;
        Assert.True(mapped > consumed);
        Assert.Equal(mapped, positions.Restore(token, consumed));
        Assert.Equal(parts.Length, positions.Restore(token, oldParts.Length));
        Assert.Throws<InvalidDataException>(() => positions.Restore(token, oldParts.Length + 1));

        var inline = oldVm.CreateDialogueCodeThread(oldToken, code);
        var copy = RoundTrip(oldVm, vm, inline, positions);
        Assert.Equal(updated.Position, copy.CurrentFrame.ProgramCounter);
        Assert.Equal(updated.Position + updated.Length, copy.CurrentFrame.EndPosition);
        var freshPositions = new SaveDialoguePositions();
        var resaved = RoundTrip(vm, vm, copy, freshPositions);
        Assert.Equal(mapped, freshPositions.Restore(token, mapped));
        var builtins = new TestBuiltins();
        for (int tick = 0; tick < 20 && !resaved.DoneExecuting; tick++) vm.Tick(ref resaved, builtins);
        Assert.True(resaved.DoneExecuting);
        Assert.Equal(1, builtins.Assertions);

        // A valid layout hash must not make a PC in non-executable markup valid.
        inline.CurrentFrame.ProgramCounter = oldModule.GetSubroutine(0).DialogueBlocks[0].Position;
        Assert.Throws<InvalidDataException>(() => RoundTrip(oldVm, vm, inline, positions));

        static NsScriptThreadState RoundTrip(NsScriptVM from, NsScriptVM to, NsScriptThreadState state,
            SaveDialoguePositions positions)
        {
            using var bytes = new MemoryStream();
            using (var writer = new BinaryWriter(bytes, Encoding.UTF8, leaveOpen: true))
                from.WriteThreadState(writer, state);
            bytes.Position = 0;
            using var reader = new BinaryReader(bytes);
            return to.ReadThreadState(reader, positions);
        }
    }

    [Fact]
    public void VmRejectsChangedBytecodeWithAnIdenticalSourceHash()
    {
        const string source = "chapter main { Wait(1); }";
        using var script = new Script(source);
        var vm = script.CreateVm();
        var state = vm.CreateThread("test", "main")!.Value;
        using var bytes = new MemoryStream();
        using (var writer = new BinaryWriter(bytes, Encoding.UTF8, leaveOpen: true)) vm.WriteThreadState(writer, state);

        using var recompiled = new Script("chapter main { Wait(2); Wait(1); }");
        recompiled.ReplaceSource(source);
        bytes.Position = 0;
        using var reader = new BinaryReader(bytes);
        var error = Assert.Throws<InvalidDataException>(() => recompiled.CreateVm().ReadThreadState(reader));
        Assert.Contains("bytecode layout for 'test' has changed", error.Message);
    }

    [Fact]
    public void RestoreGlobalsCreatesDynamicEntriesInsteadOfDroppingThem()
    {
        using var script = new Script("chapter main { }");
        var original = script.CreateVm();
        original.SetHostFlag("SYSTEM_save_path", ConstantValue.String("/save/0042/"));
        byte[] bytes = SaveGlobals(original);
        var restored = script.CreateVm();
        RestoreGlobals(restored, bytes);
        Assert.Equal("/save/0042/", restored.GetHostFlag("SYSTEM_save_path").AsString());
    }

    [Theory]
    [InlineData(4, 0)]
    [InlineData(1, -1)]
    [InlineData(2, 4097)]
    public void VmRejectsUnsupportedVersionsAndInvalidStackSizes(int version, int count)
    {
        using var script = new Script("chapter main { }");
        using var bytes = new MemoryStream();
        using (var writer = new BinaryWriter(bytes, Encoding.UTF8, leaveOpen: true)) { writer.Write(version); writer.Write(count); }
        bytes.Position = 0;
        using var reader = new BinaryReader(bytes);
        Assert.Throws<InvalidDataException>(() => script.CreateVm().ReadThreadState(reader));
    }

    private static BinaryReader LegacyThreadReader(NsScriptVM vm, in NsScriptThreadState state, int version = 2)
    {
        using var current = new MemoryStream();
        using (var writer = new BinaryWriter(current, Encoding.UTF8, leaveOpen: true))
            vm.WriteThreadState(writer, state);

        var legacy = new MemoryStream();
        using (var writer = new BinaryWriter(legacy, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(version);
            writer.Write(state.CallFrameStack.Count);
            foreach (CallFrame frame in state.CallFrameStack.AsSpan())
            {
                vm.WriteSaveModule(writer, frame.Module);
                writer.Write(frame.SubroutineIndex);
                writer.Write(frame.ProgramCounter);
                writer.Write(frame.EndPosition.HasValue);
                if (frame.EndPosition is { } end) writer.Write(end);
                writer.Write(frame.HasCallScope);
                if (version == 2) NsScriptVM.WriteQuotedArguments(writer, frame.RuntimeInfo, frame.QuotedArguments);
                else Assert.Empty(frame.RuntimeInfo.QuotedParameters);
            }
        }
        current.Position = legacy.Position + state.CallFrameStack.Count * NsxConstants.SaveLayoutHashSize;
        current.CopyTo(legacy);
        legacy.Position = 0;
        return new BinaryReader(legacy);
    }

    private static byte[] SaveGlobals(NsScriptVM vm)
    {
        var bytes = new ArrayBufferWriter<byte>();
        var writer = new MessagePackWriter(bytes);
        vm.DumpVariables().Serialize(ref writer);
        vm.DumpFlags().Serialize(ref writer);
        writer.Flush();
        return bytes.WrittenSpan.ToArray();
    }

    private static void RestoreGlobals(NsScriptVM vm, byte[] bytes)
    {
        var reader = new MessagePackReader(bytes);
        vm.RestoreVariables(new GlobalsDump(ref reader));
        vm.RestoreFlags(new GlobalsDump(ref reader));
    }

    private sealed class TestBuiltins : BuiltInFunctions
    {
        public int Assertions;
        public int ScopeExits;
        public readonly List<string> Media = [];
        public readonly List<bool> VideoLocks = [];
        public ScriptReadHistory? History;
        public override void LockVideo(bool locked) => VideoLocks.Add(locked);
        public override bool Conquest(string file, string? scene, bool? value)
        {
            var routines = VM.GetReadRoutines(file, out string module);
            return History?.Conquest(module, routines, scene, value) ?? false;
        }
        public override void CompleteTextlessRoutine(string module, string routine)
            => History?.CompleteTextlessRoutine(module, routine);
        public override void DrawEffect(in EntityQuery query, TimeSpan duration, string effect,
            int start, int end, NsEaseFunction ease) => Media.Add(effect);
        public override void MoviePlay(string source, bool allowSkip) => Media.Add(source);
        public override Vector2 GetCursorPosition() => new(12, 34);
        public override void AssertTrue(bool value) { Assert.True(value); Assertions++; }
        public override void LeaveCallScope() => ScopeExits++;
    }

    private sealed class Script : IDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "n2-save-thread-" + Guid.NewGuid().ToString("N"));
        public Script(string source, Dictionary<string, string>? additionalSources = null, bool legacyMedia = false,
            bool legacyBreaks = false, bool legacyProgress = false)
        {
            Directory.CreateDirectory(_directory);
            File.WriteAllText(Path.Combine(_directory, "test.nss"), source, Encoding.UTF8);
            foreach ((string name, string text) in additionalSources ?? [])
                File.WriteAllText(Path.Combine(_directory, name), text, Encoding.UTF8);
            var compilation = new Compilation(_directory, Encoding.UTF8)
            {
                OmittedCalls = (legacyMedia ? LegacyCalls.Media : 0) | (legacyProgress ? LegacyCalls.ProgressAndVideo : 0),
                LegacyDialogueBreaks = legacyBreaks
            };
            var diagnostics = compilation.Emit([compilation.GetSourceModule("test.nss")], _directory, "globals").Diagnostics;
            if (!legacyMedia && !legacyProgress) Assert.Empty(diagnostics);
        }
        public ScriptReadHistory OpenHistory() => new(_directory, message => throw new IOException(message));
        public void ReplaceSource(string source) => File.WriteAllText(Path.Combine(_directory, "test.nss"), source, Encoding.UTF8);
        public NsScriptVM CreateVm() => new(new FileSystemNsxModuleLocator(_directory, _directory, Encoding.UTF8),
            new MemoryStream(File.ReadAllBytes(Path.Combine(_directory, "globals"))));
        public void Dispose() => Directory.Delete(_directory, recursive: true);
    }
}
