using System;
using System.IO;
using AetherN2System;
using NitroSharp.Saving;
using Xunit;

namespace NitroSharp.Tests;

public sealed class SaveStorageLocationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "n2-save-location-" + Guid.NewGuid().ToString("N"));
    private string Game => Path.Combine(_root, "game");
    private string Writable => Path.Combine(_root, "app");
    private string Identity => SaveStorageLocation.Identity("product", "Default");
    private string Previous => Path.Combine(Writable, "savedata", Identity);
    private string Preferred => Path.Combine(Game, "savedata", "AetherN2System", Identity);

    public SaveStorageLocationTests()
    {
        Directory.CreateDirectory(Game);
        Directory.CreateDirectory(Writable);
    }

    [Fact]
    public void WritableGameDirectoryIsPreferredAndStableWhenAppDirectoryChanges()
    {
        string first = SaveStorageLocation.Select(Game, Writable, "product", "Default");
        string second = SaveStorageLocation.Select(Game, Path.Combine(_root, "another-app"), "product", "Default");
        Assert.Equal(Preferred, first);
        Assert.Equal(first, second);
        Assert.Empty(Directory.GetFiles(first));
    }

    [Fact]
    public void ObstructedGameSavePathFallsBackWithoutChangingOriginalGameFiles()
    {
        File.WriteAllText(Path.Combine(Game, "savedata"), "original-game-file");
        string selected = SaveStorageLocation.Select(Game, Writable, "product", "Default");
        Assert.Equal(Previous, selected);
        Assert.Equal("original-game-file", File.ReadAllText(Path.Combine(Game, "savedata")));
        Assert.Empty(Directory.GetFiles(selected));
    }

    [Fact]
    public void MigrationCopiesSupportedSavesAndSidecarsWithoutReplacingOrDeleting()
    {
        Write(Previous, "0001/0001.sav", "old-checkpoint");
        Write(Previous, "0001/date.npf", "old-date");
        Write(Previous, "0001/thum.npf", "old-thumbnail");
        Write(Previous, "common/val.npf", "common-flags");
        Write(Previous, "9998/9998.sav", "quick-save");
        Write(Previous, "0001/unrelated.txt", "unrelated");
        Write(Previous, "unrelated/other.sav", "unrelated");
        Write(Preferred, "0001/0001.sav", "new-checkpoint");
        Write(Preferred, "0001/thum.npf", "new-thumbnail");

        Assert.Equal(Preferred, SaveStorageLocation.Select(Game, Writable, "product", "Default"));

        Assert.Equal("new-checkpoint", File.ReadAllText(Path.Combine(Preferred, "0001/0001.sav")));
        Assert.False(File.Exists(Path.Combine(Preferred, "0001/date.npf")));
        Assert.Equal("new-thumbnail", File.ReadAllText(Path.Combine(Preferred, "0001/thum.npf")));
        Assert.Equal("common-flags", File.ReadAllText(Path.Combine(Preferred, "common/val.npf")));
        Assert.Equal("quick-save", File.ReadAllText(Path.Combine(Preferred, "9998/9998.sav")));
        Assert.False(File.Exists(Path.Combine(Preferred, "0001/unrelated.txt")));
        Assert.False(Directory.Exists(Path.Combine(Preferred, "unrelated")));
        Assert.Equal("old-checkpoint", File.ReadAllText(Path.Combine(Previous, "0001/0001.sav")));
        Assert.Single(Directory.GetFiles(Previous, ".migrated-to-game-*"));
        Assert.Empty(Directory.GetFiles(Preferred, ".migrated-to-game-*"));
    }

    [Fact]
    public void ExistingCommonCheckpointKeepsItsOwnMetadata()
    {
        Write(Previous, "common/val.npf", "old-flags");
        Write(Previous, "common/date.npf", "old-date");
        Write(Preferred, "common/val.npf", "new-flags");

        SaveStorageLocation.Select(Game, Writable, "product", "Default");

        Assert.Equal("new-flags", File.ReadAllText(Path.Combine(Preferred, "common/val.npf")));
        Assert.False(File.Exists(Path.Combine(Preferred, "common/date.npf")));
    }

    [Fact]
    public void DeletingASlotAfterMigrationDoesNotRestoreItOnNextLaunch()
    {
        Write(Previous, "0001/0001.sav", "old-checkpoint");
        SaveStorageLocation.Select(Game, Writable, "product", "Default");
        Directory.Delete(Path.Combine(Preferred, "0001"), recursive: true);
        SaveStorageLocation.Select(Game, Writable, "product", "Default");
        Assert.False(Directory.Exists(Path.Combine(Preferred, "0001")));
        Assert.True(File.Exists(Path.Combine(Previous, "0001/0001.sav")));
    }

    [Fact]
    public void DeletingTheWholeGameSaveDirectoryDoesNotRestoreOldAppSaves()
    {
        Write(Previous, "0001/0001.sav", "old-checkpoint");
        SaveStorageLocation.Select(Game, Writable, "product", "Default");
        Directory.Delete(Path.Combine(Game, "savedata"), recursive: true);
        string selected = SaveStorageLocation.Select(Game, Writable, "product", "Default");
        Assert.Equal(Preferred, selected);
        Assert.Empty(Directory.GetFileSystemEntries(selected));
        Assert.True(File.Exists(Path.Combine(Previous, "0001/0001.sav")));
    }

    [Fact]
    public void MigrationRunsOnlyOnceForEachTarget()
    {
        Write(Previous, "0001/0001.sav", "old-checkpoint");
        SaveStorageLocation.Select(Game, Writable, "product", "Default");
        Write(Previous, "0002/0002.sav", "later-old-checkpoint");
        SaveStorageLocation.Select(Game, Writable, "product", "Default");
        Assert.False(Directory.Exists(Path.Combine(Preferred, "0002")));
        string anotherGame = Path.Combine(_root, "another-game");
        string selected = SaveStorageLocation.Select(anotherGame, Writable, "product", "Default");
        Assert.True(File.Exists(Path.Combine(selected, "0002/0002.sav")));
        Assert.Equal(2, Directory.GetFiles(Previous, ".migrated-to-game-*").Length);
    }

    [Fact]
    public void MigrationSkipsSymbolicSlotDirectoriesAndFiles()
    {
        string outside = Path.Combine(_root, "outside");
        Write(outside, "0002.sav", "outside");
        Directory.CreateDirectory(Path.Combine(Previous, "0001"));
        Directory.CreateSymbolicLink(Path.Combine(Previous, "0002"), outside);
        File.CreateSymbolicLink(Path.Combine(Previous, "0001", "0001.sav"), Path.Combine(outside, "0002.sav"));
        string selected = SaveStorageLocation.Select(Game, Writable, "product", "Default");
        Assert.False(Directory.Exists(Path.Combine(selected, "0002")));
        Assert.False(File.Exists(Path.Combine(selected, "0001", "0001.sav")));
        Assert.Equal("outside", File.ReadAllText(Path.Combine(outside, "0002.sav")));
    }

    [Theory]
    [InlineData("装甲恶鬼村正", "装甲悪鬼村正")]
    [InlineData("装甲悪鬼村正", "装甲恶鬼村正")]
    public void LocalizedInstallFindsOriginalAndUnpackedSlotsWithoutReplacingCurrentSaves(string product, string old)
    {
        string current = SaveStorageLocation.Select(Game, Writable, product, "Default");
        string root = Path.Combine(Game, "savedata");
        string engine = Path.Combine(root, "AetherN2System");
        string alternate = Path.Combine(engine, SaveStorageLocation.Identity(old, "Default"));
        var oldStorage = new SaveSlotStorage(alternate, old, "Default");
        oldStorage.Write(61, [61]);
        oldStorage.Write(1, [9]);
        Write(alternate, "0001/date.npf", "old");
        new SaveSlotStorage(current, product, "Default").Write(1, [1]);
        new SaveSlotStorage(current, "archive-name", "Default").Write(9998, [8]);
        new SaveSlotStorage(root, old, "Default").Write(76, [76]);
        new SaveSlotStorage(Path.Combine(root, "0077"), old, "Default").Write(77, [77]);
        Write(root, "0077/0077/cmt.npf", "choice");
        Write(root, "0077/0077/unrelated.bin", "skip");

        string? alias = SaveStorageLocation.ImportLocalizedSlots(Game, Writable, current, product, "Default");
        Assert.Equal(old, alias);
        var storage = new SaveSlotStorage(current, product, "Default", "archive-name", alias);
        Assert.Equal(new byte[] { 1 }, storage.Read(1));
        Assert.False(File.Exists(Path.Combine(current, "0001/date.npf")));
        Assert.Equal(new byte[] { 8 }, storage.Read(9998));
        Assert.Equal(new byte[] { 61 }, storage.Read(61));
        Assert.Equal(new byte[] { 76 }, storage.Read(76));
        Assert.Equal(new byte[] { 77 }, storage.Read(77));
        Assert.Equal("choice", File.ReadAllText(Path.Combine(current, "0077/cmt.npf")));
        Assert.False(File.Exists(Path.Combine(current, "0077/unrelated.bin")));
        storage.Write(61, [2]);
        Assert.Equal(new byte[] { 2 }, new SaveSlotStorage(current, product, "Default").Read(61));
        Assert.Equal(new byte[] { 61 }, oldStorage.Read(61));
        storage.Delete(77);
        SaveStorageLocation.ImportLocalizedSlots(Game, Writable, current, product, "Default");
        Assert.False(storage.Exists(77));
        Assert.True(File.Exists(Path.Combine(root, "0077/0077/0077.sav")));
    }

    [Fact]
    public void UnpackedSlotsMustMatchTheProductProfileAndChecksum()
    {
        const string product = "装甲恶鬼村正", old = "装甲悪鬼村正";
        string current = SaveStorageLocation.Select(Game, Writable, product, "Default");
        string root = Path.Combine(Game, "savedata");
        new SaveSlotStorage(root, "other", "Default").Write(1, [1]);
        new SaveSlotStorage(root, old, "other").Write(2, [2]);
        var incoming = new SaveSlotStorage(root, old, "Default");
        incoming.Write(3, [3]);
        string file = Path.Combine(root, "0003/0003.sav");
        byte[] bytes = File.ReadAllBytes(file);
        bytes[^1] ^= 1;
        File.WriteAllBytes(file, bytes);
        Write(root, "0003/thum.npf", "not a valid slot");
        var outside = new SaveSlotStorage(_root, old, "Default");
        outside.Write(4, [4]);
        Directory.CreateSymbolicLink(Path.Combine(root, "0004"), outside.SlotDirectory(4));
        incoming.Write(5, [5]);
        Assert.Null(SaveStorageLocation.ImportLocalizedSlots(Game, Writable, current, "other", "Default"));
        Assert.Empty(Directory.GetDirectories(current));
        string? alias = SaveStorageLocation.ImportLocalizedSlots(Game, Writable, current, product, "Default");
        Assert.Equal(new[] { Path.Combine(current, "0005") }, Directory.GetDirectories(current));
        Assert.Equal(new byte[] { 5 }, new SaveSlotStorage(current, product, "Default", localizedProduct: alias).Read(5));
    }

    private static void Write(string root, string relative, string value)
    {
        string path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, value);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
