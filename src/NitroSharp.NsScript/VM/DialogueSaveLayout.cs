using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NitroSharp.NsScript.Compiler;

namespace NitroSharp.NsScript.VM;

// An old dialogue page has no layout hash of its own. Share the verified
// thread mappings only within the scene that is currently being restored.
public sealed class SaveDialoguePositions
{
    internal Dictionary<NsxModule, DialogueSaveLayout> Layouts { get; } = new();

    public int Restore(in DialogueBlockToken token, int part)
        => Layouts.TryGetValue(token.Module, out var layout)
            ? layout.MapPart(token.SubroutineIndex, token.Offset, part) : part;
}

internal sealed record DialogueSaveLayout(NsxModule Previous, NsxModule Current, int[][][] Before, int[][][] After,
    CallSaveLayout? Calls = null)
{
    // The compiler emits chapters, scenes and functions in that order.
    internal static int[][][] PartEnds(SourceFileSymbol file)
        => file.Chapters.Cast<SubroutineSymbol>().Concat(file.Scenes).Concat(file.Functions)
            .Select(routine => routine.Declaration.DialogueBlocks.Select(block =>
                block.Parts.Select(part => part.Span.End).ToArray()).ToArray()).ToArray();

    internal int MapPart(int routine, int block, int part)
    {
        int[] before = Before[routine][block], after = After[routine][block];
        if ((uint)part > before.Length) throw new InvalidDataException("Invalid saved dialogue position.");
        if (part == 0) return 0;
        if (part == before.Length) return after.Length;
        // part is the next unread element. A former markup run can cover
        // several new runs and pauses, all of which have already been shown.
        int next = 0;
        while (next < after.Length && after[next] <= before[part - 1]) next++;
        return next;
    }

    internal int MapPosition(int index, int position)
    {
        int mapped = MapDialoguePosition(index, position);
        return Calls?.Map(mapped) ?? mapped;
    }

    private int MapDialoguePosition(int index, int position)
    {
        Subroutine old = Previous.GetSubroutine(index), current = Current.GetSubroutine(index);
        if (old.DialogueBlocks.Length != current.DialogueBlocks.Length || position < old.BytecodeStart
            || position >= old.BytecodeEnd) throw new InvalidDataException("Invalid saved routine position.");
        // Dialogue records follow the routine body. Inserting a pause moves
        // later routines and inline code, but never changes instruction sizes.
        int bodyEnd = old.DialogueBlocks.IsEmpty ? old.BytecodeEnd : old.DialogueBlocks[0].Position;
        int newEnd = current.DialogueBlocks.IsEmpty ? current.BytecodeEnd : current.DialogueBlocks[0].Position;
        if (position < bodyEnd && bodyEnd - old.BytecodeStart == newEnd - current.BytecodeStart)
            return current.BytecodeStart + (position - old.BytecodeStart);
        for (int i = 0; i < old.DialogueBlocks.Length; i++)
        {
            var parts = old.DialogueBlocks[i].Parts;
            for (int j = 0; j < parts.Length; j++)
            {
                if (parts[j] is not CompiledDialogueBlockPart.CodeBlock code
                    || position < code.Position || position > code.Position + code.Length) continue;
                var updated = current.DialogueBlocks[i].Parts;
                int mapped = MapPart(index, i, j + 1) - 1;
                if ((uint)mapped < updated.Length && updated[mapped] is CompiledDialogueBlockPart.CodeBlock target
                    && target.Length == code.Length) return target.Position + (position - code.Position);
            }
        }
        throw new InvalidDataException("The saved position is outside executable dialogue code.");
    }
}
