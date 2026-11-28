using EnvyConverter.Conversion;

// Uso:
//   EnvyConverter.Smoke <entrada.pdf> <saida.docx>   → testa PDF → DOCX editável
//   EnvyConverter.Smoke imagens <pasta>               → testa todas as conversões de imagem
if (args.Length == 2 && args[0] == "imagens")
    return ImageTests.Run(args[1]);

if (args.Length != 2)
{
    Console.Error.WriteLine("Uso: EnvyConverter.Smoke <entrada.pdf> <saida.docx> | imagens <pasta>");
    return 2;
}

var layout = PdfLayoutReader.Read(args[0]);
DocxWriter.WriteEditable(layout, args[1]);
OutputValidator.Validate(new[] { args[1] }, OutputFormat.Docx);

int paragraphs = layout.Pages.Sum(p => p.Blocks.OfType<TextParagraph>().Count());
int images = layout.Pages.Sum(p => p.Blocks.OfType<ImageBlock>().Count());
Console.WriteLine($"OK: {layout.Pages.Count} página(s), {paragraphs} parágrafo(s), {images} imagem(ns) → {args[1]}");
return 0;

static class ImageTests
{
    public static int Run(string dir)
    {
        Directory.CreateDirectory(dir);
        ImageConverter.Codec = new SkiaTestCodec();
        int failures = 0;

        // Amostras: PNG com transparência, "foto" JPG com muitas cores e PNG de poucas cores.
        var transparent = new byte[320 * 200 * 4];
        for (int y = 40; y < 160; y++)
            for (int x = 40; x < 280; x++) { int i = (y * 320 + x) * 4; transparent[i] = 45; transparent[i + 1] = 184; transparent[i + 2] = 207; transparent[i + 3] = 255; }
        var png = Path.Combine(dir, "amostra-transparente.png");
        File.WriteAllBytes(png, ImageConverter.Codec.Encode(new RasterImage(320, 200, transparent), OutputFormat.Png, 100, true)!);

        var photo = new byte[640 * 480 * 4];
        for (int y = 0; y < 480; y++)
            for (int x = 0; x < 640; x++) { int i = (y * 640 + x) * 4; photo[i] = (byte)(x % 256); photo[i + 1] = (byte)(y % 256); photo[i + 2] = (byte)((x * y) % 256); photo[i + 3] = 255; }
        var jpg = Path.Combine(dir, "amostra-foto.jpg");
        File.WriteAllBytes(jpg, ImageConverter.Codec.Encode(new RasterImage(640, 480, photo), OutputFormat.Jpg, 92, false)!);

        var flat = new byte[64 * 48 * 4];
        for (int i = 0; i < flat.Length; i += 4) { flat[i] = (byte)(i % 3 == 0 ? 255 : 0); flat[i + 1] = 80; flat[i + 2] = 10; flat[i + 3] = 255; }
        var pngFlat = Path.Combine(dir, "amostra-poucas-cores.png");
        File.WriteAllBytes(pngFlat, ImageConverter.Codec.Encode(new RasterImage(64, 48, flat), OutputFormat.Png, 100, true)!);

        var allOutputs = new List<string>();
        foreach (var input in new[] { png, jpg, pngFlat })
        {
            var original = ImageConverter.Load(input);
            foreach (var format in OutputFormats.ImageFormats)
            {
                var output = Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(input)}-para{OutputFormats.Extension(format)}");
                failures += Check($"{Path.GetFileName(input)} → {OutputFormats.Label(format)}", () =>
                {
                    ImageConverter.Convert(input, output, format);
                    OutputValidator.Validate(new[] { output }, format);
                    var result = ImageConverter.Load(output);
                    if (result.Width != original.Width || result.Height != original.Height)
                        throw new Exception($"tamanho mudou: {result.Width}x{result.Height}");
                    if (input == png && format is OutputFormat.Jpg or OutputFormat.Jfif or OutputFormat.Bmp)
                    {
                        // Transparência vira branco, não preto.
                        if (result.Rgba[0] < 240 || result.Rgba[1] < 240 || result.Rgba[2] < 240)
                            throw new Exception($"fundo não ficou branco ({result.Rgba[0]},{result.Rgba[1]},{result.Rgba[2]})");
                    }
                    if (input == pngFlat && format is OutputFormat.Gif or OutputFormat.Bmp or OutputFormat.Tiff or OutputFormat.Png)
                    {
                        // Formatos sem perda: pixels idênticos.
                        if (!result.Rgba.SequenceEqual(original.Rgba)) throw new Exception("pixels diferentes do original");
                    }
                    allOutputs.Add(output);
                });
            }
        }

        // Volta: cada imagem gerada também serve de entrada (GIF/BMP/TIFF/WEBP → PNG).
        foreach (var produced in allOutputs.Where(p => !p.EndsWith(".png")).Take(40))
        {
            var back = produced + ".volta.png";
            failures += Check($"{Path.GetFileName(produced)} → PNG", () =>
            {
                ImageConverter.Convert(produced, back, OutputFormat.Png);
                OutputValidator.Validate(new[] { back }, OutputFormat.Png);
            });
        }

        var pdf = Path.Combine(dir, "imagens-juntas.pdf");
        failures += Check("3 imagens → 1 PDF", () =>
        {
            ImageConverter.ToPdf(new[] { png, jpg, pngFlat }, pdf);
            OutputValidator.Validate(new[] { pdf }, OutputFormat.Pdf);
            using var doc = UglyToad.PdfPig.PdfDocument.Open(pdf);
            if (doc.NumberOfPages != 3) throw new Exception($"{doc.NumberOfPages} páginas");
        });
        var docx = Path.Combine(dir, "imagens-juntas.docx");
        failures += Check("3 imagens → 1 DOCX", () =>
        {
            ImageConverter.ToDocx(new[] { png, jpg, pngFlat }, docx);
            OutputValidator.Validate(new[] { docx }, OutputFormat.Docx);
        });
        failures += Check("JPG → JFIF/JPEG é cópia exata (sem recompressão)", () =>
        {
            var copy = Path.Combine(dir, "copia.jfif");
            ImageConverter.Convert(jpg, copy, OutputFormat.Jfif);
            if (!File.ReadAllBytes(copy).SequenceEqual(File.ReadAllBytes(jpg))) throw new Exception("bytes diferentes");
        });
        foreach (var ext in new[] { ".png", ".gif", ".bmp", ".tiff", ".jpg", ".webp" })
        {
            failures += Check($"arquivo {ext} cortado ao meio é rejeitado", () =>
            {
                var source = allOutputs.First(p => p.EndsWith(ext));
                var broken = Path.Combine(dir, "corrompido" + ext);
                var bytes = File.ReadAllBytes(source);
                File.WriteAllBytes(broken, bytes.Take(bytes.Length / 2).ToArray());
                try { OutputValidator.Validate(new[] { broken }, OutputFormat.Png); }
                catch (InvalidDataException) { return; }
                throw new Exception("o validador aceitou um arquivo corrompido");
            });
        }

        Console.WriteLine(failures == 0 ? "TODOS OS TESTES DE IMAGEM PASSARAM" : $"{failures} FALHA(S)");
        return failures == 0 ? 0 : 1;
    }

    private static int Check(string name, Action test)
    {
        try { test(); Console.WriteLine($"  ✓ {name}"); return 0; }
        catch (Exception ex) { Console.WriteLine($"  ✗ {name}: {ex.Message}"); return 1; }
    }
}
