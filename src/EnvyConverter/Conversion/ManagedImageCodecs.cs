using System.IO;
using System.Text;

namespace EnvyConverter.Conversion;

/// <summary>
/// Codificadores próprios, iguais em todos os sistemas, para os formatos que nem todo
/// sistema sabe gravar: BMP (24 bits), TIFF (sem compressão) e GIF (256 cores).
/// </summary>
public static class ManagedImageCodecs
{
    // ---------- BMP ----------

    public static byte[] EncodeBmp(RasterImage image)
    {
        int rowSize = (image.Width * 3 + 3) & ~3;
        int dataSize = rowSize * image.Height;
        using var ms = new MemoryStream(54 + dataSize);
        using var w = new BinaryWriter(ms);
        w.Write((byte)'B'); w.Write((byte)'M');
        w.Write(54 + dataSize); w.Write(0); w.Write(54);
        w.Write(40); w.Write(image.Width); w.Write(image.Height); w.Write((short)1); w.Write((short)24);
        w.Write(0); w.Write(dataSize); w.Write(3780); w.Write(3780); w.Write(0); w.Write(0);
        var row = new byte[rowSize];
        for (int y = image.Height - 1; y >= 0; y--) // BMP guarda de baixo para cima
        {
            for (int x = 0; x < image.Width; x++)
            {
                int i = (y * image.Width + x) * 4;
                row[x * 3] = image.Rgba[i + 2];
                row[x * 3 + 1] = image.Rgba[i + 1];
                row[x * 3 + 2] = image.Rgba[i];
            }
            w.Write(row);
        }
        return ms.ToArray();
    }

    // ---------- TIFF ----------

    public static byte[] EncodeTiff(RasterImage image)
    {
        bool alpha = image.HasTransparency;
        int spp = alpha ? 4 : 3;
        int dataSize = image.Width * image.Height * spp;
        var tags = new List<(ushort Tag, ushort Type, uint Count, uint Value)>();
        const int headerSize = 8;
        int bitsOffset = headerSize + dataSize;
        int resOffset = bitsOffset + spp * 2;
        int ifdOffset = resOffset + 16;

        tags.Add((256, 4, 1, (uint)image.Width));
        tags.Add((257, 4, 1, (uint)image.Height));
        tags.Add((258, 3, (uint)spp, (uint)bitsOffset));
        tags.Add((259, 3, 1, 1));                 // sem compressão
        tags.Add((262, 3, 1, 2));                 // RGB
        tags.Add((273, 4, 1, headerSize));        // início dos pixels
        tags.Add((277, 3, 1, (uint)spp));
        tags.Add((278, 4, 1, (uint)image.Height));
        tags.Add((279, 4, 1, (uint)dataSize));
        tags.Add((282, 5, 1, (uint)resOffset));
        tags.Add((283, 5, 1, (uint)(resOffset + 8)));
        tags.Add((284, 3, 1, 1));
        tags.Add((296, 3, 1, 2));
        if (alpha) tags.Add((338, 3, 1, 2));      // alfa não associado

        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write((byte)'I'); w.Write((byte)'I'); w.Write((ushort)42); w.Write((uint)ifdOffset);
        if (alpha)
            w.Write(image.Rgba);
        else
            for (int i = 0; i < image.Rgba.Length; i += 4) { w.Write(image.Rgba[i]); w.Write(image.Rgba[i + 1]); w.Write(image.Rgba[i + 2]); }
        for (int i = 0; i < spp; i++) w.Write((ushort)8);
        w.Write(96u); w.Write(1u); w.Write(96u); w.Write(1u);
        w.Write((ushort)tags.Count);
        foreach (var (tag, type, count, value) in tags)
        {
            w.Write(tag); w.Write(type); w.Write(count);
            if (type == 3 && count == 1) { w.Write((ushort)value); w.Write((ushort)0); }
            else w.Write(value);
        }
        w.Write(0u);
        return ms.ToArray();
    }

    /// <summary>Lê TIFF sem compressão (8 bits, RGB/RGBA/cinza). Usado onde o sistema não lê TIFF e na verificação.</summary>
    public static RasterImage DecodeTiff(byte[] data)
    {
        if (data.Length < 8) throw new InvalidDataException("TIFF vazio.");
        bool le = data[0] == 'I' && data[1] == 'I';
        if (!le && !(data[0] == 'M' && data[1] == 'M')) throw new InvalidDataException("Não é um TIFF.");
        ushort U16(int o) => le ? (ushort)(data[o] | data[o + 1] << 8) : (ushort)(data[o] << 8 | data[o + 1]);
        uint U32(int o) => le ? (uint)(data[o] | data[o + 1] << 8 | data[o + 2] << 16 | data[o + 3] << 24)
                              : (uint)(data[o] << 24 | data[o + 1] << 16 | data[o + 2] << 8 | data[o + 3]);
        if (U16(2) != 42) throw new InvalidDataException("Não é um TIFF.");

        int ifd = checked((int)U32(4));
        int count = U16(ifd);
        uint width = 0, height = 0, compression = 1, spp = 1, rowsPerStrip = uint.MaxValue, photometric = 2;
        uint[] offsets = Array.Empty<uint>(), byteCounts = Array.Empty<uint>();
        uint[] Values(int entry)
        {
            ushort type = U16(entry + 2); uint n = U32(entry + 4);
            int size = type == 3 ? 2 : 4;
            int at = n * size <= 4 ? entry + 8 : checked((int)U32(entry + 8));
            var result = new uint[n];
            for (int k = 0; k < n; k++) result[k] = size == 2 ? U16(at + k * 2) : U32(at + k * 4);
            return result;
        }
        for (int i = 0; i < count; i++)
        {
            int e = ifd + 2 + i * 12;
            switch (U16(e))
            {
                case 256: width = Values(e)[0]; break;
                case 257: height = Values(e)[0]; break;
                case 258: if (Values(e).Any(b => b != 8)) throw new InvalidDataException("TIFF com profundidade não suportada."); break;
                case 259: compression = Values(e)[0]; break;
                case 262: photometric = Values(e)[0]; break;
                case 273: offsets = Values(e); break;
                case 277: spp = Values(e)[0]; break;
                case 278: rowsPerStrip = Values(e)[0]; break;
                case 279: byteCounts = Values(e); break;
            }
        }
        if (compression != 1) throw new InvalidDataException("TIFF compactado não é suportado neste aparelho.");
        if (width == 0 || height == 0 || offsets.Length == 0 || width * (ulong)height > 200_000_000) throw new InvalidDataException("TIFF inválido.");

        var raw = new MemoryStream();
        for (int s = 0; s < offsets.Length; s++)
        {
            int len = s < byteCounts.Length ? (int)byteCounts[s] : 0;
            if (offsets[s] + (ulong)len > (ulong)data.Length) throw new InvalidDataException("TIFF truncado.");
            raw.Write(data, (int)offsets[s], len);
        }
        var pixels = raw.ToArray();
        if (pixels.Length < width * height * spp) throw new InvalidDataException("TIFF truncado.");

        var rgba = new byte[width * height * 4];
        for (int p = 0; p < width * height; p++)
        {
            int src = (int)(p * spp);
            if (spp >= 3)
            {
                rgba[p * 4] = pixels[src]; rgba[p * 4 + 1] = pixels[src + 1]; rgba[p * 4 + 2] = pixels[src + 2];
                rgba[p * 4 + 3] = spp >= 4 ? pixels[src + 3] : (byte)255;
            }
            else
            {
                byte v = photometric == 0 ? (byte)(255 - pixels[src]) : pixels[src];
                rgba[p * 4] = rgba[p * 4 + 1] = rgba[p * 4 + 2] = v;
                rgba[p * 4 + 3] = 255;
            }
        }
        return new RasterImage((int)width, (int)height, rgba);
    }

    // ---------- GIF ----------

    public static byte[] EncodeGif(RasterImage image)
    {
        var (palette, indices, transparent) = Quantize(image);
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(Encoding.ASCII.GetBytes("GIF89a"));
        w.Write((ushort)image.Width); w.Write((ushort)image.Height);
        w.Write((byte)0xF7); w.Write((byte)0); w.Write((byte)0); // paleta global de 256 cores
        for (int i = 0; i < 256; i++)
        {
            if (i < palette.Count) { w.Write(palette[i].R); w.Write(palette[i].G); w.Write(palette[i].B); }
            else { w.Write((byte)0); w.Write((byte)0); w.Write((byte)0); }
        }
        if (transparent >= 0)
        {
            w.Write((byte)0x21); w.Write((byte)0xF9); w.Write((byte)4);
            w.Write((byte)1); w.Write((ushort)0); w.Write((byte)transparent); w.Write((byte)0);
        }
        w.Write((byte)0x2C); w.Write((ushort)0); w.Write((ushort)0);
        w.Write((ushort)image.Width); w.Write((ushort)image.Height); w.Write((byte)0);
        w.Write((byte)8);
        var lzw = Lzw(indices, 8);
        for (int i = 0; i < lzw.Length; i += 255)
        {
            int n = Math.Min(255, lzw.Length - i);
            w.Write((byte)n); w.Write(lzw, i, n);
        }
        w.Write((byte)0);
        w.Write((byte)0x3B);
        return ms.ToArray();
    }

    private static (List<(byte R, byte G, byte B)> Palette, byte[] Indices, int Transparent) Quantize(RasterImage image)
    {
        var px = image.Rgba;
        int n = image.Width * image.Height;
        bool hasTransparent = false;
        var exact = new Dictionary<int, int>();
        for (int p = 0; p < n && exact.Count <= 256; p++)
        {
            if (px[p * 4 + 3] < 128) { hasTransparent = true; continue; }
            exact.TryAdd(px[p * 4] << 16 | px[p * 4 + 1] << 8 | px[p * 4 + 2], 0);
        }
        int maxColors = hasTransparent ? 255 : 256;
        var palette = new List<(byte, byte, byte)>();
        var indices = new byte[n];

        if (exact.Count <= maxColors)
        {
            // Poucas cores: paleta exata, sem perda nenhuma.
            foreach (var key in exact.Keys.ToList()) { exact[key] = palette.Count; palette.Add(((byte)(key >> 16), (byte)(key >> 8), (byte)key)); }
            int t = hasTransparent ? palette.Count : -1;
            for (int p = 0; p < n; p++)
                indices[p] = px[p * 4 + 3] < 128 ? (byte)t : (byte)exact[px[p * 4] << 16 | px[p * 4 + 1] << 8 | px[p * 4 + 2]];
            if (hasTransparent) palette.Add((0, 0, 0));
            return (palette, indices, t);
        }

        // Muitas cores (fotos): as cores mais frequentes num espaço de 15 bits.
        var counts = new long[32768]; var sumR = new long[32768]; var sumG = new long[32768]; var sumB = new long[32768];
        for (int p = 0; p < n; p++)
        {
            if (px[p * 4 + 3] < 128) continue;
            int k = (px[p * 4] >> 3) << 10 | (px[p * 4 + 1] >> 3) << 5 | (px[p * 4 + 2] >> 3);
            counts[k]++; sumR[k] += px[p * 4]; sumG[k] += px[p * 4 + 1]; sumB[k] += px[p * 4 + 2];
        }
        foreach (int k in Enumerable.Range(0, 32768).Where(k => counts[k] > 0).OrderByDescending(k => counts[k]).Take(maxColors))
            palette.Add(((byte)(sumR[k] / counts[k]), (byte)(sumG[k] / counts[k]), (byte)(sumB[k] / counts[k])));
        int transparentIndex = hasTransparent ? palette.Count : -1;
        var cache = new short[32768];
        Array.Fill(cache, (short)-1);
        for (int p = 0; p < n; p++)
        {
            if (px[p * 4 + 3] < 128) { indices[p] = (byte)transparentIndex; continue; }
            int k = (px[p * 4] >> 3) << 10 | (px[p * 4 + 1] >> 3) << 5 | (px[p * 4 + 2] >> 3);
            if (cache[k] < 0)
            {
                int r = (k >> 10) << 3 | 4, g = ((k >> 5) & 31) << 3 | 4, b = (k & 31) << 3 | 4;
                int best = 0, bestDist = int.MaxValue;
                for (int c = 0; c < palette.Count; c++)
                {
                    int dr = palette[c].Item1 - r, dg = palette[c].Item2 - g, db = palette[c].Item3 - b;
                    int d = dr * dr * 2 + dg * dg * 4 + db * db * 3;
                    if (d < bestDist) { bestDist = d; best = c; }
                }
                cache[k] = (short)best;
            }
            indices[p] = (byte)cache[k];
        }
        if (hasTransparent) palette.Add((0, 0, 0));
        return (palette, indices, transparentIndex);
    }

    private static byte[] Lzw(byte[] indices, int minCodeSize)
    {
        int clear = 1 << minCodeSize, end = clear + 1;
        var output = new List<byte>();
        int bitBuffer = 0, bitCount = 0, codeSize = minCodeSize + 1, next = end + 1;
        var table = new Dictionary<int, int>();
        void Emit(int code)
        {
            bitBuffer |= code << bitCount; bitCount += codeSize;
            while (bitCount >= 8) { output.Add((byte)bitBuffer); bitBuffer >>= 8; bitCount -= 8; }
        }
        Emit(clear);
        if (indices.Length == 0) { Emit(end); if (bitCount > 0) output.Add((byte)bitBuffer); return output.ToArray(); }
        int prefix = indices[0];
        for (int i = 1; i < indices.Length; i++)
        {
            int c = indices[i];
            int key = prefix << 8 | c;
            if (table.TryGetValue(key, out int code)) { prefix = code; continue; }
            Emit(prefix);
            if (next < 4096)
            {
                table[key] = next++;
                if (next > (1 << codeSize) && codeSize < 12) codeSize++;
            }
            else
            {
                Emit(clear); table.Clear(); codeSize = minCodeSize + 1; next = end + 1;
            }
            prefix = c;
        }
        Emit(prefix);
        Emit(end);
        if (bitCount > 0) output.Add((byte)bitBuffer);
        return output.ToArray();
    }
}
