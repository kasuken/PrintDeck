using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using PrintDeck.Core.Commands;
using PrintDeck.Core.Files;
using PrintDeck.Core.Workshop;
using PrintDeck.Dialogs;
using PrintDeck.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace PrintDeck.Pages;

public sealed class FileRow
{
    public FileRow(RemoteEntry entry) => Entry = entry;

    public RemoteEntry Entry { get; }

    public string Glyph => Entry.IsDirectory ? "" : Entry.IsPrintable ? "" : Entry.IsVideo ? "" : Entry.IsImage ? "" : "";

    public Brush IconBrush => (Brush)Application.Current.Resources[
        Entry.IsDirectory ? "SystemFillColorCautionBrush" : Entry.IsPrintable ? "AccentTextFillColorPrimaryBrush" : "TextFillColorSecondaryBrush"];

    public string Kind => Entry.IsDirectory ? "Folder"
        : Entry.IsSlicedFile ? "Sliced project"
        : Entry.IsGcode ? "G-code"
        : Entry.IsVideo ? "Timelapse video"
        : Entry.IsImage ? "Image"
        : Entry.Name.EndsWith(".3mf", StringComparison.OrdinalIgnoreCase) ? "Project (not sliced)"
        : "File";

    public string SizeText => Entry.IsDirectory ? "" : Ui.FormatSize(Entry.Size);

    public string DateText => Entry.Modified is { } d ? d.ToString(d.Year == DateTime.Now.Year ? "d MMM, HH:mm" : "d MMM yyyy") : "";
}

public sealed partial class FilesPage : Page
{
    private readonly PrinterService _printer = PrinterService.Instance;
    private string _path = "/";
    private SlicedFileInfo? _info;
    private CancellationTokenSource? _detailCts;

    public FilesPage() => InitializeComponent();

    private FileRow? Selected => FileList.SelectedItem as FileRow;

    protected override async void OnNavigatedTo(NavigationEventArgs e) => await LoadAsync("/");

    private async Task LoadAsync(string path)
    {
        if (_printer.Files is not { } files)
        {
            ShowError("No printer set up", "Open Settings and enter the printer's IP address and access code.");
            EmptyState.Visibility = Visibility.Visible;
            EmptyText.Text = "Connect a printer to see its SD card.";
            return;
        }

        _path = path;
        UpdateCrumbs();
        ListLoading.IsActive = true;
        EmptyState.Visibility = Visibility.Collapsed;
        var keep = Selected?.Entry.FullPath;
        try
        {
            var entries = await files.ListAsync(path);
            var rows = entries.Select(x => new FileRow(x)).ToList();
            FileList.ItemsSource = rows;
            EmptyState.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            EmptyText.Text = "This folder is empty. Drop a sliced .gcode.3mf here to upload it.";
            var printable = rows.Count(r => r.Entry.IsPrintable);
            Summary.Text = path == "/"
                ? $"{printable} printable file{(printable == 1 ? "" : "s")} on the SD card. Drop files on the list to upload them."
                : $"{rows.Count} item{(rows.Count == 1 ? "" : "s")} in {path}";
            if (keep is not null) FileList.SelectedItem = rows.FirstOrDefault(r => r.Entry.FullPath == keep);
            else if (App.SnapshotFolder is not null) FileList.SelectedItem = rows.FirstOrDefault(r => r.Entry.IsSlicedFile);
            if (Feedback.Severity == InfoBarSeverity.Error) Feedback.IsOpen = false;
        }
        catch (Exception ex)
        {
            ShowError("Couldn't read the SD card", $"{ex.Message} Check that the printer is on and an SD card is inserted.");
        }
        finally
        {
            ListLoading.IsActive = false;
        }
    }

    private void UpdateCrumbs()
    {
        var parts = _path.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        var items = new List<string> { "SD card" };
        items.AddRange(parts);
        Crumbs.ItemsSource = items;
    }

    private async void OnCrumbClicked(BreadcrumbBar sender, BreadcrumbBarItemClickedEventArgs args)
    {
        var parts = _path.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries).Take(args.Index);
        await LoadAsync("/" + string.Join('/', parts));
    }

    private async void OnRefresh(object sender, RoutedEventArgs e) => await LoadAsync(_path);

    private async void OnDoubleTapped(object sender, Microsoft.UI.Xaml.Input.DoubleTappedRoutedEventArgs e)
    {
        if (Selected is { Entry.IsDirectory: true } row) await LoadAsync(row.Entry.FullPath);
    }

    private async void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        if (Selected is { Entry.IsDirectory: true } row) await LoadAsync(row.Entry.FullPath);
    }

    private async void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _detailCts?.Cancel();
        _info = null;
        PlanButton.Visibility = Visibility.Collapsed;
        PlateBox.Tag = null;
        if (Selected is not { } row)
        {
            NoSelection.Visibility = Visibility.Visible;
            Details.Visibility = Visibility.Collapsed;
            return;
        }

        NoSelection.Visibility = Visibility.Collapsed;
        Details.Visibility = Visibility.Visible;
        var entry = row.Entry;
        DetailName.Text = entry.Name;
        DetailMeta.Text = entry.IsDirectory ? $"Folder, {entry.FullPath}" : $"{row.Kind}, {row.SizeText}{(entry.Modified is { } d ? $", {d:d MMM yyyy HH:mm}" : "")}";
        Preview.Source = null;
        PreviewGlyph.Glyph = row.Glyph;
        PreviewGlyph.Visibility = Visibility.Visible;
        PlateBox.Visibility = PlateFacts.Visibility = NotSlicedNote.Visibility = Visibility.Collapsed;
        PrintButton.Visibility = entry.IsPrintable ? Visibility.Visible : Visibility.Collapsed;
        PrintButton.IsEnabled = false;
        OpenButton.Visibility = entry.IsDirectory ? Visibility.Visible : Visibility.Collapsed;
        DownloadButton.IsEnabled = !entry.IsDirectory;

        if (entry.IsGcode) PrintButton.IsEnabled = !_printer.State.Current.IsBusy;
        if (entry.IsDirectory || !(entry.Name.EndsWith(".3mf", StringComparison.OrdinalIgnoreCase) || entry.IsImage)) return;
        if (entry.Size > 80L * 1024 * 1024) return;

        var cts = _detailCts = new CancellationTokenSource();
        PreviewRing.IsActive = true;
        try
        {
            var local = await _printer.GetCachedCopyAsync(entry, cts.Token);
            if (cts.IsCancellationRequested) return;
            if (entry.IsImage)
            {
                Preview.Source = await Ui.ToBitmapAsync(await File.ReadAllBytesAsync(local, cts.Token));
                PreviewGlyph.Visibility = Visibility.Collapsed;
                return;
            }

            _info = SlicedFileInfo.Read(local);
            var plates = _info.Plates.Where(p => p.HasGcode).ToList();
            if (plates.Count == 0) plates = _info.Plates.ToList();
            PlateBox.ItemsSource = plates.Select(p => $"Plate {p.Index}{(p.HasGcode ? "" : " (not sliced)")}").ToList();
            PlateBox.Tag = plates;
            PlateBox.Visibility = plates.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            if (plates.Count > 0) PlateBox.SelectedIndex = 0;
            else NotSlicedNote.Visibility = Visibility.Visible;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            DetailMeta.Text += $"\nCouldn't read the file: {ex.Message}";
        }
        finally
        {
            if (!cts.IsCancellationRequested) PreviewRing.IsActive = false;
        }
    }

    private async void OnPlateChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PlateBox.Tag is not List<PlateInfo> plates || PlateBox.SelectedIndex < 0) return;
        var p = plates[PlateBox.SelectedIndex];
        var thumbnail = await Ui.ToBitmapAsync(p.Thumbnail);
        if (PlateBox.Tag != plates || PlateBox.SelectedIndex < 0 || plates[PlateBox.SelectedIndex] != p) return;
        Preview.Source = thumbnail;
        PreviewGlyph.Visibility = p.Thumbnail is null ? Visibility.Visible : Visibility.Collapsed;
        PlateFacts.Visibility = p.HasGcode ? Visibility.Visible : Visibility.Collapsed;
        NotSlicedNote.Visibility = p.HasGcode ? Visibility.Collapsed : Visibility.Visible;
        PlanButton.Visibility = p.HasGcode ? Visibility.Visible : Visibility.Collapsed;
        PlanButton.IsEnabled = p.Filaments.Count <= 1;
        ToolTipService.SetToolTip(PlanButton, p.Filaments.Count > 1
            ? "Multi-material plates need separate manual plans per spool. The planner currently tracks one spool per plan."
            : "Plan this plate without starting the printer.");
        FactTime.Text = p.PrintTime is { } t ? Ui.FormatDuration(t) : "–";
        FactWeight.Text = p.WeightGrams is { } g ? $"{g:0.#} g" : "–";
        FactPrinter.Text = $"{SlicedFileInfo.DescribeModel(p.PrinterModelId)}{(string.IsNullOrEmpty(p.NozzleDiameter) ? "" : $", {p.NozzleDiameter} mm")}";
        var f = p.Filaments.FirstOrDefault();
        FactMaterial.Text = f is null ? "–" : string.Join(", ", p.Filaments.Select(x => x.Type).Distinct());
        FactSwatch.Fill = Ui.Brush(Ui.ParseColor(f?.ColorHex, Ui.Transparent));

        var busy = _printer.State.Current.IsBusy;
        PrintButton.IsEnabled = p.HasGcode && !busy;
        PrintLabel.Text = busy ? "Printer is busy" : plates.Count > 1 ? $"Print plate {p.Index}" : "Print this plate";
    }

    private async void OnPrint(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } row) return;
        var plate = PlateBox.Tag is List<PlateInfo> plates && PlateBox.SelectedIndex >= 0 ? plates[PlateBox.SelectedIndex].Index : 1;

        var leveling = new CheckBox { Content = "Auto bed leveling", IsChecked = true };
        var flow = new CheckBox { Content = "Flow dynamics calibration", IsChecked = true };
        var vibration = new CheckBox { Content = "Vibration compensation", IsChecked = true };
        var timelapse = new CheckBox { Content = "Record a timelapse", IsChecked = false };
        var dialog = new ContentDialog
        {
            Title = $"Print {row.Entry.Name.Replace(".gcode.3mf", "")}?",
            Content = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    new TextBlock
                    {
                        Text = $"Plate {plate} starts right away. Make sure the build plate is clear and the right filament is loaded.",
                        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8),
                    },
                    leveling, flow, vibration, timelapse,
                },
            },
            PrimaryButtonText = "Start print",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        var reply = await _printer.SendAsync(PrinterCommands.StartPrint(new StartPrintOptions(row.Entry.FullPath, plate,
            leveling.IsChecked == true, flow.IsChecked == true, vibration.IsChecked == true, timelapse.IsChecked == true)),
            $"Start {row.Entry.Name} (plate {plate})");
        ShowMessage(reply.Succeeded ? "Print sent" : "The print didn't start",
            reply.Succeeded ? "Follow it on the Dashboard." : reply.Describe(),
            reply.Succeeded ? InfoBarSeverity.Success : InfoBarSeverity.Warning);
    }

    private async void OnPlan(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } row || PlateBox.Tag is not List<PlateInfo> plates ||
            PlateBox.SelectedIndex < 0 || PlateBox.SelectedIndex >= plates.Count) return;
        var plate = plates[PlateBox.SelectedIndex];
        if (!plate.HasGcode || plate.Filaments.Count > 1) return;
        if (WorkshopUi.Read(Feedback) is not { } data) return;
        var grams = plate.WeightGrams ?? plate.Filaments.Sum(f => f.Grams);
        var hours = plate.PrintTime?.TotalHours ?? 0;
        if (!double.IsFinite(grams) || grams is < 0 or > 100000 || !double.IsFinite(hours) || hours is < 0 or > 100000)
        {
            ShowError("Invalid plate estimates", "The sliced file reports invalid time or filament usage. Create a manual plan with corrected estimates.");
            return;
        }
        var seed = new PlannedPrint(Guid.NewGuid(), $"{row.Entry.Name.Replace(".gcode.3mf", "")} / plate {plate.Index}",
            null, plate.Filaments.FirstOrDefault()?.Type ?? "",
            (decimal)grams, Math.Round((decimal)hours, 3),
            Source: $"{row.Entry.FullPath} / plate {plate.Index}");
        if (await PrintPlanDialog.ShowAsync(data, seed, isNew: true))
            ShowMessage("Added to print planner", "The plate is saved as a local plan. No print has been started.", InfoBarSeverity.Success);
    }

    private async void OnUpload(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.Downloads };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(Ui.MainWindow));
        var picked = await picker.PickMultipleFilesAsync();
        if (picked.Count > 0) await UploadAsync(picked.Select(f => f.Path).ToList());
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = $"Upload to {(_path == "/" ? "the SD card" : _path)}";
        DropHintText.Text = $"Drop to upload to {(_path == "/" ? "the SD card" : _path)}";
        DropHint.Visibility = Visibility.Visible;
    }

    private void OnDragLeave(object sender, DragEventArgs e) => DropHint.Visibility = Visibility.Collapsed;

    private async void OnDrop(object sender, DragEventArgs e)
    {
        DropHint.Visibility = Visibility.Collapsed;
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        var items = await e.DataView.GetStorageItemsAsync();
        var paths = items.OfType<StorageFile>().Select(f => f.Path).Where(p => !string.IsNullOrEmpty(p)).ToList();
        if (paths.Count > 0) await UploadAsync(paths);
    }

    private async Task UploadAsync(IReadOnlyList<string> paths)
    {
        if (_printer.Files is not { } files) return;
        var projects = paths.Where(p => p.EndsWith(".3mf", StringComparison.OrdinalIgnoreCase) && !p.EndsWith(".gcode.3mf", StringComparison.OrdinalIgnoreCase)).ToList();
        var done = 0;
        try
        {
            foreach (var path in paths)
            {
                var name = Path.GetFileName(path);
                await TransferAsync($"Uploading {name}{(paths.Count > 1 ? $" ({done + 1} of {paths.Count})" : "")}",
                    progress => files.UploadAsync(path, $"{_path.TrimEnd('/')}/{name}", progress));
                done++;
            }
            ShowMessage(done == 1 ? $"Uploaded {Path.GetFileName(paths[0])}" : $"Uploaded {done} files",
                projects.Count > 0
                    ? "Some files are projects without G-code. Export them from Bambu Studio with File, Export, Export plate sliced file to print them."
                    : "Select a file to see its plates and start a print.",
                projects.Count > 0 ? InfoBarSeverity.Warning : InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            ShowError("Upload failed", ex.Message);
        }
        await LoadAsync(_path);
    }

    private async void OnDownload(object sender, RoutedEventArgs e)
    {
        if (Selected is not { Entry.IsDirectory: false } row || _printer.Files is not { } files) return;
        var picker = new FileSavePicker { SuggestedStartLocation = PickerLocationId.Downloads, SuggestedFileName = row.Entry.Name };
        var ext = Path.GetExtension(row.Entry.Name);
        picker.FileTypeChoices.Add(string.IsNullOrEmpty(ext) ? "File" : $"{ext.TrimStart('.').ToUpperInvariant()} file", [string.IsNullOrEmpty(ext) ? "." : ext]);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(Ui.MainWindow));
        var target = await picker.PickSaveFileAsync();
        if (target is null) return;
        try
        {
            await TransferAsync($"Downloading {row.Entry.Name}", p => files.DownloadAsync(row.Entry.FullPath, target.Path, p));
            ShowMessage($"Downloaded {row.Entry.Name}", $"Saved to {target.Path}", InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            ShowError("Download failed", ex.Message);
        }
    }

    private async void OnRename(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } row || _printer.Files is not { } files) return;
        var box = new TextBox { Text = row.Entry.Name, SelectionStart = 0 };
        box.SelectionLength = row.Entry.IsSlicedFile ? row.Entry.Name.Length - ".gcode.3mf".Length : row.Entry.Name.Length;
        var dialog = new ContentDialog
        {
            Title = "Rename", Content = box, PrimaryButtonText = "Rename", CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary, XamlRoot = XamlRoot,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        var name = box.Text.Trim();
        if (name.Length == 0 || name == row.Entry.Name || name.Contains('/')) return;
        try
        {
            await files.RenameAsync(row.Entry.FullPath, name);
            ShowMessage("Renamed", $"{row.Entry.Name} is now {name}.", InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            ShowError("Rename failed", ex.Message);
        }
        await LoadAsync(_path);
    }

    private async void OnDelete(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } row || _printer.Files is not { } files) return;
        var current = _printer.State.Current;
        if (current.IsBusy && row.Entry.Name.Contains(current.JobName, StringComparison.OrdinalIgnoreCase) && current.JobName.Length > 0)
        {
            ShowError("This file is printing", "Delete it after the print has finished.");
            return;
        }
        if (!await Ui.ConfirmAsync($"Delete {row.Entry.Name}?",
                row.Entry.IsDirectory ? "The folder and everything in it are removed from the SD card. This can't be undone."
                                      : "The file is removed from the SD card. This can't be undone.",
                "Delete", destructive: true)) return;
        try
        {
            await files.DeleteAsync(row.Entry);
            ShowMessage("Deleted", $"{row.Entry.Name} was removed from the SD card.", InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            ShowError("Delete failed", ex.Message);
        }
        await LoadAsync(_path);
    }

    private async void OnNewFolder(object sender, RoutedEventArgs e)
    {
        if (_printer.Files is not { } files) return;
        var box = new TextBox { PlaceholderText = "Folder name" };
        var dialog = new ContentDialog
        {
            Title = "New folder", Content = box, PrimaryButtonText = "Create", CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary, XamlRoot = XamlRoot,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary || string.IsNullOrWhiteSpace(box.Text)) return;
        try
        {
            await files.CreateFolderAsync($"{_path.TrimEnd('/')}/{box.Text.Trim()}");
        }
        catch (Exception ex)
        {
            ShowError("Couldn't create the folder", ex.Message);
        }
        await LoadAsync(_path);
    }

    private async Task TransferAsync(string label, Func<IProgress<double>, Task> work)
    {
        TransferPanel.Visibility = Visibility.Visible;
        TransferText.Text = label;
        TransferBar.Value = 0;
        TransferPercent.Text = "";
        var progress = new Progress<double>(p =>
        {
            TransferBar.Value = p;
            TransferPercent.Text = $"{p:0} %";
        });
        try
        {
            await work(progress);
        }
        finally
        {
            TransferPanel.Visibility = Visibility.Collapsed;
        }
    }

    private void ShowMessage(string title, string message, InfoBarSeverity severity)
    {
        Feedback.Title = title;
        Feedback.Message = message;
        Feedback.Severity = severity;
        Feedback.IsOpen = true;
    }

    private void ShowError(string title, string message) => ShowMessage(title, message, InfoBarSeverity.Error);
}
