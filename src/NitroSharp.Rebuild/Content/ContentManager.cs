using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NitroSharp.Utilities;
using Veldrid;

namespace NitroSharp.Content;

internal readonly struct AssetRef<T> : IEquatable<AssetRef<T>>, IDisposable
    where T : class, IDisposable
{
    private readonly ContentManager _contentManager;

    public readonly string Path;
    public readonly FreeListHandle Handle;

    public AssetRef(ContentManager contentManager, string path, FreeListHandle handle)
    {
        _contentManager = contentManager;
        Path = path;
        Handle = handle;
    }

    public AssetRef<T> Clone()
    {
        _contentManager.IncrementRefCount(Handle);
        return this;
    }

    public void Dispose()
    {
        _contentManager.ReleaseRef(this);
    }

    public bool Equals(AssetRef<T> other) => Handle.Equals(other.Handle);
    public override int GetHashCode() => Handle.GetHashCode();
    public override string ToString() => $"Asset '{Path}'";
}

internal sealed class ContentManager : IDisposable
{
    private static readonly Encoding s_defaultEncoding;

    private readonly TextureLoader _textureLoader;

    private readonly FreeList<CacheEntry> _cache;
    private readonly Dictionary<(string Path, int? Stencil), FreeListHandle> _strongHandles = [];
    private readonly ConcurrentBag<(FreeListHandle Handle, IDisposable? Asset)> _loadedAssets = [];
    private volatile int _nbPending;

    private readonly VfsNode _root;
    private readonly Encoding _encoding;
    private readonly Func<MemoryMappedFile, Encoding, ArchiveFile?>[] _archiveLoadFuncs;

    [StructLayout(LayoutKind.Auto)]
    private struct CacheEntry
    {
        public (string Path, int? Stencil) Key;
        public uint RefCount;
        public bool Loaded;
        public TextureSizeU TextureSize;
        public IDisposable? Asset;
    }

    static ContentManager()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        s_defaultEncoding = Encoding.GetEncoding("shift-jis");
    }

    public ContentManager(
        string rootDirectory,
        TextureLoader textureLoader,
        MountPoint[]? mountPoints,
        Encoding? encoding = null,
        string? npaScheme = null)
    {
        RootDirectory = rootDirectory;
        _textureLoader = textureLoader;
        _cache = new FreeList<CacheEntry>();
        _encoding = encoding ?? s_defaultEncoding;
        _root = new VfsNode();
        _archiveLoadFuncs =
        [
            (file, names) => NpaFile.TryLoad(file, names, npaScheme),
            AfsFile.TryLoad,
            LegacyPakArchive.TryLoad
        ];
        if (mountPoints is not null)
        {
            foreach (MountPoint mountPoint in mountPoints)
            {
                TryAddMount(mountPoint);
            }
        }
    }

    public string RootDirectory { get; }

    public Texture LoadTexture(string path, bool staging)
    {
        Stream stream = OpenStream(path);
        return _textureLoader.LoadTexture(stream, staging);
    }

    internal Texture LoadTexture(Stream stream) => _textureLoader.LoadTexture(stream, staging: false);

    public T? TryGet<T>(AssetRef<T> assetRef) where T : class, IDisposable
        => _cache.Get(assetRef.Handle).Asset as T;

    public T Get<T>(AssetRef<T> assetRef)
        where T : class, IDisposable
    {
        if (_cache.Get(assetRef.Handle).Asset is not T loadedAsset)
        {
            throw new InvalidOperationException(
                $"BUG: asset '{assetRef.Path}' is missing from the cache."
            );
        }

        return loadedAsset;
    }

    // TODO: consider replacing with RequestAsset<T>
    public void IncrementRefCount(FreeListHandle handle) => _cache.Get(handle).RefCount++;

    public TextureSizeU GetTextureSize(AssetRef<Texture> textureRef)
        => _cache.Get(textureRef.Handle).TextureSize;

    internal AssetRef<Texture>? RequestTransitionMask(string path)
    {
        var mask = RequestTexture(path);
        string extension = Path.GetExtension(path);
        if (mask is null && extension.Length > 0)
        {
            string singleExtension = path[..^extension.Length];
            if (singleExtension.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                return RequestTexture(singleExtension);
        }
        return mask;
    }

    public AssetRef<Texture>? RequestTexture(string path, bool staging = false, int? stencil = null)
    {
        var key = (path, stencil);
        if (_strongHandles.TryGetValue(key, out FreeListHandle existing))
        {
            IncrementRefCount(existing);
            return new AssetRef<Texture>(this, path, existing);
        }

        Stream? stream = null;
        FreeListHandle handle;
        try
        {
            stream = OpenStream(path);
            TextureSizeU size = _textureLoader.GetTextureSize(stream);
            handle = _cache.Insert(new CacheEntry
            {
                Key = key,
                TextureSize = size,
                RefCount = 1
            });
            _strongHandles.Add(key, handle);
        }
        catch
        {
            stream?.Dispose();
            return null;
        }
        Interlocked.Increment(ref _nbPending);
        _ = Task.Run(() =>
        {
            try
            {
                Texture tex = _textureLoader.LoadTexture(stream, staging, stencil);
                _loadedAssets.Add((handle, tex));
            }
            catch
            {
                _loadedAssets.Add((handle, null));
            }
        });
        return new AssetRef<Texture>(this, path, handle);
    }

    public void ReleaseRef<T>(AssetRef<T> assetRef)
        where T : class, IDisposable
    {
        ref CacheEntry cacheEntry = ref _cache.Get(assetRef.Handle);
        if (--cacheEntry.RefCount == 0 && cacheEntry.Loaded)
        {
            cacheEntry.Asset?.Dispose();
            _strongHandles.Remove(cacheEntry.Key);
            _cache.Free(assetRef.Handle);
        }
    }

    public bool ResolveAssets()
    {
        if (_nbPending > 0)
        {
            while (_loadedAssets.TryTake(out var result))
            {
                Interlocked.Decrement(ref _nbPending);
                ref CacheEntry cacheEntry = ref _cache.Get(result.Handle);
                if (cacheEntry.RefCount == 0)
                {
                    result.Asset?.Dispose();
                    _strongHandles.Remove(cacheEntry.Key);
                    _cache.Free(result.Handle);
                    continue;
                }
                cacheEntry.Asset = result.Asset;
                cacheEntry.Loaded = true;
            }
        }

        return _nbPending == 0;
    }

    public Stream? TryOpenStream(string path)
    {
        try
        {
            return OpenStream(path);
        }
        catch
        {
            return null;
        }
    }

    private string? FindLooseFile(string path)
    {
        // Android app storage can be case-sensitive. Preserve authored names
        // before trying the lowercase filenames used by older installations.
        string exact = Path.Combine(RootDirectory, path);
        if (File.Exists(exact)) return exact;

        string filename = Path.GetFileName(path);
        string lower = filename.ToLowerInvariant();
        if (filename == lower) return null;
        string fallback = Path.Combine(RootDirectory, Path.GetDirectoryName(path) ?? "", lower);
        return File.Exists(fallback) ? fallback : null;
    }

    public bool Contains(string path) => FindLooseFile(path) is not null || LocateFileInArchives(path) is not null;

    private Stream OpenStream(string path)
    {
        if (FindLooseFile(path) is { } fullPath)
        {
            return File.OpenRead(fullPath);
        }

        (ArchiveFile, string)? archiveDetails = LocateFileInArchives(path);
        if (archiveDetails is null)
        {
            throw new FileNotFoundException("File not found in the VFS", path);
        }
        (ArchiveFile archive, string archivePath) = archiveDetails.Value;
        return archive.OpenStream(archivePath);
    }

    private void TryAddMount(in MountPoint mountPoint)
    {
        VfsNode head = _root;
        string[] pathParts = mountPoint.MountName.ToLowerInvariant().Split("/", StringSplitOptions.RemoveEmptyEntries);
        foreach (string part in pathParts)
        {
            head.Children ??= new Dictionary<string, VfsNode>();
            if (!head.Children.TryGetValue(part, out VfsNode? value))
            {
                value = new VfsNode();
                head.Children[part] = value;
            }
            head = value;
        }

        string fullPath = Path.Combine(RootDirectory, mountPoint.ArchiveName);
        if (File.Exists(fullPath))
        {
            var file = MemoryMappedFile.CreateFromFile(
                fullPath,
                FileMode.Open,
                mapName: null,
                capacity: 0,
                MemoryMappedFileAccess.Read
            );
            ArchiveFile? archive = _archiveLoadFuncs
                .Select(load => load(file, _encoding))
                .FirstOrDefault(archive => archive is not null);
            if (archive is null)
            {
                throw new FileLoadException("Archive format not recognized", fullPath);
            }
            if (mountPoint.FileNamesIni is { } fileNamesIni)
            {
                // Only AFSFile supports INI files
                ((AfsFile)archive).LoadFileNames(OpenStream(fileNamesIni));
            }
            head.MountedArchives.Add(archive);
        }
        else
        {
            // Only AFSFile supports sub-archives
            (ArchiveFile, string)? parentArchiveDetails = LocateFileInArchives(mountPoint.ArchiveName);
            if (parentArchiveDetails is null)
            {
                return;
            }
            (ArchiveFile parentArchive, string archivePath) = parentArchiveDetails.Value;
            var archive = AfsFile.Load((AfsFile) parentArchive, archivePath, _encoding);
            if (mountPoint.FileNamesIni is { } fileNamesIni)
            {
                archive.LoadFileNames(OpenStream(fileNamesIni));
            }
            head.MountedArchives.Add(archive);
        }
    }

    private (ArchiveFile archive, string path)? LocateFileInArchives(string path)
    {
        string[] pathParts = path.ToLowerInvariant().Split("/");
        VfsNode head = _root;
        var nodes = new List<VfsNode>(pathParts.Length + 1) { head };
        for (int depth = 0; depth < pathParts.Length - 1; depth++)
        {
            if (head.Children is null || !head.Children.TryGetValue(pathParts[depth], out VfsNode? child))
                break;
            head = child;
            nodes.Add(head);
        }

        // Prefer the deepest mount, then fall back to archives mounted at an
        // ancestor when a more specific directory node exists but has no file.
        for (int depth = nodes.Count - 1; depth >= 0; depth--)
        {
            string archivePath = string.Join("/", pathParts, depth, pathParts.Length - depth);
            foreach (ArchiveFile archive in nodes[depth].MountedArchives)
            {
                if (archive.Contains(archivePath))
                    return (archive, archivePath);
            }
        }

        return null;
    }

    public void Dispose()
    {
        // Texture workers read archive streams and submit uploads. Drain them
        // before disposing the archives or the graphics device on game exit.
        SpinWait.SpinUntil(ResolveAssets);
        foreach ((_, FreeListHandle handle) in _strongHandles)
        {
            _cache.Get(handle).Asset?.Dispose();
        }
        _strongHandles.Clear();
        _textureLoader.Dispose();
        _root.Dispose();
    }
}
