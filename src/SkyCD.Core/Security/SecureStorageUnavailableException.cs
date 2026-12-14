using System;

namespace SkyCD.Core.Security;

internal sealed class SecureStorageUnavailableException() : Exception("Secure storage is unavailable.");
