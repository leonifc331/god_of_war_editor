using GowEditor.Core.Resources;
using OpenTK.Graphics.OpenGL4;

namespace GowEditor.Rendering;

public class TextureManager : IDisposable
{
    private readonly Dictionary<Guid, int> _textureCache = new();

    public TextureManager()
    {
    }

    public int GetOrUploadTexture(GowTexture texture)
    {
        if (_textureCache.TryGetValue(texture.Id, out int textureId))
        {
            return textureId;
        }

        var pixelData = texture.GetPixelData();
        if (pixelData == null || pixelData.Length == 0)
        {
            var gfxVal = texture.Gfx.Value;
            var palVal = texture.Pal.Value;
            Console.WriteLine($"Warning: No pixel data for texture {texture.Metadata.Name}"
                + $" gfxName='{texture.TxrData.GfxName}' palName='{texture.TxrData.PalName}'"
                + $" gfxResolved={gfxVal != null} palResolved={palVal != null}"
                + $" gfxDataLen={gfxVal?.GfxData?.Data?.Length ?? -1}"
                + $" palDataLen={palVal?.GfxData?.Data?.Length ?? -1}"
                + $" subTxr='{texture.TxrData.SubTxrName}'"
                + $" lodK={texture.TxrData.LODParamK} lodMul={texture.TxrData.LODMultiplier}");
            _textureCache[texture.Id] = 0;
            return 0;
        }

        var gfx = texture.Gfx.Value;
        if (gfx == null)
        {
            Console.WriteLine($"Warning: GFX not resolved for texture {texture.Metadata.Name}");
            return 0;
        }

        int width = (int)gfx.GfxData.Width;
        int height = (int)gfx.GfxData.RealHeight;

        textureId = UploadRGBA(pixelData[0], width, height);

        if (textureId != 0)
        {
            _textureCache[texture.Id] = textureId;
            // Console.WriteLine($"Uploaded texture {texture.Metadata.Name} ({width}x{height}) to GPU");
        }

        return textureId;
    }

    public int GetOrUploadMaterialTexture(GowMaterial material)
    {
        if (material.Textures.Count == 0)
        {
            return 0;
        }

        var texture = material.Textures[0];
        if (texture == null)
        {
            return 0;
        }

        return GetOrUploadTexture(texture);
    }

    public static int UploadRGBA(byte[] pixelData, int width, int height)
    {
        if (pixelData == null || pixelData.Length == 0)
        {
            return 0;
        }

        int expectedSize = width * height * 4;
        if (pixelData.Length < expectedSize)
        {
            Console.WriteLine($"Warning: Pixel data too small ({pixelData.Length} < {expectedSize})");
            return 0;
        }

        int textureId = GL.GenTexture();
        GL.BindTexture(TextureTarget.Texture2D, textureId);

        GL.TexImage2D(
            TextureTarget.Texture2D,
            0,
            PixelInternalFormat.Rgba,
            width,
            height,
            0,
            OpenTK.Graphics.OpenGL4.PixelFormat.Rgba,
            PixelType.UnsignedByte,
            pixelData
        );

        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.Repeat);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.Repeat);

        GL.BindTexture(TextureTarget.Texture2D, 0);

        return textureId;
    }

    public void InvalidateTexture(Guid textureId)
    {
        if (_textureCache.TryGetValue(textureId, out int glTextureId))
        {
            GL.DeleteTexture(glTextureId);
            _textureCache.Remove(textureId);
        }
    }

    public void Dispose()
    {
        foreach (var textureId in _textureCache.Values)
        {
            GL.DeleteTexture(textureId);
        }
        _textureCache.Clear();
        GC.SuppressFinalize(this);
    }
}
