using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.MediaCache;
using SkyCD.SDK.Properties;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels;

public sealed partial class DescriptionViewModel : ObservableObject
{
    private readonly CatalogMetadataWorkflow? metadata;
    private readonly string entryId;
    private readonly string? catalogDescription;
    private string? cachedDescription;

    public DescriptionViewModel(string? catalogDescription, CatalogMetadataWorkflow? metadata, string entryId)
    {
        this.catalogDescription = string.IsNullOrWhiteSpace(catalogDescription) ? null : catalogDescription;
        this.metadata = metadata;
        this.entryId = entryId;
        Reload();
        LocalizationObserver.Observe(this, static vm => vm.NotifyDescriptionChanged());
    }

    public event Action<string>? CopyRequested;

    [ObservableProperty] private bool isBusy;

    [ObservableProperty] private string? errorText;

    public bool HasDescription => catalogDescription is not null || cachedDescription is not null;
    public string DescriptionText => catalogDescription ?? cachedDescription ?? string.Empty;
    public bool CanGenerate => CanShowGenerate && !IsBusy;
    public bool CanCopy => HasDescription;
    public bool CanClear => CanShowClear && !IsBusy;
    public bool CanShowGenerate => catalogDescription is null && metadata?.CanRequestField(KnownPropertyKeys.Description) == true;
    public bool CanShowClear => catalogDescription is null &&
        metadata?.CanClearField(entryId, KnownPropertyKeys.Description) == true;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorText);

    public string GenerateButtonText => LocalizationService.Current.Get(
        cachedDescription is null ? AppUiKeys.Generate : AppUiKeys.Regenerate);

    public string SourceText => catalogDescription is not null
        ? LocalizationService.Current.Get(AppUiKeys.DescriptionCatalogSource)
        : cachedDescription is not null ? LocalizationService.Current.Get(AppUiKeys.DescriptionMetadataSource) : string.Empty;

    public string StateText => HasDescription
        ? string.Empty : LocalizationService.Current.Get(AppUiKeys.DescriptionEmpty);

    [RelayCommand]
    private async Task GenerateAsync()
    {
        if (!CanGenerate)
            return;

        IsBusy = true;
        ErrorText = null;
        try
        {
            var saved = await metadata!.EnrichAsync(entryId, CancellationToken.None,
                requestedField: KnownPropertyKeys.Description, includeOptIn: true);
            if (!saved)
                ErrorText = LocalizationService.Current.Get(TextKeys.DescriptionMissingResult);
            Reload();
        }
        catch (Exception exception)
        {
            ErrorText = LocalizationService.Current.Format(
                TextKeys.DescriptionGenerateFailed, PresentationExceptionText.Describe(exception));
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Clear()
    {
        if (!CanClear)
            return;

        metadata!.ClearField(entryId, KnownPropertyKeys.Description);
        ErrorText = null;
        Reload();
    }

    [RelayCommand]
    private void Copy()
    {
        if (CanCopy)
            CopyRequested?.Invoke(DescriptionText);
    }

    public void Reload()
    {
        cachedDescription = metadata?.ReadField(entryId, KnownPropertyKeys.Description);
        NotifyDescriptionChanged();
    }

    partial void OnIsBusyChanged(bool value) => NotifyDescriptionChanged();

    partial void OnErrorTextChanged(string? value) => OnPropertyChanged(nameof(HasError));

    private void NotifyDescriptionChanged()
    {
        OnPropertyChanged(nameof(HasDescription));
        OnPropertyChanged(nameof(DescriptionText));
        OnPropertyChanged(nameof(CanGenerate));
        OnPropertyChanged(nameof(CanCopy));
        OnPropertyChanged(nameof(CanClear));
        OnPropertyChanged(nameof(CanShowGenerate));
        OnPropertyChanged(nameof(CanShowClear));
        OnPropertyChanged(nameof(GenerateButtonText));
        OnPropertyChanged(nameof(SourceText));
        OnPropertyChanged(nameof(StateText));
    }
}
