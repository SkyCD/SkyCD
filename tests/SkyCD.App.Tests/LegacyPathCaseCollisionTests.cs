using SkyCD.Core.Catalog;
using System.Collections.Generic;
using System.Threading;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.Catalog;
using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
#if MARKETPLACE_CONFORMANCE
using SkyCD.Plugin.FileFormat.CompressedTextSkyCD;
#endif
#if MARKETPLACE_CONFORMANCE
using SkyCD.Plugin.FileFormat.LegacySkyCD;
#endif
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.TestSupport;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class LegacyPathCaseCollisionTests
{
    private const string CaseLoss = "Paths merged on reopen because their capitalization differs";
    private const string SizeNameLoss = "Paths changed because names resemble legacy size prefixes";

    [Theory]
    [InlineData("legacy-scd", "[1 Bytes]", -1L, true)]
    [InlineData("legacy-cscd", "[1 Bytes]   report", -1L, true)]
    [InlineData("legacy-scd-binary", "[1 Bytes]   report", -1L, true)]
    [InlineData("legacy-scd", "huge", long.MaxValue, true)]
    [InlineData("legacy-cscd", "huge", long.MaxValue, true)]
    [InlineData("legacy-scd", "[1 Bytes] report\nreport", 24L, false)]
    [InlineData("legacy-cscd", "first\rfolder\\file", 24L, false)]
    public async Task LegacySaveReportsHostFallbackWarningsWhenTheWriterProvidesNoAssessment(
        string formatId, string name, long size, bool expectsLoss)
    {
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("catalog.scd");
        var formats = new FileFormatManager([new LegacyWriterFixture(formatId)]);
        CatalogDocument[] documents = [new() { Id = "file", Name = name, Size = size }];

        var reportedSizeLoss = false;
        var saved = await new CatalogSaveService(formats).SaveAsync(target, documents, [], preview =>
        {
            reportedSizeLoss = System.Linq.Enumerable.Any(preview.Items, item => item.Name == SizeNameLoss);
            return Task.FromResult(!reportedSizeLoss);
        }, selectedFormatId: formatId);

        Assert.Equal(expectsLoss, reportedSizeLoss);
        Assert.Equal(!expectsLoss, saved);
        Assert.Equal(!expectsLoss, File.Exists(target));
    }

    private sealed class LegacyWriterFixture(string formatId) : IFileWriter
    {
        public FileFormatDescriptor SupportedFormat =>
            new(formatId, "Legacy writer fixture", [".scd"], [], false, true);

        public async Task<long> WriteAsync(string destinationPath, IAsyncEnumerable<CatalogRecord> records,
            IReadOnlyDictionary<string, object?>? metadata, CancellationToken cancellationToken)
        {
            await using var target = new FileStream(destinationPath, FileMode.CreateNew);
            return target.Length;
        }
    }

#if MARKETPLACE_CONFORMANCE
    [Theory]
    [InlineData("legacy-scd", ".scd")]
    [InlineData("legacy-cscd", ".cscd")]
    [InlineData("legacy-scd-binary", ".scd")]
    public async Task WriterRejectsHttpsDotSegmentsWithoutCreatingDestination(string formatId, string extension)
    {
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("catalog" + extension);
        var formats = new FileFormatManager([new LegacyScdPlugin(), new LegacyCscdPlugin(), new LegacyScdBinaryPlugin()]);
        CatalogDocument[] documents =
        [
            new() { Id = "root", Name = "https://example.com/", Type = CatalogDocumentType.NetworkFolder },
            new() { Id = "child", Name = "..", ParentId = "root" }
        ];

        var error = await Assert.ThrowsAnyAsync<Exception>(() => new CatalogSaveService(formats)
            .SaveAsync(target, documents, [], confirmLoss: null, selectedFormatId: formatId));

        Assert.Equal("..", error.Data["SkyCD.FileFormats.Legacy.HttpsDotSegment"]);
        Assert.False(File.Exists(target));
    }

    [Theory]
    [InlineData("legacy-scd", ".scd")]
    [InlineData("legacy-cscd", ".cscd")]
    public async Task TextWarnsWhenGeneratedSizeExceedsReaderRange(string formatId, string extension)
    {
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("catalog" + extension);
        var formats = new FileFormatManager([new LegacyScdPlugin(), new LegacyCscdPlugin()]);
        CatalogDocument[] documents = [new() { Id = "file", Name = "huge", Size = long.MaxValue }];
        Assert.False(await new CatalogSaveService(formats).SaveAsync(target, documents, [], preview =>
        {
            Assert.Equal(1, Assert.Single(preview.Items, item => item.Name == SizeNameLoss).AffectedCount);
            return Task.FromResult(false);
        }, selectedFormatId: formatId));
        Assert.True(await new CatalogSaveService(formats).SaveAsync(target, documents, [], _ => Task.FromResult(true),
            selectedFormatId: formatId));
        var imported = await new CatalogLoadService(formats).LoadAsync(target,
            (payload, _) => CatalogImportTests.Extract(payload!), new Progress<int>(_ => { }));
        Assert.Contains(imported, item => item.Name.StartsWith("[", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("line\nbreak", 24L)]
    [InlineData("huge", long.MaxValue)]
    public async Task BinaryWarnsWhenGeneratedSizePrefixSurvivesParsing(string name, long size)
    {
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("catalog.scd");
        var formats = new FileFormatManager([new LegacyScdPlugin(), new LegacyScdBinaryPlugin()]);
        CatalogDocument[] documents = [new() { Id = "file", Name = name, Size = size }];
        Assert.False(await new CatalogSaveService(formats).SaveAsync(target, documents, [], preview =>
        {
            Assert.Equal(1, Assert.Single(preview.Items, item => item.Name == SizeNameLoss).AffectedCount);
            return Task.FromResult(false);
        }, selectedFormatId: "legacy-scd-binary"));
        Assert.True(await new CatalogSaveService(formats).SaveAsync(target, documents, [], _ => Task.FromResult(true),
            selectedFormatId: "legacy-scd-binary"));
        var imported = await new CatalogLoadService(formats).LoadAsync(target,
            (payload, _) => CatalogImportTests.Extract(payload!), new Progress<int>(_ => { }));
        Assert.Contains(imported, item => item.Name.StartsWith("[", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("legacy-scd", ".scd", "[1 Bytes]")]
    [InlineData("legacy-cscd", ".cscd", "[1 Bytes]")]
    [InlineData("legacy-scd-binary", ".scd", "[1 Bytes]")]
    [InlineData("legacy-scd", ".scd", "[1 Bytes]   report")]
    [InlineData("legacy-cscd", ".cscd", "[1 Bytes]   report")]
    [InlineData("legacy-scd-binary", ".scd", "[1 Bytes]   report")]
    [InlineData("legacy-scd", ".scd", "[1 Bytes]   [2 Bytes] report")]
    [InlineData("legacy-scd", ".scd", "[1 Bytes] report\nsecond")]
    [InlineData("legacy-scd", ".scd", "[1 Bytes] \ud800")]
    public async Task SizeNameWarningIncludesEmptyAndWhitespacePrefixedResults(string formatId, string extension, string name)
    {
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("catalog" + extension);
        var formats = new FileFormatManager([new LegacyScdPlugin(), new LegacyCscdPlugin(), new LegacyScdBinaryPlugin()]);
        CatalogDocument[] documents = [new() { Id = "file", Name = name, Size = -1 }];
        Assert.False(await new CatalogSaveService(formats).SaveAsync(target, documents, [], preview =>
        {
            Assert.Equal(1, Assert.Single(preview.Items, item => item.Name == SizeNameLoss).AffectedCount);
            return Task.FromResult(false);
        }, selectedFormatId: formatId));
        Assert.False(File.Exists(target));
    }

    [Theory]
    [InlineData(@"foo\\bar")]
    [InlineData(@"[1 Bytes] foo\\bar")]
    public async Task BinarySeparatorNormalizationAloneIsNotASizeNameLoss(string name)
    {
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("catalog.scd");
        var formats = new FileFormatManager([new LegacyScdPlugin(), new LegacyScdBinaryPlugin()]);
        CatalogDocument[] documents = [new() { Id = "file", Name = name, Size = -1 }];
        Assert.True(await new CatalogSaveService(formats).SaveAsync(target, documents, [], preview =>
        {
            Assert.DoesNotContain(preview.Items, item => item.Name == SizeNameLoss);
            return Task.FromResult(true);
        }, selectedFormatId: "legacy-scd-binary"));
    }

    [Theory]
    [InlineData("legacy-scd", ".scd")]
    [InlineData("legacy-cscd", ".cscd")]
    public async Task IndependentTextLinesAreNotComparedWithEachOther(string formatId, string extension)
    {
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("catalog" + extension);
        var formats = new FileFormatManager([new LegacyScdPlugin(), new LegacyCscdPlugin()]);
        CatalogDocument[] documents = [new() { Id = "file", Name = "[1 Bytes] report\nreport", Size = 24 }];
        Assert.True(await new CatalogSaveService(formats).SaveAsync(target, documents, [], preview =>
        {
            Assert.DoesNotContain(preview.Items, item => item.Name == SizeNameLoss);
            return Task.FromResult(true);
        }, selectedFormatId: formatId));
    }

    [Theory]
    [InlineData("legacy-scd", ".scd", "first\r\nfolder\\file")]
    [InlineData("legacy-cscd", ".cscd", "first\rfolder\\file")]
    public async Task GeneratedSizeOnLaterTextLineIsMatchedToItsPhysicalLine(string formatId, string extension, string name)
    {
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("catalog" + extension);
        var formats = new FileFormatManager([new LegacyScdPlugin(), new LegacyCscdPlugin()]);
        CatalogDocument[] documents = [new() { Id = "file", Name = name, Size = 24 }];
        Assert.True(await new CatalogSaveService(formats).SaveAsync(target, documents, [], preview =>
        {
            Assert.DoesNotContain(preview.Items, item => item.Name == SizeNameLoss);
            return Task.FromResult(true);
        }, selectedFormatId: formatId));
    }

    [Fact]
    public async Task OverflowSizeOnLaterTextLineIsReported()
    {
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("catalog.scd");
        var formats = new FileFormatManager([new LegacyScdPlugin()]);
        CatalogDocument[] documents = [new() { Id = "file", Name = "first\r\nfolder\\file", Size = long.MaxValue }];
        Assert.False(await new CatalogSaveService(formats).SaveAsync(target, documents, [], preview =>
        {
            Assert.Equal(1, Assert.Single(preview.Items, item => item.Name == SizeNameLoss).AffectedCount);
            return Task.FromResult(false);
        }, selectedFormatId: "legacy-scd"));
    }

    [Fact]
    public async Task BinaryReportsBothAnAddedAndRemovedSizeOnlyComponent()
    {
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("catalog.scd");
        var formats = new FileFormatManager([new LegacyScdPlugin(), new LegacyScdBinaryPlugin()]);
        CatalogDocument[] documents = [
            new() { Id = "parent", Name = "[1 Bytes]", Size = 24 },
            new() { Id = "child", ParentId = "parent", Name = "[2 Bytes]", Size = -1 }
        ];
        Assert.False(await new CatalogSaveService(formats).SaveAsync(target, documents, [], preview =>
        {
            Assert.Equal(2, Assert.Single(preview.Items, item => item.Name == SizeNameLoss).AffectedCount);
            return Task.FromResult(false);
        }, selectedFormatId: "legacy-scd-binary"));
    }

    [Theory]
    [InlineData("legacy-scd", ".scd")]
    [InlineData("legacy-cscd", ".cscd")]
    [InlineData("legacy-scd-binary", ".scd")]
    public async Task LegacySaveAsWarnsBeforeLosingAnUnsizedSizeShapedName(string formatId, string extension)
    {
        using var workspace = new TestWorkspace();
        var target = workspace.CreateFile("catalog" + extension, "unchanged");
        var formats = new FileFormatManager([new LegacyScdPlugin(), new LegacyCscdPlugin(), new LegacyScdBinaryPlugin()]);
        CatalogDocument[] documents = [new() { Id = "file", Name = "[1 Bytes] report", Size = -1 }];
        Assert.False(await new CatalogSaveService(formats).SaveAsync(target, documents, [], preview =>
        {
            var warning = Assert.Single(preview.Items, item => item.Name == SizeNameLoss);
            Assert.Equal(1, warning.AffectedCount);
            Assert.Contains("report", warning.Sample);
            return Task.FromResult(false);
        }, selectedFormatId: formatId));
        Assert.Equal("unchanged", File.ReadAllText(target));

        Assert.True(await new CatalogSaveService(formats).SaveAsync(target, documents, [], _ => Task.FromResult(true),
            selectedFormatId: formatId));
        var imported = await new CatalogLoadService(formats).LoadAsync(target,
            (payload, _) => CatalogImportTests.Extract(payload!), new Progress<int>(_ => { }));
        Assert.Contains(imported, entry => entry.Name == "report");
    }

    [Theory]
    [InlineData("legacy-scd", ".scd")]
    [InlineData("legacy-cscd", ".cscd")]
    [InlineData("legacy-scd-binary", ".scd")]
    public async Task SizedFileWithSizeShapedNameDoesNotRaiseSizeNameWarning(string formatId, string extension)
    {
        using var workspace = new TestWorkspace();
        var formats = new FileFormatManager([new LegacyScdPlugin(), new LegacyCscdPlugin(), new LegacyScdBinaryPlugin()]);
        CatalogDocument[] documents = [new() { Id = "file", Name = "[1 Bytes] report", Size = 24 }];
        Assert.True(await new CatalogSaveService(formats).SaveAsync(workspace.GetPath("catalog" + extension), documents, [], preview =>
        {
            Assert.DoesNotContain(preview.Items, item => item.Name == SizeNameLoss);
            return Task.FromResult(true);
        }, selectedFormatId: formatId));
    }

    [Theory]
    [InlineData("legacy-scd", ".scd")]
    [InlineData("legacy-cscd", ".cscd")]
    public async Task UnsizedDescendantWarnsWhenFirstAncestorLooksLikeASize(string formatId, string extension)
    {
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("catalog" + extension);
        var formats = new FileFormatManager([new LegacyScdPlugin(), new LegacyCscdPlugin()]);
        CatalogDocument[] documents = [
            new() { Id = "folder", Name = "[1 Bytes] folder", Type = CatalogDocumentType.Folder },
            new() { Id = "child", ParentId = "folder", Name = "report", Size = -1 }
        ];
        Assert.True(await new CatalogSaveService(formats).SaveAsync(target, documents, [], preview =>
        {
            Assert.Equal(1, Assert.Single(preview.Items, item => item.Name == SizeNameLoss).AffectedCount);
            return Task.FromResult(true);
        }, selectedFormatId: formatId));
        var imported = await new CatalogLoadService(formats).LoadAsync(target,
            (payload, _) => CatalogImportTests.Extract(payload!), new Progress<int>(_ => { }));
        Assert.Contains(imported, item => item.Name == "folder");
    }

    [Theory]
    [InlineData("legacy-scd", ".scd")]
    [InlineData("legacy-cscd", ".cscd")]
    public async Task UnsizedDescendantWarnsWhenTheWholeAncestorDisappears(string formatId, string extension)
    {
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("catalog" + extension);
        var formats = new FileFormatManager([new LegacyScdPlugin(), new LegacyCscdPlugin()]);
        CatalogDocument[] documents = [
            new() { Id = "folder", Name = "[1 Bytes]", Type = CatalogDocumentType.Folder },
            new() { Id = "child", ParentId = "folder", Name = "report", Size = -1 }
        ];
        Assert.False(await new CatalogSaveService(formats).SaveAsync(target, documents, [], preview =>
        {
            Assert.Equal(1, Assert.Single(preview.Items, item => item.Name == SizeNameLoss).AffectedCount);
            return Task.FromResult(false);
        }, selectedFormatId: formatId));
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 0)]
    public async Task BinaryParentWarningReflectsWhichRowCreatesTheNodeFirst(bool childFirst, int expected)
    {
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("catalog.scd");
        var formats = new FileFormatManager([new LegacyScdPlugin(), new LegacyScdBinaryPlugin()]);
        CatalogDocument parent = new() { Id = "parent", Name = "archive", Size = 24 };
        CatalogDocument child = new() { Id = "child", ParentId = "parent", Name = "report", Size = 24 };
        CatalogDocument[] documents = childFirst ? [child, parent] : [parent, child];
        Assert.True(await new CatalogSaveService(formats).SaveAsync(target, documents, [], preview =>
        {
            var matches = System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Where(preview.Items, item => item.Name == SizeNameLoss));
            if (expected == 0) Assert.Empty(matches);
            else Assert.Equal(expected, Assert.Single(matches).AffectedCount);
            return Task.FromResult(true);
        }, selectedFormatId: "legacy-scd-binary"));
        var imported = await new CatalogLoadService(formats).LoadAsync(target,
            (payload, _) => CatalogImportTests.Extract(payload!), new Progress<int>(_ => { }));
        Assert.Contains(imported, item => item.Name == (childFirst ? "archive" : "[24         Bytes] archive"));
    }

    [Theory]
    [InlineData("legacy-scd-binary", ".scd")]
    public async Task LegacySaveAsDoesNotReportCaseCollisionBeforeReplacingTheTarget(string formatId, string extension)
    {
        using var workspace = new TestWorkspace();
        var target = workspace.CreateFile("catalog" + extension, "unchanged");
        var formats = new FileFormatManager([new LegacyScdPlugin(), new LegacyCscdPlugin(), new LegacyScdBinaryPlugin()]);
        var saver = new CatalogSaveService(formats);
        CatalogDocument[] documents =
        [
            new() { Id = "mixed", Name = "Readme.txt", Size = 24 },
            new() { Id = "upper", Name = "README.txt", Size = 24 }
        ];
        CatalogSavePreview? preview = null;
        Assert.False(await saver.SaveAsync(target, documents, [new(FileFormatDataLossCategories.Collections, "virtualCollections", 1)], loss =>
        {
            preview = loss;
            return Task.FromResult(false);
        }, selectedFormatId: formatId));

        Assert.Equal("unchanged", File.ReadAllText(target));
        Assert.NotNull(preview);
        Assert.DoesNotContain(preview.Items, candidate => candidate.Name == CaseLoss);

        Assert.True(await saver.SaveAsync(target, documents, [], _ => Task.FromResult(true),
            selectedFormatId: formatId));
        var entries = await new CatalogLoadService(formats).LoadAsync(target,
            (payload, _) => CatalogImportTests.Extract(payload!), new Progress<int>(_ => { }));
        Assert.Contains(entries, entry => entry.Type == CatalogDocumentType.File &&
            entry.Name.Equals("Readme.txt", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("legacy-scd", ".scd")]
    [InlineData("legacy-cscd", ".cscd")]
    public async Task LegacyTextSaveAndReopenPreservesCaseDistinctNames(string formatId, string extension)
    {
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("catalog" + extension);
        var formats = new FileFormatManager([new LegacyScdPlugin(), new LegacyCscdPlugin()]);
        CatalogDocument[] documents =
        [
            new() { Id = "mixed", Name = "Readme.txt", Size = 24 },
            new() { Id = "upper", Name = "README.txt", Size = 24 }
        ];

        Assert.True(await new CatalogSaveService(formats).SaveAsync(target, documents, [], preview =>
        {
            Assert.DoesNotContain(preview.Items, item => item.Name == CaseLoss);
            return Task.FromResult(true);
        }, selectedFormatId: formatId));
        var entries = await new CatalogLoadService(formats).LoadWithFormatAsync(target,
            (payload, detectedFormat, _) => CatalogImport.ExtractCatalogEntriesForFormat(payload, detectedFormat, () => { }),
            new Progress<int>(_ => { }));
        Assert.Contains(entries, entry => entry.Name == "Readme.txt");
        Assert.Contains(entries, entry => entry.Name == "README.txt");
    }

    [Theory]
    [InlineData("legacy-scd", ".scd")]
    [InlineData("legacy-cscd", ".cscd")]
    [InlineData("legacy-scd-binary", ".scd")]
    public async Task LegacySaveAsAndDesktopImportDoNotFoldHttpsResourcePaths(string formatId, string extension)
    {
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("catalog" + extension);
        var formats = new FileFormatManager([new LegacyScdPlugin(), new LegacyCscdPlugin(), new LegacyScdBinaryPlugin()]);
        const string mixed = "https://example.com/Readme";
        const string upper = "https://example.com/README";
        CatalogDocument[] documents =
        [
            new() { Id = "mixed", Name = mixed, Size = 24 },
            new() { Id = "upper", Name = upper, Size = 24 }
        ];
        Assert.True(await new CatalogSaveService(formats).SaveAsync(target, documents, [], preview =>
        {
            Assert.DoesNotContain(preview.Items, item => item.Name == CaseLoss);
            return Task.FromResult(true);
        }, selectedFormatId: formatId));

        var entries = await new CatalogLoadService(formats).LoadWithFormatAsync(target,
            (payload, detectedFormat, _) => CatalogImport.ExtractCatalogEntriesForFormat(payload, detectedFormat, () => { }),
            new Progress<int>(_ => { }));
        Assert.Contains(entries, entry => entry.Type == CatalogDocumentType.NetworkResource && entry.Name == mixed);
        Assert.Contains(entries, entry => entry.Type == CatalogDocumentType.NetworkResource && entry.Name == upper);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LegacySaveAsAssessesBinaryDecodedParentAndLeafNames(bool sizeShapedLeaf)
    {
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("catalog.scd");
        var formats = new FileFormatManager([new LegacyScdPlugin(), new LegacyScdBinaryPlugin()]);
        CatalogDocument[] documents = sizeShapedLeaf
            ? [
                new() { Id = "ambiguous", Name = "[1MB] README.txt", Type = CatalogDocumentType.Folder },
                new() { Id = "file", Name = "Readme.txt", Size = 24 }
            ]
            : [
                new() { Id = "archive", Name = "Games", Size = 24 },
                new() { Id = "child", Name = "A.txt", ParentId = "archive", Size = 24 },
                new() { Id = "folder", Name = "games", Type = CatalogDocumentType.Folder },
                new() { Id = "other", Name = "B.txt", ParentId = "folder", Size = 24 }
            ];
        Assert.True(await new CatalogSaveService(formats).SaveAsync(target, documents, [], preview =>
        {
            Assert.DoesNotContain(preview.Items, item => item.Name == CaseLoss);

            return Task.FromResult(true);
        }, selectedFormatId: "legacy-scd-binary"));

        var entries = await new CatalogLoadService(formats).LoadAsync(target,
            (payload, _) => CatalogImportTests.Extract(payload!), new Progress<int>(_ => { }));
        if (sizeShapedLeaf)
        {
            Assert.Contains(entries, entry => entry.Type == CatalogDocumentType.File &&
                entry.Name.Equals("Readme.txt", StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            var archive = Assert.Single(entries, entry => entry.Name.StartsWith("[24", StringComparison.Ordinal));
            var folder = Assert.Single(entries, entry => entry.Name == "games");
            Assert.Contains(entries, entry => entry.Name == "A.txt" && entry.ParentId == archive.Id);
            Assert.Contains(entries, entry => entry.Name == "B.txt" && entry.ParentId == folder.Id);
        }
    }

    [Fact]
    public async Task BinarySaveDoesNotWarnForCaseDistinctPaths()
    {
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("catalog.scd");
        var formats = new FileFormatManager([new LegacyScdPlugin(), new LegacyScdBinaryPlugin()]);
        CatalogDocument[] documents =
        [
            new() { Id = "mixed", Name = "Readme.txt", Size = 24 },
            new() { Id = "upper", Name = "README.txt", Size = 24 }
        ];

        Assert.True(await new CatalogSaveService(formats).SaveAsync(target, documents, [], preview =>
        {
            Assert.DoesNotContain(preview.Items, item => item.Name == CaseLoss);
            return Task.FromResult(true);
        }, selectedFormatId: "legacy-scd-binary"));
        var entries = await new CatalogLoadService(formats).LoadWithFormatAsync(target,
            (payload, detectedFormat, _) => CatalogImport.ExtractCatalogEntriesForFormat(payload, detectedFormat, () => { }),
            new Progress<int>(_ => { }));
        Assert.Contains(entries, entry => entry.Name == "Readme.txt" && entry.ParentId is null);
        Assert.Contains(entries, entry => entry.Name == "README.txt" && entry.ParentId is null);
    }

    [Fact]
    public async Task BinarySaveAndReopenPreservesCaseDistinctRootFolders()
    {
        using var workspace = new TestWorkspace();
        var target = workspace.GetPath("catalog.scd");
        var formats = new FileFormatManager([new LegacyScdPlugin(), new LegacyScdBinaryPlugin()]);
        CatalogDocument[] documents =
        [
            new() { Id = "mixed", Name = "Library", Type = CatalogDocumentType.Folder },
            new() { Id = "upper", Name = "LIbrary", Type = CatalogDocumentType.Folder },
            new() { Id = "first", ParentId = "mixed", Name = "x.txt", Size = 24 },
            new() { Id = "second", ParentId = "upper", Name = "x.txt", Size = 24 }
        ];
        Assert.True(await new CatalogSaveService(formats).SaveAsync(target, documents, [], preview =>
        {
            Assert.DoesNotContain(preview.Items, item => item.Name == CaseLoss);
            return Task.FromResult(true);
        }, selectedFormatId: "legacy-scd-binary"));
        var entries = await new CatalogLoadService(formats).LoadWithFormatAsync(target,
            (payload, detectedFormat, _) => CatalogImport.ExtractCatalogEntriesForFormat(payload, detectedFormat, () => { }),
            new Progress<int>(_ => { }));
        var mixed = Assert.Single(entries, entry => entry.Name == "Library" && entry.ParentId is null);
        var upper = Assert.Single(entries, entry => entry.Name == "LIbrary" && entry.ParentId is null);
        Assert.Contains(entries, entry => entry.Name == "x.txt" && entry.ParentId == mixed.Id);
        Assert.Contains(entries, entry => entry.Name == "x.txt" && entry.ParentId == upper.Id);
    }

#endif
    [Theory]
    [InlineData("en", CaseLoss)]
    [InlineData("lt", "Atveriant sujungiami keliai, kurie skiriasi didžiosiomis ir mažosiomis raidėmis")]
    public void LegacyCaseCollisionLabelIsTranslated(string culture, string expected) =>
        Assert.Equal(expected, LocalizationService.Current.Get(AppUiKeys.DataLossFieldLegacyPathCaseCollision,
            CultureInfo.GetCultureInfo(culture)));
}
