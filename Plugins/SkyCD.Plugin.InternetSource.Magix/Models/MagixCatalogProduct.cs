namespace SkyCD.Plugin.InternetSource.Magix.Models;

public sealed record MagixCatalogProduct(string? SerialNumber, IReadOnlyList<MagixDownload> Downloads);
