using System.Collections.Generic;
using System.Linq;

namespace SkyCD.Presentation.ViewModels;

public partial class AddToListDialogViewModel
{
    private AddToListInternetSource? selectedLiveInternetSource;

    public IReadOnlyList<AddToListInternetSource> InternetSources { get; }
    public bool HasInternetSources => InternetSources.Count > 0;

    public AddToListInternetSource? SelectedInternetSource
    {
        get => IsSourceInternet ? selectedLiveInternetSource : null;
        set
        {
            if (value is null || value == SelectedInternetSource)
            {
                return;
            }

            selectedLiveInternetSource = value;
            if (IsSourceInternet)
            {
                RefreshLiveInternetSetup();
                OnPropertyChanged();
            }
            else
            {
                SourceMode = AddToListSourceMode.Internet;
            }
        }
    }

    public void RestoreInternetProtocol(string? protocol)
    {
        if (protocol is not null && InternetSources.FirstOrDefault(source => source.FolderType == protocol) is { } source)
        {
            selectedLiveInternetSource = source;
        }
    }
}
