using SkyCD.Presentation.Localization;
using System;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Catalog;

internal sealed class UnrepresentableNativeJsonPathException(string path, string reasonKey)
    : Exception(LocalizationService.Current.Format(AppUiKeys.UnrepresentableNativeJsonPath, path,
        LocalizationService.Current.Get(reasonKey)));
