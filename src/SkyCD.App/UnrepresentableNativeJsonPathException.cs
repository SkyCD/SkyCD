using System;
using SkyCD.UI.Localization;

namespace SkyCD.App;

internal sealed class UnrepresentableNativeJsonPathException(string path, string reasonKey)
    : Exception(LocalizationService.Current.Format(UiKeys.UnrepresentableNativeJsonPath, path,
        LocalizationService.Current.Get(reasonKey)));
