using System;
using System.Collections.Generic;
using System.Linq;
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
    private const int VisibleRows = 5;
    private RuntimeStatus? status;
    private bool localRequested;
    private RuntimeInstallationRow? systemRow;
    private RuntimeInstallationRow? localRow;

    private RuntimeInstallationRow SystemRow => systemRow ??= new RuntimeInstallationRow(this, false);
    private RuntimeInstallationRow LocalRow => localRow ??= new RuntimeInstallationRow(this, true);

    private RuntimeInstallationRow[]? emptyRows;

    public IReadOnlyList<RuntimeInstallationRow> Installations
    {
        get
        {
            emptyRows ??= Enumerable.Range(0, VisibleRows - 1)
                .Select(_ => new RuntimeInstallationRow(this, false, isPlaceholder: true)).ToArray();
            return HasSystem
                ? [SystemRow, LocalRow, .. emptyRows.Take(VisibleRows - 2)]
                : [LocalRow, .. emptyRows];
        }
    }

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
    private bool LocalSelected => localRequested || status?.Local is not null && (status.PreferLocal || status.System is null);
    private bool SystemSelected => HasSystem && !LocalSelected;
    private bool HasSystem => status?.System is not null;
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
    public Func<string, Task>? ShowInstallFailureAsync { get; set; }

    internal Task RefreshAsync() => RunAsync(_ => Task.CompletedTask, CancellationToken.None);

    private bool CanInstallOrUpdate() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanInstallOrUpdate))]
    private Task InstallOrUpdateAsync(CancellationToken cancellationToken) =>
        RunAsync(token => RuntimeService.InstallOrUpdateAsync(kind, token), cancellationToken,
            reportInstallFailure: true);

    private bool CanRemove() => !IsBusy && HasManaged && !InUse;
    private bool CanUseLocal() => !IsBusy;
    private bool CanUseSystem() => !IsBusy && HasSystem;

    [RelayCommand(CanExecute = nameof(CanUseLocal))]
    private Task UseLocalAsync(CancellationToken cancellationToken)
    {
        if (LocalSelected && HasManaged) return Task.CompletedTask;
        localRequested = !HasManaged;
        LocalRow.ValidationMessage = null;
        return RunAsync(token => RuntimeService.SetPreferredSourceAsync(kind, true, token), cancellationToken,
            installingLocal: !HasManaged, reportInstallFailure: !HasManaged);
    }

    [RelayCommand(CanExecute = nameof(CanUseSystem))]
    private Task UseSystemAsync(CancellationToken cancellationToken)
    {
        if (SystemSelected) return Task.CompletedTask;
        localRequested = false;
        LocalRow.ValidationMessage = null;
        return RunAsync(token => RuntimeService.SetPreferredSourceAsync(kind, false, token), cancellationToken);
    }

    internal bool ValidateSelection()
    {
        if (!LocalSelected || HasManaged) return true;
        LocalRow.ValidationMessage ??= LocalizationService.Current.Get(AppUiKeys.RuntimeSelectionRequiresInstall);
        return false;
    }

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private async Task RemoveAsync(CancellationToken cancellationToken)
    {
        if (ConfirmRemoveAsync is not null && await ConfirmRemoveAsync())
            await RunAsync(token => RuntimeService.RemoveAsync(kind, token), cancellationToken);
    }

    private async Task RunAsync(Func<CancellationToken, Task> action, CancellationToken cancellationToken,
        bool installingLocal = false, bool reportInstallFailure = false)
    {
        if (IsBusy) return;
        string? installFailure = null;
        IsBusy = true;
        LocalRow.ShowInstallProgress = installingLocal;
        if (reportInstallFailure) LocalRow.ValidationMessage = null;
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
            if (reportInstallFailure) installFailure = exception.Message;
            else Error = exception.Message;
        }
        finally
        {
            try
            {
                var hadSystem = HasSystem;
                status = await RuntimeService.InspectAsync(kind, CancellationToken.None);
                SystemRow.Version = SystemVersion;
                SystemRow.Path = SystemPath;
                LocalRow.Version = LocalVersion;
                LocalRow.ShowLocalActions = HasManaged;
                if (HasManaged)
                {
                    localRequested = false;
                    LocalRow.ValidationMessage = null;
                }
                LocalRow.Path = LocalPath;
                if (hadSystem != HasSystem) OnPropertyChanged(nameof(Installations));
                OnPropertyChanged(nameof(HasManaged));
                OnPropertyChanged(nameof(InUse));
                OnPropertyChanged(nameof(RequiredBy));
            }
            catch (Exception exception)
            {
                Error ??= exception.Message;
            }

            SystemRow.RefreshSelection(SystemSelected);
            LocalRow.RefreshSelection(LocalSelected);
            LocalRow.ShowInstallProgress = false;
            IsBusy = false;
        }

        if (installFailure is null) return;
        LocalRow.ValidationMessage = LocalizationService.Current.Format(AppUiKeys.RuntimeInstallFailed, Name, installFailure);
        if (ShowInstallFailureAsync is { } showFailure) await showFailure(installFailure);
        else Error ??= installFailure;
    }
}
