using System.Collections.Generic;
using System.Linq;
using SkyCD.Core.Localization;
using SkyCD.SDK.FileFormats.DataLoss;

namespace SkyCD.App.Localization;

public static class CatalogDataLossText
{
    public static IReadOnlyList<string> BuildLines(FileFormatDataLossCollection items) =>
        items.GetTranslatedItems(new HostDataLossTranslationService()).ToArray();
}
