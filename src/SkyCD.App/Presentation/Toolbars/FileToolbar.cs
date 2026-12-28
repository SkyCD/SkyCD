using System.Collections.Generic;
using System.Linq;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.UI.Toolbars;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Toolbars;

internal sealed class FileToolbar(ILocalizationService localizer, IEnumerable<IBuiltInToolbarButton> buttons) : IBuiltInToolbar
{
    public const string ToolbarId = "file";

    public string Id => ToolbarId;
    public int Order => 0;
    public string Title => MnemonicText.Strip(localizer.Get(AppUiKeys.FileMenu));
    public IReadOnlyList<IBuiltInToolbarButton> Buttons { get; } = ToolbarCommandIds.All
        .Join(buttons.Where(button => button.Icon is { Length: > 0 }), id => id, button => button.CommandId, (_, button) => button)
        .ToArray();

    IReadOnlyList<IToolbarButton> IToolbar.Buttons => Buttons;
}
