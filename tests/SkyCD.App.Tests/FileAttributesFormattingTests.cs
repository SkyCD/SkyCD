using System;
using System.Globalization;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;
using Xunit;
using FileAttributes = SkyCD.IO.FileSystem.Enums.FileAttributes;

namespace SkyCD.App.Tests;

public class FileAttributesFormattingTests
{
    [Fact]
    public void FormatFileAttributes_OneDriveMask_ListsFlagsInAscendingBitOrder()
    {
        var text = FormatAttributes((FileAttributes)5242912);

        Assert.Equal("Archive, Unpinned, Recall on data access", text);
    }

    [Fact]
    public void FormatFileAttributes_Zero_ReturnsLocalizedNone()
    {
        var text = FormatAttributes(FileAttributes.None, "lt");

        Assert.Equal("Nėra", text);
    }

    [Theory]
    [InlineData(0x00000001u, "Read-only")]
    [InlineData(0x00000002u, "Hidden")]
    [InlineData(0x00000004u, "System")]
    [InlineData(0x00000010u, "Directory")]
    [InlineData(0x00000020u, "Archive")]
    [InlineData(0x00000040u, "Device")]
    [InlineData(0x00000080u, "Normal")]
    [InlineData(0x00000100u, "Temporary")]
    [InlineData(0x00000200u, "Sparse file")]
    [InlineData(0x00000400u, "Reparse point")]
    [InlineData(0x00000800u, "Compressed")]
    [InlineData(0x00001000u, "Offline")]
    [InlineData(0x00002000u, "Not content indexed")]
    [InlineData(0x00004000u, "Encrypted")]
    [InlineData(0x00008000u, "Integrity stream")]
    [InlineData(0x00020000u, "No scrub data")]
    [InlineData(0x00040000u, "Recall on open")]
    [InlineData(0x00080000u, "Pinned")]
    [InlineData(0x00100000u, "Unpinned")]
    [InlineData(0x00200000u, "Strictly sequential")]
    [InlineData(0x00400000u, "Recall on data access")]
    public void FormatFileAttributes_SingleFlag_ReturnsEnglishName(uint mask, string expected)
    {
        var text = FormatAttributes((FileAttributes)mask);

        Assert.Equal(expected, text);
    }

    [Theory]
    [InlineData(1UL << 32, "Executable")]
    [InlineData(1UL << 33, "Symbolic link")]
    [InlineData(1UL << 34, "Immutable")]
    [InlineData(1UL << 35, "Append-only")]
    [InlineData(1UL << 36, "Set user ID")]
    [InlineData(1UL << 37, "Set group ID")]
    [InlineData(1UL << 38, "Sticky bit")]
    public void FormatFileAttributes_CrossPlatformFlag_ReturnsEnglishName(ulong mask, string expected)
    {
        var text = FormatAttributes((FileAttributes)mask);

        Assert.Equal(expected, text);
    }

    [Fact]
    public void FormatFileAttributes_MixedWindowsAndUnixFlags_ListsInAscendingBitOrder()
    {
        var mask = FileAttributes.Hidden | FileAttributes.Archive | FileAttributes.Executable |
            FileAttributes.SymbolicLink | FileAttributes.StickyBit;

        var text = FormatAttributes(mask);

        Assert.Equal("Hidden, Archive, Executable, Symbolic link, Sticky bit", text);
    }

    [Fact]
    public void FormatFileAttributes_CrossPlatformFlag_ResolveName_UsesLocalizedNames()
    {
        var text = FormatAttributes(
            FileAttributes.Executable | FileAttributes.Immutable | FileAttributes.Hidden,
            "lt");

        Assert.Equal("Paslėptas, Vykdomasis, Nekintamas", text);
    }

    [Fact]
    public void FormatFileAttributes_UnknownHighBit_AppendsHexRemainder()
    {
        var text = FormatAttributes((FileAttributes)(1UL << 63));

        Assert.Equal("0x8000000000000000", text);
    }

    [Fact]
    public void FormatFileAttributes_CombinedKnownAndUnknownBits_AppendsHexRemainder()
    {
        var text = FormatAttributes((FileAttributes)0x00800020);

        Assert.Equal("Archive, 0x800000", text);
    }

    [Fact]
    public void FormatFileAttributes_OnlyUnknownBits_ReturnsHexRemainder()
    {
        var text = FormatAttributes((FileAttributes)0x80000000);

        Assert.Equal("0x80000000", text);
    }

    [Fact]
    public void FormatFileAttributes_ResolveName_UsesLocalizedNames()
    {
        var text = FormatAttributes(
            (FileAttributes)5242912,
            "lt");

        Assert.Equal("Archyvinis, Neprisegtas, Atsisiunčiama skaitant duomenis", text);
    }

    [Fact]
    public void FormatFileAttributes_MultipleFlags_ListsNamesInAscendingBitOrder()
    {
        var text = FormatAttributes((FileAttributes)0x00000821);

        Assert.Equal("Read-only, Archive, Compressed", text);
    }
    private static string FormatAttributes(FileAttributes attributes, string language = "en")
    {
        var localizer = new LocalizationService(languageDirectory: string.Empty);
        localizer.RegisterEmbeddedCoreCatalog(typeof(AppUiKeys).Assembly, "SkyCD.Presentation.Translations.");
        return string.Join(", ", localizer.GetFlagNames(attributes, "core.column.values.attribute_", CultureInfo.GetCultureInfo(language)));
    }
}
