using System;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace AetherN2System;

internal static class MuramasaHorizontalPatch
{
    private const int MaximumPatchSize = 32 * 1024 * 1024;
    private const uint ResourceDirectoryFlag = 0x80000000;

    internal static FileStream OpenScripts(string patchPath, string cacheDirectory)
    {
        // The Windows release stores a complete NPA in the named DATA/NSSNPA resource.
        using var patch = File.OpenRead(patchPath);
        byte[] archive = ReadArchive(patch);
        Directory.CreateDirectory(cacheDirectory);
        var stream = new FileStream(Path.Combine(cacheDirectory, "horizontal.npa"),
            FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read, 4096, FileOptions.DeleteOnClose);
        try
        {
            stream.Write(archive);
            stream.Position = 0;
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    private static byte[] ReadArchive(FileStream patch)
    {
        try
        {
            if (patch.Length > MaximumPatchSize)
                throw new BadImageFormatException("Patch exceeds the supported size.");
            using var pe = new PEReader(patch, PEStreamOptions.LeaveOpen);
            DirectoryEntry table = pe.PEHeaders.PEHeader?.ResourceTableDirectory ?? default;
            BlobReader resources = pe.GetSectionData(table.RelativeVirtualAddress).GetReader(0, table.Size);
            int type = FindNamedDirectory(resources, 0, "DATA");
            int name = FindNamedDirectory(resources, type, "NSSNPA");

            BlobReader languages = OpenDirectory(resources, name, out int count);
            if (count != 1)
                throw new BadImageFormatException("Expected one language entry for NSSNPA.");
            languages.ReadUInt32(); // Language identifier.
            uint dataOffset = languages.ReadUInt32();
            if ((dataOffset & ResourceDirectoryFlag) != 0)
                throw new BadImageFormatException("Expected a data entry for NSSNPA.");

            resources.Offset = (int)dataOffset;
            int rva = resources.ReadInt32();
            int length = resources.ReadInt32();
            if (rva <= 0 || length <= 0 || length > patch.Length)
                throw new BadImageFormatException("Invalid NSSNPA resource range.");
            byte[] archive = pe.GetSectionData(rva).GetReader(0, length).ReadBytes(length);
            if (!archive.AsSpan().StartsWith("NPA\x01\0\0\0"u8))
                throw new BadImageFormatException("NSSNPA does not contain an NPA archive.");
            return archive;
        }
        catch (Exception error) when (error is BadImageFormatException or ArgumentOutOfRangeException)
        {
            throw new InvalidDataException("Could not read the MuramasaHorizontal script archive from Horizontal.dll.", error);
        }
    }

    private static int FindNamedDirectory(BlobReader resources, int offset, string name)
    {
        BlobReader entries = OpenDirectory(resources, offset, out int count);
        for (int i = 0; i < count; i++)
        {
            uint key = entries.ReadUInt32();
            uint child = entries.ReadUInt32();
            if ((key & ResourceDirectoryFlag) == 0) continue;

            resources.Offset = (int)(key & ~ResourceDirectoryFlag);
            string entryName = resources.ReadUTF16(resources.ReadUInt16() * sizeof(char));
            if (!entryName.Equals(name, StringComparison.Ordinal)) continue;
            if ((child & ResourceDirectoryFlag) != 0)
                return (int)(child & ~ResourceDirectoryFlag);
            break;
        }
        throw new BadImageFormatException($"Missing {name} resource directory.");
    }

    private static BlobReader OpenDirectory(BlobReader resources, int offset, out int count)
    {
        // Skip characteristics, timestamp and version before the two entry counts.
        resources.Offset = offset;
        resources.Offset += 12;
        count = resources.ReadUInt16() + resources.ReadUInt16();
        if (count > resources.RemainingBytes / 8)
            throw new BadImageFormatException("Truncated resource directory.");
        return resources;
    }
}
