using System.Collections.Generic;
using System.Threading.Tasks;
using SkyCD.SDK.Services;

namespace SkyCD.Presentation.ViewModels;

public partial class OptionsDialogViewModel
{
    private const string RuntimesCategoryId = "runtimes";

    public bool ShowRuntimesSection => CurrentCategory.Id == RuntimesCategoryId && IsCurrentCategoryVisibleInSearch;

    public IReadOnlyList<RuntimeRowViewModel> RuntimeRows { get; } =
    [
        new(RuntimeKind.NodeJs, "Node.js + npm"),
        new(RuntimeKind.Python, "Python + uv")
    ];

    private Task RefreshRuntimesAsync() => Task.WhenAll(
        RuntimeRows[0].RefreshAsync(), RuntimeRows[1].RefreshAsync());
}
