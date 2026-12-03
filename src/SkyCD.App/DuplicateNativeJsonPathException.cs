using System;
using SkyCD.UI.Localization;

namespace SkyCD.App;

internal sealed class DuplicateNativeJsonPathException(string path)
    : Exception(LocalizationService.Current.Format(UiKeys.DuplicateNativeJsonPath, path));
