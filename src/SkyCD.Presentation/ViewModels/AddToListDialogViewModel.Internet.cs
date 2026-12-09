using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels;

public partial class AddToListDialogViewModel
{
    private IReadOnlyList<AddToListInternetSource> LiveInternetSources { get; }
    private AddToListInternetSource? selectedAccountSource;
    private AddToListInternetSource? selectedLiveInternetSource;

    public IReadOnlyList<AddToListInternetSource> InternetSources { get; private set; }
    public bool HasInternetSources => InternetSources.Count > 0;

    public IEnumerable<IGrouping<string, AddToListInternetSource>> InternetSourceGroups => InternetSources
        .GroupBy(source => source.LiveSource is not null
            ? UiKeys.InternetSourceNetworkProtocols
            : source.Connector?.ProviderId?.ToLowerInvariant() switch
            {
                "jetbrains" or "microsoft365" => UiKeys.InternetSourceSoftwareShops,
                "steam" or "gog" or "epic" or "epicgames" => UiKeys.InternetSourceGameShops,
                _ => UiKeys.InternetSourceOtherAccounts
            })
        .OrderBy(group => group.Key switch
        {
            UiKeys.InternetSourceNetworkProtocols => 0,
            UiKeys.InternetSourceSoftwareShops => 1,
            UiKeys.InternetSourceGameShops => 2,
            _ => 3
        });


    public AddToListInternetSource? SelectedInternetSource
    {
        get => IsLiveInternetSource ? selectedLiveInternetSource : IsSourceFromAccount ? selectedAccountSource : null;
        set
        {
            if (value is null || value == SelectedInternetSource)
            {
                return;
            }

            selectedAccountSource = value.Connector is null ? null : value;
            selectedLiveInternetSource = value.LiveSource is null ? null : value;
            if (value.LiveSource is not null)
            {
                if (IsLiveInternetSource)
                {
                    RefreshLiveInternetSetup();
                }
                else
                {
                    SourceMode = AddToListSourceMode.LiveInternet;
                }
            }
            else
            {
                SourceMode = AddToListSourceMode.FromAccount;
                if (!IsMagixSource && CanTargetSelectedFolder)
                {
                    TargetPlacement = AddToListTargetPlacement.SelectedFolder;
                }
            }

            OnPropertyChanged();
            OnPropertyChanged(nameof(VisibleAccountConnectors));
            OnPropertyChanged(nameof(IsMagixSource));
            OnPropertyChanged(nameof(IsDestinationSectionVisible));
            ApplyAccountChoices(accountChoices);
        }
    }

    private AddToListSourceMode PreferredInternetSourceMode()
    {
        if (selectedLiveInternetSource is not null)
        {
            return AddToListSourceMode.LiveInternet;
        }

        if (selectedAccountSource is not null)
        {
            return AddToListSourceMode.FromAccount;
        }

        if (LiveInternetSources.FirstOrDefault() is { } source)
        {
            selectedLiveInternetSource = source;
            return AddToListSourceMode.LiveInternet;
        }

        return InternetSources.Count == 0 ? AddToListSourceMode.Internet : AddToListSourceMode.FromAccount;
    }

    public string? SelectedInternetAccountId => SelectedInternetSource?.Connector?.ProviderId;

    public void RestoreInternetProtocol(string? protocol)
    {
        if (protocol is not null && LiveInternetSources.FirstOrDefault(source => source.FolderType == protocol) is { } live)
        {
            selectedLiveInternetSource = live;
            return;
        }

    }

    public void RestoreInternetAccount(string? providerId)
    {
        if (providerId is null || InternetSources.FirstOrDefault(source =>
                source.Connector?.ProviderId == providerId) is not { } account)
        {
            return;
        }

        if (IsInternetSourceSection)
        {
            SelectedInternetSource = account;
        }
        else
        {
            selectedAccountSource = account;
        }
    }

    public IEnumerable<AccountConnectorItemViewModel> VisibleAccountConnectors =>
        selectedAccountSource?.Connector is { } connector ? [connector] : AvailableAccountConnectors;

    public bool IsMagixSource => IsSourceFromAccount &&
        string.Equals(selectedAccountSource?.Connector?.ProviderId, "magix", StringComparison.OrdinalIgnoreCase);

}
