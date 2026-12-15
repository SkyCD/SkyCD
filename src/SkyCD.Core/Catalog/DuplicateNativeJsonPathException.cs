using System;
using SkyCD.UI.Localization;

namespace SkyCD.Core.Catalog;

internal sealed class DuplicateNativeJsonPathException(string path)
    : Exception(LocalizationService.Current.Format(CatalogImportTextKeys.DuplicateNativeJsonPath, path));
