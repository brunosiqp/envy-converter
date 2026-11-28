using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using EnvyConverter.Conversion;
using EnvyConverter.Ui;
using Microsoft.Win32;

namespace EnvyConverter;

public partial class MainWindow : Window
{
    private readonly ConversionService _service = new();
    private readonly ObservableCollection<FileItem> _files = new();
    private readonly List<ChipOption<OutputFormat>> _docFormats;
    private readonly List<ChipOption<OutputFormat>> _imageFormats;
    private string? _outputFolder;
    private bool _busy;
    private bool _syncingSelection;

    // Sempre automático: usa o melhor motor disponível e tenta o próximo se um falhar.
    private const EngineChoice Engine = EngineChoice.Auto;

    public MainWindow()
    {
        InitializeComponent();
        Title = ThemeLoader.AppName;
        AppTitle.Text = ThemeLoader.AppName;
        FileList.ItemsSource = _files;
        _files.CollectionChanged += (_, _) => { UpdateAvailableFormats(); RefreshState(); };

        _docFormats = new List<ChipOption<OutputFormat>>
        {
            Chip(OutputFormat.Docx, "Word editável. A partir de PDF: texto, negrito, recuos e imagens reconstruídos. A partir de imagens: uma imagem por página."),
            Chip(OutputFormat.DocxFiel, "Word com cada página do PDF como imagem: idêntico ao PDF, mas o texto não é editável."),
            Chip(OutputFormat.Pdf, "PDF. A partir de imagens: uma página A4 por imagem. A partir de documentos: requer Word ou LibreOffice."),
            Chip(OutputFormat.Doc, "Word 97-2003. Requer Microsoft Word ou LibreOffice."),
            Chip(OutputFormat.Rtf, "Rich Text, abre em qualquer editor. Requer Word ou LibreOffice."),
            Chip(OutputFormat.Odt, "OpenDocument (LibreOffice/Google Docs). Requer Word ou LibreOffice."),
            Chip(OutputFormat.Txt, "Somente o texto, em UTF-8."),
            Chip(OutputFormat.Html, "Página web. Requer Word ou LibreOffice."),
        };
        _imageFormats = new List<ChipOption<OutputFormat>>
        {
            Chip(OutputFormat.Png, "PNG: sem perda de qualidade e com transparência. A partir de PDF: uma imagem por página."),
            Chip(OutputFormat.Jpg, "JPG: arquivo leve, ideal para fotos. Áreas transparentes ficam brancas."),
            Chip(OutputFormat.Jpeg, "JPEG: o mesmo formato do JPG, com a extensão .jpeg."),
            Chip(OutputFormat.Jfif, "JFIF: o mesmo formato do JPG, com a extensão .jfif."),
            Chip(OutputFormat.Webp, "WEBP: leve e moderno, mantém a transparência. Ótimo para sites e WhatsApp."),
            Chip(OutputFormat.Bmp, "BMP: imagem sem compressão, compatível com programas antigos."),
            Chip(OutputFormat.Gif, "GIF: até 256 cores, mantém a transparência."),
            Chip(OutputFormat.Tiff, "TIFF: sem perda de qualidade, usado em gráficas e digitalização."),
        };
        DocFormatList.ItemsSource = _docFormats;
        ImageFormatList.ItemsSource = _imageFormats;
        DocFormatList.SelectedIndex = 0;

        // Permite "Abrir com" e arrastar arquivos sobre o .exe.
        AddFiles(Environment.GetCommandLineArgs().Skip(1));
        UpdateAvailableFormats();
        RefreshState();
    }

    private static ChipOption<OutputFormat> Chip(OutputFormat format, string description) =>
        new() { Label = OutputFormats.Label(format), Value = format, Description = description };

    private ChipOption<OutputFormat>? SelectedChip =>
        (DocFormatList.SelectedItem ?? ImageFormatList.SelectedItem) as ChipOption<OutputFormat>;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        NativeTitleBar.Apply(this);
        // Telas pequenas (notebooks 1366x768): abre maximizado para nada ficar cortado.
        if (SystemParameters.WorkArea.Width < Width + 40 || SystemParameters.WorkArea.Height < Height + 40)
            WindowState = WindowState.Maximized;
    }

    private void AddFiles(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            if (Directory.Exists(path))
            {
                AddFiles(Directory.EnumerateFiles(path));
                continue;
            }
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (!File.Exists(path) || !OutputFormats.SupportedInputs.Contains(ext)) continue;
            if (_files.Any(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase))) continue;
            _files.Add(new FileItem(path));
        }
    }

    private bool AllImages => _files.Count > 0 && _files.All(f => OutputFormats.IsImageInput(Path.GetExtension(f.Path)));

    /// <summary>Só os formatos que servem para TODOS os arquivos escolhidos ficam clicáveis.</summary>
    private void UpdateAvailableFormats()
    {
        foreach (var chip in _docFormats.Concat(_imageFormats))
            chip.IsAvailable = _files.Count == 0 || _files.All(f => _service.CanConvert(f.Path, chip.Value, Engine));

        if (SelectedChip is { IsAvailable: true }) return;

        // O formato escolhido não serve mais: escolhe um que faça sentido.
        var preferred = AllImages ? OutputFormat.Pdf
            : _files.All(f => OutputFormats.IsPdf(Path.GetExtension(f.Path))) ? OutputFormat.Docx
            : OutputFormat.Pdf;
        var next = _docFormats.Concat(_imageFormats).FirstOrDefault(c => c.Value == preferred && c.IsAvailable)
                   ?? _docFormats.Concat(_imageFormats).FirstOrDefault(c => c.IsAvailable);
        if (next is null) return;
        Select(next);
    }

    private void Select(ChipOption<OutputFormat> chip)
    {
        _syncingSelection = true;
        DocFormatList.SelectedItem = _docFormats.Contains(chip) ? chip : null;
        ImageFormatList.SelectedItem = _imageFormats.Contains(chip) ? chip : null;
        _syncingSelection = false;
        RefreshState();
    }

    private void OnFormatChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSelection || e.AddedItems.Count == 0) return;
        // Um formato por vez, mesmo estando em duas listas.
        _syncingSelection = true;
        if (sender == DocFormatList) ImageFormatList.SelectedItem = null;
        else DocFormatList.SelectedItem = null;
        _syncingSelection = false;
        RefreshState();
    }

    private bool MergeApplies =>
        AllImages && _files.Count > 1 && SelectedChip?.Value is OutputFormat.Pdf or OutputFormat.Docx;

    private void RefreshState()
    {
        var chip = SelectedChip;
        bool someUnavailable = _docFormats.Concat(_imageFormats).Any(c => !c.IsAvailable);
        FormatHint.Text = (chip?.Description ?? "") +
                          (someUnavailable ? "\nFormatos apagados não servem para os arquivos escolhidos." : "");

        MergeCheck.Visibility = MergeApplies ? Visibility.Visible : Visibility.Collapsed;
        EmptyHint.Visibility = _files.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        FilesHeader.Text = _files.Count == 0 ? "Escolha os arquivos" : $"Arquivos escolhidos ({_files.Count})";
        ClearButton.IsEnabled = !_busy && _files.Count > 0;
        ConvertButton.IsEnabled = !_busy && _files.Count > 0 && chip is { IsAvailable: true };
        DocFormatList.IsEnabled = ImageFormatList.IsEnabled = MergeCheck.IsEnabled = !_busy;
        ConvertButton.Content = _busy ? "Convertendo…"
            : chip is null ? "Converter"
            : MergeApplies && MergeCheck.IsChecked == true ? $"Juntar {_files.Count} imagens em {chip.Label}"
            : _files.Count > 1 ? $"Converter {_files.Count} arquivos para {chip.Label}"
            : $"Converter para {chip.Label}";
    }

    private async void OnConvert(object sender, RoutedEventArgs e)
    {
        if (SelectedChip is not { } chip) return;
        var format = chip.Value;
        var queue = _files.ToList();
        int ok = 0, failed = 0;
        bool merge = MergeApplies && MergeCheck.IsChecked == true;

        _busy = true;
        RefreshState();
        Progress.Value = 0;

        if (merge)
        {
            ProgressText.Text = $"Juntando {queue.Count} imagens em um {chip.Label}…";
            queue.ForEach(i => i.Status = FileStatus.Working);
            try
            {
                var result = await _service.ConvertMergedAsync(queue.Select(i => i.Path).ToList(), format, _outputFolder, CancellationToken.None);
                foreach (var item in queue)
                {
                    item.OutputPath = result.OutputPath;
                    item.Detail = $"Junto em {result.OutputPath}  ·  verificado ✓";
                    item.Status = FileStatus.Done;
                }
                ok = queue.Count;
            }
            catch (Exception ex)
            {
                foreach (var item in queue) { item.Detail = ex.Message; item.Status = FileStatus.Failed; }
                failed = queue.Count;
            }
            Progress.Value = 1;
        }
        else
        {
            for (int i = 0; i < queue.Count; i++)
            {
                var item = queue[i];
                ProgressText.Text = $"Convertendo {i + 1} de {queue.Count}: {item.Name}";
                item.Status = FileStatus.Working;
                try
                {
                    if (!_service.CanConvert(item.Path, format, Engine))
                        throw new NotSupportedException(UnsupportedMessage(item.Path, format));

                    var result = await _service.ConvertAsync(item.Path, format, Engine, _outputFolder, CancellationToken.None);
                    item.OutputPath = result.OutputPath;
                    item.Detail = $"Salvo em {result.OutputPath}  ·  verificado ✓";
                    item.Status = FileStatus.Done;
                    ok++;
                }
                catch (Exception ex)
                {
                    item.Detail = ex.Message.Replace(Environment.NewLine, "  |  ");
                    item.Status = FileStatus.Failed;
                    failed++;
                }
                Progress.Value = (i + 1.0) / queue.Count;
            }
        }

        ProgressText.Text = failed == 0
            ? merge ? "Pronto! Imagens juntas e arquivo verificado." : $"Pronto! {ok} arquivo(s) convertido(s) e verificado(s)."
            : $"{ok} convertido(s), {failed} com erro. Passe o mouse no erro para ver o motivo.";
        _busy = false;
        RefreshState();
    }

    private static string UnsupportedMessage(string path, OutputFormat format)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".pdf" && format == OutputFormat.Pdf) return "O arquivo já é PDF.";
        if (OutputFormats.IsImageInput(ext)) return $"Imagens podem virar outra imagem, PDF ou DOCX — não {OutputFormats.Label(format)}.";
        if (format is OutputFormat.DocxFiel || OutputFormats.IsImage(format))
            return "Este formato só está disponível para arquivos PDF e imagens.";
        return $"Para {OutputFormats.Label(format)} a partir de {ext.TrimStart('.').ToUpperInvariant()}, é preciso ter o Microsoft Word ou o LibreOffice instalado.";
    }

    private void OnPickFiles(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var images = string.Join(";", OutputFormats.ImageInputs.Select(x => "*" + x));
        var docs = string.Join(";", OutputFormats.DocumentInputs.Select(x => "*" + x));
        var dialog = new OpenFileDialog
        {
            Multiselect = true,
            Title = "Escolha os arquivos para converter",
            Filter = $"Documentos e imagens|{docs};{images}|PDF|*.pdf|Imagens|{images}|Todos os arquivos|*.*",
        };
        if (dialog.ShowDialog(this) == true) AddFiles(dialog.FileNames);
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = !_busy && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        DropRect.Stroke = (System.Windows.Media.Brush)FindResource("AccentBrush");
        e.Handled = true;
    }

    private void OnDragLeave(object sender, DragEventArgs e) =>
        DropRect.Stroke = (System.Windows.Media.Brush)FindResource("LineBrush");

    private void OnDrop(object sender, DragEventArgs e)
    {
        DropRect.Stroke = (System.Windows.Media.Brush)FindResource("LineBrush");
        if (!_busy && e.Data.GetData(DataFormats.FileDrop) is string[] paths) AddFiles(paths);
    }

    private void OnPickFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Onde salvar os arquivos convertidos?" };
        if (dialog.ShowDialog(this) == true)
        {
            _outputFolder = dialog.FolderName;
            OutputFolderText.Text = _outputFolder;
        }
    }

    private void OnResetFolder(object sender, RoutedEventArgs e)
    {
        _outputFolder = null;
        OutputFolderText.Text = "Mesma pasta do arquivo original";
    }

    private void OnOpenOutput(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not FileItem { OutputPath: { } path }) return;
        var args = Directory.Exists(path) ? $"\"{path}\"" : $"/select,\"{path}\"";
        Process.Start(new ProcessStartInfo("explorer.exe", args) { UseShellExecute = true });
    }

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        if (!_busy && (sender as FrameworkElement)?.Tag is FileItem item) _files.Remove(item);
    }

    private void OnClear(object sender, RoutedEventArgs e) => _files.Clear();

    private void OnMergeToggled(object sender, RoutedEventArgs e) => RefreshState();
}
