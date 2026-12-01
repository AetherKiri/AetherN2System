namespace NitroSharp.NsScript.VM
{
    public readonly struct DialogueBlockToken
    {
        public readonly string BoxName;
        public readonly string BlockName;
        public readonly NsxModule Module;
        public readonly int SubroutineIndex;
        public readonly int Offset;
        internal ConstantValue[]? QuotedArguments { get; init; }

        public DialogueBlockToken WithCallerArguments(in NsScriptThreadState thread)
        {
            if (Module.GetSubroutineRuntimeInfo(SubroutineIndex).QuotedParameters.Length == 0) return this;
            var frames = thread.CallFrameStack.AsSpan();
            for (int i = frames.Length - 1; i >= 0; i--)
                if (frames[i].Module == Module && frames[i].SubroutineIndex == SubroutineIndex)
                    return this with { QuotedArguments = frames[i].QuotedArguments };
            return this;
        }

        public void WriteArguments(System.IO.BinaryWriter writer)
            => NsScriptVM.WriteQuotedArguments(writer, Module.GetSubroutineRuntimeInfo(SubroutineIndex), QuotedArguments);

        public DialogueBlockToken RestoreArguments(NsScriptVM vm, System.IO.BinaryReader? reader)
            => this with { QuotedArguments = vm.ReadQuotedArguments(Module.GetSubroutineRuntimeInfo(SubroutineIndex), reader) };

        public DialogueBlockToken(
            string boxName,
            string blockName,
            NsxModule module,
            int subroutineIndex,
            int offset)
        {
            BoxName = boxName;
            BlockName = blockName;
            Module = module;
            SubroutineIndex = subroutineIndex;
            Offset = offset;
        }
    }
}
