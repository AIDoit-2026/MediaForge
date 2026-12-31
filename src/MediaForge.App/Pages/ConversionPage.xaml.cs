using System.Collections.ObjectModel;
using System.Text.Json;
using MediaForge.Core.Configuration;
using MediaForge.Core.Conversion;
using MediaForge.Core.Jobs;
using MediaForge.Core.Ffmpeg;
using MediaForge.Core.Importing;
using MediaForge.Infrastructure.Ffmpeg;
using MediaForge.Infrastructure.Importing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace MediaForge.App.Pages;

public sealed partial class ConversionPage : Page
{
    private readonly ObservableCollection<ImportedMediaRow> _media = [];
    private bool _presetLoaded;
    private bool _syncingVolume;
    private bool _canAdjustVolume;
    private int _defaultVolume = 100;
    private bool _isCommandBarCollapsed;
    private ApplicationSettings _settings = ApplicationSettings.CreateDefault();
    private bool _outputDirectorySettingsLoaded;

    public ConversionPage()
    {
        InitializeComponent();
        ApplyStrings();
        MediaListView.ItemsSource = _media;
        foreach (var job in App.Services.ConversionQueueRuntime.Snapshot.Jobs)
        {
            _media.Add(ImportedMediaRow.FromJob(job));
        }
        App.Services.ConversionQueueRuntime.Queue.Changed += OnQueueChanged;
        App.Services.ConversionQueueRuntime.ProgressChanged += OnProgressChanged;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void ApplyStrings()
    {
        var strings = App.Services.Localization;
        ResetVolumeButton.Content = strings.GetString("Conversion.VolumeReset");
        TitleTextBlock.Text = strings.GetString("Conversion.Title");
        AddFilesButton.Label = strings.GetString("Conversion.AddFiles");
        AddFilesButton.SetValue(Microsoft.UI.Xaml.Automation.AutomationProperties.NameProperty, AddFilesButton.Label);
        AddFolderButton.Label = strings.GetString("Conversion.AddFolder");
        AddFolderButton.SetValue(Microsoft.UI.Xaml.Automation.AutomationProperties.NameProperty, AddFolderButton.Label);
        StartButton.Label = strings.GetString("Conversion.Start");
        ClearButton.Label = strings.GetString("Conversion.Clear");
        ExitButton.Label = strings.GetString("Application.Exit");
        ExitButton.SetValue(Microsoft.UI.Xaml.Automation.AutomationProperties.NameProperty, ExitButton.Label);
        UpdateCommandBarToggle();
        EmptyTitleTextBlock.Text = strings.GetString("Conversion.EmptyTitle");
        EmptyDescriptionTextBlock.Text = strings.GetString("Conversion.EmptyDescription");
        PresetLabel.Text = strings.GetString("Conversion.PresetLabel");
        OutputDirectoryLabel.Text = strings.GetString("Conversion.OutputDirectoryLabel");
        SourceSiblingOutputDirectoryOption.Content = strings.GetString("Conversion.OutputDirectory.SourceSibling");
        SettingsDefaultDirectoryOption.Content = strings.GetString("Conversion.OutputDirectory.Settings");
        MainPageOutputDirectoryOption.Content = strings.GetString("Conversion.OutputDirectory.MainPage");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(
            BrowseMainPageOutputDirectoryButton,
            strings.GetString("Conversion.OutputDirectory.Browse"));
    }

    private async void OnAddFilesClick(object sender, RoutedEventArgs args)
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, App.WindowHandle);
        var files = await picker.PickMultipleFilesAsync();
        await ProbeFilesAsync(files);
    }

    private async void OnLoaded(object sender, RoutedEventArgs args)
    {
        Loaded -= OnLoaded;
        _settings = (await App.Services.SettingsStore.LoadAsync()).Settings;
        OutputDirectoryModeComboBox.SelectionChanged -= OnOutputDirectoryModeChanged;
        OutputDirectoryModeComboBox.SelectedIndex = (int)_settings.OutputDirectoryMode;
        MainPageOutputDirectoryTextBox.Text = _settings.MainPageOutputDirectory ?? string.Empty;
        OutputDirectoryModeComboBox.SelectionChanged += OnOutputDirectoryModeChanged;
        _outputDirectorySettingsLoaded = true;
        UpdateOutputDirectoryControls();
        await LoadPresetsAsync();
    }

    private async Task LoadPresetsAsync()
    {
        var runtime = App.Services.ConversionQueueRuntime;
        var presets = await App.Services.UserPresetStore.LoadAsync();
        var items = new List<PresetComboBoxItem>
        {
            new(null, App.Services.Localization.GetString("Conversion.PresetDefault"))
        };
        items.AddRange(presets.Select(preset => new PresetComboBoxItem(preset, PresetDisplay(preset))));
        _presetLoaded = false;
        PresetComboBox.ItemsSource = items;
        var selectedId = runtime.SelectedPreset?.Id;
        var selectedIndex = selectedId is { } id
            ? items.FindIndex(item => item.Preset?.Id == id)
            : 0;
        PresetComboBox.SelectedIndex = selectedIndex >= 0 ? selectedIndex : 0;
        runtime.SetSelectedPreset(items[Math.Max(0, selectedIndex)].Preset);
        _presetLoaded = true;
        UpdateVolumeAvailability();
    }

    private static string PresetDisplay(PresetDocument preset) =>
        $"{preset.Name} ({preset.Parameters.OutputContainer.ToUpperInvariant()})";

    private void OnPresetSelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (!_presetLoaded) return;
        if (PresetComboBox.SelectedItem is PresetComboBoxItem selected)
            App.Services.ConversionQueueRuntime.SetSelectedPreset(selected.Preset);
        UpdateVolumeAvailability();
    }

    private void UpdateVolumeAvailability()
    {
        try
        {
            var parameters = App.Services.ConversionQueueRuntime.CreateJobParameters();
            _canAdjustVolume = ConversionProfileFactory.Create(parameters).Audio.Mode == StreamProcessingMode.Encode;
        }
        catch (FormatException) { _canAdjustVolume = false; }
        VolumeButton.Visibility = _canAdjustVolume ? Visibility.Visible : Visibility.Collapsed;
        foreach (var row in _media.Where(IsEditable)) row.Volume.Enabled = _canAdjustVolume;
        RefreshVolume();
    }

    private static bool IsPending(ImportedMediaRow row) => row.JobId is null && row.Source is not null;
    private static bool IsEditable(ImportedMediaRow row) => IsPending(row) || row.JobStatus == ConversionJobStatus.Succeeded;

    private ImportedMediaRow[] VolumeTargets() =>
        (MediaListView.SelectedItems.Count == 0 ? _media.AsEnumerable() : MediaListView.SelectedItems.Cast<ImportedMediaRow>())
            .Where(IsEditable).ToArray();

    private void OnMediaSelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (_presetLoaded) RefreshVolume();
    }

    private void RefreshVolume()
    {
        if (!_canAdjustVolume) return;
        var strings = App.Services.Localization;
        var targets = VolumeTargets();
        var selected = MediaListView.SelectedItems.Count > 0;
        VolumeButton.IsEnabled = !selected || targets.Length > 0;
        var value = targets.FirstOrDefault()?.Volume.Percent ?? _defaultVolume;
        var mixed = targets.Any(row => row.Volume.Percent != value);
        _syncingVolume = true;
        VolumeSlider.Value = value;
        _syncingVolume = false;
        var label = strings.GetString("Conversion.Volume") + " " +
            (mixed ? strings.GetString("Conversion.VolumeMixed") : $"{value}%");
        VolumeButton.Content = label;
        VolumeSlider.Header = label;
        VolumeScope.Text = selected ? string.Format(strings.GetString("Conversion.VolumeSelected"), targets.Length)
            : strings.GetString("Conversion.VolumeAll");
        VolumeHint.Text = strings.GetString("Conversion.VolumeHint");
    }

    private void OnVolumeChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs args)
    {
        if (!_syncingVolume && _canAdjustVolume) ApplyVolume((int)Math.Round(args.NewValue));
    }

    private void OnResetVolume(object sender, RoutedEventArgs args) => ApplyVolume(100);

    private void ApplyVolume(int percent)
    {
        if (MediaListView.SelectedItems.Count == 0) _defaultVolume = percent;
        foreach (var row in VolumeTargets()) row.Volume.Percent = percent;
        RefreshVolume();
    }

    private async void OnOutputDirectoryModeChanged(object sender, SelectionChangedEventArgs args)
    {
        if (!_outputDirectorySettingsLoaded) return;
        UpdateOutputDirectoryControls();
        await PersistOutputDirectorySettingsAsync();
    }

    private async void OnMainPageOutputDirectoryLostFocus(object sender, RoutedEventArgs args)
    {
        if (!_outputDirectorySettingsLoaded) return;
        await SaveMainPageOutputDirectoryAsync();
    }

    private async void OnBrowseMainPageOutputDirectoryClick(object sender, RoutedEventArgs args)
    {
        var picker = new FolderPicker();
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, App.WindowHandle);
        var folder = await picker.PickSingleFolderAsync();
        if (folder is null) return;

        MainPageOutputDirectoryTextBox.Text = folder.Path;
        await SaveMainPageOutputDirectoryAsync();
    }

    private void UpdateOutputDirectoryControls()
    {
        var isMainPageDirectory = OutputDirectoryModeComboBox.SelectedIndex == (int)OutputDirectoryMode.MainPageDirectory;
        MainPageOutputDirectoryTextBox.Visibility = isMainPageDirectory ? Visibility.Visible : Visibility.Collapsed;
        BrowseMainPageOutputDirectoryButton.Visibility = isMainPageDirectory ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task SaveMainPageOutputDirectoryAsync()
    {
        await PersistOutputDirectorySettingsAsync();
    }

    private async Task PersistOutputDirectorySettingsAsync()
    {
        var latest = await App.Services.SettingsStore.LoadAsync();
        _settings = latest.Settings with
        {
            SchemaVersion = ApplicationSettings.CurrentSchemaVersion,
            OutputDirectoryMode = (OutputDirectoryMode)OutputDirectoryModeComboBox.SelectedIndex,
            MainPageOutputDirectory = EmptyToNull(MainPageOutputDirectoryTextBox.Text)
        };
        await App.Services.SettingsStore.SaveAsync(_settings);
    }

    private static string? EmptyToNull(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private void OnToggleCommandBarClick(object sender, RoutedEventArgs args)
    {
        _isCommandBarCollapsed = !_isCommandBarCollapsed;
        UpdateCommandBarToggle();
    }

    private void UpdateCommandBarToggle()
    {
        FloatingCommandBar.DefaultLabelPosition = _isCommandBarCollapsed
            ? CommandBarDefaultLabelPosition.Collapsed
            : CommandBarDefaultLabelPosition.Right;
        ToggleCommandBarButton.Icon = new SymbolIcon(_isCommandBarCollapsed ? Symbol.Forward : Symbol.Back);
        var label = App.Services.Localization.GetString(
            _isCommandBarCollapsed ? "Conversion.ToolbarExpand" : "Conversion.ToolbarCollapse");
        ToggleCommandBarButton.Label = label;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(ToggleCommandBarButton, label);
        ToolTipService.SetToolTip(ToggleCommandBarButton, label);
    }

    private void OnMediaContextRequested(UIElement sender, Microsoft.UI.Xaml.Input.ContextRequestedEventArgs args)
    {
        var element = args.OriginalSource as DependencyObject;
        while (element is not null && element is not ListViewItem)
            element = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(element);
        if (element is not ListViewItem { Content: ImportedMediaRow { JobStatus: ConversionJobStatus.Succeeded } row } item)
            return;

        var menu = new MenuFlyout();
        var regenerate = new MenuFlyoutItem
        {
            Text = App.Services.Localization.GetString("Conversion.Regenerate") +
                (_canAdjustVolume ? $" · {App.Services.Localization.GetString("Conversion.Volume")} {row.Volume.Percent}%" : ""),
            Icon = new SymbolIcon(Symbol.Refresh)
        };
        regenerate.Click += async (_, _) => await StartConversionAsync(row);
        menu.Items.Add(regenerate);
        if (args.TryGetPosition(item, out var point)) menu.ShowAt(item, point);
        else menu.ShowAt(item);
        args.Handled = true;
    }

    private async void OnStartClick(object sender, RoutedEventArgs args) => await StartConversionAsync(null);

    private bool _preparingJobs;

    private async Task StartConversionAsync(ImportedMediaRow? regenerate)
    {
        if (_preparingJobs) return;
        _preparingJobs = true;
        StartButton.IsEnabled = false;
        try
        {
            await PersistOutputDirectorySettingsAsync();
            var settings = (await App.Services.SettingsStore.LoadAsync()).Settings;
            if (settings.OutputDirectoryMode == OutputDirectoryMode.SettingsDefaultDirectory &&
                (string.IsNullOrWhiteSpace(settings.DefaultOutputDirectory) || !Directory.Exists(settings.DefaultOutputDirectory)))
            {
                App.ShowError("Output folder unavailable", "The output folder configured in Settings does not exist. Choose an existing folder or select a different output option.");
                return;
            }
            var resolution = App.Services.FfmpegToolResolver.Resolve(settings.FfmpegDirectory);
            if (!resolution.IsSuccess)
            {
                App.ShowError("Conversion cannot start", App.Services.Localization.GetString("Conversion.ToolsNotFound"));
                return;
            }

            var runtime = App.Services.ConversionQueueRuntime;
            var parameters = runtime.CreateJobParameters();
            var rows = regenerate is null ? _media.Where(IsPending).ToArray() : new[] { regenerate };
            var sources = new List<(MediaForge.Core.Media.MediaSourceInfo Source, ConversionParameterSnapshot Parameters)>();
            foreach (var row in rows)
            {
                var jobParameters = parameters with { VolumePercent = _canAdjustVolume ? row.Volume.Percent : 100 };
                var source = regenerate is null ? row.Source! :
                    await new FfprobeMediaProbeService(resolution.Toolset!, App.Services.FfmpegProcessRunner).ProbeAsync(row.Path);
                sources.Add((source, jobParameters));
            }
            var capabilities = await App.Services.FfmpegCapabilityService.GetAsync(resolution.Toolset!, forceRefresh: false);
            var requirements = PresetFeatureRequirements(parameters, sources.Any(s => s.Parameters.VolumePercent != 100));
            var guard = new FfmpegFeatureGuard();
            var unsupported = requirements
                .Select(requirement => guard.Check(capabilities, requirement))
                .FirstOrDefault(result => !result.IsSupported);
            if (unsupported is not null)
            {
                App.ShowError("Conversion cannot start", string.Format(
                    App.Services.Localization.GetString("Conversion.UnsupportedFeature"),
                    unsupported.MissingCapability));
                return;
            }

            if (sources.Count == 0 || rows.Any(row => !_media.Contains(row)))
            {
                ShowStatus(App.Services.Localization.GetString("Conversion.NoFilesToQueue"), InfoBarSeverity.Warning);
                return;
            }

            IReadOnlyList<ConversionJobSnapshot> jobs = regenerate is null
                ? runtime.AddDefaultJobs(sources, settings)
                : [runtime.Regenerate(regenerate.JobId!.Value, sources[0].Source, sources[0].Parameters, settings)];
            for (var i = 0; i < jobs.Count; i++)
            {
                var job = jobs[i];
                var index = _media.IndexOf(rows[i]);
                _media[index] = ImportedMediaRow.Create(job.InputPath, sources[i].Source, null) with
                {
                    Volume = new FileVolume { Percent = job.Parameters.VolumePercent },
                    JobId = job.Id,
                    JobStatus = ConversionJobStatus.Queued,
                    QueueStatus = QueueStatusText(ConversionJobStatus.Queued)
                };
            }
            UpdateOverallProgress();
            await runtime.StartAsync(resumeInterrupted: regenerate is null);
            ShowStatus(string.Format(App.Services.Localization.GetString("Conversion.QueuedCount"), jobs.Count), InfoBarSeverity.Success);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception error)
        {
            App.ShowError("Conversion cannot start", error.Message);
        }
        finally
        {
            _preparingJobs = false;
            StartButton.IsEnabled = true;
        }
    }

    private static IReadOnlyList<FfmpegFeatureRequirement> PresetFeatureRequirements(ConversionParameterSnapshot parameters, bool adjustVolume)
    {
        var requirements = new List<FfmpegFeatureRequirement>
        {
            new($"Output container {parameters.OutputContainer}", FfmpegFeatureKind.Muxer, parameters.OutputContainer)
        };
        var profile = MediaForge.Core.Conversion.ConversionProfileFactory.Create(parameters);
        if (profile.Video.Encoder is { } video)
            requirements.Add(new FfmpegFeatureRequirement($"Video encoder {video}", FfmpegFeatureKind.Encoder, video));
        if (profile.Audio.Encoder is { } audio)
            requirements.Add(new FfmpegFeatureRequirement($"Audio encoder {audio}", FfmpegFeatureKind.Encoder, audio));
        if (adjustVolume && profile.Audio.Mode == StreamProcessingMode.Encode)
            requirements.Add(new FfmpegFeatureRequirement("Audio volume", FfmpegFeatureKind.Filter, "volume"));
        return requirements;
    }

    private void OnClearClick(object sender, RoutedEventArgs args)
    {
        if (App.Services.ConversionQueueRuntime.Snapshot.Jobs.Any(job => job.Status == MediaForge.Core.Jobs.ConversionJobStatus.Running))
        {
            ShowStatus(App.Services.Localization.GetString("Conversion.CannotClearRunning"), InfoBarSeverity.Warning);
            return;
        }

        App.Services.ConversionQueueRuntime.Queue.Clear();
        _media.Clear();
    }

    private async void OnExitClick(object sender, RoutedEventArgs args) => await App.ExitAsync();

    private void OnQueueChanged(object? sender, MediaForge.Core.Jobs.ConversionQueueChangedEventArgs args)
    {
        App.DispatcherQueue.TryEnqueue(() =>
        {
            var statuses = args.Snapshot.Jobs.ToDictionary(job => job.Id);
            for (var index = 0; index < _media.Count; index++)
            {
                var row = _media[index];
                if (row.JobId is not { } jobId || !statuses.TryGetValue(jobId, out var job))
                {
                    continue;
                }
                if (row.JobStatus == job.Status) continue;
                if (job.Status == ConversionJobStatus.Succeeded) row.Volume.Enabled = _canAdjustVolume;
                _media[index] = row with
                {
                    JobStatus = job.Status,
                    QueueStatus = QueueStatusText(job),
                    ProgressText = job.Status == ConversionJobStatus.Succeeded ? null : row.ProgressText,
                    ProgressPercentage = job.Status == ConversionJobStatus.Succeeded ? 100 : row.ProgressPercentage
                };
            }
            RefreshVolume();
            UpdateOverallProgress();
        });
    }

    private void OnProgressChanged(object? sender, MediaForge.App.Services.ConversionProgressChangedEventArgs args)
    {
        App.DispatcherQueue.TryEnqueue(() =>
        {
            for (var index = 0; index < _media.Count; index++)
            {
                if (_media[index].JobId != args.Progress.JobId || _media[index].JobStatus != ConversionJobStatus.Running) continue;
                _media[index] = _media[index] with
                {
                    ProgressPercentage = args.Progress.Percentage ?? 0,
                    ProgressVisibility = Visibility.Visible,
                    ProgressText = FormatProgress(args.Progress, _media[index].Source?.Duration)
                };
                break;
            }
            UpdateOverallProgress();
        });
    }

    private static string FormatProgress(MediaForge.App.Services.ConversionProgressSnapshot progress, TimeSpan? sourceDuration)
    {
        var percent = progress.Percentage is { } value ? $"{value:F0}%" : App.Services.Localization.GetString("Conversion.ProgressUnknown");
        var speed = progress.Speed is { } multiplier ? $" · {multiplier:F2}x" : string.Empty;
        var elapsed = $" · {App.Services.Localization.GetString("Conversion.Elapsed")} {progress.Elapsed:g}";
        var remaining = progress.EstimatedRemaining is { } duration && sourceDuration is not null
            ? $" · {App.Services.Localization.GetString("Conversion.Remaining")} {duration:g}"
            : string.Empty;
        return string.Concat(percent, speed, elapsed, remaining);
    }

    private void UpdateOverallProgress()
    {
        var jobs = _media.Where(row => row.JobId is not null).ToArray();
        OverallProgressPanel.Visibility = jobs.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (jobs.Length == 0) return;

        var value = jobs.Average(row => row.JobStatus is { } status && IsTerminalStatus(status) ? 100 : row.ProgressPercentage);
        OverallProgressBar.Value = value;
        OverallProgressTextBlock.Text = string.Format(App.Services.Localization.GetString("Conversion.OverallProgress"),
            jobs.Count(row => row.JobStatus is { } status && IsTerminalStatus(status)), jobs.Length, value);
    }

    private static bool IsTerminalStatus(MediaForge.Core.Jobs.ConversionJobStatus status) => status is
        MediaForge.Core.Jobs.ConversionJobStatus.Succeeded or
        MediaForge.Core.Jobs.ConversionJobStatus.Failed or
        MediaForge.Core.Jobs.ConversionJobStatus.Skipped or
        MediaForge.Core.Jobs.ConversionJobStatus.Interrupted;

    internal static string QueueStatusText(ConversionJobSnapshot job)
    {
        var status = QueueStatusText(job.Status);
        if (job.Status != ConversionJobStatus.Succeeded) return status;
        var volume = job.Parameters.VolumePercent == 100 ? "" :
            " · " + string.Format(App.Services.Localization.GetString("Conversion.AppliedVolume"), job.Parameters.VolumePercent);
        return $"{status}{volume} · {Path.GetFileName(job.OutputPath)}";
    }

    internal static string QueueStatusText(MediaForge.Core.Jobs.ConversionJobStatus status) =>
        App.Services.Localization.GetString($"Conversion.Status.{status}");

    private void OnUnloaded(object sender, RoutedEventArgs args)
    {
        App.Services.ConversionQueueRuntime.Queue.Changed -= OnQueueChanged;
        App.Services.ConversionQueueRuntime.ProgressChanged -= OnProgressChanged;
        Unloaded -= OnUnloaded;
    }    private async void OnAddFolderClick(object sender, RoutedEventArgs args)
    {
        var settings = (await App.Services.SettingsStore.LoadAsync()).Settings;
        var dialog = new FolderImportDialog(settings.LastFolderImport) { XamlRoot = XamlRoot };
        await dialog.ShowAsync();
        if (dialog.Result is not { } import)
        {
            return;
        }

        try
        {
            var resolution = App.Services.FfmpegToolResolver.Resolve(settings.FfmpegDirectory);
            if (!resolution.IsSuccess)
            {
                AddError(import.Directory!, App.Services.Localization.GetString("Conversion.ToolsNotFound"));
                App.ShowError("Folder import failed", App.Services.Localization.GetString("Conversion.ToolsNotFound"));
                return;
            }

            var service = new FolderMediaImportService(new FfprobeMediaProbeService(
                resolution.Toolset!, App.Services.FfmpegProcessRunner));
            var files = await service.ImportFolderAsync(
                import.Directory!, import.IncludeSubdirectories,
                FileNameFilter.Create(import.FilterMode, import.FilterExpression), settings.MaxConcurrentJobs);
            foreach (var file in files)
            {
                Add(file.Path, file.Media, file.Error);
            }

            await App.Services.SettingsStore.SaveAsync(settings with { LastFolderImport = import });
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception error)
        {
            AddError(import.Directory!, error.Message);
            App.ShowError("Folder import failed", error.Message);
        }
    }

    private async void OnDrop(object sender, DragEventArgs args)
    {
        if (!args.DataView.Contains(StandardDataFormats.StorageItems)) return;
        var deferral = args.GetDeferral();
        try
        {
            var items = await args.DataView.GetStorageItemsAsync();
            await ProbeFilesAsync(items.OfType<StorageFile>());
        }
        finally { deferral.Complete(); }
    }

    private void OnDragOver(object sender, DragEventArgs args)
    {
        args.AcceptedOperation = args.DataView.Contains(StandardDataFormats.StorageItems)
            ? DataPackageOperation.Copy : DataPackageOperation.None;
    }

    private async Task ProbeFilesAsync(IEnumerable<StorageFile> files)
    {
        var failed = 0;
        var settings = (await App.Services.SettingsStore.LoadAsync()).Settings;
        var resolution = App.Services.FfmpegToolResolver.Resolve(settings.FfmpegDirectory);
        if (!resolution.IsSuccess)
        {
            foreach (var file in files) AddError(file.Path, App.Services.Localization.GetString("Conversion.ToolsNotFound"));
            App.ShowError("File import failed", App.Services.Localization.GetString("Conversion.ToolsNotFound"));
            return;
        }

        var probe = new FfprobeMediaProbeService(resolution.Toolset!, App.Services.FfmpegProcessRunner);
        foreach (var file in files)
        {
            try { Add(file.Path, await probe.ProbeAsync(file.Path), null); }
            catch (OperationCanceledException) { throw; }
            catch (Exception error)
            {
                failed++;
                AddError(file.Path, FormatProbeError(error));
            }
        }
        if (failed > 0)
        {
            App.ShowError("File import failed", $"Could not read {failed} file(s). Review the file details in the conversion list.");
            ShowStatus($"Could not read {failed} file(s). They remain in the list with the error details.", InfoBarSeverity.Warning);
        }
    }

    private static string FormatProbeError(Exception error) => error switch
    {
        JsonException => "FFprobe returned invalid JSON: " + error.Message,
        InvalidOperationException or UnauthorizedAccessException or IOException => error.Message,
        _ => "Unable to read media information: " + error.Message
    };

    private void Add(string path, MediaForge.Core.Media.MediaSourceInfo? media, string? error)
    {
        if (_media.Any(item => string.Equals(item.Path, path, StringComparison.OrdinalIgnoreCase))) return;
        var row = ImportedMediaRow.Create(path, media, error);
        row.Volume.Enabled = _canAdjustVolume;
        row.Volume.Percent = _defaultVolume;
        _media.Add(row);
        RefreshVolume();
    }

    private void AddError(string path, string error) => Add(path, null, error);

    private void ShowStatus(string message, InfoBarSeverity severity)
    {
        ConversionStatusInfoBar.Message = message;
        ConversionStatusInfoBar.Severity = severity;
        ConversionStatusInfoBar.IsOpen = true;
    }
}

public sealed record ImportedMediaRow(
    string Path,
    string FileName,
    string Summary,
    MediaForge.Core.Media.MediaSourceInfo? Source,
    Guid? JobId,
    MediaForge.Core.Jobs.ConversionJobStatus? JobStatus,
    string? QueueStatus,
    double ProgressPercentage,
    Visibility ProgressVisibility,
    string? ProgressText)
{
    public FileVolume Volume { get; init; } = new();

    public static ImportedMediaRow Create(string path, MediaForge.Core.Media.MediaSourceInfo? media, string? error)
    {
        var summary = error ?? (media is null ? App.Services.Localization.GetString("Conversion.UnsupportedFile") : Format(media));
        return new ImportedMediaRow(path, System.IO.Path.GetFileName(path), summary, media, null, null, null, 0, Visibility.Collapsed, null);
    }

    public static ImportedMediaRow FromJob(MediaForge.Core.Jobs.ConversionJobSnapshot job) =>
        new(job.InputPath, System.IO.Path.GetFileName(job.InputPath),
            string.Format(App.Services.Localization.GetString("Conversion.Output"), job.OutputPath),
            null, job.Id, job.Status, ConversionPage.QueueStatusText(job), 0, Visibility.Collapsed, null) { Volume = new FileVolume { Percent = job.Parameters.VolumePercent } };

    private static string Format(MediaForge.Core.Media.MediaSourceInfo media)
    {
        var video = media.Streams.FirstOrDefault(stream => stream.Type == MediaForge.Core.Media.MediaStreamType.Video);
        var audio = media.Streams.FirstOrDefault(stream => stream.Type == MediaForge.Core.Media.MediaStreamType.Audio);
        var duration = media.Duration?.ToString("g") ?? App.Services.Localization.GetString("Conversion.UnknownDuration");
        var resolution = video?.Width is not null && video.Height is not null ? $"{video.Width}×{video.Height}" : null;
        return string.Join(" · ", new[] { duration, resolution, video?.Codec, video?.FrameRate, audio?.Codec, media.BitRate is null ? null : $"{media.BitRate / 1000} kb/s" }.Where(value => !string.IsNullOrWhiteSpace(value)));
    }
}

public sealed class FileVolume : System.ComponentModel.INotifyPropertyChanged
{
    private int _percent = 100;
    private bool _enabled = true;
    public int Percent { get => _percent; set { _percent = value; Notify(); } }
    public bool Enabled { get => _enabled; set { _enabled = value; Notify(); } }
    public string Label => Enabled && Percent != 100 ? $"{App.Services.Localization.GetString("Conversion.Volume")} {Percent}%" : "";
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    private void Notify() => PropertyChanged?.Invoke(this, new(nameof(Label)));
}

public sealed record PresetComboBoxItem(PresetDocument? Preset, string DisplayName)
{
    public override string ToString() => DisplayName;
}
