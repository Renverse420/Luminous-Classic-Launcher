using System.ComponentModel;
using WheelWizard.CustomDistributions;
using WheelWizard.Launching;
using WheelWizard.Models.Enums;
using WheelWizard.Native;
using WheelWizard.Settings;
using WheelWizard.Views.Components;

namespace WheelWizard.Views.Shell.ViewModels;

public interface IHomePresentation
{
    void ShowError(OperationError error);
    void OpenSettings();
    void SetCloseGuarded(bool guarded);
}

public sealed class HomeViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly ILauncherProvider _launchers;
    private readonly ICustomDistributionPaths _paths;
    private readonly ICustomDistributionSingletonService _distributions;
    private readonly IDolphinLaunchService _dolphin;
    private readonly ISettingsManager _settings;
    private readonly IHomePresentation _presentation;
    private readonly TimeProvider _time;
    private readonly CancellationTokenSource _lifetime = new();
    private ILauncher _launcher;
    private int _refreshGeneration;
    private string? _repairMessage;
    private string _versionText = string.Empty;
    private bool _disposed;
    private bool _busy;
    private WheelWizardStatus _status = WheelWizardStatus.Loading;

    public HomeViewModel(
        ILauncherProvider launchers,
        ICustomDistributionPaths paths,
        ICustomDistributionSingletonService distributions,
        IDolphinLaunchService dolphin,
        ISettingsManager settings,
        IHomePresentation presentation,
        TimeProvider time
    )
    {
        _launchers = launchers;
        _paths = paths;
        _distributions = distributions;
        _launcher = launchers.GetActiveLauncher();
        _dolphin = dolphin;
        _settings = settings;
        _presentation = presentation;
        _time = time;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? MainActionStarted;
    public WheelWizardStatus Status => _status;
    public bool IsBusy => _busy;
    public bool IsInteractable => !_busy && !_disposed;

    /// <summary>The pack the toggle has selected.</summary>
    public PackDefinition ActivePack => _paths.ActivePack;
    public bool IsClassicActive => ActivePack.Id == PackId.Classic;

    /// <summary>What stops a setup from playing right now, e.g. a Dolphin folder on an unplugged drive; <see langword="null"/> when nothing does.</summary>
    public string? RepairMessage => _repairMessage;
    public bool IsRepairVisible => _repairMessage is not null;
    public bool IsDolphinVisible => true;
    public bool AnimationsEnabled => _settings.Get<bool>(_settings.ENABLE_ANIMATIONS);
    public string GameTitle => _launcher.GameTitle;

    /// <summary>"Beta 142 installed", with the newest beta when there is a newer one.</summary>
    public string VersionText => _versionText;
    public bool IsVersionVisible => !string.IsNullOrEmpty(_versionText);

    public bool CanSwitchPack => IsInteractable;

    public bool CanExecuteMain =>
        IsInteractable
        && _status
            is WheelWizardStatus.NoServerButInstalled
                or WheelWizardStatus.NoDolphin
                or WheelWizardStatus.ConfigNotFinished
                or WheelWizardStatus.NotInstalled
                or WheelWizardStatus.OutOfDate
                or WheelWizardStatus.Ready;
    public bool CanLaunchDolphin =>
        IsInteractable
        && _settings.PathsSetupCorrectly()
        && _status is not (WheelWizardStatus.Loading or WheelWizardStatus.NoDolphin or WheelWizardStatus.NoDolphinExtension);

    public string ButtonText =>
        _status switch
        {
            WheelWizardStatus.NoServer => t("state.no_server"),
            WheelWizardStatus.NoDolphinExtension => t("state.no_dolphin_extension"),
            WheelWizardStatus.NoServerButInstalled => t("action.play_offline"),
            WheelWizardStatus.NoDolphin => "Dolphin not setup",
            WheelWizardStatus.ConfigNotFinished => t("state.config_not_finished"),
            WheelWizardStatus.NotInstalled => t("action.install"),
            WheelWizardStatus.OutOfDate => t("action.update"),
            WheelWizardStatus.Ready => t("action.play"),
            _ => t("state.loading"),
        };

    public ActionButtonTone ButtonTone =>
        _status switch
        {
            WheelWizardStatus.NoServer or WheelWizardStatus.NoDolphinExtension => ActionButtonTone.Danger,
            WheelWizardStatus.Ready => ActionButtonTone.Brand,
            WheelWizardStatus.Loading => ActionButtonTone.Secondary,
            _ => ActionButtonTone.Primary,
        };

    public bool IsLoading => IsBusy || Status == WheelWizardStatus.Loading;

    public string IconName =>
        _status switch
        {
            WheelWizardStatus.NoServer or WheelWizardStatus.NoDolphinExtension => "RoadError",
            WheelWizardStatus.NoServerButInstalled or WheelWizardStatus.Ready => "Play",
            WheelWizardStatus.NoDolphin or WheelWizardStatus.ConfigNotFinished => "Settings",
            WheelWizardStatus.NotInstalled or WheelWizardStatus.OutOfDate => "Download",
            _ => string.Empty,
        };

    /// <summary>Switches Home to the other pack (the toggle).</summary>
    public async Task SelectPackAsync(PackDefinition pack)
    {
        if (_disposed || _busy || pack.Id == ActivePack.Id)
            return;
        _settings.Set(_settings.ACTIVE_PACK, pack.Key);
        _launcher = _launchers.GetLauncher(pack);
        _versionText = string.Empty;
        await RefreshAsync();
    }

    public async Task RefreshAsync()
    {
        if (_disposed)
            return;
        var generation = ++_refreshGeneration;
        _status = WheelWizardStatus.Loading;
        NotifyStateChanged();
        WheelWizardStatus status;
        var pack = ActivePack;
        try
        {
            status = await _launcher.GetCurrentStatus();
        }
        catch (Exception ex)
        {
            status = WheelWizardStatus.NoServer;
            if (!_disposed && generation == _refreshGeneration)
                _presentation.ShowError(new OperationError { Message = "Failed to check game status.", Exception = ex });
        }
        var repairMessage = status is WheelWizardStatus.NoDolphin or WheelWizardStatus.ConfigNotFinished
            ? await Task.Run(GetRepairMessage)
            : null;
        var versionText = await DescribeVersionAsync(pack, status);
        if (_disposed || generation != _refreshGeneration)
            return;
        _status = status;
        _repairMessage = repairMessage;
        _versionText = versionText;
        NotifyStateChanged();
    }

    private async Task<string> DescribeVersionAsync(PackDefinition pack, WheelWizardStatus status)
    {
        var text = await DescribeInstalledAsync(pack, status);
        // The Play button starts the native build instead of Dolphin
        return text.Length > 0 && _launcher is PackLauncher { PlaysNative: true } ? $"{text} · {NativePlay.Name}" : text;
    }

    private async Task<string> DescribeInstalledAsync(PackDefinition pack, WheelWizardStatus status)
    {
        try
        {
            var distribution = _distributions.Get(pack);
            var installed = distribution.InstalledVersion;
            if (status == WheelWizardStatus.OutOfDate && await distribution.GetNewestReleaseAsync() is { } newest)
                return $"{distribution.InstalledName ?? "?"} installed · {pack.BetaWord} {newest.Number} is out";
            if (installed is not null)
                return status == WheelWizardStatus.NoServerButInstalled
                    ? $"{distribution.InstalledName} installed"
                    : $"{distribution.InstalledName} · newest";
            if (status == WheelWizardStatus.NotInstalled && await distribution.GetNewestReleaseAsync() is { } release)
                return $"{pack.BetaWord} {release.Number} available";
        }
        catch
        {
            // Only a hint under the title; never breaks Home.
        }

        return string.Empty;
    }

    public void OpenSettings() => _presentation.OpenSettings();

    private string? GetRepairMessage()
    {
        try
        {
            var report = _settings.ValidateCorePathSettings();
            if (report is not { IsSuccess: true })
                return null;
            var codes = report.Value.Issues.Select(issue => issue.Code).ToHashSet();
            // A missing Dolphin usually takes its user folder with it, so that is the one to name.
            if (codes.Contains(SettingsValidationCode.InvalidDolphinLocation))
                return t("onboarding.repair_dolphin");
            if (codes.Contains(SettingsValidationCode.InvalidUserFolderPath))
                return t("onboarding.repair_user_folder");
            if (codes.Contains(SettingsValidationCode.InvalidGameLocation))
                return t("onboarding.repair_game");
            return null;
        }
        catch
        {
            // The banner only explains the Settings button; it must never break Home.
            return null;
        }
    }

    public async Task ExecuteMainAsync()
    {
        if (!CanExecuteMain)
            return;
        var action = _status;
        var setup = action is WheelWizardStatus.NotInstalled or WheelWizardStatus.OutOfDate;
        await RunActionAsync(
            async () =>
            {
                MainActionStarted?.Invoke(this, EventArgs.Empty);
                if (action is WheelWizardStatus.NoDolphin or WheelWizardStatus.ConfigNotFinished)
                {
                    _presentation.OpenSettings();
                    return Ok();
                }
                return action switch
                {
                    WheelWizardStatus.NotInstalled => await _launcher.Install(),
                    WheelWizardStatus.OutOfDate => await _launcher.Update(),
                    _ => await _launcher.Launch(),
                };
            },
            setup
        );
    }

    // Dolphin owns its preflight choices and launch-error dialogs; only unexpected exceptions need Home's error handling.
    public Task LaunchDolphinAsync() =>
        CanLaunchDolphin ? RunActionAsync(() => _dolphin.LaunchDolphin(), setup: false, showResultErrors: false) : Task.CompletedTask;

    private async Task RunActionAsync(Func<Task<OperationResult>> action, bool setup, bool showResultErrors = true)
    {
        _busy = true;
        ++_refreshGeneration;
        NotifyStateChanged();
        var started = _time.GetTimestamp();
        try
        {
            if (setup)
                _presentation.SetCloseGuarded(true);
            var result = await action();
            if (showResultErrors && result.IsFailure && !_disposed)
                _presentation.ShowError(result.Error);
        }
        catch (Exception ex)
        {
            if (!_disposed)
                _presentation.ShowError(new OperationError { Message = "The requested game operation failed.", Exception = ex });
        }
        finally
        {
            if (setup)
                _presentation.SetCloseGuarded(false);
            var remaining = TimeSpan.FromSeconds(2) - _time.GetElapsedTime(started);
            try
            {
                if (remaining > TimeSpan.Zero && !_disposed)
                    await Task.Delay(remaining, _time, _lifetime.Token);
            }
            catch (OperationCanceledException) when (_disposed) { }
            _busy = false;
            if (!_disposed)
                await RefreshAsync();
        }
    }

    private void NotifyStateChanged() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        ++_refreshGeneration;
        _lifetime.Cancel();
        _lifetime.Dispose();
    }
}
