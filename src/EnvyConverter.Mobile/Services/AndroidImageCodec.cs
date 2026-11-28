using Android.Graphics;
using Android.OS;
using EnvyConverter.Conversion;
using AndroidExif = Android.Media.ExifInterface;

namespace EnvyConverter.Mobile.Services;

/// <summary>
/// Imagens no Android com o decodificador do próprio sistema (PNG, JPG, GIF, BMP, WEBP, HEIC/HEIF,
/// ICO e, no Android 12+, AVIF). Grava PNG, JPG e WEBP; os demais formatos usam os codificadores próprios.
/// </summary>
public sealed class AndroidImageCodec : IImageCodec
{
    public RasterImage Decode(string path)
    {
        var options = new BitmapFactory.Options { InPreferredConfig = Bitmap.Config.Argb8888 };
        using var bitmap = BitmapFactory.DecodeFile(path, options)
            ?? throw new InvalidDataException($"Não foi possível ler a imagem {System.IO.Path.GetFileName(path)} neste aparelho.");

        int w = bitmap.Width, h = bitmap.Height;
        var argb = new int[w * h];
        bitmap.GetPixels(argb, 0, w, 0, 0, w, h); // cores sem pré-multiplicação
        var rgba = new byte[w * h * 4];
        for (int i = 0; i < argb.Length; i++)
        {
            int c = argb[i];
            rgba[i * 4] = (byte)(c >> 16);
            rgba[i * 4 + 1] = (byte)(c >> 8);
            rgba[i * 4 + 2] = (byte)c;
            rgba[i * 4 + 3] = (byte)(c >> 24);
        }
        bitmap.Recycle();
        return new RasterImage(w, h, rgba).Oriented(Orientation(path));
    }

    private static int Orientation(string path)
    {
        try
        {
            using var exif = new AndroidExif(path);
            return exif.GetAttributeInt(AndroidExif.TagOrientation, 1);
        }
        catch
        {
            return 1;
        }
    }

    public byte[]? Encode(RasterImage image, OutputFormat format, int quality, bool lossless)
    {
        Bitmap.CompressFormat? compress = format switch
        {
            OutputFormat.Png => Bitmap.CompressFormat.Png,
            OutputFormat.Jpg or OutputFormat.Jpeg or OutputFormat.Jfif => Bitmap.CompressFormat.Jpeg,
            OutputFormat.Webp when Build.VERSION.SdkInt >= BuildVersionCodes.R =>
                lossless ? Bitmap.CompressFormat.WebpLossless : Bitmap.CompressFormat.WebpLossy,
#pragma warning disable CA1422 // Android 8 a 10: só existe o WEBP antigo
            OutputFormat.Webp => Bitmap.CompressFormat.Webp,
#pragma warning restore CA1422
            _ => null,
        };
        if (compress is null) return null;

        var argb = new int[image.Width * image.Height];
        for (int i = 0; i < argb.Length; i++)
            argb[i] = image.Rgba[i * 4 + 3] << 24 | image.Rgba[i * 4] << 16 | image.Rgba[i * 4 + 1] << 8 | image.Rgba[i * 4 + 2];
        using var bitmap = Bitmap.CreateBitmap(argb, image.Width, image.Height, Bitmap.Config.Argb8888!)!;
        using var buffer = new MemoryStream();
        int q = format == OutputFormat.Webp && lossless ? 100 : quality;
        if (!bitmap.Compress(compress, q, buffer))
            throw new InvalidDataException($"Falha ao gravar {OutputFormats.Label(format)}.");
        bitmap.Recycle();
        return buffer.ToArray();
    }
}
