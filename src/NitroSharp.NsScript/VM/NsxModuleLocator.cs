using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NitroSharp.NsScript.Compiler;

namespace NitroSharp.NsScript.VM;

public readonly struct SourceMappingScope(NsxModuleLocator moduleLocator) : IDisposable
{
    private readonly Dictionary<string, SourceText> _sourceTexts = new();

    public SourceText GetSourceText(string moduleName)
    {
        if (!_sourceTexts.TryGetValue(moduleName, out SourceText? sourceText))
        {
            _sourceTexts[moduleName] = sourceText = moduleLocator.LoadSourceText(moduleName);
        }

        return sourceText;
    }

    public void Dispose()
    {
    }
}

public abstract class NsxModuleLocator
{
    internal virtual string NormalizeModuleName(string name)
    {
        name = name.Replace('\\', '/');
        return Path.GetExtension(name) is ".nss" or ".nsx" ? name[..^4] : name;
    }

    internal virtual CompiledModuleSet? CompileModuleIfMissing(
        string name, GlobalsLookupTable globals, IReadOnlyDictionary<string, NsxModule> loadedModules,
        string[]? callerScopes = null) => null;

    internal virtual DialogueSaveLayout? GetDialogueSaveLayout(NsxModule current, GlobalsLookupTable globals,
        byte[] savedHash) => null;

    internal virtual MediaSaveLayout? GetMediaSaveLayout(NsxModule current, GlobalsLookupTable globals) => null;

    /// <param name="name">Name without extension.</param>
    public abstract Stream OpenModule(string name);

    protected internal abstract SourceText LoadSourceText(string moduleName);
    public SourceMappingScope BeginSourceMapping() => new(this);
}

internal sealed record CompiledModuleSet(GlobalsLookupTable Globals, Dictionary<string, byte[]> Modules);

public sealed class FileSystemNsxModuleLocator(string bytecodeDirectory, string sourceDirectory, Encoding? sourceEncoding = null,
    SourceTextDecodingOptions? decodingOptions = null)
    : NsxModuleLocator
{
    private readonly SourceReferenceResolver _sourceResolver = new DefaultSourceReferenceResolver(sourceDirectory);

    internal override string NormalizeModuleName(string name)
    {
        name = base.NormalizeModuleName(name);
        string prefix = new DirectoryInfo(sourceDirectory).Name + "/";
        if (name.StartsWith(prefix, StringComparison.Ordinal)) name = name[prefix.Length..];
        return _sourceResolver.TryResolvePath(name + ".nss") is { } source
            ? Path.ChangeExtension(Path.GetRelativePath(sourceDirectory, source.Value), null).Replace('\\', '/')
            : name;
    }

    internal override CompiledModuleSet? CompileModuleIfMissing(
        string name, GlobalsLookupTable globals, IReadOnlyDictionary<string, NsxModule> loadedModules,
        string[]? callerScopes = null)
    {
        return CompileModules(name, globals, loadedModules, callerScopes, null);
    }

    private CompiledModuleSet? CompileModules(string name, GlobalsLookupTable globals,
        IReadOnlyDictionary<string, NsxModule>? loadedModules, string[]? callerScopes, Compilation? forSave,
        Action<SourceFileSymbol>? recordSource = null)
    {
        if (forSave is null && File.Exists(Path.Combine(bytecodeDirectory, name) + ".nsx"))
        {
            if (callerScopes is null || !hasSource(name)) return null;
            foreach (string scope in callerScopes)
                if (!hasSource(scope)) return null;
        }
        var compilation = forSave ?? new Compilation(_sourceResolver, sourceEncoding, decodingOptions);
        SourceModuleSymbol? fallback = null;
        if (callerScopes is not null)
        {
            for (int i = callerScopes.Length - 1; i >= 0; i--)
                fallback = compilation.GetSourceModule(callerScopes[i] + ".nss", fallback);
        }
        SourceModuleSymbol root = compilation.GetSourceModule(name + ".nss", fallback);
        recordSource?.Invoke(root.RootSourceFile);
        var modules = new Dictionary<string, MemoryStream>();
        using var globalBytes = new MemoryStream();
        _ = compilation.EmitIncremental(root, createOutput, globalBytes, globals);
        // Keep incremental bytecode with this VM's global table, rather than
        // caching files whose new slots are absent from the startup globals.
        var bytecode = new Dictionary<string, byte[]>();
        foreach ((string module, MemoryStream bytes) in modules) bytecode.Add(module, bytes.ToArray());
        return new CompiledModuleSet(GlobalsLookupTable.Load(new MemoryStream(globalBytes.ToArray())), bytecode);

        bool hasSource(string module)
            => _sourceResolver.TryResolvePath(module + ".nss") is { } path && File.Exists(path.Value);

        Stream createOutput(NsxModuleBuilder builder)
        {
            string module = NormalizeModuleName(builder.SourceFile.Name);
            if (forSave is not null && module != name) return Stream.Null;
            if (forSave is null && callerScopes is null && (loadedModules!.ContainsKey(module) || File.Exists(Path.Combine(bytecodeDirectory, module) + ".nsx"))) return Stream.Null;
            var bytes = new MemoryStream();
            modules.Add(module, bytes);
            return bytes;
        }
    }

    internal override DialogueSaveLayout? GetDialogueSaveLayout(NsxModule current, GlobalsLookupTable globals,
        byte[] savedHash)
    {
        // Only migrate a known compiler change. Verify BOTH layouts against the
        // very same source, encoding and caller scopes before using any old PC.
        NsxModule previous = Build(true, out var before);
        if (!savedHash.AsSpan().SequenceEqual(previous.SaveLayoutHash)) return null;
        NsxModule compiled = Build(false, out var after);
        if (current.SaveLayoutHash is null || !current.SaveLayoutHash.AsSpan().SequenceEqual(compiled.SaveLayoutHash))
            return null;
        return new DialogueSaveLayout(previous, current, before, after);

        NsxModule Build(bool legacy, out int[][][] ends)
        {
            var compiler = new Compilation(_sourceResolver, sourceEncoding, decodingOptions)
                { LegacyDialogueBreaks = legacy };
            int[][][] positions = [];
            var set = CompileModules(current.Name, globals, null, current.SourceScopes, compiler,
                file => positions = DialogueSaveLayout.PartEnds(file))!;
            ends = positions;
            return NsxModule.LoadModule(new MemoryStream(set.Modules[current.Name]), current.Name);
        }
    }

    internal override MediaSaveLayout? GetMediaSaveLayout(NsxModule current, GlobalsLookupTable globals)
    {
        string source = LoadSourceText(current.Name).Source;
        if (!source.Contains("DrawEffect", StringComparison.Ordinal) && !source.Contains("MoviePlay", StringComparison.Ordinal))
            return null;
        List<BytecodeSpan> before = [], after = [];
        NsxModule previous = Build(true, before), compiled = Build(false, after);
        if (before.Count == 0 || before.Count != after.Count || compiled.SaveLayoutHash is null
            || !compiled.SaveLayoutHash.AsSpan().SequenceEqual(current.SaveLayoutHash)) return null;
        int delta = 0;
        for (int i = 0; i < before.Count; i++)
        {
            if (before[i].Start + delta != after[i].Start) return null;
            delta += after[i].Length - before[i].Length;
        }
        return previous.Code.Length + delta == current.Code.Length ? new(previous, before, after) : null;

        NsxModule Build(bool legacy, List<BytecodeSpan> spans)
        {
            var compiler = new Compilation(_sourceResolver, sourceEncoding, decodingOptions)
            {
                LegacyMediaCalls = legacy,
                RecordMediaCall = (module, start, end) =>
                {
                    if (!NormalizeModuleName(module).Equals(current.Name, StringComparison.OrdinalIgnoreCase)) return;
                    // A previously unknown outer call also suppressed its nested arguments.
                    while (spans.Count > 0 && spans[^1].Start >= start) spans.RemoveAt(spans.Count - 1);
                    spans.Add(new BytecodeSpan(start, end - start));
                }
            };
            var set = CompileModules(current.Name, globals, null, current.SourceScopes, compiler)!;
            return NsxModule.LoadModule(new MemoryStream(set.Modules[current.Name]), current.Name);
        }
    }

    public override Stream OpenModule(string name)
    {
        string path = Path.Combine(bytecodeDirectory, name) + ".nsx";
        return File.OpenRead(path);
    }

    protected internal override SourceText LoadSourceText(string moduleName)
    {
        string path = Path.Combine(sourceDirectory, moduleName) + ".nss";
        using FileStream stream = File.OpenRead(path);
        return SourceText.From(stream, new ResolvedPath(path), sourceEncoding, decodingOptions);
    }
}

internal sealed record MediaSaveLayout(NsxModule Previous, List<BytecodeSpan> Before, List<BytecodeSpan> After)
{
    public int Map(int position)
    {
        int delta = 0;
        for (int i = 0; i < Before.Count; i++)
        {
            if (position <= Before[i].Start) break;
            if (position < Before[i].End) throw new InvalidDataException("Saved position is inside a replaced media call.");
            delta = After[i].End - Before[i].End;
        }
        return checked(position + delta);
    }
}
