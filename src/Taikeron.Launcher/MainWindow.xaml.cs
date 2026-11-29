using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using System.Windows.Threading;
using Taikeron.Launcher.Models;
using Taikeron.Launcher.Services;

namespace Taikeron.Launcher;

public partial class MainWindow : Window
{
    private readonly LauncherSettingsService _settingsService = new();
    private readonly VaultBackupService _backupService = new();
    private readonly TlIntegrityService _integrityService = new();
    private readonly LauncherSelfUpdateService _launcherSelfUpdateService = new();
    private readonly TaikeronLabService _labService;
    private readonly TaikeronMapBuilderService _tmbService;
    private readonly TaikeronMapChooserService _tmcService;
    private readonly TlUpdateWorkerService _updateWorkerService;
    private readonly DispatcherTimer _backupTimer;

    private TlReleaseManifest? _tlRelease;
    private TmbReleaseManifest? _tmbRelease;
    private TmcReleaseManifest? _tmcRelease;
    private LauncherReleaseInfo? _launcherRelease;
    private TlIntegrityCheckResult? _integrityResult;
    private TmbIntegrityCheckResult? _tmbIntegrityResult;
    private TmcIntegrityCheckResult? _tmcIntegrityResult;
    private string? _installedExecutable;
    private string? _installedVersion;
    private string? _tmbInstalledExecutable;
    private string? _tmbInstalledVersion;
    private string? _tmcInstalledExecutable;
    private string? _tmcInstalledVersion;
    private bool _backupInProgress;
    private bool _globalTransferActive;
    private bool _uiBusy;
    private bool _channelReady;
    private CancellationTokenSource? _launcherUpdateCancellation;
    private string _selectedProduct = "TL";

    public MainWindow()
    {
        _labService = new TaikeronLabService(_settingsService);
        _tmbService = new TaikeronMapBuilderService(_settingsService);
        _tmcService = new TaikeronMapChooserService(_settingsService);
        _updateWorkerService = new TlUpdateWorkerService(_settingsService);
        _backupTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(10) };
        _backupTimer.Tick += async (_, _) => await CheckAutomaticBackupAsync();

        InitializeComponent();
        TlChannelSelector.SelectedIndex = _settingsService.Current.TlReleaseChannel == "beta" ? 1 : 0;
        _channelReady = true;
        Loaded += async (_, _) =>
        {
            LauncherVersionText.Text = $"v{_launcherSelfUpdateService.CurrentVersion}";
            if (await CheckLauncherSelfUpdateAsync())
                return;

            _settingsService.EnsureConfiguredDirectories();
            await RefreshAsync();
            await CheckAutomaticBackupAsync();
            _backupTimer.Start();
        };
        Closed += (_, _) => _backupTimer.Stop();
    }


    private async void ProductCard_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement element || element.Tag is not string product)
            return;

        if (_launcherUpdateCancellation is not null || (_uiBusy && !_globalTransferActive))
            return;
        await SelectProductAsync(product);
    }

    private async Task SelectProductAsync(string product)
    {
        _selectedProduct = product;
        _channelReady = false;
        TlChannelSelector.SelectedIndex = _settingsService.Current.GetReleaseChannel(product) == "beta" ? 1 : 0;
        _channelReady = true;
        ApplySidebarSelection();

        if (string.Equals(product, "TMC", StringComparison.OrdinalIgnoreCase))
        {
            ApplyTmcIdentity();
            await RefreshTmcAsync();
            return;
        }

        if (string.Equals(product, "TMB", StringComparison.OrdinalIgnoreCase))
        {
            ApplyTmbIdentity();
            await RefreshTmbAsync();
            return;
        }

        ApplyTlIdentity();
        await RefreshAsync();
    }

    private void ApplySidebarSelection()
    {
        var gold = (Brush)FindResource("Gold");
        var inactiveBorder = new SolidColorBrush(Color.FromRgb(0x25, 0x3B, 0x49));
        var activeBackground = new SolidColorBrush(Color.FromRgb(0x16, 0x27, 0x1E));
        var inactiveBackground = new SolidColorBrush(Color.FromRgb(0x09, 0x19, 0x23));

        var tlSelected = string.Equals(_selectedProduct, "TL", StringComparison.OrdinalIgnoreCase);
        TlProductCard.BorderBrush = tlSelected ? gold : inactiveBorder;
        TlProductCard.Background = tlSelected ? activeBackground : inactiveBackground;
        var tmbSelected = string.Equals(_selectedProduct, "TMB", StringComparison.OrdinalIgnoreCase);
        var tmcSelected = string.Equals(_selectedProduct, "TMC", StringComparison.OrdinalIgnoreCase);
        TmbProductCard.BorderBrush = tmbSelected ? gold : inactiveBorder;
        TmbProductCard.Background = tmbSelected ? activeBackground : inactiveBackground;
        TmcProductCard.BorderBrush = tmcSelected ? gold : inactiveBorder;
        TmcProductCard.Background = tmcSelected ? activeBackground : inactiveBackground;
    }

    private void ApplyTlIdentity()
    {
        ProductHeroImage.Source = new BitmapImage(new Uri("pack://application:,,,/Assets/TaikeronLabMark.png", UriKind.Absolute));
        ProductHeroTitleText.Text = "Taikeron Lab (TL)";
        ProductHeroSubtitleText.Text = "Création, édition et analyse de parcours cyclistes.";
        ProductHeroDescriptionText.Text = "Le Launcher installe, vérifie, répare et met à jour TL.";
        ProductBullet1Text.Text = "• Distribution centralisée par le Launcher";
        ProductBullet2Text.Text = "• Vérification taille + SHA-256";
        ProductBullet3Text.Text = "• Remplacement intégral runtime + caches, Data/Vault/Maps protégés";
        RepairActionButton.IsEnabled = true;
        UninstallButton.IsEnabled = true;
        UninstallButton.Content = "✕  Désinstaller TL";
    }

    private void ApplyTmbIdentity()
    {
        ProductHeroImage.Source = new BitmapImage(new Uri("pack://application:,,,/Assets/TaikeronMapBuilderMark.png", UriKind.Absolute));
        ProductHeroTitleText.Text = "Taikeron Map Builder (TMB)";
        ProductHeroSubtitleText.Text = "Création et préparation de cartes Taikeron.";
        ProductHeroDescriptionText.Text = "Le Launcher installe, vérifie, répare et met à jour TMB.";
        ProductBullet1Text.Text = "• Runtime Portable officiel géré dans Apps/MapBuilder";
        ProductBullet2Text.Text = "• Vérification taille + SHA-256 du binaire public";
        ProductBullet3Text.Text = "• Workspace et cartes restent séparés du code";
        UninstallButton.Content = "✕  Désinstaller TMB";
    }

    private void ApplyTmcIdentity()
    {
        ProductHeroImage.Source = new BitmapImage(new Uri("pack://application:,,,/Assets/TaikeronMapChooserMark.png", UriKind.Absolute));
        ProductHeroTitleText.Text = "Taikeron Map Chooser (TMC)";
        ProductHeroSubtitleText.Text = "Sélection des cellules TGG et téléchargement de TaikerMap.";
        ProductHeroDescriptionText.Text = "Le Launcher installe, vérifie, répare et met à jour TMC.";
        ProductBullet1Text.Text = "• Runtime Portable officiel géré dans Apps/MapChooser";
        ProductBullet2Text.Text = "• Vérification taille + SHA-256 du binaire public";
        ProductBullet3Text.Text = "• Bibliothèque Maps partagée, indépendante de TMC";
        UninstallButton.Content = "✕  Désinstaller TMC";
    }

    private bool _launcherCheckActive;

    private async Task<bool> CheckLauncherSelfUpdateAsync(bool interactive = false)
    {
        if (_launcherCheckActive || _uiBusy || _globalTransferActive)
            return false;

        _launcherCheckActive = true;
        LauncherSelfUpdateButton.IsEnabled = false;
        LauncherSelfUpdateButton.Content = "↻  Vérification…";
        try
        {
            using var checkTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            _launcherRelease = await _launcherSelfUpdateService.GetLatestReleaseAsync(checkTimeout.Token);
            if (_launcherRelease is null)
                throw new InvalidOperationException("Aucune référence officielle exploitable pour le Launcher.");

            if (!_launcherSelfUpdateService.IsUpdateAvailable(_launcherRelease))
            {
                LauncherSelfUpdateButton.Content = "↻  MàJ Launcher";
                if (interactive)
                    MessageBox.Show($"Launcher {_launcherSelfUpdateService.CurrentVersion} est à jour.",
                        "Mise à jour du Launcher", MessageBoxButton.OK, MessageBoxImage.Information);
                return false;
            }

            var release = _launcherRelease;
            LauncherSelfUpdateButton.Content = $"↑  Launcher {release.Version}";
            if (_uiBusy || _globalTransferActive)
                return false;

            if (interactive && MessageBox.Show(
                $"Launcher {_launcherSelfUpdateService.CurrentVersion} → {release.Version}\\n\\n" +
                $"Téléchargement : {FormatBytes(release.Package.Bytes)}. Installer maintenant ?",
                "Mise à jour du Launcher", MessageBoxButton.YesNo, MessageBoxImage.Question,
                MessageBoxResult.Yes) != MessageBoxResult.Yes)
                return false;

            try
            {
                await RunLauncherUpdateAsync(release);
                ActivityText.Text = $"Launcher {release.Version} vérifié. Redémarrage automatique…";
                Application.Current.Shutdown();
                return true;
            }
            catch (Exception ex)
            {
                ActivityText.Text = ex is OperationCanceledException
                    ? "Mise à jour Launcher annulée. Réessai possible."
                    : $"Échec de mise à jour du Launcher : {ex.Message}";
                if (interactive && ex is not OperationCanceledException)
                    MessageBox.Show(ex.Message, "Échec de mise à jour du Launcher",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }
        catch (Exception ex)
        {
            _launcherRelease = null;
            LauncherSelfUpdateButton.Content = "↻  MàJ Launcher";
            var message = ex is OperationCanceledException
                ? "Le serveur de mise à jour ne répond pas dans le délai imparti. Réessaie."
                : ex.Message;
            if (interactive)
                MessageBox.Show(message, "Vérification du Launcher impossible",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        finally
        {
            _launcherCheckActive = false;
            LauncherSelfUpdateButton.IsEnabled = !_uiBusy && !_globalTransferActive;
        }
    }

    private async void LauncherSelfUpdateButton_Click(object sender, RoutedEventArgs e)
    {
        await CheckLauncherSelfUpdateAsync(interactive: true);
    }

    private async Task RunLauncherUpdateAsync(LauncherReleaseInfo release)
    {
        using var cancellation = new CancellationTokenSource();
        _launcherUpdateCancellation = cancellation;
        BeginGlobalTransfer("Launcher", release.Version, "Connexion à GitHub…");
        SetBusy(true);
        CancelLauncherUpdateButton.Visibility = Visibility.Visible;
        CancelLauncherUpdateButton.IsEnabled = true;

        // Both progress streams use the same dispatcher, and stale messages
        // from a finished attempt must not overwrite a different transfer.
        var phases = new Progress<string>(message =>
        {
            if (_launcherUpdateCancellation != cancellation) return;
            ActivityText.Text = message;
            SetGlobalTransferStage(message, indeterminate: true);
        });
        var downloads = new Progress<LauncherDownloadProgress>(item =>
        {
            if (_launcherUpdateCancellation != cancellation) return;
            var isPackage = item.Label == "Paquet Launcher";
            var ratio = (double)item.Received / item.Total;
            var stage = $"{item.Label} · {FormatBytes(item.Received)} / {FormatBytes(item.Total)} · " +
                        $"{FormatBytes((long)item.BytesPerSecond)}/s · tentative {item.Attempt}/{item.MaxAttempts}";
            if (item.Notice is not null) stage += $" · {item.Notice}";
            ActivityText.Text = stage;
            ReportGlobalTransfer(isPackage ? ratio : 1, stage);
        });

        try
        {
            await _launcherSelfUpdateService.PrepareAndLaunchUpdateAsync(
                release, phases, cancellation.Token, downloads);
            CompleteGlobalTransfer(true, "Launcher vérifié · redémarrage automatique.");
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            CompleteGlobalTransfer(false, "Mise à jour annulée. Le Launcher actuel reste utilisable.");
            TransferPercentText.Text = "Annulé";
            throw;
        }
        catch (Exception ex)
        {
            CompleteGlobalTransfer(false, $"Échec Launcher : {ex.Message}");
            throw;
        }
        finally
        {
            _launcherUpdateCancellation = null;
            CancelLauncherUpdateButton.Visibility = Visibility.Collapsed;
            SetBusy(false);
        }
    }

    private void CancelLauncherUpdateButton_Click(object sender, RoutedEventArgs e)
    {
        CancelLauncherUpdateButton.IsEnabled = false;
        _launcherUpdateCancellation?.Cancel();
    }

    private async void TlChannelSelector_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (!_channelReady || _uiBusy || _globalTransferActive)
            return;

        var settings = _settingsService.Current;
        var product = _selectedProduct;
        var previous = settings.GetReleaseChannel(product);
        var selected = TlChannelSelector.SelectedIndex == 1 ? "beta" : "stable";
        if (previous == selected)
            return;

        try
        {
            settings.SetReleaseChannel(product, selected);
            _settingsService.Save(settings);
        }
        catch (Exception ex)
        {
            settings.SetReleaseChannel(product, previous);
            _channelReady = false;
            TlChannelSelector.SelectedIndex = previous == "beta" ? 1 : 0;
            _channelReady = true;
            MessageBox.Show(ex.Message, "Impossible de mémoriser le canal", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (product == "TMB") _tmbRelease = null;
        else if (product == "TMC") _tmcRelease = null;
        else _tlRelease = null;
        await RefreshAsync(forceRemoteRefresh: true);
    }

    // A return to an older channel requires explicit confirmation.
    private bool TlDowngradeAvailable =>
        _tlRelease is not null && !string.IsNullOrWhiteSpace(_installedVersion) &&
        _labService.IsUpdateAvailable(_tlRelease.Version, _installedVersion);

    private async Task RefreshAsync(bool forceRemoteRefresh = false)
    {
        if (string.Equals(_selectedProduct, "TMC", StringComparison.OrdinalIgnoreCase))
        {
            await RefreshTmcAsync(forceRemoteRefresh);
            return;
        }
        if (!string.Equals(_selectedProduct, "TL", StringComparison.OrdinalIgnoreCase))
        {
            await RefreshTmbAsync(forceRemoteRefresh);
            return;
        }

        SetBusy(true, "Vérification de Taikeron Lab…");
        _tlRelease = null;

        try
        {
            _installedExecutable = _labService.FindInstalledExecutable();
            _installedVersion = _labService.GetInstalledVersion(_installedExecutable);

            InstallPathText.Text = _installedExecutable is null
                ? $"TL non détecté. Emplacement canonique prévu : {_labService.CanonicalInstallDirectory}"
                : _installedExecutable;

            InstalledVersionText.Text = _installedVersion ?? "Non installé";

            _tlRelease = await _labService.GetReleaseAsync(_settingsService.Current.TlReleaseChannel, forceRemoteRefresh);
            LatestVersionText.Text = string.IsNullOrWhiteSpace(_tlRelease?.Version) ? "—" : _tlRelease.Version;
            VersionCardValue.Text = LatestVersionText.Text;
            DownloadSizeText.Text = _tlRelease is null ? "Taille : —" : $"Taille : {FormatBytes(_tlRelease.Bytes)}";
            VersionDateText.Text = _tlRelease?.PublishedAt is null
                ? "Publication : —"
                : $"Publication : {_tlRelease.PublishedAt.Value.LocalDateTime:dd/MM/yyyy HH:mm}";

            _integrityResult = await CheckIntegrityAsync();
            ApplyTruthStatus();
        }
        catch (Exception ex)
        {
            StatusDot.Fill = Brushes.OrangeRed;
            StatusText.Foreground = Brushes.OrangeRed;
            StatusText.Text = "Vérification incomplète";
            LatestVersionText.Text = "Indisponible";
            UpdateBadge.Visibility = Visibility.Collapsed;
            UpdateButton.IsEnabled = false;
            ShaStatusText.Text = "Référence officielle indisponible";
            FooterInstallStateText.Text = "⚠  État TL non vérifié";
            ActivityText.Text = $"Impossible d’établir l’état officiel de TL : {ex.Message}";
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task RefreshTmbAsync(bool forceRemoteRefresh = false)
    {
        SetBusy(true, "Vérification de Taikeron Map Builder…");
        _tmbRelease = null;

        try
        {
            _tmbInstalledExecutable = _tmbService.FindInstalledExecutable();
            _tmbInstalledVersion = _tmbService.GetInstalledVersion(_tmbInstalledExecutable);

            InstallPathText.Text = _tmbInstalledExecutable is null
                ? $"TMB non détecté. Emplacement canonique prévu : {_tmbService.CanonicalInstallDirectory}"
                : _tmbInstalledExecutable;
            InstalledVersionText.Text = _tmbInstalledVersion ?? "Non installé";

            _tmbRelease = await _tmbService.GetReleaseAsync(_settingsService.Current.TmbReleaseChannel, forceRemoteRefresh);
            LatestVersionText.Text = _tmbRelease is null
                ? "Indisponible"
                : _tmbRelease.Version;
            VersionCardValue.Text = LatestVersionText.Text;
            DownloadSizeText.Text = _tmbRelease is null
                ? "Taille : —"
                : $"Taille : {FormatBytes(_tmbRelease.Bytes)}";
            VersionDateText.Text = _tmbRelease?.PublishedAt is null
                ? "Publication : —"
                : $"Publication : {_tmbRelease.PublishedAt.Value.LocalDateTime:dd/MM/yyyy HH:mm}";

            _tmbIntegrityResult = await _tmbService.VerifyAsync(
                _tmbInstalledExecutable,
                _tmbInstalledVersion,
                _tmbRelease);
            ApplyTmbTruthStatus();
            if (_tmbRelease is null)
                ActivityText.Text = $"Aucune version TMB publiée sur le canal {_settingsService.Current.TmbReleaseChannel}.";
        }
        catch (Exception ex)
        {
            StatusDot.Fill = Brushes.OrangeRed;
            StatusText.Foreground = Brushes.OrangeRed;
            StatusText.Text = "Vérification TMB incomplète";
            LatestVersionText.Text = "Indisponible";
            UpdateBadge.Visibility = Visibility.Collapsed;
            UpdateButton.IsEnabled = false;
            ShaStatusText.Text = "Référence officielle TMB indisponible";
            FooterInstallStateText.Text = "⚠  État TMB non vérifié";
            ActivityText.Text = $"Impossible d’établir l’état officiel de TMB : {ex.Message}";
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void ApplyTmbTruthStatus()
    {
        var updateAvailable = _tmbService.IsUpdateAvailable(
            _tmbInstalledVersion,
            _tmbRelease?.Version);
        var installed = _tmbInstalledExecutable is not null;
        var blocked = _tmbIntegrityResult?.BlocksLaunch == true;
        var managed = _tmbService.IsLauncherManaged(_tmbInstalledExecutable);

        UpdateBadge.Visibility = updateAvailable || blocked || (installed && !managed)
            ? Visibility.Visible
            : Visibility.Collapsed;
        UpdateBadgeText.Text = blocked
            ? "Réparation requise"
            : installed && !managed
                ? "Migration Launcher"
                : updateAvailable
                    ? "Mise à jour disponible"
                    : "";

        RepairActionButton.IsEnabled = true;
        UninstallButton.IsEnabled = managed;

        if (!installed || _tmbIntegrityResult?.State == TmbIntegrityState.NotInstalled)
        {
            StatusDot.Fill = Brushes.DarkOrange;
            StatusText.Foreground = Brushes.DarkOrange;
            StatusText.Text = "Non installé";
            ShaStatusText.Text = "Intégrité : non applicable";
            FooterInstallStateText.Text = "◉  TMB non installé";
            ActivityText.Text = $"TMB pourra être installé dans {_tmbService.CanonicalInstallDirectory}.";
            ApplyTmbLaunchButtonState(updateAvailable);
            return;
        }

        if (_tmbIntegrityResult?.State == TmbIntegrityState.Corrupted)
        {
            StatusDot.Fill = Brushes.OrangeRed;
            StatusText.Foreground = Brushes.OrangeRed;
            StatusText.Text = "Installation TMB altérée";
            ShaStatusText.Text = "SHA-256 TMB : ÉCHEC";
            FooterInstallStateText.Text = "⚠  Installation TMB à réparer";
            ActivityText.Text = _tmbIntegrityResult.Message;
            ApplyTmbLaunchButtonState(updateAvailable);
            return;
        }

        if (_tmbIntegrityResult?.State == TmbIntegrityState.Healthy)
        {
            StatusDot.Fill = (Brush)FindResource("Green");
            StatusText.Foreground = (Brush)FindResource("Green");
            StatusText.Text = updateAvailable || _tmbRelease is null ||
                MapReleaseChannels.IsDowngrade(_tmbInstalledVersion, _tmbRelease.Version)
                ? "Installé · intact" : "Installé · intact · à jour";
            ShaStatusText.Text = "Portable TMB vérifié · SHA-256 conforme";
            FooterInstallStateText.Text = "✓  Installation TMB vérifiée";
            ActivityText.Text = updateAvailable
                ? "Runtime TMB vérifié. Une version plus récente est disponible."
                : _tmbIntegrityResult.Message;
            ApplyTmbLaunchButtonState(updateAvailable);
            return;
        }

        if (_tmbIntegrityResult?.State == TmbIntegrityState.LegacyUnmanaged)
        {
            StatusDot.Fill = Brushes.DarkOrange;
            StatusText.Foreground = Brushes.DarkOrange;
            StatusText.Text = "Installé · hors gestion Launcher";
            ShaStatusText.Text = "Intégrité : installation historique";
            FooterInstallStateText.Text = "◉  TMB détecté hors Apps/MapBuilder";
            ActivityText.Text = "TMB peut être lancé tel quel ou migré vers le runtime Portable géré par le Launcher.";
            ApplyTmbLaunchButtonState(updateAvailable);
            return;
        }

        StatusDot.Fill = Brushes.DarkOrange;
        StatusText.Foreground = Brushes.DarkOrange;
        StatusText.Text = updateAvailable ? "Installé · mise à jour disponible" : "Installé · référence incomplète";
        ShaStatusText.Text = "Intégrité : référence locale non comparable";
        FooterInstallStateText.Text = "◉  Installation TMB non certifiée";
        ActivityText.Text = _tmbIntegrityResult?.Message ?? "Impossible de certifier le runtime TMB.";
        ApplyTmbLaunchButtonState(updateAvailable);
    }

    private void ApplyTmbLaunchButtonState(bool updateAvailable)
    {
        var installed = _tmbInstalledExecutable is not null;
        var blocked = _tmbIntegrityResult?.BlocksLaunch == true;
        var managed = _tmbService.IsLauncherManaged(_tmbInstalledExecutable);
        var ready = installed && !blocked && (!managed || !updateAvailable);

        LaunchButton.Style = (Style)FindResource(ready ? "GoldButton" : "ActionButton");
        LaunchButton.IsEnabled = ready || _tmbRelease is not null;
        UpdateButton.IsEnabled = _tmbRelease is not null;

        if (!installed)
        {
            LaunchButton.Content = "↓  Installer TMB";
            UpdateButton.Content = "↓  Installer TMB";
        }
        else if (blocked)
        {
            LaunchButton.Content = "↻  Réparer TMB";
            UpdateButton.Content = "↻  Réinstaller TMB";
        }
        else if (!managed)
        {
            LaunchButton.Content = "▶  Lancer TMB";
            UpdateButton.Content = "↓  Migrer TMB vers le Launcher";
        }
        else if (updateAvailable)
        {
            LaunchButton.Content = "↓  Mettre à jour TMB";
            UpdateButton.Content = "↓  Mettre à jour TMB";
        }
        else
        {
            LaunchButton.Content = "▶  Lancer TMB";
            UpdateButton.Content = MapReleaseChannels.IsDowngrade(_tmbInstalledVersion, _tmbRelease?.Version)
                ? "↓  Revenir à la version du canal"
                : "↻  Réinstaller proprement";
        }
    }

    private async Task RefreshTmcAsync(bool forceRemoteRefresh = false)
    {
        SetBusy(true, "Vérification de Taikeron Map Chooser…");
        _tmcRelease = null;

        try
        {
            _tmcInstalledExecutable = _tmcService.FindInstalledExecutable();
            _tmcInstalledVersion = _tmcService.GetInstalledVersion(_tmcInstalledExecutable);

            InstallPathText.Text = _tmcInstalledExecutable is null
                ? $"TMC non détecté. Emplacement canonique prévu : {_tmcService.CanonicalInstallDirectory}"
                : _tmcInstalledExecutable;
            InstalledVersionText.Text = _tmcInstalledVersion ?? "Non installé";

            _tmcRelease = await _tmcService.GetReleaseAsync(_settingsService.Current.TmcReleaseChannel, forceRemoteRefresh);
            LatestVersionText.Text = _tmcRelease is null
                ? "Indisponible"
                : _tmcRelease.Version;
            VersionCardValue.Text = LatestVersionText.Text;
            DownloadSizeText.Text = _tmcRelease is null
                ? "Taille : —"
                : $"Taille : {FormatBytes(_tmcRelease.Bytes)}";
            VersionDateText.Text = _tmcRelease?.PublishedAt is null
                ? "Publication : —"
                : $"Publication : {_tmcRelease.PublishedAt.Value.LocalDateTime:dd/MM/yyyy HH:mm}";

            _tmcIntegrityResult = await _tmcService.VerifyAsync(
                _tmcInstalledExecutable,
                _tmcInstalledVersion,
                _tmcRelease);
            ApplyTmcTruthStatus();
            if (_tmcRelease is null)
                ActivityText.Text = $"Aucune version TMC publiée sur le canal {_settingsService.Current.TmcReleaseChannel}.";
        }
        catch (Exception ex)
        {
            StatusDot.Fill = Brushes.OrangeRed;
            StatusText.Foreground = Brushes.OrangeRed;
            StatusText.Text = "Vérification TMC incomplète";
            LatestVersionText.Text = "Indisponible";
            UpdateBadge.Visibility = Visibility.Collapsed;
            UpdateButton.IsEnabled = false;
            ShaStatusText.Text = "Référence officielle TMC indisponible";
            FooterInstallStateText.Text = "⚠  État TMC non vérifié";
            ActivityText.Text = $"Impossible d’établir l’état officiel de TMC : {ex.Message}";
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void ApplyTmcTruthStatus()
    {
        var updateAvailable = _tmcService.IsUpdateAvailable(
            _tmcInstalledVersion,
            _tmcRelease?.Version);
        var installed = _tmcInstalledExecutable is not null;
        var blocked = _tmcIntegrityResult?.BlocksLaunch == true;
        var managed = _tmcService.IsLauncherManaged(_tmcInstalledExecutable);

        UpdateBadge.Visibility = updateAvailable || blocked || (installed && !managed)
            ? Visibility.Visible
            : Visibility.Collapsed;
        UpdateBadgeText.Text = blocked
            ? "Réparation requise"
            : installed && !managed
                ? "Migration Launcher"
                : updateAvailable
                    ? "Mise à jour disponible"
                    : "";

        RepairActionButton.IsEnabled = true;
        UninstallButton.IsEnabled = managed;

        if (!installed || _tmcIntegrityResult?.State == TmcIntegrityState.NotInstalled)
        {
            StatusDot.Fill = Brushes.DarkOrange;
            StatusText.Foreground = Brushes.DarkOrange;
            StatusText.Text = "Non installé";
            ShaStatusText.Text = "Intégrité : non applicable";
            FooterInstallStateText.Text = "◉  TMC non installé";
            ActivityText.Text = $"TMC pourra être installé dans {_tmcService.CanonicalInstallDirectory}.";
            ApplyTmcLaunchButtonState(updateAvailable);
            return;
        }

        if (_tmcIntegrityResult?.State == TmcIntegrityState.Corrupted)
        {
            StatusDot.Fill = Brushes.OrangeRed;
            StatusText.Foreground = Brushes.OrangeRed;
            StatusText.Text = "Installation TMC altérée";
            ShaStatusText.Text = "SHA-256 TMC : ÉCHEC";
            FooterInstallStateText.Text = "⚠  Installation TMC à réparer";
            ActivityText.Text = _tmcIntegrityResult.Message;
            ApplyTmcLaunchButtonState(updateAvailable);
            return;
        }

        if (_tmcIntegrityResult?.State == TmcIntegrityState.Healthy)
        {
            StatusDot.Fill = (Brush)FindResource("Green");
            StatusText.Foreground = (Brush)FindResource("Green");
            StatusText.Text = updateAvailable || _tmcRelease is null ||
                MapReleaseChannels.IsDowngrade(_tmcInstalledVersion, _tmcRelease.Version)
                ? "Installé · intact" : "Installé · intact · à jour";
            ShaStatusText.Text = "Portable TMC vérifié · SHA-256 conforme";
            FooterInstallStateText.Text = "✓  Installation TMC vérifiée";
            ActivityText.Text = updateAvailable
                ? "Runtime TMC vérifié. Une version plus récente est disponible."
                : _tmcIntegrityResult.Message;
            ApplyTmcLaunchButtonState(updateAvailable);
            return;
        }

        if (_tmcIntegrityResult?.State == TmcIntegrityState.LegacyUnmanaged)
        {
            StatusDot.Fill = Brushes.DarkOrange;
            StatusText.Foreground = Brushes.DarkOrange;
            StatusText.Text = "Installé · hors gestion Launcher";
            ShaStatusText.Text = "Intégrité : installation historique";
            FooterInstallStateText.Text = "◉  TMC détecté hors Apps/MapChooser";
            ActivityText.Text = "TMC peut être lancé tel quel ou migré vers le runtime Portable géré par le Launcher.";
            ApplyTmcLaunchButtonState(updateAvailable);
            return;
        }

        StatusDot.Fill = Brushes.DarkOrange;
        StatusText.Foreground = Brushes.DarkOrange;
        StatusText.Text = updateAvailable ? "Installé · mise à jour disponible" : "Installé · référence incomplète";
        ShaStatusText.Text = "Intégrité : référence locale non comparable";
        FooterInstallStateText.Text = "◉  Installation TMC non certifiée";
        ActivityText.Text = _tmcIntegrityResult?.Message ?? "Impossible de certifier le runtime TMC.";
        ApplyTmcLaunchButtonState(updateAvailable);
    }

    private void ApplyTmcLaunchButtonState(bool updateAvailable)
    {
        var installed = _tmcInstalledExecutable is not null;
        var blocked = _tmcIntegrityResult?.BlocksLaunch == true;
        var managed = _tmcService.IsLauncherManaged(_tmcInstalledExecutable);
        var ready = installed && !blocked && (!managed || !updateAvailable);

        LaunchButton.Style = (Style)FindResource(ready ? "GoldButton" : "ActionButton");
        LaunchButton.IsEnabled = ready || _tmcRelease is not null;
        UpdateButton.IsEnabled = _tmcRelease is not null;

        if (!installed)
        {
            LaunchButton.Content = "↓  Installer TMC";
            UpdateButton.Content = "↓  Installer TMC";
        }
        else if (blocked)
        {
            LaunchButton.Content = "↻  Réparer TMC";
            UpdateButton.Content = "↻  Réinstaller TMC";
        }
        else if (!managed)
        {
            LaunchButton.Content = "▶  Lancer TMC";
            UpdateButton.Content = "↓  Migrer TMC vers le Launcher";
        }
        else if (updateAvailable)
        {
            LaunchButton.Content = "↓  Mettre à jour TMC";
            UpdateButton.Content = "↓  Mettre à jour TMC";
        }
        else
        {
            LaunchButton.Content = "▶  Lancer TMC";
            UpdateButton.Content = MapReleaseChannels.IsDowngrade(_tmcInstalledVersion, _tmcRelease?.Version)
                ? "↓  Revenir à la version du canal"
                : "↻  Réinstaller proprement";
        }
    }

    private async Task<TlIntegrityCheckResult> CheckIntegrityAsync()
    {
        if (_installedExecutable is null)
        {
            return new TlIntegrityCheckResult(
                TlIntegrityState.NotInstalled,
                "Taikeron Lab n’est pas installé.",
                0,
                0,
                0,
                []);
        }

        try
        {
            ActivityText.Text = "Lecture de la référence d’intégrité officielle…";
            var manifest = await _integrityService.GetManifestForInstalledVersionAsync(_installedVersion, _tlRelease);
            var progress = new Progress<double>(value =>
            {
                ActivityText.Text = $"Vérification locale du code TL… {value:P0}";
            });

            return await _integrityService.VerifyAsync(
                _installedExecutable,
                _installedVersion,
                _tlRelease,
                manifest,
                progress);
        }
        catch (Exception ex)
        {
            return new TlIntegrityCheckResult(
                TlIntegrityState.ReferenceUnavailable,
                $"Référence d’intégrité indisponible : {ex.Message}",
                0,
                0,
                0,
                []);
        }
    }

    private void ApplyTruthStatus()
    {
        var updateAvailable = _labService.IsUpdateAvailable(_installedVersion, _tlRelease?.Version);
        UpdateButton.IsEnabled = _tlRelease is not null;
        UpdateBadge.Visibility = updateAvailable || TlDowngradeAvailable ? Visibility.Visible : Visibility.Collapsed;
        UpdateBadgeText.Text = TlDowngradeAvailable ? "Version du canal plus ancienne" : updateAvailable ? "Mise à jour disponible" : "";
        ApplyLaunchButtonState(updateAvailable);
        UninstallButton.IsEnabled = true;

        if (_installedExecutable is null || _integrityResult?.State == TlIntegrityState.NotInstalled)
        {
            StatusDot.Fill = Brushes.DarkOrange;
            StatusText.Foreground = Brushes.DarkOrange;
            StatusText.Text = "Non installé";
            UpdateButton.Content = "↓  Installer TL";
            ShaStatusText.Text = "Intégrité : non applicable";
            FooterInstallStateText.Text = "◉  TL non installé";
            ActivityText.Text = $"TL pourra être installé dans {_labService.CanonicalInstallDirectory}.";
            return;
        }

        if (_integrityResult?.State == TlIntegrityState.Corrupted)
        {
            StatusDot.Fill = Brushes.OrangeRed;
            StatusText.Foreground = Brushes.OrangeRed;
            StatusText.Text = "Installation altérée";
            UpdateBadge.Visibility = Visibility.Visible;
            UpdateBadgeText.Text = "Réparation requise";
            UpdateButton.Content = "↻  Supprimer + réinstaller TL";
            ShaStatusText.Text = "Intégrité : ÉCHEC";
            FooterInstallStateText.Text = "⚠  Installation TL à réparer";
            var detail = _integrityResult.Problems.FirstOrDefault();
            ActivityText.Text = string.IsNullOrWhiteSpace(detail)
                ? _integrityResult.Message
                : $"{_integrityResult.Message} {detail}";
            return;
        }

        if (_integrityResult?.State == TlIntegrityState.Healthy)
        {
            StatusDot.Fill = (Brush)FindResource("Green");
            StatusText.Foreground = (Brush)FindResource("Green");
            StatusText.Text = TlDowngradeAvailable ? "Installé · intact · plus récent que le canal" : updateAvailable ? "Installé · intact" : "Installé · intact · à jour";
            UpdateButton.Content = TlDowngradeAvailable ? "↶  Installer la version du canal" : updateAvailable ? "↻  Réinstaller la dernière version" : "↻  Réinstaller proprement";
            ShaStatusText.Text = $"Intégrité vérifiée · {_integrityResult.CheckedFiles} SHA-256";
            FooterInstallStateText.Text = "✓  Installation TL vérifiée";
            ActivityText.Text = TlDowngradeAvailable
                ? $"{_integrityResult.Message} Le canal sélectionné propose une version plus ancienne."
                : updateAvailable ? $"{_integrityResult.Message} Une version plus récente est disponible."
                : _integrityResult.Message;
            return;
        }

        StatusDot.Fill = Brushes.DarkOrange;
        StatusText.Foreground = Brushes.DarkOrange;
        StatusText.Text = updateAvailable ? "Installé · non certifié" : "Installé · référence incomplète";
        LaunchButton.IsEnabled = true;
        UpdateButton.Content = TlDowngradeAvailable ? "↶  Installer la version du canal" : updateAvailable ? "↻  Réinstaller la dernière version" : "↻  Réinstaller proprement";
        ShaStatusText.Text = "Intégrité : référence indisponible";
        FooterInstallStateText.Text = "◉  Installation TL non certifiée";
        ActivityText.Text = _integrityResult?.Message ?? "Impossible de certifier les fichiers locaux.";
    }

    private void ApplyLaunchButtonState(bool updateAvailable)
    {
        var installed = _installedExecutable is not null;
        var blocked = _integrityResult?.BlocksLaunch == true;
        var readyForLatest = installed && !blocked && !updateAvailable;

        LaunchButton.Style = (Style)FindResource(readyForLatest ? "GoldButton" : "ActionButton");
        LaunchButton.IsEnabled = readyForLatest || _tlRelease is not null;

        if (readyForLatest)
        {
            LaunchButton.Content = "▶  Lancer";
        }
        else if (!installed)
        {
            LaunchButton.Content = "↓  Installer TL";
        }
        else if (blocked)
        {
            LaunchButton.Content = "↻  Réparer TL";
        }
        else
        {
            LaunchButton.Content = "↓  Mettre à jour TL";
        }
    }

    private void LaunchButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.Equals(_selectedProduct, "TMC", StringComparison.OrdinalIgnoreCase))
        {
            var tmbUpdateAvailable = _tmcService.IsUpdateAvailable(
                _tmcInstalledVersion,
                _tmcRelease?.Version);
            var managed = _tmcService.IsLauncherManaged(_tmcInstalledExecutable);
            var ready = _tmcInstalledExecutable is not null
                && _tmcIntegrityResult?.BlocksLaunch != true
                && (!managed || !tmbUpdateAvailable);

            if (!ready)
            {
                UpdateButton_Click(sender, e);
                return;
            }

            try
            {
                _tmcService.Launch(_tmcInstalledExecutable!);
                ActivityText.Text = "Taikeron Map Chooser lancé.";
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Impossible de lancer TMC", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            return;
        }

        if (string.Equals(_selectedProduct, "TMB", StringComparison.OrdinalIgnoreCase))
        {
            var tmbUpdateAvailable = _tmbService.IsUpdateAvailable(
                _tmbInstalledVersion,
                _tmbRelease?.Version);
            var managed = _tmbService.IsLauncherManaged(_tmbInstalledExecutable);
            var ready = _tmbInstalledExecutable is not null
                && _tmbIntegrityResult?.BlocksLaunch != true
                && (!managed || !tmbUpdateAvailable);

            if (!ready)
            {
                UpdateButton_Click(sender, e);
                return;
            }

            try
            {
                _tmbService.Launch(_tmbInstalledExecutable!);
                ActivityText.Text = "Taikeron Map Builder lancé.";
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Impossible de lancer TMB", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            return;
        }

        if (!string.Equals(_selectedProduct, "TL", StringComparison.OrdinalIgnoreCase))
            return;

        var updateAvailable = _labService.IsUpdateAvailable(_installedVersion, _tlRelease?.Version);
        var readyForLatest = _installedExecutable is not null
            && _integrityResult?.BlocksLaunch != true
            && !updateAvailable;

        if (!readyForLatest)
        {
            UpdateButton_Click(sender, e);
            return;
        }

        try
        {
            if (!_settingsService.Current.InitialSetupCompleted)
            {
                var setup = new FirstInstallWindow(_settingsService)
                {
                    Owner = this
                };

                if (setup.ShowDialog() != true)
                {
                    ActivityText.Text = "Configuration du stockage annulée avant lancement.";
                    return;
                }

                _settingsService.EnsureConfiguredDirectories();
            }

            if (_installedExecutable is null)
            {
                MessageBox.Show("Taikeron Lab n’est pas installé ou n’a pas été détecté.", "Taikeron Launcher", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (_integrityResult?.BlocksLaunch == true)
            {
                MessageBox.Show(
                    "Le Launcher a détecté que les fichiers de Taikeron Lab ne correspondent pas à la référence officielle. Répare TL avant de le lancer.",
                    "Intégrité TL invalide",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            _labService.Launch(_installedExecutable);
            ActivityText.Text = "Taikeron Lab lancé.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Impossible de lancer TL", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void UpdateButton_Click(object sender, RoutedEventArgs e)
    {
        if (_uiBusy || _globalTransferActive)
            return;
        if (string.Equals(_selectedProduct, "TMC", StringComparison.OrdinalIgnoreCase))
        {
            await InstallOrUpdateTmcAsync();
            return;
        }

        if (string.Equals(_selectedProduct, "TMB", StringComparison.OrdinalIgnoreCase))
        {
            await InstallOrUpdateTmbAsync();
            return;
        }

        if (!string.Equals(_selectedProduct, "TL", StringComparison.OrdinalIgnoreCase))
            return;

        if (_installedExecutable is null && !_settingsService.Current.InitialSetupCompleted)
        {
            var setup = new FirstInstallWindow(_settingsService)
            {
                Owner = this
            };

            if (setup.ShowDialog() != true)
            {
                ActivityText.Text = "Installation TL annulée avant choix des emplacements.";
                return;
            }

            _settingsService.EnsureConfiguredDirectories();
            InstallPathText.Text = $"TL sera installé dans {_labService.CanonicalInstallDirectory}.";
        }

        var release = _tlRelease;
        if (release is null || !string.Equals(release.Channel, _settingsService.Current.TlReleaseChannel, StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show("Aucune version du canal TL sélectionné n’est disponible.", "Taikeron Launcher", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (TlDowngradeAvailable &&
            MessageBox.Show(
                $"Revenir de TL {_installedVersion} à {release.Version} ?\n\n" +
                "Data, Vault et Maps restent en place, mais leur compatibilité avec une ancienne version n’est pas garantie. Effectue une sauvegarde avant de continuer.",
                "Retour à une version antérieure", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        BeginGlobalTransfer("TL", release.Version, $"Téléchargement de TL {release.Version}…");
        SetBusy(true);

        try
        {
            var downloadProgress = new Progress<double>(value =>
            {
                ReportGlobalTransfer(
                    value,
                    $"Téléchargement du paquet officiel TL {release.Version}…");
            });

            var packagePath = await _labService.DownloadAndVerifyAsync(release, downloadProgress);
            SetGlobalTransferStage(
                "Paquet TL vérifié. Remplacement propre du runtime…",
                indeterminate: true);

            var workerProgress = new Progress<TlWorkerStatus>(status =>
            {
                SetGlobalTransferStage(status.Message, indeterminate: true);
            });

            var result = await _updateWorkerService.ReplaceAsync(
                packagePath,
                release,
                _installedExecutable,
                _installedVersion,
                workerProgress);

            if (!result.Ok)
            {
                var recovery = string.IsNullOrWhiteSpace(result.PreservedMapsPath)
                    ? string.Empty
                    : $"\n\nCartes protégées dans :\n{result.PreservedMapsPath}";
                throw new InvalidOperationException((result.Error ?? "Le remplacement TL a échoué.") + recovery);
            }

            if (!result.OldCodeRemoved)
                throw new InvalidOperationException("Le worker n’a pas confirmé la suppression de l’ancien code TL.");

            _installedExecutable = result.ExecutablePath;
            SetGlobalTransferStage(
                "Runtime TL installé. Contrôle d’intégrité final…",
                indeterminate: true);
            await RefreshTlAfterTransferAsync();

            if (_integrityResult?.BlocksLaunch == true)
                throw new InvalidOperationException("La réinstallation est terminée, mais le contrôle d’intégrité final a échoué. TL ne sera pas lancé.");

            if (File.Exists(result.ExecutablePath))
                _labService.Launch(result.ExecutablePath);

            var verification = _integrityResult?.State == TlIntegrityState.Healthy
                ? "Le nouveau runtime correspond au manifeste d’intégrité officiel."
                : "Le paquet officiel a été vérifié et installé proprement ; cette version ne dispose pas encore d’un manifeste d’intégrité fichier par fichier.";

            CompleteGlobalTransfer(true, $"TL {release.Version} installé et vérifié.");

            MessageBox.Show(
                $"Taikeron Lab {release.Version} a été installé proprement.\n\n" +
                "L’ancien dossier code a été supprimé avant l’installation du nouveau runtime.\n" +
                verification,
                "Mise à jour TL terminée",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            CompleteGlobalTransfer(false, $"Échec TL : {ex.Message}");
            ActivityText.Text = $"Échec : {ex.Message}";
            MessageBox.Show(ex.Message, "Échec de la mise à jour", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task InstallOrUpdateTmbAsync()
    {
        if (!_settingsService.Current.InitialSetupCompleted)
        {
            var setup = new FirstInstallWindow(_settingsService)
            {
                Owner = this
            };

            if (setup.ShowDialog() != true)
            {
                ActivityText.Text = "Installation TMB annulée avant choix des emplacements.";
                return;
            }

            _settingsService.EnsureConfiguredDirectories();
        }

        var release = _tmbRelease;
        if (release is null || !string.Equals(release.Channel, _settingsService.Current.TmbReleaseChannel, StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(
                "Aucune version TMB du canal sélectionné n’est disponible.",
                "Taikeron Launcher",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        if (MapReleaseChannels.IsDowngrade(_tmbInstalledVersion, release.Version) &&
            MessageBox.Show(
                $"Revenir de TMB {_tmbInstalledVersion} à {release.Version} ?\n\n" +
                "Les cartes et les données utilisateur sont conservées, mais leur compatibilité avec cette ancienne version n’est pas garantie.",
                "Retour à une version antérieure", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        BeginGlobalTransfer("TMB", release.Version, $"Téléchargement de TMB {release.Version}…");
        SetBusy(true);

        try
        {
            var downloadProgress = new Progress<double>(value =>
            {
                ReportGlobalTransfer(
                    value,
                    $"Téléchargement du Portable TMB {release.Version}…");
            });

            var packagePath = await _tmbService.DownloadAndVerifyAsync(
                release,
                downloadProgress);

            SetGlobalTransferStage(
                "Portable TMB vérifié. Installation du runtime…",
                indeterminate: true);
            var installProgress = new Progress<string>(
                message => SetGlobalTransferStage(message, indeterminate: true));
            var executable = await _tmbService.InstallOrReplaceAsync(
                packagePath,
                release,
                _tmbInstalledExecutable,
                installProgress);

            _tmbInstalledExecutable = executable;
            SetGlobalTransferStage(
                "Runtime TMB installé. Contrôle SHA-256 final…",
                indeterminate: true);
            var finalIntegrity = await _tmbService.VerifyAsync(executable,
                _tmbService.GetInstalledVersion(executable), release, allowOtherChannel: false);
            _tmbIntegrityResult = finalIntegrity;
            if (finalIntegrity.State != TmbIntegrityState.Healthy)
                throw new InvalidOperationException(
                    "TMB a été installé, mais le contrôle SHA-256 final a échoué.");

            await RefreshTmbAfterTransferAsync();
            if (_tmbIntegrityResult?.BlocksLaunch == true)
                throw new InvalidOperationException("Le contrôle officiel final a détecté une installation altérée.");
            _tmbService.Launch(executable);
            CompleteGlobalTransfer(true, $"TMB {release.Version} installé et vérifié.");
            MessageBox.Show(
                $"Taikeron Map Builder {release.Version} a été installé et vérifié.\n\n" +
                $"Runtime : {_tmbService.CanonicalInstallDirectory}\n" +
                "Le workspace, les cartes et la configuration TMB restent séparés du code.",
                "Installation TMB terminée",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            CompleteGlobalTransfer(false, $"Échec TMB : {ex.Message}");
            ActivityText.Text = $"Échec TMB : {ex.Message}";
            MessageBox.Show(
                ex.Message,
                "Échec de l’installation TMB",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task InstallOrUpdateTmcAsync()
    {
        if (!_settingsService.Current.InitialSetupCompleted)
        {
            var setup = new FirstInstallWindow(_settingsService)
            {
                Owner = this
            };

            if (setup.ShowDialog() != true)
            {
                ActivityText.Text = "Installation TMC annulée avant choix des emplacements.";
                return;
            }

            _settingsService.EnsureConfiguredDirectories();
        }

        var release = _tmcRelease;
        if (release is null || !string.Equals(release.Channel, _settingsService.Current.TmcReleaseChannel, StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(
                "Aucune version TMC du canal sélectionné n’est disponible.",
                "Taikeron Launcher",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        if (MapReleaseChannels.IsDowngrade(_tmcInstalledVersion, release.Version) &&
            MessageBox.Show(
                $"Revenir de TMC {_tmcInstalledVersion} à {release.Version} ?\n\n" +
                "Les cartes et les données utilisateur sont conservées, mais leur compatibilité avec cette ancienne version n’est pas garantie.",
                "Retour à une version antérieure", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        BeginGlobalTransfer("TMC", release.Version, $"Téléchargement de TMC {release.Version}…");
        SetBusy(true);

        try
        {
            var downloadProgress = new Progress<double>(value =>
            {
                ReportGlobalTransfer(
                    value,
                    $"Téléchargement du Portable TMC {release.Version}…");
            });

            var packagePath = await _tmcService.DownloadAndVerifyAsync(
                release,
                downloadProgress);

            SetGlobalTransferStage(
                "Portable TMC vérifié. Installation du runtime…",
                indeterminate: true);
            var installProgress = new Progress<string>(
                message => SetGlobalTransferStage(message, indeterminate: true));
            var executable = await _tmcService.InstallOrReplaceAsync(
                packagePath,
                release,
                _tmcInstalledExecutable,
                installProgress);

            _tmcInstalledExecutable = executable;
            SetGlobalTransferStage(
                "Runtime TMC installé. Contrôle SHA-256 final…",
                indeterminate: true);
            var finalIntegrity = await _tmcService.VerifyAsync(executable,
                _tmcService.GetInstalledVersion(executable), release, allowOtherChannel: false);
            _tmcIntegrityResult = finalIntegrity;
            if (finalIntegrity.State != TmcIntegrityState.Healthy)
                throw new InvalidOperationException(
                    "TMC a été installé, mais le contrôle SHA-256 final a échoué.");

            await RefreshTmcAfterTransferAsync();
            if (_tmcIntegrityResult?.BlocksLaunch == true)
                throw new InvalidOperationException("Le contrôle officiel final a détecté une installation altérée.");
            _tmcService.Launch(executable);
            CompleteGlobalTransfer(true, $"TMC {release.Version} installé et vérifié.");
            MessageBox.Show(
                $"Taikeron Map Chooser {release.Version} a été installé et vérifié.\n\n" +
                $"Runtime : {_tmcService.CanonicalInstallDirectory}\n" +
                "La bibliothèque Maps partagée est conservée.",
                "Installation TMC terminée",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            CompleteGlobalTransfer(false, $"Échec TMC : {ex.Message}");
            ActivityText.Text = $"Échec TMC : {ex.Message}";
            MessageBox.Show(
                ex.Message,
                "Échec de l’installation TMC",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void UninstallButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.Equals(_selectedProduct, "TMC", StringComparison.OrdinalIgnoreCase))
        {
            if (!_tmcService.IsLauncherManaged(_tmcInstalledExecutable))
            {
                MessageBox.Show(
                    "Cette installation TMC n’est pas gérée par le Launcher. Elle ne sera pas supprimée automatiquement.",
                    "TMC hors gestion Launcher",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            var tmbConfirm = MessageBox.Show(
                "Supprimer le runtime Taikeron Map Chooser géré par le Launcher ?\n\n" +
                "Le workspace TMC, les cartes produites et la configuration utilisateur sont conservés.",
                "Désinstaller Taikeron Map Chooser",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (tmbConfirm != MessageBoxResult.Yes)
                return;

            try
            {
                SetBusy(true, "Désinstallation du runtime TMC…");
                var progress = new Progress<string>(message => ActivityText.Text = message);
                var removed = await _tmcService.UninstallAsync(_tmcInstalledExecutable, progress);
                _tmcInstalledExecutable = null;
                _tmcInstalledVersion = null;
                _tmcIntegrityResult = null;
                await RefreshTmcAsync(forceRemoteRefresh: true);
                MessageBox.Show(
                    $"Runtime TMC supprimé :\n{removed}\n\nWorkspace et cartes conservés.",
                    "Désinstallation TMC terminée",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Échec de désinstallation TMC", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                SetBusy(false);
            }
            return;
        }

        if (string.Equals(_selectedProduct, "TMB", StringComparison.OrdinalIgnoreCase))
        {
            if (!_tmbService.IsLauncherManaged(_tmbInstalledExecutable))
            {
                MessageBox.Show(
                    "Cette installation TMB n’est pas gérée par le Launcher. Elle ne sera pas supprimée automatiquement.",
                    "TMB hors gestion Launcher",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            var tmbConfirm = MessageBox.Show(
                "Supprimer le runtime Taikeron Map Builder géré par le Launcher ?\n\n" +
                "Le workspace TMB, les cartes produites et la configuration utilisateur sont conservés.",
                "Désinstaller Taikeron Map Builder",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (tmbConfirm != MessageBoxResult.Yes)
                return;

            try
            {
                SetBusy(true, "Désinstallation du runtime TMB…");
                var progress = new Progress<string>(message => ActivityText.Text = message);
                var removed = await _tmbService.UninstallAsync(_tmbInstalledExecutable, progress);
                _tmbInstalledExecutable = null;
                _tmbInstalledVersion = null;
                _tmbIntegrityResult = null;
                await RefreshTmbAsync(forceRemoteRefresh: true);
                MessageBox.Show(
                    $"Runtime TMB supprimé :\n{removed}\n\nWorkspace et cartes conservés.",
                    "Désinstallation TMB terminée",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Échec de désinstallation TMB", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                SetBusy(false);
            }
            return;
        }

        if (!string.Equals(_selectedProduct, "TL", StringComparison.OrdinalIgnoreCase))
            return;

        var installedLabel = _installedExecutable is null
            ? "Aucune installation TL active n’est détectée. Le Launcher peut néanmoins nettoyer les restes runtime."
            : $"Installation détectée :\n{_installedExecutable}";

        var confirm = MessageBox.Show(
            $"{installedLabel}\n\n" +
            "Cette opération supprime complètement le code Taikeron Lab, les profils Electron/Chromium, caches GPU/Code Cache, IndexedDB/localStorage/sessionStorage, crash dumps et paquets TL temporaires.\n\n" +
            "Data, Vault, Maps et les sauvegardes configurées sont conservés.\n\n" +
            "Continuer ?",
            "Désinstaller complètement Taikeron Lab",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes)
            return;

        try
        {
            SetBusy(true, "Désinstallation complète du runtime Taikeron Lab…");
            var progress = new Progress<string>(message => ActivityText.Text = message);
            var result = await _labService.UninstallAsync(_installedExecutable, progress);

            _installedExecutable = null;
            _installedVersion = null;
            _integrityResult = null;

            await RefreshAsync(forceRemoteRefresh: true);

            MessageBox.Show(
                "Taikeron Lab a été désinstallé complètement.\n\n" +
                $"Profils/caches runtime supprimés : {result.RemovedRuntimeDirectories}\n" +
                $"Fichiers runtime supprimés : {result.RemovedRuntimeFiles}\n\n" +
                $"Data conservées : {result.DataRoot}\n" +
                $"Vault conservé : {result.VaultRoot}\n" +
                $"Maps conservées : {result.MapsRoot}",
                "Désinstallation TL terminée",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            ActivityText.Text = $"Échec de désinstallation : {ex.Message}";
            MessageBox.Show(
                ex.Message,
                "Échec de désinstallation TL",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        if (_uiBusy || _globalTransferActive)
            return;
        if (string.Equals(_selectedProduct, "TMC", StringComparison.OrdinalIgnoreCase))
        {
            RefreshButton.IsEnabled = false;
            var tmbPreviousContent = RefreshButton.Content;
            RefreshButton.Content = "↻  Actualisation…";
            try
            {
                await RefreshTmcAsync(forceRemoteRefresh: true);
            }
            finally
            {
                RefreshButton.Content = tmbPreviousContent;
                RefreshButton.IsEnabled = true;
            }
            return;
        }

        if (string.Equals(_selectedProduct, "TMB", StringComparison.OrdinalIgnoreCase))
        {
            RefreshButton.IsEnabled = false;
            var tmbPreviousContent = RefreshButton.Content;
            RefreshButton.Content = "↻  Actualisation…";
            try
            {
                await RefreshTmbAsync(forceRemoteRefresh: true);
            }
            finally
            {
                RefreshButton.Content = tmbPreviousContent;
                RefreshButton.IsEnabled = true;
            }
            return;
        }

        RefreshButton.IsEnabled = false;
        var previousContent = RefreshButton.Content;
        RefreshButton.Content = "↻  Actualisation…";

        try
        {
            await RefreshAsync(forceRemoteRefresh: true);
        }
        finally
        {
            RefreshButton.Content = previousContent;
            RefreshButton.IsEnabled = true;
        }
    }

    private async void RepairButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.Equals(_selectedProduct, "TMC", StringComparison.OrdinalIgnoreCase))
        {
            await RefreshTmcAsync(forceRemoteRefresh: true);
            var integrity = _tmcIntegrityResult?.Message ?? "État d’intégrité inconnu.";
            var location = _tmcInstalledExecutable ?? _tmcService.CanonicalInstallDirectory;
            MessageBox.Show(
                $"Installation :\n{location}\n\n" +
                $"Version : {_tmcInstalledVersion ?? "non installée"}\n\n" +
                $"État Launcher :\n{integrity}\n\n" +
                "Réinstaller TMC remplace uniquement le runtime géré ; workspace et cartes sont conservés.",
                "Diagnostic TMC",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        if (string.Equals(_selectedProduct, "TMB", StringComparison.OrdinalIgnoreCase))
        {
            await RefreshTmbAsync(forceRemoteRefresh: true);
            var integrity = _tmbIntegrityResult?.Message ?? "État d’intégrité inconnu.";
            var location = _tmbInstalledExecutable ?? _tmbService.CanonicalInstallDirectory;
            MessageBox.Show(
                $"Installation :\n{location}\n\n" +
                $"Version : {_tmbInstalledVersion ?? "non installée"}\n\n" +
                $"État Launcher :\n{integrity}\n\n" +
                "Réinstaller TMB remplace uniquement le runtime géré ; workspace et cartes sont conservés.",
                "Diagnostic TMB",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        await RefreshAsync();

        var settings = _settingsService.Current;
        var truth = _integrityResult?.Message ?? "État d’intégrité inconnu.";
        var message = _installedExecutable is null
            ? $"TL n’est pas détecté.\n\nDossier code prévu :\n{_labService.CanonicalInstallDirectory}\n\nData :\n{settings.DataRoot}\n\nVault :\n{settings.VaultRoot}\n\n{truth}"
            : $"Installation détectée :\n{_installedExecutable}\n\nVersion : {_installedVersion ?? "inconnue"}\n\nData :\n{settings.DataRoot}\n\nVault :\n{settings.VaultRoot}\n\nVérité Launcher :\n{truth}\n\nData et Vault ne sont jamais inclus dans le contrôle d’intégrité du code.";

        MessageBox.Show(message, "Diagnostic TL", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private async void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        if (_uiBusy || _globalTransferActive)
            return;
        var window = new StorageSettingsWindow(_settingsService, _backupService)
        {
            Owner = this
        };

        if (window.ShowDialog() == true)
        {
            _settingsService.EnsureConfiguredDirectories();
            await RefreshAsync();
            await CheckAutomaticBackupAsync();
        }
    }

    private async Task CheckAutomaticBackupAsync()
    {
        if (_backupInProgress)
            return;

        var settings = _settingsService.Current;
        if (!_backupService.IsBackupDue(settings))
            return;

        var state = _backupService.GetTargetState(settings);
        if (!state.Available)
        {
            settings.LastBackupAttemptUtc = DateTimeOffset.UtcNow;
            settings.LastBackupStatus = $"Sauvegarde en attente — {state.Message}";
            _settingsService.Save(settings);
            ActivityText.Text = settings.LastBackupStatus;
            return;
        }

        _backupInProgress = true;
        ActivityText.Text = "Sauvegarde automatique Data + Vault en cours…";

        try
        {
            var result = await Task.Run(async () => await _backupService.BackupAsync(settings));
            settings.LastBackupStatus = result.Message;
            _settingsService.Save(settings);
            ActivityText.Text = result.Success
                ? $"Data + Vault sauvegardés : {result.SnapshotPath}"
                : result.Message;
        }
        catch (Exception ex)
        {
            settings.LastBackupStatus = $"Sauvegarde automatique échouée — {ex.Message}";
            _settingsService.Save(settings);
            ActivityText.Text = settings.LastBackupStatus;
        }
        finally
        {
            _backupInProgress = false;
        }
    }

    private void BeginGlobalTransfer(string product, string version, string stage)
    {
        _globalTransferActive = true;
        GlobalTransferPanel.Visibility = Visibility.Visible;
        TransferProductText.Text = $"{product} {version} · mise à jour";
        TransferStageText.Text = stage;
        TransferPercentText.Text = "0 %";
        DownloadProgress.IsIndeterminate = false;
        DownloadProgress.Value = 0;
    }

    private void ReportGlobalTransfer(double value, string stage)
    {
        var fraction = Math.Clamp(value, 0, 1);
        GlobalTransferPanel.Visibility = Visibility.Visible;
        DownloadProgress.IsIndeterminate = false;
        DownloadProgress.Value = fraction * 100;
        TransferPercentText.Text = $"{fraction:P0}";
        TransferStageText.Text = stage;
    }

    private void SetGlobalTransferStage(string stage, bool indeterminate = false)
    {
        GlobalTransferPanel.Visibility = Visibility.Visible;
        TransferStageText.Text = stage;
        DownloadProgress.IsIndeterminate = indeterminate;
        TransferPercentText.Text = indeterminate ? "…" : $"{DownloadProgress.Value:0} %";
    }

    private void CompleteGlobalTransfer(bool success, string message)
    {
        _globalTransferActive = false;
        GlobalTransferPanel.Visibility = Visibility.Visible;
        DownloadProgress.IsIndeterminate = false;
        DownloadProgress.Value = success ? 100 : 0;
        TransferPercentText.Text = success ? "100 %" : "Échec";
        TransferStageText.Text = message;
    }

    private async Task RefreshTlAfterTransferAsync()
    {
        if (string.Equals(_selectedProduct, "TL", StringComparison.OrdinalIgnoreCase))
        {
            await RefreshAsync(forceRemoteRefresh: true);
            return;
        }

        _installedExecutable = _labService.FindInstalledExecutable();
        _installedVersion = _labService.GetInstalledVersion(_installedExecutable);
        _tlRelease = await _labService.GetReleaseAsync(_settingsService.Current.TlReleaseChannel, forceRefresh: true);
        _integrityResult = await CheckIntegrityBackgroundAsync();
    }

    private async Task<TlIntegrityCheckResult> CheckIntegrityBackgroundAsync()
    {
        if (_installedExecutable is null)
        {
            return new TlIntegrityCheckResult(
                TlIntegrityState.NotInstalled,
                "Taikeron Lab n’est pas installé.",
                0,
                0,
                0,
                []);
        }

        try
        {
            var manifest = await _integrityService.GetManifestForInstalledVersionAsync(
                _installedVersion,
                _tlRelease);
            return await _integrityService.VerifyAsync(
                _installedExecutable,
                _installedVersion,
                _tlRelease,
                manifest,
                progress: null);
        }
        catch (Exception ex)
        {
            return new TlIntegrityCheckResult(
                TlIntegrityState.ReferenceUnavailable,
                $"Référence d’intégrité indisponible : {ex.Message}",
                0,
                0,
                0,
                []);
        }
    }

    private async Task RefreshTmbAfterTransferAsync()
    {
        if (string.Equals(_selectedProduct, "TMB", StringComparison.OrdinalIgnoreCase))
        {
            await RefreshTmbAsync(forceRemoteRefresh: true);
            return;
        }

        _tmbInstalledExecutable = _tmbService.FindInstalledExecutable();
        _tmbInstalledVersion = _tmbService.GetInstalledVersion(_tmbInstalledExecutable);
        _tmbRelease = await _tmbService.GetReleaseAsync(_settingsService.Current.TmbReleaseChannel, forceRefresh: true);
        _tmbIntegrityResult = await _tmbService.VerifyAsync(
            _tmbInstalledExecutable,
            _tmbInstalledVersion,
            _tmbRelease);
    }

    private async Task RefreshTmcAfterTransferAsync()
    {
        if (string.Equals(_selectedProduct, "TMC", StringComparison.OrdinalIgnoreCase))
        {
            await RefreshTmcAsync(forceRemoteRefresh: true);
            return;
        }

        _tmcInstalledExecutable = _tmcService.FindInstalledExecutable();
        _tmcInstalledVersion = _tmcService.GetInstalledVersion(_tmcInstalledExecutable);
        _tmcRelease = await _tmcService.GetReleaseAsync(_settingsService.Current.TmcReleaseChannel, forceRefresh: true);
        _tmcIntegrityResult = await _tmcService.VerifyAsync(
            _tmcInstalledExecutable,
            _tmcInstalledVersion,
            _tmcRelease);
    }

    private void SetBusy(bool busy, string? text = null)
    {
        _uiBusy = busy;
        TlChannelSelector.IsEnabled = !busy && !_globalTransferActive;
        LauncherSelfUpdateButton.IsEnabled = !busy && !_globalTransferActive && !_launcherCheckActive;
        if (busy)
        {
            LaunchButton.IsEnabled = false;
            UpdateButton.IsEnabled = false;
            RepairActionButton.IsEnabled = false;
            UninstallButton.IsEnabled = false;
        }
        else if (_globalTransferActive)
        {
            LaunchButton.IsEnabled = false;
            UpdateButton.IsEnabled = false;
            RepairActionButton.IsEnabled = false;
            UninstallButton.IsEnabled = false;
        }
        else if (string.Equals(_selectedProduct, "TMB", StringComparison.OrdinalIgnoreCase))
        {
            var updateAvailable = _tmbService.IsUpdateAvailable(
                _tmbInstalledVersion,
                _tmbRelease?.Version);
            ApplyTmbLaunchButtonState(updateAvailable);
            RepairActionButton.IsEnabled = true;
            UninstallButton.IsEnabled = _tmbService.IsLauncherManaged(_tmbInstalledExecutable);
        }
        else if (string.Equals(_selectedProduct, "TMC", StringComparison.OrdinalIgnoreCase))
        {
            var updateAvailable = _tmcService.IsUpdateAvailable(
                _tmcInstalledVersion,
                _tmcRelease?.Version);
            ApplyTmcLaunchButtonState(updateAvailable);
            RepairActionButton.IsEnabled = true;
            UninstallButton.IsEnabled = _tmcService.IsLauncherManaged(_tmcInstalledExecutable);
        }
        else
        {
            UpdateButton.IsEnabled = _tlRelease is not null;
            RepairActionButton.IsEnabled = true;
            UninstallButton.IsEnabled = true;
            ApplyLaunchButtonState(_labService.IsUpdateAvailable(_installedVersion, _tlRelease?.Version));
        }

        if (!string.IsNullOrWhiteSpace(text))
            ActivityText.Text = text;
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes <= 0)
            return "—";

        string[] units = ["o", "Ko", "Mo", "Go"];
        var size = (double)bytes;
        var unit = 0;

        while (size >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }

        return $"{size:0.#} {units[unit]}";
    }
}
