using SkyCD.Presentation.Localization;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class ExtraKeysTests
{
    [Theory]
    [InlineData("File", "core.column.entry_type.file")]
    [InlineData("Network Folder", "core.column.entry_type.network_folder")]
    [InlineData("MyFileType", "core.column.entry_type.my_file_type")]
    [InlineData("ISOImage", "core.column.entry_type.iso_image")]
    [InlineData("H264Video", "core.column.entry_type.h264_video")]
    public void TypeKey_ConvertsDisplayNamesToSnakeCaseKeys(string displayName, string expected)
    {
        Assert.Equal(expected, ExtraKeys.TypeKey(displayName));
    }
}
