using System;
using System.Globalization;
using System.IO;
using System.Security;
using System.Text;
using System.Text.Json;
using NitroSharp.Common;
using NitroSharp.Saving;

namespace AetherN2System;

internal static class SaveStorageLocation
{
    private const long MaximumFileLength = 256L * 1024 * 1024 + 64 * 1024;
    private const long MaximumMigrationLength = 2L * 1024 * 1024 * 1024;
    private const int MaximumMigrationFiles = 20_000;

    internal static string Identity(string product, string profile)
        => Convert.ToHexString(CacheNameHash.HashData(Encoding.UTF8.GetBytes(product + "\0" + profile)))[..24];

    internal static string Select(string gameRoot, string writable, string product, string profile)
    {
        string identity = Identity(product, profile);
        string previous = Path.GetFullPath(Path.Combine(writable, "savedata", identity));
        string preferred = Path.GetFullPath(Path.Combine(gameRoot, "savedata", "AetherN2System", identity));
        if (CanWrite(preferred))
        {
            if (!PathsEqual(previous, preferred)) MigrateOnce(previous, preferred);
            return preferred;
        }
        if (!CanWrite(previous)) throw new IOException("No writable N2System save directory is available.");
        return previous;
    }

    internal static string? ImportArchivedSlots(string gameRoot, string writable, string destination,
        string product, string profile)
    {
        string manifest = Path.Combine(gameRoot, "aether-save.json");
        if (!File.Exists(manifest)) return null;
        try
        {
            using var input = File.OpenRead(manifest);
            if (input.Length > 8 * 1024 * 1024) return null;
            byte[] contents = new byte[(int)input.Length];
            input.ReadExactly(contents);
            using var json = JsonDocument.Parse(contents);
            JsonElement root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("format", out var format) || !format.ValueEquals("aether-saves")
                || !root.TryGetProperty("version", out var version) || !version.TryGetInt32(out int v) || v != 1
                || !root.TryGetProperty("engine", out var engine) || !engine.ValueEquals("n2system")
                || !root.TryGetProperty("game_name", out var name) || name.GetString() is not { Length: > 0 } archived
                || archived == product || !root.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Array)
                return null;

            string identity = Identity(archived, profile);
            string prefix = $"main/AetherN2System/{identity}/";
            foreach (JsonElement entry in files.EnumerateArray())
            {
                if (!entry.TryGetProperty("path", out var path) || path.GetString() is not string value
                    || !value.StartsWith(prefix, StringComparison.Ordinal) || !value.EndsWith(".sav", StringComparison.Ordinal))
                    continue;
                // The archive identifies the folder-derived product used when the
                // slot was written. Keep existing slots and the active product for new saves.
                string source = Path.Combine(gameRoot, "savedata", "AetherN2System", identity);
                if (!Directory.Exists(source) || IsLink(source)) return null;
                string revision = Convert.ToHexString(CacheNameHash.HashData(contents));
                MigrateOnce(source, destination, Path.Combine(writable, ".imported-n2-" + Identity(destination, revision)));
                return archived;
            }
        }
        catch (Exception error) when (IsFileError(error) || error is JsonException or InvalidOperationException)
        {
            Console.Error.WriteLine($"[N2] Cannot read the imported save archive: {error.Message}");
        }
        return null;
    }

    // These two folder names identify the same base game. Do not apply the
    // alias to an explicit product, the standalone expansion or a patch profile.
    internal static string? ImportLocalizedSlots(string gameRoot, string writable, string destination,
        string product, string profile)
    {
        string? alias = product switch
        {
            "装甲恶鬼村正" => "装甲悪鬼村正",
            "装甲悪鬼村正" => "装甲恶鬼村正",
            _ => null
        };
        if (alias is null) return null;
        string savedata = Path.Combine(gameRoot, "savedata");
        string engine = Path.Combine(savedata, "AetherN2System");
        string alternate = Identity(alias, profile);
        long remaining = MaximumMigrationLength;
        int budget = MaximumMigrationFiles;
        foreach (string root in new[] { destination, Path.Combine(engine, alternate),
            Path.Combine(writable, "savedata", alternate), engine, savedata })
        {
            try
            {
                if (!Directory.Exists(root) || IsLink(root)) continue;
                foreach (string slot in Directory.EnumerateDirectories(root))
                {
                    if (--budget < 0) return alias;
                    string name = Path.GetFileName(slot);
                    if (name.Length != 4 || !uint.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture,
                            out uint id) || id == 0) continue;
                    try { ImportSlot(slot, name, id); }
                    catch (Exception error) when (IsFileError(error) || error is InvalidDataException or FormatException)
                    {
                        Console.Error.WriteLine($"[N2] Cannot import save {name}: {error.Message}");
                    }
                }
            }
            catch (Exception error) when (IsFileError(error))
            {
                Console.Error.WriteLine($"[N2] Cannot inspect local saves: {error.Message}");
            }
        }
        return alias;

        void ImportSlot(string slot, string name, uint id)
        {
            string target = Path.Combine(destination, name);
            string file = name + ".sav";
            if (IsLink(slot) || (Directory.Exists(target) && IsLink(target))
                || File.Exists(Path.Combine(target, file))) return;

            // Accept one repeated slot name from an extracted download, never a recursive search.
            string source = File.Exists(Path.Combine(slot, file)) ? slot : Path.Combine(slot, name);
            if (!Directory.Exists(source) || IsLink(source)) return;
            string checkpoint = Path.Combine(source, file);
            var info = new FileInfo(checkpoint);
            if (!info.Exists || IsLink(checkpoint) || info.Length > MaximumFileLength || info.Length > remaining) return;
            string marker = Path.Combine(writable, ".imported-n2-" + Identity(checkpoint,
                $"{destination}/{info.Length}/{info.LastWriteTimeUtc.Ticks}"));
            if (File.Exists(marker)) return;
            remaining -= info.Length;
            var storage = new SaveSlotStorage(Path.GetDirectoryName(source)!, product, profile, localizedProduct: alias);
            _ = storage.Read(id); // Verify identity, profile, slot number and checksum before copying.

            Directory.CreateDirectory(target);
            foreach (string metadata in Directory.EnumerateFiles(source, "*.npf"))
            {
                if (--budget < 0) return;
                string output = Path.Combine(target, Path.GetFileName(metadata));
                if (IsLink(metadata) || File.Exists(output)) continue;
                long size = new FileInfo(metadata).Length;
                if (size > MaximumFileLength || size > remaining) return;
                remaining -= size;
                CopyWithoutReplacing(metadata, output);
            }
            // Publish the checkpoint last. Keep the source and remember deletions on later launches.
            CopyWithoutReplacing(checkpoint, Path.Combine(target, file));
            using var completed = new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        }
    }

    private static bool CanWrite(string directory)
    {
        string? probe = null;
        try
        {
            Directory.CreateDirectory(directory);
            probe = Path.Combine(directory, ".aether-save-probe-" + Guid.NewGuid().ToString("N"));
            using (var stream = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.WriteByte(0);
                stream.Flush(flushToDisk: true);
            }
            File.Delete(probe);
            return true;
        }
        catch (Exception error) when (IsFileError(error)) { return false; }
        finally
        {
            if (probe is not null)
                try { File.Delete(probe); } catch (Exception error) when (IsFileError(error)) { }
        }
    }

    private static void MigrateOnce(string source, string destination, string? marker = null)
    {
        if (!Directory.Exists(source) || IsLink(source)) return;
        string targetIdentity = Convert.ToHexString(CacheNameHash.HashData(Encoding.UTF8.GetBytes(
            OperatingSystem.IsWindows() ? destination.ToUpperInvariant() : destination)))[..24];
        // Keep completion beside the old app data: deleting the entire game
        // savedata directory must not resurrect a previously migrated checkpoint.
        marker ??= Path.Combine(source, ".migrated-to-game-" + targetIdentity);
        if (File.Exists(marker)) return;
        long copied = 0;
        int files = 0, slots = 0;
        foreach (string slot in Directory.EnumerateDirectories(source))
        {
            if (++slots > MaximumMigrationFiles) throw new IOException("Too many old N2System save directories to migrate.");
            string name = Path.GetFileName(slot);
            if (!IsSlot(name) || IsLink(slot)) continue;
            string targetDirectory = Path.Combine(destination, name);
            string checkpoint = name == "common" ? "val.npf"
                : uint.Parse(name, NumberStyles.None, CultureInfo.InvariantCulture).ToString("D4", CultureInfo.InvariantCulture) + ".sav";
            // Metadata and thumbnails belong to their checkpoint. A local slot
            // wins as a whole instead of acquiring sidecars from an older save.
            if (File.Exists(Path.Combine(targetDirectory, checkpoint))) continue;
            foreach (string file in Directory.EnumerateFiles(slot))
            {
                if (++files > MaximumMigrationFiles) throw new IOException("Too many old N2System save files to migrate.");
                if (IsLink(file)) continue;
                string extension = Path.GetExtension(file);
                if (!extension.Equals(".npf", StringComparison.OrdinalIgnoreCase)
                    && !extension.Equals(".sav", StringComparison.OrdinalIgnoreCase)) continue;
                var info = new FileInfo(file);
                if (info.Length > MaximumFileLength || copied > MaximumMigrationLength - info.Length)
                    throw new IOException("The old N2System saves exceed the supported migration size.");
                Directory.CreateDirectory(targetDirectory);
                string target = Path.Combine(targetDirectory, Path.GetFileName(file));
                if (File.Exists(target) || Directory.Exists(target)) continue;
                CopyWithoutReplacing(file, target);
                copied += info.Length;
            }
        }
        // Publish only after every supported file was copied or already existed.
        // The fallback is retained intact for recovery and never imported again.
        using var completed = new FileStream(marker, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read);
        completed.Write(Encoding.UTF8.GetBytes(destination));
        completed.Flush(flushToDisk: true);
    }

    private static void CopyWithoutReplacing(string source, string destination)
    {
        string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                input.CopyTo(output);
                output.Flush(flushToDisk: true);
            }
            File.Move(temporary, destination, overwrite: false);
        }
        finally
        {
            try { File.Delete(temporary); } catch (Exception error) when (IsFileError(error)) { }
        }
    }

    private static bool IsSlot(string name)
        => name == "common" || name.Length is >= 1 and <= 10
            && uint.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out _);

    private static bool IsLink(string path)
        => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    private static bool PathsEqual(string left, string right)
        => string.Equals(Path.TrimEndingDirectorySeparator(left), Path.TrimEndingDirectorySeparator(right),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static bool IsFileError(Exception error)
        => error is IOException or UnauthorizedAccessException or SecurityException;
}
