using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using SkyCD.Cli.Enum;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.Cli.Tests;

public sealed class CliLocalizationTests
{
    [Theory]
    [InlineData("--help", CliExitCodes.Success, "Naudojimas:", false)]
    [InlineData("--help", CliExitCodes.Success, "Leisti pakeisti esamą išvesties failą.", false)]
    [InlineData("--unknown-option", CliExitCodes.InvalidArguments, "Neatpažinta parinktis", true)]
    [InlineData("", CliExitCodes.InvalidArguments, "Trūksta būtinų parinkčių: --in <file> --out <file>", true)]
    public async Task Convert_UsesSharedCatalogForHelpAndErrors(
        string argument, CliExitCodes expectedExitCode, string expectedText, bool expectStandardError)
    {
        var localizer = LocalizationService.Current;
        var previousCulture = localizer.CurrentCulture;
        try
        {
            localizer.SetCulture(CultureInfo.GetCultureInfo("lt"));
            using var output = new StringWriter();
            using var error = new StringWriter();
            string[] args = argument.Length == 0 ? ["convert"] : ["convert", argument];

            var result = await new CliHost(output, error).TryRunAsync(args);

            Assert.True(result.Handled);
            Assert.Equal(expectedExitCode, result.ExitCode);
            Assert.Contains(expectedText, (expectStandardError ? error : output).ToString(), StringComparison.Ordinal);
        }
        finally
        {
            localizer.SetCulture(previousCulture);
        }
    }
}
