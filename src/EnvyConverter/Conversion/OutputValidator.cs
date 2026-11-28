using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml;
using DocumentFormat.OpenXml.Packaging;

namespace EnvyConverter.Conversion;

/// <summary>
/// Abre cada arquivo gerado e confere a estrutura antes de entregá-lo.
/// Se algo estiver errado, o arquivo nunca chega à pasta de destino.
/// </summary>
public static class OutputValidator
{
    public static void Validate(IReadOnlyList<string> files, OutputFormat format)
    {
        if (files.Count == 0)
            throw new InvalidDataException("Nenhum arquivo foi gerado.");

        foreach (var file in files)
        {
            var info = new FileInfo(file);
            if (!info.Exists || info.Length == 0)
                throw new InvalidDataException($"Arquivo gerado vazio: {info.Name}");

            switch (Path.GetExtension(file).ToLowerInvariant())
            {
                case ".docx":
                    using (var doc = WordprocessingDocument.Open(file, false))
                    {
                        // Acessar Document força a leitura e o parse do XML principal.
                        if (doc.MainDocumentPart?.Document?.Body is null)
                            throw new InvalidDataException("DOCX sem corpo de documento.");
                    }
                    break;

                case ".odt":
                    using (var zip = ZipFile.OpenRead(file))
                    {
                        var content = zip.GetEntry("content.xml") ?? throw new InvalidDataException("ODT sem content.xml.");
                        using var stream = content.Open();
                        using var reader = XmlReader.Create(stream);
                        while (reader.Read()) { }
                    }
                    break;

                case ".doc":
                    RequireHeader(file, new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 }, "DOC");
                    break;

                case ".rtf":
                    RequireHeader(file, Encoding.ASCII.GetBytes(@"{\rtf"), "RTF");
                    break;

                case ".pdf":
                    RequireHeader(file, Encoding.ASCII.GetBytes("%PDF-"), "PDF");
                    using (var pdf = UglyToad.PdfPig.PdfDocument.Open(file))
                    {
                        if (pdf.NumberOfPages < 1) throw new InvalidDataException("PDF sem páginas.");
                    }
                    break;

                case ".png":
                    RequireHeader(file, new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, "PNG");
                    DecodeFully(file);
                    break;

                case ".jpg":
                case ".jpeg":
                case ".jfif":
                    RequireHeader(file, new byte[] { 0xFF, 0xD8, 0xFF }, "JPEG");
                    DecodeFully(file);
                    break;

                case ".webp":
                    RequireHeader(file, Encoding.ASCII.GetBytes("RIFF"), "WEBP");
                    DecodeFully(file);
                    break;

                case ".bmp":
                    RequireHeader(file, Encoding.ASCII.GetBytes("BM"), "BMP");
                    DecodeFully(file);
                    break;

                case ".gif":
                    RequireHeader(file, Encoding.ASCII.GetBytes("GIF8"), "GIF");
                    DecodeFully(file);
                    break;

                case ".tif":
                case ".tiff":
                    DecodeFully(file);
                    break;

                case ".html":
                    if (!File.ReadAllText(file, Encoding.Latin1).Contains('<'))
                        throw new InvalidDataException("O HTML gerado está vazio.");
                    break;

                case ".txt":
                    // Leitura estrita: falha se o texto não for UTF-8/UTF-16 válido.
                    using (var reader = new StreamReader(file, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true))
                        reader.ReadToEnd();
                    break;
            }
        }
    }

    /// <summary>
    /// Confere a estrutura do arquivo (os leitores de imagem costumam "abrir" arquivos cortados,
    /// preenchendo o resto com cinza) e depois decodifica a imagem inteira.
    /// </summary>
    private static void DecodeFully(string file)
    {
        CheckStructure(file);
        try
        {
            var ext = Path.GetExtension(file).ToLowerInvariant();
            RasterImage? image;
            if (ext is ".tif" or ".tiff")
            {
                try { image = ManagedImageCodecs.DecodeTiff(File.ReadAllBytes(file)); }
                catch (InvalidDataException) when (ImageConverter.Codec is not null) { image = ImageConverter.Codec.Decode(file); }
            }
            else
            {
                image = ImageConverter.Codec?.Decode(file);
            }
            if (image is not null && (image.Width < 1 || image.Height < 1))
                throw new InvalidDataException("A imagem gerada está vazia.");
        }
        catch (Exception ex) when (ex is not InvalidDataException)
        {
            throw new InvalidDataException($"A imagem gerada não abre corretamente ({ex.Message}).");
        }
    }

    private static void CheckStructure(string file)
    {
        var d = File.ReadAllBytes(file);
        switch (Path.GetExtension(file).ToLowerInvariant())
        {
            case ".png":
                // Cada bloco tem tamanho e CRC; o arquivo precisa terminar em IEND.
                int pos = 8;
                bool end = false;
                while (pos + 12 <= d.Length)
                {
                    int len = d[pos] << 24 | d[pos + 1] << 16 | d[pos + 2] << 8 | d[pos + 3];
                    if (len < 0 || pos + 12L + len > d.Length) break;
                    uint crc = (uint)(d[pos + 8 + len] << 24 | d[pos + 9 + len] << 16 | d[pos + 10 + len] << 8 | d[pos + 11 + len]);
                    if (Crc32(d, pos + 4, len + 4) != crc) throw new InvalidDataException("PNG gerado com bloco corrompido (CRC).");
                    if (d[pos + 4] == 'I' && d[pos + 5] == 'E' && d[pos + 6] == 'N' && d[pos + 7] == 'D') { end = true; break; }
                    pos += 12 + len;
                }
                if (!end) throw new InvalidDataException("PNG gerado incompleto.");
                break;

            case ".jpg" or ".jpeg" or ".jfif":
                int last = d.Length - 1;
                while (last > 0 && d[last] == 0) last--; // alguns gravadores completam com zeros
                if (last < 3 || d[last - 1] != 0xFF || d[last] != 0xD9) throw new InvalidDataException("JPEG gerado incompleto.");
                break;

            case ".bmp":
                if (d.Length < 54 || BitConverter.ToInt32(d, 2) != d.Length || BitConverter.ToInt32(d, 10) >= d.Length)
                    throw new InvalidDataException("BMP gerado incompleto.");
                break;

            case ".webp":
                long riffEnd = d.Length >= 12 ? BitConverter.ToUInt32(d, 4) + 8L : -1;
                if (riffEnd < 0 || d[8] != 'W' || d[9] != 'E' || d[10] != 'B' || d[11] != 'P' || (d.Length != riffEnd && d.Length != riffEnd + 1))
                    throw new InvalidDataException("WEBP gerado incompleto.");
                break;

            case ".gif":
                if (d.Length < 14 || d[^1] != 0x3B) throw new InvalidDataException("GIF gerado incompleto.");
                break;
        }
    }

    private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(n =>
    {
        uint c = (uint)n;
        for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    private static uint Crc32(byte[] data, int offset, int length)
    {
        uint c = 0xFFFFFFFFu;
        for (int i = offset; i < offset + length; i++) c = CrcTable[(c ^ data[i]) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }

    private static void RequireHeader(string file, byte[] header, string kind)
    {
        var buffer = new byte[header.Length];
        using var stream = File.OpenRead(file);
        if (stream.Read(buffer, 0, buffer.Length) != buffer.Length || !buffer.AsSpan().SequenceEqual(header))
            throw new InvalidDataException($"O arquivo gerado não é um {kind} válido.");
    }
}
