namespace GowEditor.Serialization;

public static class TextureConverter
{
    public struct ConvertedTexture
    {
        public Gfx TextureGfx;
        public Gfx? PaletteGfx;
        public Txr Txr;
    }

    public static ConvertedTexture ConvertRGBA(byte[] pixelsRGBA, int width, int height,
        string texName, bool usePalette)
    {
        // Resize to power-of-2, max 256x256
        int potW = NextPowerOf2(Math.Min(width, 256));
        int potH = NextPowerOf2(Math.Min(height, 256));
        if (potW != width || potH != height)
        {
            pixelsRGBA = ResizeBilinear(pixelsRGBA, width, height, potW, potH);
            width = potW;
            height = potH;
        }

        if (usePalette)
            return ConvertPalette256(pixelsRGBA, width, height, texName);
        else
            return ConvertDirect32(pixelsRGBA, width, height, texName);
    }

    private static ConvertedTexture ConvertPalette256(byte[] pixelsRGBA, int width, int height, string texName)
    {
        // Quantize to 256 colors
        var (palette, indices) = MedianCutQuantize(pixelsRGBA, width, height, 256);

        // Build palette GFX: 16x16 PSMCT32 (256 entries x 4 bytes = 1024 bytes)
        var palData = new byte[256 * 4];
        for (int i = 0; i < 256; i++)
        {
            // Apply forward palette swizzle (IndexSwizzlePalette maps logical->physical)
            int swizzledIndex = Gfx.IndexSwizzlePalette(i);
            int srcIdx = Math.Min(i, palette.Length / 4 - 1);
            palData[swizzledIndex * 4 + 0] = palette[srcIdx * 4 + 0]; // R
            palData[swizzledIndex * 4 + 1] = palette[srcIdx * 4 + 1]; // G
            palData[swizzledIndex * 4 + 2] = palette[srcIdx * 4 + 2]; // B
            palData[swizzledIndex * 4 + 3] = ConvertAlphaToPS2(palette[srcIdx * 4 + 3]); // A
        }

        var paletteGfx = new Gfx
        {
            Magic = Gfx.GFX_MAGIC,
            Width = 16,
            Height = 16,
            RealHeight = 16,
            Encoding = 0,
            Bpi = 32,
            DataSize = (uint)palData.Length,
            Data = new[] { palData }
        };

        // Build texture GFX: PSMT8 linear (encoding=2 means linear, no swizzle)
        var texData = new byte[width * height];
        for (int i = 0; i < width * height; i++)
        {
            texData[i] = indices[i];
        }

        var textureGfx = new Gfx
        {
            Magic = Gfx.GFX_MAGIC,
            Width = (uint)width,
            Height = (uint)height,
            RealHeight = (uint)height,
            Encoding = 2, // Linear (no swizzle)
            Bpi = 8,
            DataSize = (uint)texData.Length,
            Data = new[] { texData }
        };

        // Build TXR — GFX tags are registered with "GFX_" prefix by WadTagBuilder
        var gfxName = TruncateName("GFX_" + texName, 24);
        var palName = TruncateName("PAL_" + texName, 24);
        var txr = new Txr
        {
            Magic = Txr.TXR_MAGIC,
            GfxName = gfxName,
            PalName = palName,
            SubTxrName = "",
            LODParamK = 0,
            LODMultiplier = 0,
            Flags = 0x010000, // 3D opaque
        };

        return new ConvertedTexture
        {
            TextureGfx = textureGfx,
            PaletteGfx = paletteGfx,
            Txr = txr
        };
    }

    private static ConvertedTexture ConvertDirect32(byte[] pixelsRGBA, int width, int height, string texName)
    {
        // Build single GFX: PSMCT32
        var texData = new byte[width * height * 4];
        for (int i = 0; i < width * height; i++)
        {
            texData[i * 4 + 0] = pixelsRGBA[i * 4 + 0]; // R
            texData[i * 4 + 1] = pixelsRGBA[i * 4 + 1]; // G
            texData[i * 4 + 2] = pixelsRGBA[i * 4 + 2]; // B
            texData[i * 4 + 3] = ConvertAlphaToPS2(pixelsRGBA[i * 4 + 3]); // A
        }

        var textureGfx = new Gfx
        {
            Magic = Gfx.GFX_MAGIC,
            Width = (uint)width,
            Height = (uint)height,
            RealHeight = (uint)height,
            Encoding = 0,
            Bpi = 32,
            DataSize = (uint)texData.Length,
            Data = new[] { texData }
        };

        var gfxName = TruncateName("GFX_" + texName, 24);
        var txr = new Txr
        {
            Magic = Txr.TXR_MAGIC,
            GfxName = gfxName,
            PalName = "",
            SubTxrName = "",
            LODParamK = 0,
            LODMultiplier = 0,
            Flags = 0x010000, // 3D opaque
        };

        return new ConvertedTexture
        {
            TextureGfx = textureGfx,
            PaletteGfx = null,
            Txr = txr
        };
    }

    private static byte ConvertAlphaToPS2(byte alpha)
    {
        // PS2 uses 0-128 range where 0x80 = full intensity
        return (byte)(alpha * 128 / 255);
    }

    private static string TruncateName(string name, int maxLen)
    {
        if (name.Length >= maxLen)
            return name.Substring(0, maxLen - 1);
        return name;
    }

    private static int NextPowerOf2(int value)
    {
        int pot = 1;
        while (pot < value) pot <<= 1;
        return pot;
    }

    private static byte[] ResizeBilinear(byte[] src, int srcW, int srcH, int dstW, int dstH)
    {
        var dst = new byte[dstW * dstH * 4];
        for (int y = 0; y < dstH; y++)
        {
            float srcY = (float)y / dstH * srcH;
            int y0 = Math.Min((int)srcY, srcH - 1);
            int y1 = Math.Min(y0 + 1, srcH - 1);
            float fy = srcY - y0;

            for (int x = 0; x < dstW; x++)
            {
                float srcX = (float)x / dstW * srcW;
                int x0 = Math.Min((int)srcX, srcW - 1);
                int x1 = Math.Min(x0 + 1, srcW - 1);
                float fx = srcX - x0;

                int i00 = (y0 * srcW + x0) * 4;
                int i10 = (y0 * srcW + x1) * 4;
                int i01 = (y1 * srcW + x0) * 4;
                int i11 = (y1 * srcW + x1) * 4;

                for (int c = 0; c < 4; c++)
                {
                    float v = src[i00 + c] * (1 - fx) * (1 - fy) +
                              src[i10 + c] * fx * (1 - fy) +
                              src[i01 + c] * (1 - fx) * fy +
                              src[i11 + c] * fx * fy;
                    dst[(y * dstW + x) * 4 + c] = (byte)Math.Clamp(v, 0, 255);
                }
            }
        }
        return dst;
    }

    // Median-cut color quantization
    private static (byte[] palette, byte[] indices) MedianCutQuantize(byte[] pixelsRGBA, int width, int height, int maxColors)
    {
        int pixelCount = width * height;

        // Collect unique colors
        var colorCounts = new Dictionary<uint, int>();
        for (int i = 0; i < pixelCount; i++)
        {
            uint key = (uint)(pixelsRGBA[i * 4] | (pixelsRGBA[i * 4 + 1] << 8) |
                              (pixelsRGBA[i * 4 + 2] << 16) | (pixelsRGBA[i * 4 + 3] << 24));
            colorCounts.TryGetValue(key, out int count);
            colorCounts[key] = count + 1;
        }

        // Build list of color entries
        var colors = new List<(byte R, byte G, byte B, byte A, int Count)>();
        foreach (var kv in colorCounts)
        {
            colors.Add(((byte)(kv.Key & 0xFF), (byte)((kv.Key >> 8) & 0xFF),
                        (byte)((kv.Key >> 16) & 0xFF), (byte)((kv.Key >> 24) & 0xFF), kv.Value));
        }

        // If already within palette size, use directly
        if (colors.Count <= maxColors)
        {
            var palette = new byte[colors.Count * 4];
            var indices = new byte[pixelCount];

            // Build lookup
            var colorToIndex = new Dictionary<uint, byte>();
            for (int i = 0; i < colors.Count; i++)
            {
                palette[i * 4 + 0] = colors[i].R;
                palette[i * 4 + 1] = colors[i].G;
                palette[i * 4 + 2] = colors[i].B;
                palette[i * 4 + 3] = colors[i].A;
                uint key = (uint)(colors[i].R | (colors[i].G << 8) | (colors[i].B << 16) | (colors[i].A << 24));
                colorToIndex[key] = (byte)i;
            }

            for (int i = 0; i < pixelCount; i++)
            {
                uint key = (uint)(pixelsRGBA[i * 4] | (pixelsRGBA[i * 4 + 1] << 8) |
                                  (pixelsRGBA[i * 4 + 2] << 16) | (pixelsRGBA[i * 4 + 3] << 24));
                indices[i] = colorToIndex[key];
            }

            return (palette, indices);
        }

        // Median-cut algorithm
        var buckets = new List<List<(byte R, byte G, byte B, byte A, int Count)>> { colors };

        while (buckets.Count < maxColors)
        {
            // Find largest bucket
            int largestIdx = 0;
            int largestSize = 0;
            for (int i = 0; i < buckets.Count; i++)
            {
                if (buckets[i].Count > largestSize)
                {
                    largestSize = buckets[i].Count;
                    largestIdx = i;
                }
            }

            if (largestSize <= 1) break;

            var bucket = buckets[largestIdx];

            // Find channel with greatest range
            byte minR = 255, maxR = 0, minG = 255, maxG = 0, minB = 255, maxB = 0;
            foreach (var c in bucket)
            {
                if (c.R < minR) minR = c.R; if (c.R > maxR) maxR = c.R;
                if (c.G < minG) minG = c.G; if (c.G > maxG) maxG = c.G;
                if (c.B < minB) minB = c.B; if (c.B > maxB) maxB = c.B;
            }

            int rangeR = maxR - minR, rangeG = maxG - minG, rangeB = maxB - minB;
            int splitChannel = (rangeR >= rangeG && rangeR >= rangeB) ? 0 :
                               (rangeG >= rangeB) ? 1 : 2;

            // Sort by split channel
            bucket.Sort((a, b) => splitChannel switch
            {
                0 => a.R.CompareTo(b.R),
                1 => a.G.CompareTo(b.G),
                _ => a.B.CompareTo(b.B),
            });

            // Split in half
            int mid = bucket.Count / 2;
            buckets[largestIdx] = bucket.GetRange(0, mid);
            buckets.Add(bucket.GetRange(mid, bucket.Count - mid));
        }

        // Build palette from bucket averages
        {
            var palette = new byte[buckets.Count * 4];
            for (int i = 0; i < buckets.Count; i++)
            {
                long sumR = 0, sumG = 0, sumB = 0, sumA = 0, totalCount = 0;
                foreach (var c in buckets[i])
                {
                    sumR += c.R * c.Count;
                    sumG += c.G * c.Count;
                    sumB += c.B * c.Count;
                    sumA += c.A * c.Count;
                    totalCount += c.Count;
                }
                palette[i * 4 + 0] = (byte)(sumR / totalCount);
                palette[i * 4 + 1] = (byte)(sumG / totalCount);
                palette[i * 4 + 2] = (byte)(sumB / totalCount);
                palette[i * 4 + 3] = (byte)(sumA / totalCount);
            }

            // Map pixels to nearest palette entry
            var indices = new byte[pixelCount];
            for (int i = 0; i < pixelCount; i++)
            {
                byte r = pixelsRGBA[i * 4], g = pixelsRGBA[i * 4 + 1], b = pixelsRGBA[i * 4 + 2];
                int bestIdx = 0;
                int bestDist = int.MaxValue;
                for (int p = 0; p < buckets.Count; p++)
                {
                    int dr = r - palette[p * 4]; int dg = g - palette[p * 4 + 1]; int db = b - palette[p * 4 + 2];
                    int dist = dr * dr + dg * dg + db * db;
                    if (dist < bestDist) { bestDist = dist; bestIdx = p; }
                }
                indices[i] = (byte)bestIdx;
            }

            return (palette, indices);
        }
    }
}
