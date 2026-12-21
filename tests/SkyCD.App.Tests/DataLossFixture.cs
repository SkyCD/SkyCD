using static SkyCD.App.Tests.DataLossFixture;
using SkyCD.SDK.FileFormats.DataLoss;

namespace SkyCD.App.Tests;

internal static class DataLossFixture
{
    public static FileFormatDataLossCollection Loss(FileFormatDataLossCategories category, long count)
    {
        var loss = new FileFormatDataLossCollection();
        loss.Add(category, count);
        return loss;
    }

    public static FileFormatDataLossCollection Loss(string reason, long count)
    {
        var loss = new FileFormatDataLossCollection();
        loss.Add(reason, count);
        return loss;
    }
}
