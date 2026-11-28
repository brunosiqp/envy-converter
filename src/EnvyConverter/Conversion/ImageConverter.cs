using System.IO;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Writer;

namespace EnvyConverter.Conversion;

/// <summary>
/// Conversão de imagens (mesmo código no Windows e no Android):
/// imagem → imagem, imagens → PDF e imagens → DOCX.
/// Corrige a rotação de fotos (EXIF), aplica fundo branco nos formatos sem transparência e,
/// quando o formato de origem e destino é o mesmo (ex.: JPG → JFIF), copia os bytes sem
/// recomprimir, para não perder nenhuma qualidade.
/// </summary>
public static class ImageConverter
{
    private const int JpegQuality = 92;

    /// <summary>Codec nativo do sistema (WIC no Windows, Android no Android). Definido ao iniciar o app.</summary>
    public static IImageCodec? Codec { get; set; }

    private enum Kind { Png, Jpeg, Webp, Bmp, Gif, Tiff, Other }

    private static Kind KindOf(string extension) => extension.ToLowerInvariant() switch
    {
        ".png" => Kind.Png,
        ".jpg" or ".jpeg" or ".jfif" or ".jpe" => Kind.Jpeg,
        ".webp" => Kind.Webp,
        ".bmp" => Kind.Bmp,
        ".gif" => Kind.Gif,
        ".tif" or ".tiff" => Kind.Tiff,
        _ => Kind.Other,
    };

    private static Kind KindOf(OutputFormat format) => format switch
    {
        OutputFormat.Png => Kind.Png,
        OutputFormat.Jpg or OutputFormat.Jpeg or OutputFormat.Jfif => Kind.Jpeg,
        OutputFormat.Webp => Kind.Webp,
        OutputFormat.Bmp => Kind.Bmp,
        OutputFormat.Gif => Kind.Gif,
        OutputFormat.Tiff => Kind.Tiff,
        _ => Kind.Other,
    };

    private static bool IsLossless(string extension) => KindOf(extension) is Kind.Png or Kind.Bmp or Kind.Gif or Kind.Tiff;

    private static IImageCodec RequireCodec() =>
        Codec ?? throw new InvalidOperationException("Leitor de imagens não inicializado.");

    public static RasterImage Load(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (KindOf(ext) == Kind.Tiff)
        {
            // Primeiro o leitor do sistema (lê TIFF compactado); se não houver, o leitor próprio.
            try { return RequireCodec().Decode(path); }
            catch (InvalidDataException) { return ManagedImageCodecs.DecodeTiff(File.ReadAllBytes(path)); }
        }
        return RequireCodec().Decode(path);
    }

    /// <summary>Converte uma imagem para outro formato de imagem.</summary>
    public static void Convert(string input, string output, OutputFormat format)
    {
        var ext = Path.GetExtension(input);
        var image = Load(input); // também confirma que a imagem de origem está íntegra
        if (KindOf(ext) == KindOf(format) && KindOf(ext) != Kind.Other)
        {
            File.Copy(input, output, overwrite: true); // mesmo formato: cópia exata, sem perda
            return;
        }
        Save(image, output, format, IsLossless(ext));
    }

    /// <summary>Re-codifica uma imagem PNG (ex.: página de PDF renderizada) no formato pedido.</summary>
    public static void ConvertPngFile(string pngPath, string output, OutputFormat format)
    {
        if (format == OutputFormat.Png) { File.Copy(pngPath, output, overwrite: true); return; }
        Save(RequireCodec().Decode(pngPath), output, format, lossless: true);
    }

    public static void Save(RasterImage image, string output, OutputFormat format, bool lossless)
    {
        if (format is not (OutputFormat.Png or OutputFormat.Webp or OutputFormat.Gif or OutputFormat.Tiff))
            image = image.OnWhite();

        byte[] bytes = format switch
        {
            OutputFormat.Bmp => ManagedImageCodecs.EncodeBmp(image),
            OutputFormat.Tiff => ManagedImageCodecs.EncodeTiff(image),
            OutputFormat.Gif => ManagedImageCodecs.EncodeGif(image),
            _ => RequireCodec().Encode(image, format, JpegQuality, lossless)
                 ?? throw new NotSupportedException($"Este aparelho não consegue gravar {OutputFormats.Label(format)}."),
        };
        File.WriteAllBytes(output, bytes);
    }

    /// <summary>Junta imagens num PDF: uma página A4 por imagem, na orientação que melhor encaixa.</summary>
    public static void ToPdf(IReadOnlyList<string> inputs, string output)
    {
        var builder = new PdfDocumentBuilder();
        const double margin = 28;
        foreach (var input in inputs)
        {
            var image = Load(input).OnWhite();
            bool portrait = image.Height >= image.Width;
            var page = builder.AddPage(PageSize.A4, portrait);
            double pageW = portrait ? 595 : 842, pageH = portrait ? 842 : 595;

            double scale = Math.Min((pageW - 2 * margin) / image.Width, (pageH - 2 * margin) / image.Height);
            double w = image.Width * scale, h = image.Height * scale;
            double x = (pageW - w) / 2, y = (pageH - h) / 2;

            // Regravada já girada e em RGB (o PDF não lê a rotação EXIF da foto).
            var jpeg = RequireCodec().Encode(image, OutputFormat.Jpg, 95, false)!;
            page.AddJpeg(jpeg, new PdfRectangle(x, y, x + w, y + h));
        }
        File.WriteAllBytes(output, builder.Build());
    }

    /// <summary>Coloca as imagens num documento Word (A4), uma por página, ajustadas à página.</summary>
    public static void ToDocx(IReadOnlyList<string> inputs, string output)
    {
        var images = new List<(byte[] Data, bool IsPng, int Width, int Height)>();
        foreach (var input in inputs)
        {
            var image = Load(input);
            bool lossless = IsLossless(Path.GetExtension(input)) || image.HasTransparency;
            var data = lossless
                ? RequireCodec().Encode(image, OutputFormat.Png, 100, true)!
                : RequireCodec().Encode(image.OnWhite(), OutputFormat.Jpg, 95, false)!;
            images.Add((data, lossless, image.Width, image.Height));
        }
        DocxWriter.WriteFittedImages(images, output);
    }

    /// <summary>Lê a orientação EXIF (tag 274) de um JPEG; 1 se não houver.</summary>
    public static int JpegOrientation(byte[] d)
    {
        for (int i = 2; i + 4 < d.Length;)
        {
            if (d[i] != 0xFF) return 1;
            byte m = d[i + 1];
            int len = d[i + 2] << 8 | d[i + 3];
            if (m == 0xE1 && i + 10 < d.Length && d[i + 4] == 'E' && d[i + 5] == 'x' && d[i + 6] == 'i' && d[i + 7] == 'f')
            {
                int t = i + 10;
                bool le = d[t] == 'I';
                int U16(int o) => le ? d[o] | d[o + 1] << 8 : d[o] << 8 | d[o + 1];
                int U32(int o) => le ? d[o] | d[o + 1] << 8 | d[o + 2] << 16 | d[o + 3] << 24 : d[o] << 24 | d[o + 1] << 16 | d[o + 2] << 8 | d[o + 3];
                int ifd = t + U32(t + 4);
                if (ifd + 2 > d.Length) return 1;
                int n = U16(ifd);
                for (int k = 0; k < n && ifd + 2 + k * 12 + 10 <= d.Length; k++)
                {
                    int e = ifd + 2 + k * 12;
                    if (U16(e) == 274) return U16(e + 8);
                }
                return 1;
            }
            if (m == 0xDA) return 1;
            i += 2 + len;
        }
        return 1;
    }
}
