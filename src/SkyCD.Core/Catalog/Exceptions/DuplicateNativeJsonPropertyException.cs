using System;
using SkyCD.UI.Localization;

namespace SkyCD.Core.Catalog.Exceptions;

internal sealed class DuplicateNativeJsonPropertyException(string name)
    : Exception(LocalizationService.Current.Format(CatalogImportTextKeys.DuplicateNativeJsonProperty, name));
