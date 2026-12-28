using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NitroSharp.NsScript.VM;

namespace NitroSharp.Saving;

// Shared by all slots. A routine with dialogue is complete only once every
// block has been read. The empty block identifies a routine without dialogue.
internal sealed class ScriptReadHistory
{
    private readonly string _path;
    private readonly Action<string> _warn;
    private readonly HashSet<string> _keys = new(StringComparer.Ordinal);
    private readonly HashSet<(string Module, string Routine)> _completed = [];

    internal ScriptReadHistory(string directory, Action<string> warn)
    {
        _path = Path.Combine(directory, "read-dialogue-v1.txt");
        _warn = warn;
        try
        {
            if (File.Exists(_path)) _keys.UnionWith(File.ReadLines(_path));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { _warn(error.Message); }
    }

    internal static string Key(string module, string routine, string block)
        => Convert.ToBase64String(Encoding.UTF8.GetBytes($"{module}\0{routine}\0{block}"));

    internal bool HasRead(string key) => _keys.Contains(key);

    internal void MarkRead(string key)
    {
        if (_keys.Add(key)) Persist([key]);
    }

    internal void CompleteTextlessRoutine(string module, string routine)
    {
        if (_completed.Add((module, routine))) MarkRead(Key(module, routine, ""));
    }

    internal bool Conquest(string module, ReadOnlySpan<ScriptRoutine> routines, string? scene, bool? value)
    {
        bool matched = false, wasRead = true, removed = false;
        List<string>? added = null;
        foreach (var routine in routines)
        {
            if (scene is not null && !routine.Name.Equals(scene, StringComparison.OrdinalIgnoreCase)) continue;
            matched = true;
            if (routine.Blocks.Length == 0)
            {
                Visit(Key(module, routine.Name, ""));
                if (value == false) _completed.Remove((module, routine.Name));
            }
            foreach (string block in routine.Blocks) Visit(Key(module, routine.Name, block));
            if (scene is not null) break;
        }
        if (removed || added is not null) Persist(added);
        // Whole-file writes return success. Scene writes return the pre-write state.
        return matched && ((scene is null && value.HasValue) || wasRead);

        void Visit(string key)
        {
            wasRead &= HasRead(key);
            if (value == true && _keys.Add(key)) (added ??= []).Add(key);
            if (value == false) removed |= _keys.Remove(key);
        }
    }

    private void Persist(List<string>? added)
    {
        try
        {
            if (added is not null) File.AppendAllLines(_path, added);
            else
            {
                string temp = _path + ".tmp";
                File.WriteAllLines(temp, _keys);
                File.Move(temp, _path, overwrite: true);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { _warn(error.Message); }
    }
}
