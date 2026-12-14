using System;
using System.Collections.Generic;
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
    private RuntimeInstallationRow? systemRow;
    private RuntimeInstallationRow? localRow;

    public IReadOnlyList<RuntimeInstallationRow> Installations { get; private set; } = [];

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
    private bool LocalSelected => status?.Local is not null && (status.PreferLocal || status.System is null);
    private bool SystemSelected => HasSystem && !LocalSelected;
    private bool HasSystem => status?.System is not null;
    private bool HasInstallation => HasManaged || HasSystem;
    public bool IsMissing => status is not null && !HasInstallation;
    public bool HasManaged => status?.Local is not null;
    public bool HasError => Error is not null;
    public bool InUse => status?.PluginIds.Length > 0;
    public string? RequiredBy => InUse
        ? LocalizationService.Current.Format(AppUiKeys.RuntimeUsedBy, string.Join(", ", status!.PluginIds))
        : null;

    private string LocalVersion => FormatVersions(status?.Local, status?.LocalManagerVersion);
    private string SystemVersion => FormatVersions(status?.System, status?.SystemManagerVersion);
    private string? LocalPath => status?.Local?.ExecutablePath;
    private string? SystemPath => status?.System?.ExecutablePath;

    private string FormatVersions(RuntimeInstallation? installation, Version? manager)
    {
        if (installation is null) return string.Empty;
        var managerName = IsNode ? "npm" : "uv";
        return manager is null ? $"{installation.Version}" : $"{installation.Version} · {managerName} {manager}";
    }

    public Func<Task<bool>>? ConfirmRemoveAsync { get; set; }

    internal Task RefreshAsync() => RunAsync(_ => Task.CompletedTask, CancellationToken.None);

    private bool CanInstallOrUpdate() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanInstallOrUpdate), IncludeCancelCommand = true)]
    private Task InstallOrUpdateAsync(CancellationToken cancellationToken) =>
        RunAsync(token => RuntimeService.InstallOrUpdateAsync(kind, token), cancellationToken);

    private bool CanRemove() => !IsBusy && HasManaged && !InUse;
    private bool CanUseLocal() => !IsBusy && HasManaged;
    private bool CanUseSystem() => !IsBusy && HasSystem;

    [RelayCommand(CanExecute = nameof(CanUseLocal))]
    private Task UseLocalAsync(CancellationToken cancellationToken) =>
        LocalSelected ? Task.CompletedTask :
            RunAsync(token => RuntimeService.SetPreferredSourceAsync(kind, true, token), cancellationToken);

    [RelayCommand(CanExecute = nameof(CanUseSystem))]
    private Task UseSystemAsync(CancellationToken cancellationToken) =>
        SystemSelected ? Task.CompletedTask :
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
                var hadSystem = HasSystem;
                var hadLocal = HasManaged;
                status = await RuntimeService.InspectAsync(kind, CancellationToken.None);
                var system = systemRow ??= new RuntimeInstallationRow(this, false);
                var local = localRow ??= new RuntimeInstallationRow(this, true);
                system.Version = SystemVersion;
                system.Path = SystemPath;
                system.IsActive = SystemSelected;
                local.Version = LocalVersion;
                local.Path = LocalPath;
                local.IsActive = LocalSelected;
                if (hadSystem != HasSystem || hadLocal != HasManaged)
                {
                    Installations = (HasSystem, HasManaged) switch
                    {
                        (true, true) => [system, local],
                        (true, false) => [system],
                        (false, true) => [local],
                        _ => []
                    };
                    OnPropertyChanged(nameof(Installations));
                }
                OnPropertyChanged(nameof(HasManaged));
                OnPropertyChanged(nameof(IsMissing));
                OnPropertyChanged(nameof(InUse));
                OnPropertyChanged(nameof(RequiredBy));
            }
            catch (Exception exception)
            {
                Error ??= exception.Message;
            }

            IsBusy = false;
        }
    }
}
