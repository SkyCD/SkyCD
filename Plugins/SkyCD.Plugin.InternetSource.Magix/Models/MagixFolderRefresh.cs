using SkyCD.SDK.Capabilities.Accounts;

namespace SkyCD.Plugin.InternetSource.Magix.Models;

public sealed record MagixFolderRefresh(AccountSessionStatus Status, string EncryptedConnection,
    IReadOnlyDictionary<string, MagixCatalogProduct> Products);
