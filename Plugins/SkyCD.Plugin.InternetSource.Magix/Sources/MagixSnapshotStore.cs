using System.Security.Cryptography;
using System.Text.Json;
using SkyCD.Core.OAuth;
using SkyCD.Plugin.InternetSource.Magix.Models;

namespace SkyCD.Plugin.InternetSource.Magix.Sources;

internal static class MagixSnapshotStore
{
    private static readonly byte[] Purpose = "SkyCD.Magix.ServiceCenter"u8.ToArray();
    private static readonly string Path = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SkyCD", "Magix", "snapshot");

    public static async Task<MagixSnapshot?> ReadAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(Path))
        {
            return null;
        }

        var encrypted = await File.ReadAllBytesAsync(Path, cancellationToken);
        var plaintext = OAuthDataProtectorFactory.Create().Unprotect(encrypted, Purpose);
        try
        {
            return JsonSerializer.Deserialize<MagixSnapshot>(plaintext);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    public static async Task SaveAsync(MagixSnapshot snapshot, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        var temporary = Path + "." + Guid.NewGuid().ToString("N");
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(snapshot);
        try
        {
            var encrypted = OAuthDataProtectorFactory.Create().Protect(plaintext, Purpose);
            await File.WriteAllBytesAsync(temporary, encrypted, cancellationToken);
            File.Move(temporary, Path, overwrite: true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
            File.Delete(temporary);
        }
    }

    public static void Delete() => File.Delete(Path);
}
