using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using SkyCD.Documents;
using SkyCD.Plugin.Runtime.Exceptions;
using SkyCD.SDK.Database.Catalog.Properties.Security;

namespace SkyCD.Plugin.Runtime.Security;

internal sealed class EncryptedPropertyService : IEncryptedPropertyService
{
    internal const string Prefix = "skycd:protected:v1:";
    private const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int HeaderSize = SaltSize + NonceSize + TagSize;
    private readonly AsyncLocal<Operation?> current = new();

    internal static EncryptedPropertyService Instance { get; } = new();

    internal Operation Begin(string? password, IReadOnlySet<string> secretNames, string? previousPassword = null,
        bool allowRead = true)
    {
        var scope = new Operation(this, current.Value, password, secretNames, previousPassword, allowRead);
        current.Value = scope;
        return scope;
    }

    public bool IsPropertyEncrypted(object? value) =>
        value is string text && text.StartsWith(Prefix, StringComparison.Ordinal);

    public object? Parse(string propertyName, object? value)
    {
        if (!IsPropertyEncrypted(value))
        {
            return value;
        }

        var operation = current.Value;
        if (operation?.ReadPassword is null)
        {
            return value;
        }

        try
        {
            var envelope = Convert.FromBase64String(((string)value!)[Prefix.Length..]);
            if (envelope.Length > HeaderSize)
            {
                var plaintext = new byte[envelope.Length - HeaderSize];
                var key = operation.GetReadKey(envelope.AsSpan(0, SaltSize));
                try
                {
                    using var cipher = new AesGcm(key, TagSize);
                    cipher.Decrypt(envelope.AsSpan(SaltSize, NonceSize), envelope.AsSpan(HeaderSize),
                        envelope.AsSpan(SaltSize + NonceSize, TagSize), plaintext, AssociatedData(propertyName));
                    using var json = JsonDocument.Parse(plaintext);
                    return json.RootElement.ValueKind == JsonValueKind.String
                        ? json.RootElement.GetString()
                        : json.RootElement.Clone();
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(key);
                    CryptographicOperations.ZeroMemory(plaintext);
                }
            }
        }
        catch (Exception exception) when (exception is FormatException or CryptographicException or JsonException)
        {
            // Preserve the original value so a locked catalog can be saved without destroying it.
        }

        return value;
    }

    internal object? PrepareCatalogProperty(string name, object? value,
        bool hasStoredBaseline = false, object? storedBaseline = null)
    {
        if (CatalogPropertyModelRegistry.TrySerializeModel(name, value, hasStoredBaseline, storedBaseline,
                out var serialized) && !ReferenceEquals(serialized, value))
        {
            value = serialized;
        }

        var prepared = Prepare(name, value);
        return ReferenceEquals(prepared, value)
            ? CatalogObjectProtection.Transform(name, value, Prepare)
            : prepared;
    }

    internal object? PrepareCatalogScopeProperty(string name, object? value,
        bool hasStoredBaseline = false, object? storedBaseline = null)
    {
        if (CatalogPropertyModelRegistry.TrySerializeCatalogModel(name, value, hasStoredBaseline, storedBaseline,
                out var serialized) && !ReferenceEquals(serialized, value))
        {
            value = serialized;
        }

        var prepared = Prepare(name, value);
        return ReferenceEquals(prepared, value)
            ? CatalogObjectProtection.Transform(name, value, Prepare, catalogScope: true)
            : prepared;
    }

    public object? Prepare(string propertyName, object? value)
    {
        var operation = current.Value;
        if (value is null || operation is null)
        {
            return value;
        }

        if (IsPropertyEncrypted(value))
        {
            if (operation.PreviousPassword is null)
            {
                return value;
            }

            var plaintextValue = Parse(propertyName, value);
            if (ReferenceEquals(plaintextValue, value))
            {
                throw new CatalogPropertyRotationException();
            }

            value = plaintextValue;
        }
        else if (!operation.SecretNames.Contains(propertyName))
        {
            return value;
        }

        if (string.IsNullOrEmpty(operation.Password))
        {
            throw new CatalogProtectionPasswordRequiredException();
        }

        var plaintext = JsonSerializer.SerializeToUtf8Bytes(value);
        try
        {
            var envelope = new byte[HeaderSize + plaintext.Length];
            operation.WriteSalt.CopyTo(envelope, 0);
            RandomNumberGenerator.Fill(envelope.AsSpan(SaltSize, NonceSize));
            using var cipher = new AesGcm(operation.WriteKey, TagSize);
            cipher.Encrypt(envelope.AsSpan(SaltSize, NonceSize), plaintext, envelope.AsSpan(HeaderSize),
                envelope.AsSpan(SaltSize + NonceSize, TagSize), AssociatedData(propertyName));
            return Prefix + Convert.ToBase64String(envelope);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private static byte[] AssociatedData(string propertyName) =>
        Encoding.UTF8.GetBytes(Prefix + propertyName.ToUpperInvariant());

    private static byte[] DeriveKey(string password, ReadOnlySpan<byte> salt) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, 600_000, HashAlgorithmName.SHA256, 32);

    internal sealed class Operation : IDisposable
    {
        private readonly EncryptedPropertyService owner;
        private readonly Operation? previous;
        private readonly Lazy<byte[]> writeSalt = new(() => RandomNumberGenerator.GetBytes(SaltSize));
        private readonly Lazy<byte[]> writeKey;
        private readonly object readKeyLock = new();
        private byte[]? readSalt;
        private byte[]? readKey;

        internal Operation(EncryptedPropertyService owner, Operation? previous, string? password,
            IReadOnlySet<string> secretNames, string? previousPassword, bool allowRead)
        {
            this.owner = owner;
            this.previous = previous;
            Password = password;
            PreviousPassword = previousPassword;
            SecretNames = secretNames;
            ReadPassword = allowRead ? previousPassword ?? password : null;
            writeKey = new Lazy<byte[]>(() => DeriveKey(Password!, WriteSalt));
        }

        internal string? Password { get; }
        internal string? PreviousPassword { get; }
        internal string? ReadPassword { get; }
        internal IReadOnlySet<string> SecretNames { get; }
        internal byte[] WriteSalt => writeSalt.Value;
        internal byte[] WriteKey => writeKey.Value;

        internal byte[] GetReadKey(ReadOnlySpan<byte> salt)
        {
            lock (readKeyLock)
            {
                if (readSalt is null || !salt.SequenceEqual(readSalt))
                {
                    if (readKey is not null)
                    {
                        CryptographicOperations.ZeroMemory(readKey);
                    }

                    readKey = DeriveKey(ReadPassword!, salt);
                    readSalt = salt.ToArray();
                }

                return (byte[])readKey!.Clone();
            }
        }

        public void Dispose()
        {
            lock (readKeyLock)
            {
                if (readKey is not null)
                {
                    CryptographicOperations.ZeroMemory(readKey);
                    readKey = null;
                    readSalt = null;
                }
            }


            if (writeKey.IsValueCreated)
            {
                CryptographicOperations.ZeroMemory(writeKey.Value);
            }

            owner.current.Value = previous;
        }
    }
}
