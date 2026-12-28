using System.Collections.Generic;
using System.Linq;
using SkyCD.Presentation.Localization;
using System.Reflection;
using SkyCD.SDK.UI.Toolbars;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Toolbars;

internal sealed class FileToolbar(ILocalizationService localizer, IEnumerable<IToolbarButton> buttons) : IToolbar
{
    public const string ToolbarId = "file";

    public string Id => ToolbarId;
    public int Order => 0;
    public string Title => MnemonicText.Strip(localizer.Get(AppUiKeys.FileMenu));
    public IReadOnlyList<IToolbarButton> Buttons { get; } = buttons
        .Where(button => button.Icon is { Length: > 0 })
        .OrderBy(button => button.GetType().GetCustomAttribute<ToolbarCategoryAttribute>()?.Order)
        .ThenBy(button => button.CommandId, System.StringComparer.Ordinal)
        .ToArray();
}
