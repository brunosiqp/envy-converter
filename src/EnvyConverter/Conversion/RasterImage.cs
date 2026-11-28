using System.IO;

namespace EnvyConverter.Conversion;

/// <summary>Imagem em memória: pixels RGBA de 8 bits, sem pré-multiplicação, já na rotação certa.</summary>
public sealed class RasterImage
{
    public RasterImage(int width, int height, byte[] rgba)
    {
        if (width < 1 || height < 1 || rgba.Length != width * height * 4)
            throw new InvalidDataException("Imagem com tamanho inválido.");
        Width = width;
        Height = height;
        Rgba = rgba;
    }

    public int Width { get; }
    public int Height { get; }
    public byte[] Rgba { get; }

    public bool HasTransparency
    {
        get
        {
            for (int i = 3; i < Rgba.Length; i += 4)
                if (Rgba[i] != 255) return true;
            return false;
        }
    }

    /// <summary>Aplica fundo branco: áreas transparentes não viram preto em JPG/BMP.</summary>
    public RasterImage OnWhite()
    {
        if (!HasTransparency) return this;
        var output = new byte[Rgba.Length];
        for (int i = 0; i < Rgba.Length; i += 4)
        {
            int a = Rgba[i + 3];
            output[i] = (byte)((Rgba[i] * a + 255 * (255 - a) + 127) / 255);
            output[i + 1] = (byte)((Rgba[i + 1] * a + 255 * (255 - a) + 127) / 255);
            output[i + 2] = (byte)((Rgba[i + 2] * a + 255 * (255 - a) + 127) / 255);
            output[i + 3] = 255;
        }
        return new RasterImage(Width, Height, output);
    }

    /// <summary>Gira/espelha conforme a orientação EXIF (1 a 8) de fotos de celular e câmera.</summary>
    public RasterImage Oriented(int exifOrientation)
    {
        if (exifOrientation is < 2 or > 8) return this;
        bool swap = exifOrientation >= 5;
        int w = swap ? Height : Width, h = swap ? Width : Height;
        var output = new byte[Rgba.Length];
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
            {
                (int nx, int ny) = exifOrientation switch
                {
                    2 => (Width - 1 - x, y),
                    3 => (Width - 1 - x, Height - 1 - y),
                    4 => (x, Height - 1 - y),
                    5 => (y, x),
                    6 => (Height - 1 - y, x),
                    7 => (Height - 1 - y, Width - 1 - x),
                    _ => (y, Width - 1 - x), // 8
                };
                Buffer.BlockCopy(Rgba, (y * Width + x) * 4, output, (ny * w + nx) * 4, 4);
            }
        }
        return new RasterImage(w, h, output);
    }
}

/// <summary>Leitura e gravação de imagens com os recursos nativos de cada sistema.</summary>
public interface IImageCodec
{
    /// <summary>Lê a imagem (primeiro quadro), já corrigindo a rotação EXIF. Lança InvalidDataException se não conseguir.</summary>
    RasterImage Decode(string path);

    /// <summary>Grava no formato pedido, ou devolve null se o sistema não sabe gravar esse formato.</summary>
    byte[]? Encode(RasterImage image, OutputFormat format, int quality, bool lossless);
}
