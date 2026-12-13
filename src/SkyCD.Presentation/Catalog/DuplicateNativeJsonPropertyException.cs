using SkyCD.Presentation.Localization;
using System;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Catalog;

internal sealed class DuplicateNativeJsonPropertyException(string name)
    : Exception(LocalizationService.Current.Format(AppUiKeys.DuplicateNativeJsonProperty, name));
