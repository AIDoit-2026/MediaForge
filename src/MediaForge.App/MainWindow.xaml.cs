using System.Runtime.InteropServices;
using MediaForge.App.Services;
using MediaForge.Core.Configuration;
using MediaForge.Core.Jobs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Graphics;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace MediaForge.App;

/// <summary>
/// The application window. This hosts a Frame that displays pages. Add your
/// UI and logic to MainPage.xaml / MainPage.xaml.cs instead of here so you
/// can use Page features such as navigation events and the Loaded lifecycle.
/// </summary>
public sealed partial class MainWindow : Window
{
    private const int GwlpWndProc = -4;
    private const uint WmClose = 0x0010;
    private const uint WmSize = 0x0005;
    private const int SizeMinimized = 1;
    private const int SwHide = 0;
    private const int SwShow = 5;
    private static readonly SizeInt32 MinimumWindowSize = new(800, 600);
    private static readonly SizeInt32 DefaultWindowSize = new(1680, 800);
    private readonly nint _windowHandle;
    private readonly WindowProc _windowProc;
    private bool _enforcingMinimumSize;
    private bool _exitRequested;
    private nint _previousWindowProc;
    private TrayIconService? _trayIcon;
    private readonly ConversionBatchProgress _batch = new();
    private readonly object _trayQueueGate = new();

    public MainWindow()
    {
        InitializeComponent();

        _windowHandle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        _windowProc = WindowProcedure;
        _previousWindowProc = SetWindowLongPtr(
            _windowHandle,
            GwlpWndProc,
            Marshal.GetFunctionPointerForDelegate(_windowProc));
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
        AppWindow.Resize(DefaultWindowSize);
        AppWindow.Changed += OnAppWindowChanged;
    }

    public void Initialize(IApplicationPaths applicationPaths)
    {
        ArgumentNullException.ThrowIfNull(applicationPaths);
        var mainPage = new MainPage();
        mainPage.Initialize(applicationPaths);
        RootFrame.Content = mainPage;
        _trayIcon ??= new TrayIconService(
            _windowHandle,
            Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"),
            ShowFromTray,
            App.ExitAsync);
        if (!_trayIcon.IsRegistered)
        {
            App.Services.Logger.Log(new MediaForge.Core.Diagnostics.ApplicationLogEntry(
                DateTimeOffset.UtcNow,
                MediaForge.Core.Diagnostics.ApplicationLogLevel.Warning,
                "TrayIconRegistrationFailed",
                _trayIcon.RegistrationError.ToString()));
        }
        UpdateTrayStrings();
        var runtime = App.Services.ConversionQueueRuntime;
        runtime.Queue.Changed += OnTrayQueueChanged;
        runtime.ProgressChanged += OnTrayProgressChanged;
    }

    public void ApplyWindowSettings(ApplicationSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        AppWindow.Resize(new SizeInt32(
            Math.Max(settings.WindowWidth, MinimumWindowSize.Width),
            Math.Max(settings.WindowHeight, MinimumWindowSize.Height)));
    }

    public async Task SaveWindowSettingsAsync()
    {
        var size = AppWindow.Size;
        var settings = (await App.Services.SettingsStore.LoadAsync()).Settings;
        await App.Services.SettingsStore.SaveAsync(settings with
        {
            WindowWidth = Math.Max(size.Width, MinimumWindowSize.Width),
            WindowHeight = Math.Max(size.Height, MinimumWindowSize.Height)
        });
    }

    public void RefreshShell()
    {
        var currentPage = (RootFrame.Content as MainPage)?.CurrentPageType;
        var mainPage = new MainPage(currentPage);
        mainPage.Initialize(App.Services.ApplicationPaths);
        RootFrame.Content = mainPage;
        App.Services.Theme.Apply(App.Services.Theme.Theme, Content as FrameworkElement);
        UpdateTrayStrings();
    }

    internal void PrepareForExit() => _exitRequested = true;

    internal void DisposeForExit()
    {
        var runtime = App.Services.ConversionQueueRuntime;
        runtime.Queue.Changed -= OnTrayQueueChanged;
        runtime.ProgressChanged -= OnTrayProgressChanged;
        _trayIcon?.Dispose();
        _trayIcon = null;
        if (_previousWindowProc != 0)
        {
            SetWindowLongPtr(_windowHandle, GwlpWndProc, _previousWindowProc);
            _previousWindowProc = 0;
        }
    }

    public void ShowStartupError(string message)
    {
        RootFrame.Content = new Microsoft.UI.Xaml.Controls.TextBlock
        {
            Margin = new Thickness(24),
            Text = $"MediaForge could not finish loading.\n\n{message}\n\nSee config\\logs\\application.ndjson for details.",
            TextWrapping = TextWrapping.Wrap
        };
    }

    public void ShowError(string title, string description)
    {
        ErrorNotificationTitle.Text = title;
        ErrorNotificationDescription.Text = description;
        ErrorNotification.Visibility = Visibility.Visible;
        AnimateErrorNotification(400, 0);
    }

    private void OnCloseErrorNotificationClick(object sender, RoutedEventArgs args)
    {
        var animation = AnimateErrorNotification(0, 400);
        animation.Completed += (_, _) => ErrorNotification.Visibility = Visibility.Collapsed;
    }

    private Storyboard AnimateErrorNotification(double from, double to)
    {
        var storyboard = new Storyboard();
        var animation = new DoubleAnimation
        {
            From = from,
            To = to,
            Duration = new Duration(TimeSpan.FromMilliseconds(220)),
            EnableDependentAnimation = true
        };
        Storyboard.SetTarget(animation, ErrorNotificationTransform);
        Storyboard.SetTargetProperty(animation, "TranslateX");
        storyboard.Children.Add(animation);
        storyboard.Begin();
        return storyboard;
    }

    private void OnAppWindowChanged(
        Microsoft.UI.Windowing.AppWindow sender,
        Microsoft.UI.Windowing.AppWindowChangedEventArgs args)
    {
        if (!args.DidSizeChange || _enforcingMinimumSize)
        {
            return;
        }

        var size = sender.Size;
        if (size.Width >= MinimumWindowSize.Width && size.Height >= MinimumWindowSize.Height)
        {
            return;
        }

        _enforcingMinimumSize = true;
        try
        {
            sender.Resize(new SizeInt32(
                Math.Max(size.Width, MinimumWindowSize.Width),
                Math.Max(size.Height, MinimumWindowSize.Height)));
        }
        finally
        {
            _enforcingMinimumSize = false;
        }
    }

    private void UpdateTrayStrings()
    {
        _trayIcon?.UpdateStrings(
            App.Services.Localization.GetString("Application.Tray.Open"),
            App.Services.Localization.GetString("Application.Tray.Exit"),
            App.Services.Localization.GetString("AppTitle"));
        RefreshTrayProgress();
    }

    private void OnTrayQueueChanged(object? sender, ConversionQueueChangedEventArgs args)
    {
        // Worker threads can publish snapshots out of order. Serialize fresh reads and dispatches.
        lock (_trayQueueGate)
        {
            var snapshot = App.Services.ConversionQueueRuntime.Snapshot;
            App.DispatcherQueue.TryEnqueue(() =>
            {
                if (_exitRequested || _trayIcon is null) return;
                var result = _batch.Update(snapshot);
                RefreshTrayProgress();
                if (result is null) return;
                var strings = App.Services.Localization;
                var warning = result.Failed > 0 || result.Interrupted > 0;
                var message = !warning && result.Skipped == 0
                    ? string.Format(strings.GetString("Application.Tray.Success"), result.Succeeded)
                    : string.Format(strings.GetString("Application.Tray.Results"),
                        result.Succeeded, result.Failed, result.Skipped, result.Interrupted);
                _trayIcon.ShowNotice(message, warning);
            });
        }
    }

    private void OnTrayProgressChanged(object? sender, ConversionProgressChangedEventArgs args)
    {
        App.DispatcherQueue.TryEnqueue(() =>
        {
            if (!_exitRequested && _batch.Report(args.Progress.JobId, args.Progress.Percentage,
                args.Progress.Speed, args.Progress.EstimatedRemaining))
                RefreshTrayProgress();
        });
    }

    private void RefreshTrayProgress()
    {
        if (_trayIcon is null) return;
        var strings = App.Services.Localization;
        var title = strings.GetString("AppTitle");
        if (_batch.Total == 0)
        {
            _trayIcon.UpdateTooltip(title);
            return;
        }

        var heading = title + " · " + string.Format(strings.GetString("Application.Tray.Progress"),
            Math.Floor(_batch.Overall), _batch.Finished, _batch.Total);
        _trayIcon.UpdateTooltip(_batch.FormatTooltip(heading, strings.GetString("Application.Tray.Remaining"),
            strings.GetString("Application.Tray.QueueRemaining"), App.Services.ConversionQueueRuntime.MaximumConcurrency));
    }

    internal void ShowFromTray()
    {
        if (_exitRequested) return;
        ShowWindow(_windowHandle, IsIconic(_windowHandle) ? 9 : SwShow);
        SetForegroundWindow(_windowHandle);
    }

    private nint WindowProcedure(nint hWnd, uint message, nint wParam, nint lParam)
    {
        if (_trayIcon?.TryHandleMessage(message, lParam) == true)
        {
            return 0;
        }

        if (message == WmClose && !_exitRequested)
        {
            if (_trayIcon?.IsRegistered != true)
            {
                _ = DispatcherQueue.TryEnqueue(async () => await App.ExitAsync());
                return 0;
            }
            ShowWindow(hWnd, SwHide);
            if (!_trayIcon.ShowNotice(App.Services.Localization.GetString("Application.Tray.Background")))
                ShowFromTray();
            return 0;
        }

        if (message == WmSize && wParam.ToInt64() == SizeMinimized && !_exitRequested && _trayIcon?.IsRegistered == true)
        {
            ShowWindow(hWnd, SwHide);
            return 0;
        }

        return CallWindowProc(_previousWindowProc, hWnd, message, wParam, lParam);
    }

    private delegate nint WindowProc(nint hWnd, uint message, nint wParam, nint lParam);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern nint SetWindowLongPtr(nint hWnd, int index, nint newLong);

    [DllImport("user32.dll", EntryPoint = "CallWindowProcW")]
    private static extern nint CallWindowProc(nint previousWindowProc, nint hWnd, uint message, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(nint hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(nint hWnd, int command);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint hWnd);
}
