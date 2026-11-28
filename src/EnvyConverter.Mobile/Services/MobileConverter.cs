using System.Text;
using EnvyConverter.Conversion;
using Microsoft.Maui.Storage;

namespace EnvyConverter.Mobile.Services;

/// <summary>
/// Mesma lógica segura da versão Windows: gera numa pasta temporária, valida,
/// e só então entrega. Usa o motor interno (não depende de nenhum app instalado).
/// </summary>
public static class MobileConverter
{
    private const int ImageDpi = 170;

    public static readonly OutputFormat[] DocumentFormats =
        { OutputFormat.Docx, OutputFormat.DocxFiel, OutputFormat.Pdf, OutputFormat.Txt };

    public static readonly OutputFormat[] ImageFormats = OutputFormats.ImageFormats;

    /// <summary>O que dá para gerar a partir de cada tipo de arquivo no Android.</summary>
    public static bool CanConvert(string fileName, OutputFormat format)
    {
        var ext = System.IO.Path.GetExtension(fileName);
        if (OutputFormats.IsPdf(ext))
            return format is OutputFormat.Docx or OutputFormat.DocxFiel or OutputFormat.Txt || OutputFormats.IsImage(format);
        if (OutputFormats.IsImageInput(ext))
            return format is OutputFormat.Pdf or OutputFormat.Docx || OutputFormats.IsImage(format);
        return false;
    }

    public static async Task<IReadOnlyList<string>> ConvertAsync(string localCopy, string displayName, OutputFormat format, CancellationToken ct)
    {
        var work = NewWorkDir();
        try
        {
            var produced = await Task.Run(() => Produce(localCopy, work, format, ct), ct);
            OutputValidator.Validate(produced, format);
            return Deliver(produced, displayName, format);
        }
        finally
        {
            try { Directory.Delete(work, true); } catch { }
        }
    }

    /// <summary>Junta várias imagens num único PDF ou DOCX.</summary>
    public static async Task<IReadOnlyList<string>> ConvertMergedAsync(IReadOnlyList<(string Path, string Name)> images, OutputFormat format, CancellationToken ct)
    {
        var work = NewWorkDir();
        try
        {
            var output = System.IO.Path.Combine(work, "saida" + OutputFormats.Extension(format));
            await Task.Run(() =>
            {
                var paths = images.Select(i => i.Path).ToList();
                if (format == OutputFormat.Pdf) ImageConverter.ToPdf(paths, output);
                else ImageConverter.ToDocx(paths, output);
            }, ct);
            OutputValidator.Validate(new[] { output }, format);
            var name = $"{System.IO.Path.GetFileNameWithoutExtension(images[0].Name)} e mais {images.Count - 1} imagem(ns)";
            return Deliver(new[] { output }, name + OutputFormats.Extension(format), format);
        }
        finally
        {
            try { Directory.Delete(work, true); } catch { }
        }
    }

    private static string NewWorkDir()
    {
        var work = System.IO.Path.Combine(FileSystem.CacheDirectory, "conversao", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        return work;
    }

    /// <summary>Copia para a pasta do app com nomes amigáveis (usada para Abrir/Compartilhar).</summary>
    private static IReadOnlyList<string> Deliver(IReadOnlyList<string> produced, string displayName, OutputFormat format)
    {
        var baseName = System.IO.Path.GetFileNameWithoutExtension(displayName) + (format == OutputFormat.DocxFiel ? " (fiel)" : "");
        var outDir = System.IO.Path.Combine(FileSystem.AppDataDirectory, "convertidos", Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(outDir);
        var finals = new List<string>();
        foreach (var file in produced)
        {
            var name = produced.Count > 1
                ? $"{baseName} - {System.IO.Path.GetFileName(file)}"
                : baseName + OutputFormats.Extension(format);
            var target = System.IO.Path.Combine(outDir, name);
            File.Copy(file, target);
            finals.Add(target);
        }
        return finals;
    }

    private static IReadOnlyList<string> Produce(string input, string work, OutputFormat format, CancellationToken ct)
    {
        var ext = System.IO.Path.GetExtension(input);
        var output = System.IO.Path.Combine(work, "saida" + OutputFormats.Extension(format));

        if (OutputFormats.IsImageInput(ext))
        {
            if (format == OutputFormat.Pdf) ImageConverter.ToPdf(new[] { input }, output);
            else if (format == OutputFormat.Docx) ImageConverter.ToDocx(new[] { input }, output);
            else ImageConverter.Convert(input, output, format);
            return new[] { output };
        }

        if (OutputFormats.IsImage(format))
        {
            var pages = AndroidPdfPages.Render(input, ImageDpi, jpeg: false, ct);
            int digits = Math.Max(2, pages.Count.ToString().Length);
            var files = new List<string>();
            for (int i = 0; i < pages.Count; i++)
            {
                var file = System.IO.Path.Combine(work, $"pagina-{(i + 1).ToString().PadLeft(digits, '0')}{OutputFormats.Extension(format)}");
                var png = System.IO.Path.Combine(work, $"pagina-{i + 1}.tmp.png");
                File.WriteAllBytes(png, pages[i].Data);
                ImageConverter.ConvertPngFile(png, file, format);
                File.Delete(png);
                files.Add(file);
            }
            return files;
        }

        switch (format)
        {
            case OutputFormat.Docx:
            {
                var layout = PdfLayoutReader.Read(input);
                if (!layout.Pages.Any(p => p.Blocks.OfType<TextParagraph>().Any()))
                    throw new InvalidOperationException("Este PDF não tem texto selecionável (parece digitalizado). Use \"DOCX fiel\".");
                DocxWriter.WriteEditable(layout, output);
                return new[] { output };
            }

            case OutputFormat.DocxFiel:
            {
                var pages = AndroidPdfPages.Render(input, ImageDpi, jpeg: false, ct);
                DocxWriter.WritePageImages(pages.Select(p => (p.Data, p.WidthPt, p.HeightPt)).ToList(), output);
                return new[] { output };
            }

            case OutputFormat.Txt:
            {
                var layout = PdfLayoutReader.Read(input);
                var text = new StringBuilder();
                foreach (var page in layout.Pages)
                {
                    foreach (var paragraph in page.Blocks.OfType<TextParagraph>())
                        text.AppendLine(paragraph.PlainText.TrimEnd());
                    text.AppendLine();
                }
                File.WriteAllText(output, text.ToString(), new UTF8Encoding(true));
                return new[] { output };
            }

            default:
                throw new NotSupportedException("Formato não disponível no Android.");
        }
    }

    public static string Label(OutputFormat format) => OutputFormats.Label(format);

    public static string Description(OutputFormat format) => format switch
    {
        OutputFormat.Docx => "Word editável. De PDF: texto e formatação reconstruídos. De imagens: uma imagem por página.",
        OutputFormat.DocxFiel => "Word com cada página do PDF como imagem: idêntico ao PDF, mas o texto não é editável.",
        OutputFormat.Pdf => "PDF com uma página A4 por imagem.",
        OutputFormat.Txt => "Somente o texto do PDF, em UTF-8.",
        OutputFormat.Png => "PNG: sem perda de qualidade e com transparência.",
        OutputFormat.Jpg => "JPG: arquivo leve, ideal para fotos.",
        OutputFormat.Jpeg => "JPEG: o mesmo formato do JPG, com a extensão .jpeg.",
        OutputFormat.Jfif => "JFIF: o mesmo formato do JPG, com a extensão .jfif.",
        OutputFormat.Webp => "WEBP: leve e moderno, mantém a transparência.",
        OutputFormat.Bmp => "BMP: imagem sem compressão.",
        OutputFormat.Gif => "GIF: até 256 cores.",
        OutputFormat.Tiff => "TIFF: sem perda, usado em gráficas.",
        _ => "",
    };

    public static string Mime(string path) => System.IO.Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        ".pdf" => "application/pdf",
        ".txt" => "text/plain",
        ".png" => "image/png",
        ".jpg" or ".jpeg" or ".jfif" => "image/jpeg",
        ".webp" => "image/webp",
        ".bmp" => "image/bmp",
        ".gif" => "image/gif",
        ".tif" or ".tiff" => "image/tiff",
        _ => "application/octet-stream",
    };
}
