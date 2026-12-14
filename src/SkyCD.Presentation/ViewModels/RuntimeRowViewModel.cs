using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Plugin.Runtime.ExternalRuntimes;
using SkyCD.Presentation.Localization;
using SkyCD.SDK.Services;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels;

public partial class RuntimeRowViewModel(RuntimeKind kind, string name) : ObservableObject
{
    internal ExternalRuntimeService RuntimeService { get; set; } = ExternalRuntimeService.Instance;
    private RuntimeStatus? status;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(InstallOrUpdateCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand))]
    [NotifyCanExecuteChangedFor(nameof(UseLocalCommand))]
    [NotifyCanExecuteChangedFor(nameof(UseSystemCommand))]
    private bool isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? error;

    public string Name { get; } = name;
    public bool IsNode => kind == RuntimeKind.NodeJs;
    public bool LocalSelected => status?.Local is not null && (status.PreferLocal || status.System is null);
    public string? LocalPath => status?.Local?.ExecutablePath;
    public string? SystemPath => status?.System?.ExecutablePath;
    public bool HasSystem => status?.System is not null;
    public bool HasInstallation => HasManaged || HasSystem;
    public string? SourceLabel => status is null ? null : LocalizationService.Current.Get(
        LocalSelected ? AppUiKeys.RuntimeActiveLocal : HasSystem ? AppUiKeys.RuntimeActiveSystem : AppUiKeys.RuntimeMissing);
    public bool HasManaged => status?.Local is not null;
    public bool HasBoth => status is { Local: not null, System: not null };
    public bool HasError => Error is not null;
    public bool InUse => status?.PluginIds.Length > 0;
    public string? RequiredBy => InUse
        ? LocalizationService.Current.Format(AppUiKeys.RuntimeUsedBy, string.Join(", ", status!.PluginIds))
        : null;

    public string Heading => LocalSelected
        ? FormatVersions(status?.Local, status?.LocalManagerVersion)
        : FormatVersions(status?.System, status?.SystemManagerVersion);

    public string LocalLabel => LocalizationService.Current.Format(AppUiKeys.RuntimeLocal,
        FormatVersions(status?.Local, status?.LocalManagerVersion));

    public string SystemLabel => LocalizationService.Current.Format(AppUiKeys.RuntimeSystem,
        FormatVersions(status?.System, status?.SystemManagerVersion));

    public string InstallLabel => LocalizationService.Current.Get(HasManaged
        ? AppUiKeys.RuntimeUpdate : AppUiKeys.RuntimeInstall);

    private string FormatVersions(RuntimeInstallation? installation, Version? manager)
    {
        if (installation is null) return Name;
        var runtimeName = IsNode ? "Node.js" : "Python";
        var managerName = IsNode ? "npm" : "uv";
        return $"{runtimeName} (v{installation.Version}) + {managerName}" + (manager is null ? "" : $" (v{manager})");
    }

    public Func<Task<bool>>? ConfirmRemoveAsync { get; set; }

    internal Task RefreshAsync() => RunAsync(_ => Task.CompletedTask, CancellationToken.None);

    private bool CanInstallOrUpdate() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanInstallOrUpdate), IncludeCancelCommand = true)]
    private Task InstallOrUpdateAsync(CancellationToken cancellationToken) =>
        RunAsync(token => RuntimeService.InstallOrUpdateAsync(kind, token), cancellationToken);

    private bool CanRemove() => !IsBusy && HasManaged && !InUse;
    private bool CanUseLocal() => !IsBusy && HasBoth && !LocalSelected;
    private bool CanUseSystem() => !IsBusy && HasBoth && LocalSelected;

    [RelayCommand(CanExecute = nameof(CanUseLocal))]
    private Task UseLocalAsync(CancellationToken cancellationToken) =>
        RunAsync(token => RuntimeService.SetPreferredSourceAsync(kind, true, token), cancellationToken);

    [RelayCommand(CanExecute = nameof(CanUseSystem))]
    private Task UseSystemAsync(CancellationToken cancellationToken) =>
        RunAsync(token => RuntimeService.SetPreferredSourceAsync(kind, false, token), cancellationToken);

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private async Task RemoveAsync(CancellationToken cancellationToken)
    {
        if (ConfirmRemoveAsync is not null && await ConfirmRemoveAsync())
            await RunAsync(token => RuntimeService.RemoveAsync(kind, token), cancellationToken);
    }

    private async Task RunAsync(Func<CancellationToken, Task> action, CancellationToken cancellationToken)
    {
        if (IsBusy) return;
        IsBusy = true;
        Error = null;
        try
        {
            await action(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            Error = exception.Message;
        }
        finally
        {
            try
            {
                status = await RuntimeService.InspectAsync(kind, CancellationToken.None);
                OnPropertyChanged(nameof(HasManaged));
                OnPropertyChanged(nameof(HasBoth));
                OnPropertyChanged(nameof(HasSystem));
                OnPropertyChanged(nameof(HasInstallation));
                OnPropertyChanged(nameof(LocalSelected));
                OnPropertyChanged(nameof(SourceLabel));
                OnPropertyChanged(nameof(InUse));
                OnPropertyChanged(nameof(RequiredBy));
                OnPropertyChanged(nameof(Heading));
                OnPropertyChanged(nameof(LocalLabel));
                OnPropertyChanged(nameof(SystemLabel));
                OnPropertyChanged(nameof(LocalPath));
                OnPropertyChanged(nameof(SystemPath));
                OnPropertyChanged(nameof(InstallLabel));
            }
            catch (Exception exception)
            {
                Error ??= exception.Message;
            }

            IsBusy = false;
        }
    }
}
