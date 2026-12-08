using System;
using System.IO;
using Veldrid;

namespace NitroSharp.Content;

internal abstract class TextureLoader : IDisposable
{
    protected readonly GraphicsDevice _gd;
    protected readonly ResourceFactory _rf;
    private readonly CommandList _cl;

    protected TextureLoader(GraphicsDevice graphicsDevice)
    {
        _gd = graphicsDevice;
        _rf = graphicsDevice.ResourceFactory;
        _cl = _gd.ResourceFactory.CreateCommandList();
        _cl.Name = "Content loading";
    }

    protected abstract Texture LoadStaging(Stream stream);
    public abstract TextureSizeU GetTextureSize(Stream stream);

    public Texture LoadTexture(Stream stream, bool staging, int? stencil = null)
    {
        using (stream)
        {
            Texture stagingTex = LoadStaging(stream);
            try
            {
                if (stencil is { } level) ApplyStencil(stagingTex, level);
            }
            catch
            {
                stagingTex.Dispose();
                throw;
            }
            if (staging) return stagingTex;
            using (stagingTex)
            {
                return Upload(stagingTex);
            }
        }
    }

    private Texture Upload(Texture stagingTex)
    {
        Texture sampledTex = _rf.CreateTexture(TextureDescription.Texture2D(
            stagingTex.Width, stagingTex.Height, mipLevels: 1, arrayLayers: 1,
            PixelFormat.R8_G8_B8_A8_UNorm, TextureUsage.Sampled
        ));
        try
        {
            using CommandList cl = _gd.ResourceFactory.CreateCommandList();
            cl.Begin();
            cl.CopyTexture(source: stagingTex, destination: sampledTex);
            cl.End();
            _gd.SubmitCommands(cl);
            return sampledTex;
        }
        catch
        {
            sampledTex.Dispose();
            throw;
        }
    }

    private unsafe void ApplyStencil(Texture texture, int level)
    {
        MappedResource map = _gd.Map(texture, MapMode.ReadWrite);
        try
        {
            for (uint y = 0; y < texture.Height; y++)
            {
                var row = new Span<byte>((byte*)map.Data + y * map.RowPitch, checked((int)texture.Width * 4));
                for (int pixel = 0; pixel < row.Length; pixel += 4)
                {
                    byte alpha = row[pixel + 3];
                    byte mask = level switch
                    {
                        128 => alpha,
                        0 => alpha == 0 ? byte.MaxValue : (byte)0,
                        255 => alpha == 255 ? byte.MaxValue : (byte)0,
                        _ => alpha is > 0 and < 255 ? byte.MaxValue : (byte)0
                    };
                    row.Slice(pixel, 4).Fill(mask);
                }
            }
        }
        finally
        {
            _gd.Unmap(texture);
        }
    }

    public virtual void Dispose()
    {
        _cl.Dispose();
    }
}
