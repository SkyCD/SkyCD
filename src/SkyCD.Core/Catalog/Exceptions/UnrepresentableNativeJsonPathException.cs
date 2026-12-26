using System;
using SkyCD.Core.Catalog.FileFormats;
using SkyCD.UI.Localization;

namespace SkyCD.Core.Catalog.Exceptions;

internal sealed class UnrepresentableNativeJsonPathException(string path, string reasonKey)
    : Exception(LocalizationService.Current.Format(CatalogImportTextKeys.UnrepresentableNativeJsonPath, path,
        LocalizationService.Current.Get(reasonKey)));
