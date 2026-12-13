using SkyCD.Presentation.Localization;
using System;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Catalog;

internal sealed class DuplicateNativeJsonPathException(string path)
    : Exception(LocalizationService.Current.Format(AppUiKeys.DuplicateNativeJsonPath, path));
