using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SkyCD.Plugin.Runtime.ExternalRuntimes;
using SkyCD.Runtime.Environments.Providers.NodeJs;
using SkyCD.Runtime.Environments.Providers.Python;

namespace SkyCD.Presentation.ViewModels;

public partial class OptionsDialogViewModel
{
    private const string RuntimesCategoryId = "runtimes";
    private HashSet<Type> requiredRuntimes = [];
    private ExternalRuntimeService? runtimeService;

    public bool ShowRuntimesSection => CurrentCategory.Id == RuntimesCategoryId && IsCurrentCategoryVisibleInSearch;

    public IReadOnlyList<RuntimeRowViewModel> RuntimeRows { get; private set; } = CreateRuntimeRows(ExternalRuntimeService.Instance);

    public IReadOnlyList<RuntimeRowViewModel> VisibleRuntimeRows { get; private set; } = [];

    private static IReadOnlyList<RuntimeRowViewModel> CreateRuntimeRows(ExternalRuntimeService service) =>
        service.SupportedProviderTypes.Select(providerType =>
        {
            var (name, manager) = providerType == typeof(NodeJsRuntimeProvider) ? ("Node.js", "npm")
                : providerType == typeof(PythonRuntimeProvider) ? ("Python", "uv")
                : (service.GetProviderId(providerType), null);
            return new RuntimeRowViewModel(providerType, name, manager) { RuntimeService = service };
        }).ToArray();

    public void SetRuntimeService(ExternalRuntimeService service)
    {
        runtimeService = service;
        RuntimeRows = CreateRuntimeRows(service);
        foreach (var row in RuntimeRows) row.UsageChanged = RefreshRuntimeVisibility;
        OnPropertyChanged(nameof(RuntimeRows));
        RefreshRuntimeVisibility();
    }

    public void SetRuntimeRequirements(IEnumerable<Type> providerTypes)
    {
        requiredRuntimes = providerTypes.ToHashSet();
        RefreshRuntimeVisibility();
    }

    private void RefreshRuntimeVisibility()
    {
        var visible = RuntimeRows
            .Where(row => requiredRuntimes.Contains(row.ProviderType) || runtimeService?.IsUsed(row.ProviderType) == true)
            .ToArray();
        if (VisibleRuntimeRows.SequenceEqual(visible)) return;

        VisibleRuntimeRows = visible;
        OnPropertyChanged(nameof(VisibleRuntimeRows));
        RefreshCategoriesPreservingSelection();
        if (ShowRuntimesSection) _ = RefreshRuntimesAsync();
    }

    private bool ValidateRuntimeSelections()
    {
        var valid = true;
        foreach (var runtime in VisibleRuntimeRows) valid &= runtime.ValidateSelection();
        if (!valid) RevealValidationCategory(RuntimesCategoryId);
        return valid;
    }

    private Task RefreshRuntimesAsync() => Task.WhenAll(VisibleRuntimeRows.Select(row => row.RefreshAsync()));
}
