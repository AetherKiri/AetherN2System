using System;
using System.Threading;
using System.Threading.Tasks;
using FFmpeg.AutoGen;
using NitroSharp.Graphics;
using Veldrid;

namespace NitroSharp.Media;

public readonly record struct VideoFrameInfo(int Serial, double Timestamp, double Duration);

internal readonly ref struct YCbCrFrame(
    YCbCrBufferInternal buffer,
    uint index,
    int serial,
    uint width,
    uint height,
    double timestamp,
    double duration)
{
    public readonly int Serial = serial;
    public readonly double Timestamp = timestamp;

    public VideoFrameInfo GetInfo() => new(Serial, Timestamp, duration);

    public void CopyToDeviceMemory(CommandList commandList)
    {
        YCbCrTextures textures  = buffer.GetTextures();
        commandList.CopyTexture(
            source: textures.LumaStaging,
            srcX: 0, srcY: 0, srcZ: 0,
            srcMipLevel: 0,
            srcBaseArrayLayer: index,
            destination: textures.Luma,
            dstX: 0, dstY: 0, dstZ: 0,
            dstMipLevel: 0, dstBaseArrayLayer: 0,
            width, height,
            depth: 1, layerCount: 1
        );
        commandList.CopyTexture(
            source: textures.ChromaStaging,
            srcX: 0, srcY: 0, srcZ: 0,
            srcMipLevel: 0,
            srcBaseArrayLayer: index * 2,
            destination: textures.Chroma,
            dstX: 0, dstY: 0, dstZ: 0,
            dstMipLevel: 0, dstBaseArrayLayer: 0,
            width / 2, height / 2,
            depth: 1, layerCount: 2
        );
    }

    public void Dispose()
    {
        buffer.TakeFrame();
    }
}

internal readonly struct YCbCrBufferWriter(YCbCrBufferInternal buffer)
{
    public ValueTask WriteFrameAsync(AVFrame frame, int serial, double timestamp, double duration, CancellationToken cancellation)
        => buffer.WriteFrameAsync(frame, serial, timestamp, duration, cancellation);
}

internal readonly struct YCbCrBufferReader(YCbCrBufferInternal buffer)
{
    public bool PeekFrame(out YCbCrFrame frame) => buffer.PeekFrame(out frame);

    public void ReleaseFrame() => buffer.TakeFrame();

    public (Texture luma, Texture chroma) GetDeviceTextures()
    {
        YCbCrTextures textures = buffer.GetTextures();
        return (textures.Luma, textures.Chroma);
    }
}

internal interface YCbCrBufferInternal
{
    YCbCrTextures GetTextures();
    ValueTask WriteFrameAsync(AVFrame frame, int serial, double timestamp, double duration, CancellationToken cancellation);
    bool PeekFrame(out YCbCrFrame frame);
    void TakeFrame();
}

internal readonly struct YCbCrTextures : IDisposable
{
    public readonly Texture LumaStaging;
    public readonly Texture Luma;
    public readonly Texture ChromaStaging;
    public readonly Texture Chroma;

    public YCbCrTextures(ResourceFactory resourceFactory, uint width, uint height, uint bufferSize)
    {
        (LumaStaging, Luma) = create(resourceFactory,
            width, height,
            cpuLayerCount: bufferSize, gpuLayerCount: 1
        );
        (ChromaStaging, Chroma) = create(resourceFactory,
            width / 2, height / 2,
            cpuLayerCount: bufferSize * 2, gpuLayerCount: 2
        );
        return;

        static (Texture, Texture) create(
            ResourceFactory rf,
            uint w, uint h,
            uint cpuLayerCount, uint gpuLayerCount)
        {
            var desc = TextureDescription.Texture2D(
                w, h, mipLevels: 1, cpuLayerCount,
                PixelFormat.R8_UNorm, TextureUsage.Staging
            );
            Texture staging = rf.CreateTexture(in desc);
            desc.Usage = TextureUsage.Sampled;
            desc.ArrayLayers = gpuLayerCount;
            Texture sampled = rf.CreateTexture(in desc);
            return (staging, sampled);
        }
    }

    public void Dispose()
    {
        LumaStaging.Dispose();
        ChromaStaging.Dispose();
        Luma.Dispose();
        Chroma.Dispose();
    }
}

internal sealed class YCbCrBuffer : YCbCrBufferInternal, IDisposable
{
    private const int BufferSize = 48;

    private readonly GraphicsDevice _gd;
    private readonly uint _width;
    private readonly uint _height;
    private readonly YCbCrTextures _textures;
    private readonly VideoFrameInfo[] _frameInfo = new VideoFrameInfo[BufferSize];

    private int _head;
    private volatile int _tail;
    // One slot stays empty to distinguish full from empty. Cancelling a blocked
    // producer must not reset the indices while the GPU still owns a frame.
    private readonly SemaphoreSlim _freeSlots = new(BufferSize - 1, BufferSize - 1);

    public YCbCrBuffer(GraphicsDevice graphicsDevice, uint width, uint height)
    {
        _gd = graphicsDevice;
        _width = width;
        _height = height;
        _textures = new YCbCrTextures(_gd.ResourceFactory, width, height, BufferSize);
        Writer = new YCbCrBufferWriter(this);
        Reader = new YCbCrBufferReader(this);
    }

    public YCbCrBufferWriter Writer { get; }
    public YCbCrBufferReader Reader { get; }

    YCbCrTextures YCbCrBufferInternal.GetTextures() => _textures;

    async ValueTask YCbCrBufferInternal.WriteFrameAsync(
        AVFrame frame, int serial, double timestamp, double duration, CancellationToken cancellation)
    {
        await _freeSlots.WaitAsync(cancellation).ConfigureAwait(false);
        int tail = _tail;
        uint index = (uint)tail;
        MappedResource luma = _gd.Map(_textures.LumaStaging, MapMode.Write, index);
        MappedResource cb = _gd.Map(_textures.ChromaStaging, MapMode.Write, index * 2);
        MappedResource cr = _gd.Map(_textures.ChromaStaging, MapMode.Write, index * 2 + 1);
        CopyPlane(frame, plane: 0, (uint)frame.width, (uint)frame.height, luma);
        CopyPlane(frame, plane: 1, (uint)frame.width / 2, (uint)frame.height / 2, cb);
        CopyPlane(frame, plane: 2, (uint)frame.width / 2, (uint)frame.height / 2, cr);
        _gd.Unmap(_textures.LumaStaging, index);
        _gd.Unmap(_textures.ChromaStaging, index * 2);
        _gd.Unmap(_textures.ChromaStaging, index * 2 + 1);

        _frameInfo[index] = new VideoFrameInfo(serial, timestamp, duration);

        _tail = Inc(tail);
    }

    bool YCbCrBufferInternal.PeekFrame(out YCbCrFrame frame)
    {
        int head = _head;
        if (head == _tail)
        {
            frame = default;
            return false;
        }

        VideoFrameInfo frameInfo = _frameInfo[head];
        frame = new YCbCrFrame(
            this, (uint)head, frameInfo.Serial,
            _width, _height,
            frameInfo.Timestamp, frameInfo.Duration
        );
        return true;
    }

    void YCbCrBufferInternal.TakeFrame()
    {
        int head = _head;
        if (head == _tail)
        {
            empty();
        }

        _head = Inc(head);
        _freeSlots.Release();

        static void empty()
        {
            throw new InvalidOperationException("The video buffer is empty.");
        }
    }

    private static int Inc(int i) => (i + 1) % BufferSize;

    private static unsafe void CopyPlane(
        in AVFrame frame,
        int plane,
        uint w, uint h,
        in MappedResource dstTexture)
    {
        byte* srcData = frame.data[(uint)plane];
        byte* dstData = (byte*)dstTexture.Data;
        uint srcRowPitch = (uint)frame.linesize[(uint)plane];
        GraphicsUtils.CopyTextureRegion(
            srcData, srcX: 0, srcY: 0, srcZ: 0,
            srcRowPitch, srcDepthPitch: (uint)(frame.linesize[0] * frame.height),
            dstData, dstX: 0, dstY: 0, dstZ: 0,
            dstTexture.RowPitch, dstTexture.DepthPitch,
            w, h, depth: 1, bytesPerPixel: 1
        );
    }

    public void Dispose()
    {
        _freeSlots.Dispose();
        _textures.Dispose();
    }
}
