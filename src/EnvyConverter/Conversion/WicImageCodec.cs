using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SkiaSharp;

namespace EnvyConverter.Conversion;

/// <summary>
/// Imagens no Windows: lê com o WIC (o mesmo leitor do Explorador de Arquivos — PNG, JPG, GIF,
/// BMP, TIFF, ICO e, com as extensões da Microsoft, HEIC, WEBP e AVIF), grava PNG/JPG pelo WIC e
/// WEBP pela SkiaSharp.
/// </summary>
public sealed class WicImageCodec : IImageCodec
{
    public RasterImage Decode(string path)
    {
        try
        {
            return DecodeWithWic(path);
        }
        catch (Exception wicError) when (wicError is not OutOfMemoryException)
        {
            // WEBP sem a extensão do Windows instalada: a SkiaSharp lê.
            using var bitmap = SKBitmap.Decode(path);
            if (bitmap is null)
                throw new InvalidDataException($"Não foi possível ler a imagem {Path.GetFileName(path)}.", wicError);
            return FromSkia(bitmap);
        }
    }

    private static RasterImage DecodeWithWic(string path)
    {
        using var stream = File.OpenRead(path);
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        // ICO traz vários tamanhos: usa o maior.
        BitmapSource frame = decoder.Frames.OrderByDescending(f => f.PixelWidth * f.PixelHeight).First();
        int orientation = Orientation(decoder.Frames[0].Metadata as BitmapMetadata);

        var bgra = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        int w = bgra.PixelWidth, h = bgra.PixelHeight;
        var pixels = new byte[w * h * 4];
        bgra.CopyPixels(pixels, w * 4, 0);
        for (int i = 0; i < pixels.Length; i += 4) (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]); // BGRA → RGBA
        return new RasterImage(w, h, pixels).Oriented(orientation);
    }

    private static int Orientation(BitmapMetadata? metadata)
    {
        try
        {
            return metadata?.GetQuery("System.Photo.Orientation") is ushort value ? value : 1;
        }
        catch
        {
            return 1;
        }
    }

    public byte[]? Encode(RasterImage image, OutputFormat format, int quality, bool lossless)
    {
        switch (format)
        {
            case OutputFormat.Png:
                return EncodeWic(image, new PngBitmapEncoder());
            case OutputFormat.Jpg or OutputFormat.Jpeg or OutputFormat.Jfif:
                return EncodeWic(image, new JpegBitmapEncoder { QualityLevel = quality });
            case OutputFormat.Webp:
                using (var bitmap = ToSkia(image))
                using (var pixmap = bitmap.PeekPixels())
                {
                    var options = new SKWebpEncoderOptions(
                        lossless ? SKWebpEncoderCompression.Lossless : SKWebpEncoderCompression.Lossy,
                        lossless ? 100 : 90);
                    using var data = pixmap.Encode(options);
                    return data?.ToArray();
                }
            default:
                return null;
        }
    }

    private static byte[] EncodeWic(RasterImage image, BitmapEncoder encoder)
    {
        var bgra = (byte[])image.Rgba.Clone();
        for (int i = 0; i < bgra.Length; i += 4) (bgra[i], bgra[i + 2]) = (bgra[i + 2], bgra[i]);
        var source = BitmapSource.Create(image.Width, image.Height, 96, 96, PixelFormats.Bgra32, null, bgra, image.Width * 4);
        BitmapSource frame = encoder is JpegBitmapEncoder
            ? new FormatConvertedBitmap(source, PixelFormats.Bgr24, null, 0) // JPG não tem alfa
            : source;
        encoder.Frames.Add(BitmapFrame.Create(frame));
        using var buffer = new MemoryStream();
        encoder.Save(buffer);
        return buffer.ToArray();
    }

    private static SKBitmap ToSkia(RasterImage image)
    {
        var bitmap = new SKBitmap(new SKImageInfo(image.Width, image.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        System.Runtime.InteropServices.Marshal.Copy(image.Rgba, 0, bitmap.GetPixels(), image.Rgba.Length);
        return bitmap;
    }

    private static RasterImage FromSkia(SKBitmap source)
    {
        using var rgba = new SKBitmap(new SKImageInfo(source.Width, source.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        source.CopyTo(rgba, SKColorType.Rgba8888);
        var pixels = new byte[source.Width * source.Height * 4];
        System.Runtime.InteropServices.Marshal.Copy(rgba.GetPixels(), pixels, 0, pixels.Length);
        return new RasterImage(source.Width, source.Height, pixels);
    }
}
