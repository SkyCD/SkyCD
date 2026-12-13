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
    private readonly ExternalRuntimeService runtimes = ExternalRuntimeService.Instance;
    private RuntimeInstallation? managed;
    private RuntimeInstallation? system;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(InstallOrUpdateCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand))]
    private bool isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? error;

    public string Name { get; } = name;
    public string? Path => (managed ?? system)?.ExecutablePath;
    public bool HasManaged => managed is not null;
    public bool HasError => Error is not null;

    public string Status => LocalizationService.Current.Get(managed is not null
        ? AppUiKeys.RuntimeManaged
        : system is not null ? AppUiKeys.RuntimeSystem : AppUiKeys.RuntimeMissing);

    public string? Version => (managed ?? system)?.Version.ToString();

    public string InstallLabel => LocalizationService.Current.Get(HasManaged
        ? AppUiKeys.RuntimeUpdate : AppUiKeys.RuntimeInstall);

    public Func<Task<bool>>? ConfirmRemoveAsync { get; set; }

    internal Task RefreshAsync() => RunAsync(_ => Task.CompletedTask, CancellationToken.None);

    private bool CanInstallOrUpdate() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanInstallOrUpdate), IncludeCancelCommand = true)]
    private Task InstallOrUpdateAsync(CancellationToken cancellationToken) =>
        RunAsync(token => runtimes.InstallOrUpdateAsync(kind, token), cancellationToken);

    private bool CanRemove() => !IsBusy && HasManaged;

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private async Task RemoveAsync(CancellationToken cancellationToken)
    {
        if (ConfirmRemoveAsync is not null && await ConfirmRemoveAsync())
            await RunAsync(token => runtimes.RemoveAsync(kind, token), cancellationToken);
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
                (managed, system) = await runtimes.InspectAsync(kind, CancellationToken.None);
                OnPropertyChanged(nameof(HasManaged));
                OnPropertyChanged(nameof(Status));
                OnPropertyChanged(nameof(Version));
                OnPropertyChanged(nameof(Path));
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
