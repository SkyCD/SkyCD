namespace SkyCD.Presentation.ViewModels;

public sealed record AddToListInternetSource(
    string DisplayName,
    string? Protocol = null,
    AccountConnectorItemViewModel? Connector = null,
    byte[]? Icon = null)
{
    public bool HasIcon => Icon is { Length: > 0 };
}
