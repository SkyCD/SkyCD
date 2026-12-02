namespace SkyCD.FileFormats;

internal static class LegacyCaseLossNames
{
    // Stable assessment identifier that remains readable in hosts without SkyCD's translations.
    internal const string PathCaseCollision = "Paths merged on reopen because their capitalization differs";
    internal const string SizeShapedPath = "Paths changed because names resemble legacy size prefixes";
}
