using EnvyConverter.Conversion;
using SkiaSharp;

/// <summary>Codec para os testes no Linux/CI (no app, Windows usa WIC e Android o leitor nativo).</summary>
sealed class SkiaTestCodec : IImageCodec
{
    public RasterImage Decode(string path)
    {
        using var source = SKBitmap.Decode(path) ?? throw new InvalidDataException($"Não foi possível ler {Path.GetFileName(path)}.");
        using var rgba = new SKBitmap(new SKImageInfo(source.Width, source.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        if (!source.CopyTo(rgba, SKColorType.Rgba8888)) throw new InvalidDataException("Falha ao converter pixels.");
        var pixels = new byte[source.Width * source.Height * 4];
        System.Runtime.InteropServices.Marshal.Copy(rgba.GetPixels(), pixels, 0, pixels.Length);
        var image = new RasterImage(source.Width, source.Height, pixels);
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext is ".jpg" or ".jpeg" or ".jfif" ? image.Oriented(ImageConverter.JpegOrientation(File.ReadAllBytes(path))) : image;
    }

    public byte[]? Encode(RasterImage image, OutputFormat format, int quality, bool lossless)
    {
        var type = format switch
        {
            OutputFormat.Png => SKEncodedImageFormat.Png,
            OutputFormat.Jpg or OutputFormat.Jpeg or OutputFormat.Jfif => SKEncodedImageFormat.Jpeg,
            OutputFormat.Webp => SKEncodedImageFormat.Webp,
            _ => (SKEncodedImageFormat?)null,
        };
        if (type is null) return null;
        using var bitmap = new SKBitmap(new SKImageInfo(image.Width, image.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        System.Runtime.InteropServices.Marshal.Copy(image.Rgba, 0, bitmap.GetPixels(), image.Rgba.Length);
        using var data = bitmap.Encode(type.Value, lossless && type == SKEncodedImageFormat.Webp ? 100 : quality);
        return data.ToArray();
    }
}
