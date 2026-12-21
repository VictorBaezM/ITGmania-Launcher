using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using ITGmaniaLauncher.Services;

namespace ITGmaniaLauncher;

public partial class MainWindow : Window
{
    private readonly VersionService _versionService = new();
    private readonly UpdateService _updateService = new();
    private readonly LaunchService _launchService = new();

    private string _itgRoot;
    private VersionStatus _currentStatus = new();
    private bool _isBusy;

    private static readonly SolidColorBrush BadgeUpToDateBg = new(Color.FromRgb(0x10, 0x2B, 0x22));
    private static readonly SolidColorBrush BadgeUpToDateFg = new(Color.FromRgb(0x34, 0xD3, 0x99));
    private static readonly SolidColorBrush BadgeUpdateBg = new(Color.FromRgb(0x33, 0x24, 0x0C));
    private static readonly SolidColorBrush BadgeUpdateFg = new(Color.FromRgb(0xFB, 0xBF, 0x24));
    private static readonly SolidColorBrush BadgeNeutralBg = new(Color.FromRgb(0x1E, 0x29, 0x3B));
    private static readonly SolidColorBrush BadgeNeutralFg = new(Color.FromRgb(0x94, 0xA3, 0xB8));

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public MainWindow()
    {
        InitializeComponent();
        _itgRoot = PathsConfig.ResolveItgRoot();
        UpdateSubtitle();
        SourceInitialized += (_, _) => EnableDarkTitleBar();
        Loaded += async (_, _) => await RefreshVersionsAsync();
    }

    private void UpdateSubtitle()
    {
        SubtitleText.Text = PathsConfig.HasItgmaniaExe(_itgRoot)
            ? $"Simply Love Extension Launcher  ·  {_itgRoot}"
            : "Simply Love Extension Launcher  ·  Ready for initial setup";
    }

    private void EnableDarkTitleBar()
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            int enabled = 1;
            if (DwmSetWindowAttribute(hwnd, 20, ref enabled, sizeof(int)) != 0)
            {
                DwmSetWindowAttribute(hwnd, 19, ref enabled, sizeof(int));
            }
        }
        catch { }
    }

    private void SetBusy(bool busy, bool showProgress = false)
    {
        _isBusy = busy;
        CheckButton.IsEnabled = !busy;
        PlayButton.IsEnabled = !busy && _currentStatus.IsEngineInstalled;
        UpdateButton.IsEnabled = !busy;
        UpdateProgressBar.Visibility = showProgress ? Visibility.Visible : Visibility.Collapsed;
        if (!showProgress)
        {
            UpdateProgressBar.IsIndeterminate = false;
            UpdateProgressBar.Value = 0;
        }
    }

    private void ApplyLocalVersionsToUi(VersionStatus st)
    {
        UpdateSubtitle();
        EngineInstalledText.Text = st.IsEngineInstalled
            ? $"Installed: {st.InstalledEngineVersion}"
            : "Installed: Not installed";

        if (st.IsExtensionsInstalled)
        {
            ForkInstalledText.Text = $"Installed: Simply Love v{st.InstalledThemeVersion}  ·  Ext {st.ShortInstalledExtSha}";
        }
        else if (st.InstalledThemeVersion != "Not installed")
        {
            ForkInstalledText.Text = $"Installed: Stock Simply Love (v{st.InstalledThemeVersion})";
        }
        else
        {
            ForkInstalledText.Text = "Installed: Not installed";
        }

        PlayButton.IsEnabled = !_isBusy && st.IsEngineInstalled;
    }

    private void ApplyRemoteVersionsToUi(VersionStatus st)
    {
        ApplyLocalVersionsToUi(st);

        if (st.IsOffline)
        {
            SetBadge(EngineBadge, EngineBadgeText, st.IsEngineInstalled ? "Offline" : "Not installed", BadgeNeutralBg, BadgeNeutralFg);
            SetBadge(ForkBadge, ForkBadgeText, st.IsExtensionsInstalled ? "Offline" : "Not installed", BadgeNeutralBg, BadgeNeutralFg);
            UpdateButton.Visibility = Visibility.Collapsed;
            StatusText.Text = st.IsEngineInstalled
                ? "Offline — ready to launch local installation."
                : "Offline — connect to the internet to download ITGmania and Simply Love.";
            return;
        }

        if (!string.IsNullOrEmpty(st.ErrorMessage))
        {
            SetBadge(EngineBadge, EngineBadgeText, "Check failed", BadgeNeutralBg, BadgeNeutralFg);
            SetBadge(ForkBadge, ForkBadgeText, "Check failed", BadgeNeutralBg, BadgeNeutralFg);
            UpdateButton.Visibility = Visibility.Collapsed;
            StatusText.Text = st.ErrorMessage;
            return;
        }

        // Engine badge
        if (!st.IsEngineInstalled)
        {
            var verLabel = string.IsNullOrEmpty(st.LatestEngineVersion) ? "Install needed" : $"{st.LatestEngineVersion} required";
            SetBadge(EngineBadge, EngineBadgeText, verLabel, BadgeUpdateBg, BadgeUpdateFg);
        }
        else if (st.EngineUpdateAvailable)
        {
            SetBadge(EngineBadge, EngineBadgeText, $"{st.LatestEngineVersion} available", BadgeUpdateBg, BadgeUpdateFg);
        }
        else if (!string.IsNullOrEmpty(st.LatestEngineVersion))
        {
            SetBadge(EngineBadge, EngineBadgeText, "Up to date", BadgeUpToDateBg, BadgeUpToDateFg);
        }
        else
        {
            SetBadge(EngineBadge, EngineBadgeText, "Unknown", BadgeNeutralBg, BadgeNeutralFg);
        }

        // Simply Love + Extensions badge
        if (!st.IsExtensionsInstalled)
        {
            SetBadge(ForkBadge, ForkBadgeText, "Ready to install", BadgeUpdateBg, BadgeUpdateFg);
        }
        else if (st.ThemeOrExtensionsUpdateAvailable)
        {
            SetBadge(ForkBadge, ForkBadgeText, "Update available", BadgeUpdateBg, BadgeUpdateFg);
        }
        else if (!string.IsNullOrEmpty(st.LatestExtensionsSha))
        {
            SetBadge(ForkBadge, ForkBadgeText, "Up to date", BadgeUpToDateBg, BadgeUpToDateFg);
        }
        else
        {
            SetBadge(ForkBadge, ForkBadgeText, "Unknown", BadgeNeutralBg, BadgeNeutralFg);
        }

        // Conditional Install / Update button: ONLY visible when installation or update is needed
        if (st.AnyUpdateAvailable)
        {
            UpdateButton.Visibility = Visibility.Visible;
            if (!st.IsEngineInstalled && !st.IsExtensionsInstalled)
            {
                UpdateButton.Content = "Install ITGmania & Theme";
                StatusText.Text = $"Ready to install ITGmania {st.LatestEngineVersion} and patched Simply Love.";
            }
            else if (!st.IsEngineInstalled)
            {
                UpdateButton.Content = $"Install ITGmania ({st.LatestEngineVersion})";
                StatusText.Text = $"ITGmania {st.LatestEngineVersion} needs to be installed first.";
            }
            else if (!st.IsExtensionsInstalled && !st.EngineUpdateAvailable)
            {
                UpdateButton.Content = "Install Extensions";
                StatusText.Text = "Ready to install latest Simply Love with custom overlays & companion.";
            }
            else if (st.EngineUpdateAvailable && st.ThemeOrExtensionsUpdateAvailable)
            {
                UpdateButton.Content = "Install Updates";
                StatusText.Text = $"Updates available for ITGmania ({st.LatestEngineVersion}) and Simply Love extensions.";
            }
            else if (st.EngineUpdateAvailable)
            {
                UpdateButton.Content = $"Update ITGmania ({st.LatestEngineVersion})";
                StatusText.Text = $"ITGmania {st.LatestEngineVersion} is available from GitHub Releases.";
            }
            else
            {
                UpdateButton.Content = "Install Update";
                StatusText.Text = "New Simply Love or extension update available.";
            }
        }
        else
        {
            UpdateButton.Visibility = Visibility.Collapsed;
            StatusText.Text = "Everything is up to date. Ready to play.";
        }
    }

    private static void SetBadge(System.Windows.Controls.Border border, System.Windows.Controls.TextBlock text, string label, Brush bg, Brush fg)
    {
        border.Background = bg;
        text.Foreground = fg;
        text.Text = label;
    }

    private async Task RefreshVersionsAsync()
    {
        if (_isBusy) return;

        _itgRoot = PathsConfig.ResolveItgRoot();
        _currentStatus = _versionService.ReadLocalVersions(_itgRoot);
        ApplyLocalVersionsToUi(_currentStatus);
        SetBadge(EngineBadge, EngineBadgeText, "Checking...", BadgeNeutralBg, BadgeNeutralFg);
        SetBadge(ForkBadge, ForkBadgeText, "Checking...", BadgeNeutralBg, BadgeNeutralFg);
        UpdateButton.Visibility = Visibility.Collapsed;
        StatusText.Text = "Checking GitHub for updates...";
        CheckButton.IsEnabled = false;

        try
        {
            _currentStatus = await _versionService.CheckForUpdatesAsync(_itgRoot);
            ApplyRemoteVersionsToUi(_currentStatus);
        }
        finally
        {
            if (!_isBusy)
            {
                CheckButton.IsEnabled = true;
            }
        }
    }

    private async void CheckButton_Click(object sender, RoutedEventArgs e)
    {
        await RefreshVersionsAsync();
    }

    private async void UpdateButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || !_currentStatus.AnyUpdateAvailable) return;

        SetBusy(true, showProgress: true);
        var progress = new Progress<UpdateProgress>(p =>
        {
            StatusText.Text = p.Message;
            UpdateProgressBar.IsIndeterminate = p.IsIndeterminate;
            if (!p.IsIndeterminate)
            {
                UpdateProgressBar.Value = p.Percent;
            }
        });

        try
        {
            _itgRoot = await _updateService.InstallUpdatesAsync(_currentStatus, progress);
            SetBusy(false, showProgress: false);
            await RefreshVersionsAsync();
        }
        catch (Exception ex)
        {
            SetBusy(false, showProgress: false);
            StatusText.Text = $"Install failed: {ex.Message}";
            MessageBox.Show(this, ex.Message, "Installation Failed", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void PlayButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || !_currentStatus.IsEngineInstalled) return;

        try
        {
            _launchService.StartDetachedSession(_itgRoot);
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Launch Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
