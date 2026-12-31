using MediaForge.Core.Conversion;
using MediaForge.Core.Configuration;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MediaForge.App.Pages;

public sealed partial class PresetsPage : Page
{
    public PresetsPage()
    {
        InitializeComponent();
        var strings = App.Services.Localization;
        TitleTextBlock.Text = strings.GetString("PresetsTitle.Text");
        DescriptionTextBlock.Text = strings.GetString("PresetsDescription.Text");
        AddButton.Content = strings.GetString("Presets.Add");
        ReloadButton.Content = strings.GetString("Presets.Reload");
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs args) { Loaded -= OnLoaded; await RefreshItemsAsync(); }
    private async void OnReloadClick(object sender, RoutedEventArgs args) => await RefreshItemsAsync();

    private async void OnAddClick(object sender, RoutedEventArgs args)
    {
        var preset = new PresetDocument(PresetDocument.CurrentSchemaVersion, Guid.NewGuid(), "新预设", PresetCommand.Create("mp4", "ffmpeg -i {input} -c:v libx264 -crf 23 -c:a aac {output}"));
        if (await EditPresetAsync(preset) is { } saved) { await App.Services.UserPresetStore.SaveAsync(saved); await RefreshItemsAsync(); }
    }

    private async Task RefreshItemsAsync()
    {
        var selected = App.Services.ConversionQueueRuntime.SelectedPreset?.Id;
        var presets = await App.Services.UserPresetStore.LoadAsync();
        if (selected.HasValue)
            App.Services.ConversionQueueRuntime.SetSelectedPreset(presets.FirstOrDefault(p => p.Id == selected));
        PresetListView.ItemsSource = presets.Select(p => new PresetItem(p.Id, p.Name, Describe(p.Parameters), p, p.Id == selected)).ToArray();
    }

    private async void OnUsePresetClick(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { DataContext: PresetItem item })
        {
            App.Services.ConversionQueueRuntime.SetSelectedPreset(item.Preset);
            await RefreshItemsAsync();
            UsePresetConfirmationTeachingTip.Content = string.Format(App.Services.Localization.GetString("Presets.Selected"), item.Name);
            UsePresetConfirmationTeachingTip.IsOpen = true;
        }
    }

    private async void OnEditPresetClick(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { DataContext: PresetItem item } && await EditPresetAsync(item.Preset) is { } edited)
        {
            await App.Services.UserPresetStore.SaveAsync(edited);
            if (App.Services.ConversionQueueRuntime.SelectedPreset?.Id == edited.Id) App.Services.ConversionQueueRuntime.SetSelectedPreset(edited);
            await RefreshItemsAsync();
        }
    }

    private async void OnDeletePresetClick(object sender, RoutedEventArgs args)
    {
        if (sender is not FrameworkElement { DataContext: PresetItem item }) return;
        await App.Services.UserPresetStore.DeleteAsync(item.Id);
        if (App.Services.ConversionQueueRuntime.SelectedPreset?.Id == item.Id) App.Services.ConversionQueueRuntime.SetSelectedPreset(null);
        await RefreshItemsAsync();
    }

    private async Task<PresetDocument?> EditPresetAsync(PresetDocument preset)
    {
        var name = new TextBox { Header = "预设名称 *", Text = preset.Name };
        var format = ConversionOptionCatalog.FindFormat(PresetCommand.Formats.Contains(preset.Parameters.OutputContainer) ? preset.Parameters.OutputContainer : "mp4");
        var groups = new StackPanel { Spacing = 12 };
        var editor = new TextBox
        {
            Header = "FFmpeg 命令", Text = PresetCommand.Format(preset.Parameters),
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 88,
            FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas")
        };
        var volume = new Slider { Minimum = 0, Maximum = 300, StepFrequency = 1, Value = 100 };
        var resetVolume = new Button { Content = "恢复 100%", VerticalAlignment = VerticalAlignment.Bottom };
        var volumeRow = new Grid { ColumnSpacing = 12 };
        volumeRow.ColumnDefinitions.Add(new ColumnDefinition());
        volumeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(resetVolume, 1);
        volumeRow.Children.Add(volume);
        volumeRow.Children.Add(resetVolume);
        var volumeHint = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        var volumePanel = new StackPanel { Spacing = 3, Children = { volumeRow, volumeHint } };
        PresetSelections? current = null;
        string? sliderCommand = null;
        var summary = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var hint = new TextBlock { Text = "* 为必选项，每组单选。视频和音频至少保留一项。", TextWrapping = TextWrapping.Wrap };
        var form = new StackPanel { Spacing = 12, MinWidth = 400, Children =
        {
            hint, name, groups, volumePanel, summary, editor,
            new TextBlock { Text = "{input} 代表源文件，{output} 代表输出文件。路径由任务自动填入。", TextWrapping = TextWrapping.Wrap }
        } };
        var scroll = new ScrollViewer { Content = form, MaxHeight = 510, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var content = new Grid { RowSpacing = 4 };
        content.RowDefinitions.Add(new RowDefinition());
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(error, 1);
        content.Children.Add(scroll);
        content.Children.Add(error);

        void Group(string title, string selected, (string Key, string Label)[] items,
            Action<string> select, bool enabled = true)
        {
            var panel = new StackPanel { Spacing = 3 };
            panel.Children.Add(new TextBlock { Text = title, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            var grid = new Grid { ColumnSpacing = 6 };
            var columns = items.Length == 4 ? 2 : 3;
            for (int i = 0; i < columns; i++) grid.ColumnDefinitions.Add(new ColumnDefinition());
            var groupName = Guid.NewGuid().ToString();
            if (!items.Any(item => item.Key == selected)) items = [.. items, (selected, "自定义 " + selected)];
            for (int i = 0; i < items.Length; i++)
            {
                var item = items[i];
                if (i % columns == 0) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var radio = new RadioButton
                {
                    GroupName = groupName, Content = item.Label, IsChecked = selected == item.Key,
                    IsEnabled = enabled, MinWidth = 0, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Stretch
                };
                Grid.SetRow(radio, i / columns);
                Grid.SetColumn(radio, i % columns);
                radio.Click += (_, _) => { if (item.Key != selected) select(item.Key); };
                grid.Children.Add(radio);
            }
            panel.Children.Add(grid);
            groups.Children.Add(panel);
        }

        static string Label(string codec) => codec switch
        {
            "libx264" => "H.264 压缩", "libx265" => "H.265 压缩", "libmp3lame" => "MP3",
            "flac" => "FLAC 无损", "alac" => "ALAC 无损", "libopus" => "Opus", "libvorbis" => "Vorbis",
            "pcm_s16le" => "PCM 无损", "libvpx-vp9" => "VP9", "libsvtav1" => "AV1 (SVT)",
            "libaom-av1" => "AV1 (AOM)", _ => codec.ToUpperInvariant()
        };

        void RefreshVolume(int percent)
        {
            volume.Header = $"音量 · {percent}%";
            resetVolume.IsEnabled = percent != 100;
            volumeHint.Text = percent switch
            {
                0 => "静音，保留音轨。",
                > 100 => "放大音量可能导致削波失真，建议先试听。",
                _ => "100% 保持原音量，0% 静音。"
            };
        }
        resetVolume.Click += (_, _) => volume.Value = 100;
        volume.ValueChanged += (_, args) =>
        {
            if (current is null || current.Audio is "none" or "copy") return;
            var percent = (int)Math.Round(args.NewValue);
            if (percent == current.VolumePercent) return;
            current.VolumePercent = percent;
            RefreshVolume(percent);
            sliderCommand = current.Command;
            summary.Text = PresetCommand.Describe(sliderCommand);
            editor.Text = sliderCommand;
        };

        void Preview()
        {
            error.Text = summary.Text = "";
            try
            {
                var state = new PresetSelections(editor.Text);
                current = state;
                volumePanel.Visibility = state.Audio is "none" or "copy" ? Visibility.Collapsed : Visibility.Visible;
                volume.Value = state.VolumePercent;
                RefreshVolume(state.VolumePercent);
                groups.IsHitTestVisible = true;
                groups.Children.Clear();
                void Update()
                {
                    if (editor.Text == state.Command) Preview();
                    else editor.Text = state.Command;
                }
                Group("输出格式 *", format.Id, PresetCommand.Formats.Select(id => (id, id.ToUpperInvariant())).ToArray(),
                    id => { format = ConversionOptionCatalog.FindFormat(id); state.SelectFormat(format); Update(); });

                var videos = format.VideoEncoders.Where(v => v.StartsWith("lib", StringComparison.Ordinal))
                    .Select(v => (v, Label(v))).ToList();
                if (videos.Count > 0) videos.Add(("copy", "直接复制"));
                videos.Add(("none", "去除视频"));
                Group("视频 *", state.Video, videos.ToArray(), v => { state.SelectVideo(v); Update(); });

                var audios = format.AudioEncoders.Select(a => (a, Label(a))).ToList();
                audios.Add(("copy", "直接复制"));
                if (state.Video != "none") audios.Add(("none", "去除音轨"));
                Group("音频 *", state.Audio, audios.ToArray(), a => { state.SelectAudio(a); Update(); });

                void Options(string title, string key, (string, string)[] items, bool enabled = true) =>
                    Group(title, state.Value(key), items, value => { state.Set(key, value); Update(); }, enabled);
                if (state.Video != "none")
                    Options(state.Video == "copy" ? "分辨率 · 直接复制时保留原尺寸" : "分辨率 *", "-vf",
                        [("", "保留原尺寸"), ("scale=1920:1080", "1920 × 1080"), ("scale=1280:720", "1280 × 720")], state.Video != "copy");
                if (state.Video is not ("none" or "copy"))
                {
                    Options("画质 · 可选", "-crf", [("", state.Value("-b:v") == "" ? "默认" : "指定码率"), ("18", "高质量 18"), ("23", "均衡 23"), ("26", "小体积 26")]);
                    if (state.Video is "libx264" or "libx265")
                        Options("编码速度 · 可选", "-preset", [("", "默认"), ("fast", "快速"), ("medium", "中等"), ("slow", "慢速")]);
                }
                if (state.Audio is "aac" or "libmp3lame" or "libopus" or "libvorbis")
                    Options("音频码率 · 可选", "-b:a", [("", "默认"), ("128k", "128 kbps"), ("192k", "192 kbps"), ("256k", "256 kbps")]);
                summary.Text = PresetCommand.Describe(editor.Text);
            }
            catch (FormatException ex)
            {
                current = null;
                volumePanel.Visibility = Visibility.Collapsed;
                groups.IsHitTestVisible = false;
                error.Text = ex.Message;
            }
        }
        editor.TextChanged += (_, _) =>
        {
            // Keep the slider and its current drag intact when it updates the command.
            var fromSlider = editor.Text == sliderCommand;
            sliderCommand = null;
            if (!fromSlider) Preview();
        };
        Preview();
        var dialog = new ContentDialog
        {
            Title = App.Services.Localization.GetString("Presets.EditTitle"),
            Content = content,
            PrimaryButtonText = App.Services.Localization.GetString("Presets.Save"),
            CloseButtonText = App.Services.Localization.GetString("FolderImport.Cancel"), XamlRoot = XamlRoot
        };
        PresetDocument? result = null;
        dialog.PrimaryButtonClick += (_, e) =>
        {
            try
            {
                if (string.IsNullOrWhiteSpace(name.Text))
                    throw new FormatException("请填写名称并选择输出格式");
                var parameters = PresetCommand.Create(format.Id, editor.Text);
                result = preset with { Name = name.Text.Trim(), Parameters = parameters };
            }
            catch (FormatException ex) { e.Cancel = true; error.Text = ex.Message; }
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? result : null;
    }

    private static string Describe(ConversionParameterSnapshot p)
    {
        try { return p.OutputContainer.ToUpperInvariant() + " · " + PresetCommand.Describe(PresetCommand.Format(p)); }
        catch (FormatException ex) { return ex.Message; }
    }
}

public sealed record PresetItem(Guid Id, string Name, string Description, PresetDocument Preset, bool IsSelected)
{
    public string SelectedText => App.Services.Localization.GetString("Presets.CurrentSelection");
    public string UseButtonText => App.Services.Localization.GetString("Presets.UseButton");
    public string EditButtonText => App.Services.Localization.GetString("Presets.Edit");
    public string DeleteButtonText => App.Services.Localization.GetString("Presets.Delete");
    public Visibility SelectedVisibility => IsSelected ? Visibility.Visible : Visibility.Collapsed;
}
