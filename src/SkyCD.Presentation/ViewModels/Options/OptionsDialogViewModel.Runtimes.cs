using System.Collections.Generic;
using System.Threading.Tasks;
using SkyCD.SDK.Services;
using SkyCD.Plugin.Runtime.ExternalRuntimes;

namespace SkyCD.Presentation.ViewModels;

public partial class OptionsDialogViewModel
{
    private const string RuntimesCategoryId = "runtimes";

    public bool ShowRuntimesSection => CurrentCategory.Id == RuntimesCategoryId && IsCurrentCategoryVisibleInSearch;

    public IReadOnlyList<RuntimeRowViewModel> RuntimeRows { get; } =
    [
        new(RuntimeKind.NodeJs, "Node.js"),
        new(RuntimeKind.Python, "Python")
    ];

    public void SetRuntimeService(ExternalRuntimeService runtimeService)
    {
        foreach (var row in RuntimeRows) row.RuntimeService = runtimeService;
        if (ShowRuntimesSection) _ = RefreshRuntimesAsync();
    }

    private bool ValidateRuntimeSelections()
    {
        var valid = true;
        foreach (var runtime in RuntimeRows) valid &= runtime.ValidateSelection();
        if (!valid) RevealValidationCategory(RuntimesCategoryId);
        return valid;
    }

    private Task RefreshRuntimesAsync() => Task.WhenAll(
        RuntimeRows[0].RefreshAsync(), RuntimeRows[1].RefreshAsync());
}
