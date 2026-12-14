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
    private const int SystemRowsPerPage = VisibleRows - 1;
    private List<RuntimeInstallationRow> systemRows = [];
    private int pageIndex;
    private RuntimeInstallationRow? localRow;
    private RuntimeInstallationRow[]? emptyRows;

    private RuntimeInstallationRow LocalRow => localRow ??= new RuntimeInstallationRow(this, true);

    public IReadOnlyList<RuntimeInstallationRow> Installations
    {
        get
        {
            emptyRows ??= Enumerable.Range(0, SystemRowsPerPage)
                .Select(_ => new RuntimeInstallationRow(this, false, isPlaceholder: true)).ToArray();
            var page = systemRows.Skip(pageIndex * SystemRowsPerPage).Take(SystemRowsPerPage).ToArray();
            return [.. page, LocalRow, .. emptyRows.Take(SystemRowsPerPage - page.Length)];
        }
    }

    private int PageCount => Math.Max(1, (systemRows.Count + SystemRowsPerPage - 1) / SystemRowsPerPage);
    public bool HasMultiplePages => PageCount > 1;
    public string PageLabel => LocalizationService.Current.Format(AppUiKeys.RuntimePagePosition, pageIndex + 1, PageCount);

    private bool CanPreviousPage() => pageIndex > 0;
    private bool CanNextPage() => pageIndex + 1 < PageCount;

    [RelayCommand(CanExecute = nameof(CanPreviousPage))]
    private void PreviousPage()
    {
        pageIndex--;
        NotifyPageChanged();
    }

    [RelayCommand(CanExecute = nameof(CanNextPage))]
    private void NextPage()
    {
        pageIndex++;
        NotifyPageChanged();
    }

    private void NotifyPageChanged()
    {
        OnPropertyChanged(nameof(Installations));
        OnPropertyChanged(nameof(PageLabel));
        OnPropertyChanged(nameof(HasMultiplePages));
        PreviousPageCommand.NotifyCanExecuteChanged();
        NextPageCommand.NotifyCanExecuteChanged();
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
    private bool LocalSelected => localRequested || status?.Local is not null && (status.PreferLocal || status.SystemInstallations.Count == 0);
    public bool HasManaged => status?.Local is not null;
    public bool HasError => Error is not null;
    public bool InUse => status?.PluginIds.Length > 0;
    public string? RequiredBy => InUse
        ? LocalizationService.Current.Format(AppUiKeys.RuntimeUsedBy, string.Join(", ", status!.PluginIds))
        : null;

    private string LocalVersion => FormatVersions(status?.Local, status?.LocalManagerVersion);
    private string? LocalPath => status?.Local?.ExecutablePath;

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
    private bool CanUseSystem(string? path) => !IsBusy && path is not null && systemRows.Any(row => row.Path == path);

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
    private Task UseSystemAsync(string? path, CancellationToken cancellationToken)
    {
        if (path is null || !LocalSelected && status?.ActiveSystemPath == path) return Task.CompletedTask;
        localRequested = false;
        LocalRow.ValidationMessage = null;
        return RunAsync(token => RuntimeService.SetPreferredSystemAsync(kind, path, token), cancellationToken);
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

    private void RefreshSystemRows(IReadOnlyList<RuntimeSystemInstallation> installations)
    {
        var existing = systemRows.ToDictionary(row => row.Path!, StringComparer.Ordinal);
        var updated = new List<RuntimeInstallationRow>();
        foreach (var system in installations)
        {
            var installation = system.Installation;
            if (!existing.TryGetValue(installation.ExecutablePath, out var row))
                row = new RuntimeInstallationRow(this, false) { Path = installation.ExecutablePath };
            row.Version = FormatVersions(installation, system.ManagerVersion);
            updated.Add(row);
        }

        if (systemRows.SequenceEqual(updated)) return;
        systemRows = updated;
        pageIndex = Math.Min(pageIndex, PageCount - 1);
        NotifyPageChanged();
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
                status = await RuntimeService.InspectAsync(kind, CancellationToken.None);
                RefreshSystemRows(status.SystemInstallations);
                LocalRow.Version = LocalVersion;
                LocalRow.ShowLocalActions = HasManaged;
                if (HasManaged)
                {
                    localRequested = false;
                    LocalRow.ValidationMessage = null;
                }
                LocalRow.Path = LocalPath;
                OnPropertyChanged(nameof(HasManaged));
                OnPropertyChanged(nameof(InUse));
                OnPropertyChanged(nameof(RequiredBy));
            }
            catch (Exception exception)
            {
                Error ??= exception.Message;
            }

            foreach (var row in systemRows)
                row.RefreshSelection(!LocalSelected && row.Path == status?.ActiveSystemPath);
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
