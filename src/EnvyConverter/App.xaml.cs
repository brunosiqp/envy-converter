using System.IO;
using System.Windows;
using EnvyConverter.Conversion;
using EnvyConverter.Ui;

namespace EnvyConverter;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        ThemeLoader.Apply(Resources);
        ImageConverter.Codec = new WicImageCodec();
        base.OnStartup(e);

        // Modo sem janela, para automação:
        //   EnvyConverter.exe --converter <formato> <pasta-de-saída> <arquivos...> [--juntar]
        if (e.Args.Length >= 4 && e.Args[0] == "--converter")
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Shutdown(CommandLine.Run(e.Args.Skip(1).ToArray()));
            return;
        }

        MainWindow = new MainWindow();
        MainWindow.Show();
    }
}

/// <summary>Conversão pela linha de comando, com as mesmas garantias da janela. Registra tudo em envy-converter.log.</summary>
internal static class CommandLine
{
    public static int Run(string[] args)
    {
        var formatName = args[0];
        var outputFolder = Path.GetFullPath(args[1]);
        bool merge = args.Contains("--juntar");
        var files = args.Skip(2).Where(a => a != "--juntar").Select(Path.GetFullPath).ToList();
        Directory.CreateDirectory(outputFolder);
        var log = new List<string>();
        int failures = 0;

        var format = Enum.GetValues<OutputFormat>().FirstOrDefault(f =>
            string.Equals(f.ToString(), formatName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(OutputFormats.Label(f).Replace(" ", ""), formatName, StringComparison.OrdinalIgnoreCase), (OutputFormat)(-1));
        if ((int)format < 0)
        {
            File.AppendAllLines(Path.Combine(outputFolder, "envy-converter.log"), new[] { $"ERRO formato desconhecido: {formatName}" });
            return 2;
        }

        var service = new ConversionService();
        try
        {
            if (merge)
            {
                var result = Task.Run(() => service.ConvertMergedAsync(files, format, outputFolder, CancellationToken.None)).GetAwaiter().GetResult();
                log.Add($"OK {files.Count} imagens -> {result.OutputPath}");
            }
            else
            {
                foreach (var file in files)
                {
                    try
                    {
                        var result = Task.Run(() => service.ConvertAsync(file, format, EngineChoice.Auto, outputFolder, CancellationToken.None)).GetAwaiter().GetResult();
                        log.Add($"OK {Path.GetFileName(file)} -> {result.OutputPath} ({result.EngineName}, {result.FileCount} arquivo(s))");
                    }
                    catch (Exception ex)
                    {
                        failures++;
                        log.Add($"ERRO {Path.GetFileName(file)}: {ex.Message}");
                    }
                }
            }
        }
        catch (Exception ex)
        {
            failures++;
            log.Add($"ERRO: {ex.Message}");
        }

        File.AppendAllLines(Path.Combine(outputFolder, "envy-converter.log"), log);
        return failures == 0 ? 0 : 1;
    }
}
