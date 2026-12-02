using System.IO;

namespace SkyCD.Plugin.Feature.Split.Exceptions;

internal sealed class SplitTargetPathTooLongException(PathTooLongException innerException)
    : IOException("The generated Split part path is too long.", innerException);
