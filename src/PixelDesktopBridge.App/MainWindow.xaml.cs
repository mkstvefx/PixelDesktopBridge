using System.Diagnostics.CodeAnalysis;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PixelDesktopBridge.App.Pages;
using PixelDesktopBridge.App.Platform;
using PixelDesktopBridge.Core.Hosting;
using PixelDesktopBridge.Presentation;

namespace PixelDesktopBridge.App;

/// <summary>The application's own window. Android's desktop has a window of its own.</summary>
[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "Disposed before the window closes.")]
public sealed partial class MainWindow : Window
{
    private const int DefaultWidth = 1000;
    private const int DefaultHeight = 760;
    private const int SmallestWidth = 720;
    private const int SmallestHeight = 480;

    private readonly WindowsPlatform _platform;
    private readonly Dictionary<object, Lazy<UIElement>> _pages;
    private bool _isClosing;
    private bool _mayClose;

    public MainWindow(Engine engine, string version)
    {
        _platform = new WindowsPlatform(this);
        App = new AppViewModel(engine, _platform, version);
        InitializeComponent();
        _pages = new()
        {
            [DashboardItem] = new(() => new DashboardPage(App)),
            [DesktopItem] = new(() => new DesktopPage(App)),
            [WallpaperItem] = new(() => new WallpaperPage(App)),
            [SettingsItem] = new(() => new SettingsPage(App)),
            [DiagnosticsItem] = new(() => new DiagnosticsPage(App)),
        };

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(WindowTitleBar);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "PixelDesktopBridge.ico"));
        SetSize();
        AppWindow.Closing += OnClosing;
        _platform.UpdateReady += OnUpdateReady;
        Activated += OnActivated;
        Navigation.SelectedItem = DashboardItem;
        App.Start();
    }

    public AppViewModel App { get; }

    internal nint Handle => _platform.Handle;

    internal void ComeToFront() => _platform.ShowWindow();

    private void SetSize()
    {
        Core.Settings.Screen screen = Monitors.Read(Handle)[0];
        int Pixels(int units) => (int)(units * screen.Scale);
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = Pixels(SmallestWidth);
            presenter.PreferredMinimumHeight = Pixels(SmallestHeight);
        }

        Core.Settings.ScreenArea area = screen.WorkArea;
        int width = Math.Min(Pixels(DefaultWidth), area.Width);
        int height = Math.Min(Pixels(DefaultHeight), area.Height);
        AppWindow.MoveAndResize(new(area.X + ((area.Width - width) / 2), area.Y + ((area.Height - height) / 2), width, height));
    }

    private void OnPageSelected(NavigationView sender, NavigationViewSelectionChangedEventArgs args) =>
        PageHost.Content = _pages[args.SelectedItem].Value;

    private void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState != WindowActivationState.Deactivated)
        {
            // Whoever comes back may have changed something on the phone.
            App.Refresh();
        }
    }

    private void OnNoticeClosed(InfoBar sender, object args) => App.Notice = null;

    private async void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_mayClose)
        {
            return;
        }

        args.Cancel = true;
        if (_isClosing)
        {
            return;
        }

        _isClosing = true;
        if (App.CanStop && !await ConfirmClosingAsync())
        {
            _isClosing = false;
            return;
        }

        await RestoreAndCloseAsync();
    }

    private async void OnUpdateReady(string installer)
    {
        if (!_isClosing)
        {
            _isClosing = true;
            ClosingText.Text = "Starting the update";
            await RestoreAndCloseAsync(() => Task.Run(() => Program.StartInstaller(installer)));
        }
    }

    /// <param name="last">What remains to be done when the phone is restored.</param>
    private async Task RestoreAndCloseAsync(Func<Task>? last = null)
    {
        ClosingCover.Visibility = Visibility.Visible;
        await App.DisposeAsync();
        _platform.Dispose();
        if (last is not null)
        {
            await last();
        }

        _mayClose = true;
        Close();
    }

    private async Task<bool> ConfirmClosingAsync()
    {
        ContentDialogResult answer = await _platform.ShowAsync(new ContentDialog
        {
            Title = "The desktop is open",
            Content = "It is closed together with PixelDesktopBridge. The apps on the phone keep running.",
            PrimaryButtonText = "Close both",
            SecondaryButtonText = "Minimize instead",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
        });
        if (answer == ContentDialogResult.Secondary && AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.Minimize();
        }

        return answer == ContentDialogResult.Primary;
    }
}
