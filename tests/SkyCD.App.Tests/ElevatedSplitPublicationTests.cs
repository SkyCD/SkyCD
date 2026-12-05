using System;
using System.IO;
using System.Text.Json;
using Xunit;

namespace SkyCD.App.Tests;

[Trait("HostPlugin", "SkyCD.Plugin.Feature.Split")]
public sealed class ElevatedSplitPublicationTests
{
    [Theory]
    [InlineData(false, false, false, 2)]
    [InlineData(true, false, false, 1)]
    [InlineData(false, true, false, 0)]
    [InlineData(false, false, true, 0)]
    public void Publish_StagesAllPartsAndPreservesExistingFiles(bool conflict, bool cancelled, bool missingPart, int published)
    {
        var workspace = Directory.CreateTempSubdirectory("skycd-split-test-");
        try
        {
            var staging = workspace.CreateSubdirectory(Guid.NewGuid().ToString("N")).FullName;
            var destination = workspace.CreateSubdirectory("output files").FullName;
            string[] names = ["part 1.scd", "part 2.scd"];
            File.WriteAllText(Path.Combine(staging, "publication.json"),
                JsonSerializer.Serialize(new { DestinationFolder = destination, FileNames = names }));
            File.WriteAllText(Path.Combine(staging, "0.tmp"), "first part");
            if (!missingPart)
            {
                File.WriteAllText(Path.Combine(staging, "1.tmp"), "second part");
            }

            var first = Path.Combine(destination, names[0]);
            var second = Path.Combine(destination, names[1]);
            if (conflict)
            {
                File.WriteAllText(second, "existing file");
            }

            if (cancelled)
            {
                File.WriteAllText(Path.Combine(staging, "cancel"), "");
            }

            Assert.Equal(published, ElevatedSplitPublication.Publish(staging));
            Assert.Empty(Directory.GetDirectories(destination));
            if (published > 0)
            {
                Assert.Equal("first part", File.ReadAllText(first));
                Assert.Equal(conflict ? "existing file" : "second part", File.ReadAllText(second));
            }
            else
            {
                Assert.Empty(Directory.GetFiles(destination));
            }
        }
        finally
        {
            workspace.Delete(recursive: true);
        }
    }
}
