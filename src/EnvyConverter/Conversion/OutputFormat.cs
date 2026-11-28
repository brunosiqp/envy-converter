namespace EnvyConverter.Conversion;

public enum OutputFormat
{
    Docx,
    DocxFiel,
    Doc,
    Rtf,
    Odt,
    Txt,
    Html,
    Pdf,
    Png,
    Jpg,
    Jpeg,
    Jfif,
    Webp,
    Bmp,
    Gif,
    Tiff,
}

public static class OutputFormats
{
    public static string Extension(OutputFormat format) => format switch
    {
        OutputFormat.Docx or OutputFormat.DocxFiel => ".docx",
        OutputFormat.Doc => ".doc",
        OutputFormat.Rtf => ".rtf",
        OutputFormat.Odt => ".odt",
        OutputFormat.Txt => ".txt",
        OutputFormat.Html => ".html",
        OutputFormat.Pdf => ".pdf",
        OutputFormat.Png => ".png",
        OutputFormat.Jpg => ".jpg",
        OutputFormat.Jpeg => ".jpeg",
        OutputFormat.Jfif => ".jfif",
        OutputFormat.Webp => ".webp",
        OutputFormat.Bmp => ".bmp",
        OutputFormat.Gif => ".gif",
        OutputFormat.Tiff => ".tiff",
        _ => throw new ArgumentOutOfRangeException(nameof(format)),
    };

    public static string Label(OutputFormat format) => format switch
    {
        OutputFormat.DocxFiel => "DOCX fiel",
        _ => format.ToString().ToUpperInvariant(),
    };

    public static readonly OutputFormat[] ImageFormats =
    {
        OutputFormat.Png, OutputFormat.Jpg, OutputFormat.Jpeg, OutputFormat.Jfif,
        OutputFormat.Webp, OutputFormat.Bmp, OutputFormat.Gif, OutputFormat.Tiff,
    };

    public static bool IsImage(OutputFormat format) => ImageFormats.Contains(format);

    /// <summary>De PDF para imagem sai uma imagem por página (numa pasta).</summary>
    public static bool IsPerPage(string inputExtension, OutputFormat format) =>
        IsPdf(inputExtension) && IsImage(format);

    public static readonly string[] DocumentInputs = { ".pdf", ".docx", ".doc", ".rtf", ".odt", ".txt", ".html", ".htm" };

    /// <summary>Imagens aceitas. HEIC/HEIF, ICO e AVIF usam o leitor de imagens do próprio sistema.</summary>
    public static readonly string[] ImageInputs =
    {
        ".png", ".jpg", ".jpeg", ".jfif", ".jpe", ".webp", ".bmp", ".gif", ".tif", ".tiff",
        ".heic", ".heif", ".ico", ".avif", ".tga", ".qoi",
    };

    public static readonly string[] SupportedInputs = DocumentInputs.Concat(ImageInputs).ToArray();

    public static bool IsPdf(string extension) => extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase);

    public static bool IsImageInput(string extension) =>
        ImageInputs.Contains(extension.ToLowerInvariant());
}
