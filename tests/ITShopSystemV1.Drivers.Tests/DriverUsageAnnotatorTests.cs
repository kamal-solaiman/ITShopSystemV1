using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Core.Models;
using ITShopSystemV1.Infrastructure.Drivers;
using Xunit;

namespace ITShopSystemV1.Drivers.Tests;

public sealed class DriverUsageAnnotatorTests
{
    private static DriverPackageInfo Pkg(string id, string published, string original = "", string infName = "x.inf") => new()
    {
        Id = id,
        DriverName = id,
        InfName = infName,
        OriginalInfName = original,
        PublishedInfName = published,
        Architecture = "x64",
        Category = DriverPackageCategory.Other,
        Status = DriverPackageStatus.Analyzed
    };

    [Fact]
    public void NormalizeInfNames_KeepsOnlyInfFileNamesLowerCasedAndIgnoresJunk()
    {
        var result = DriverUsageAnnotator.NormalizeInfNames(
        [
            "oem12.inf",
            "C:\\Windows\\INF\\OEM13.INF",
            "/windows/inf/oem14.inf",
            null,
            "  ",
            "notadriver.txt"
        ]);

        Assert.Equal(3, result.Count);
        Assert.Contains("oem12.inf", result);
        Assert.Contains("oem13.inf", result);
        Assert.Contains("oem14.inf", result);
    }

    [Fact]
    public void Annotate_WithUnknownUsage_LeavesIsInUseNull()
    {
        var annotated = DriverUsageAnnotator.Annotate([Pkg("a", "oem1.inf")], infNamesInUse: null);

        Assert.Null(annotated[0].IsInUse);
    }

    [Fact]
    public void Annotate_MarksBoundPackagesTrueAndOthersFalse_CaseInsensitive()
    {
        var inUse = DriverUsageAnnotator.NormalizeInfNames(["OEM1.inf", "display.inf"]);

        var annotated = DriverUsageAnnotator.Annotate(
        [
            Pkg("bound", "oem1.inf"),
            Pkg("unbound", "oem2.inf"),
            Pkg("inbox-bound", string.Empty, original: "display.inf"),
            Pkg("inbox-unbound", string.Empty, original: "other.inf")
        ], inUse);

        Assert.True(annotated[0].IsInUse == true);
        Assert.True(annotated[1].IsInUse == false);
        Assert.True(annotated[2].IsInUse == true);
        Assert.True(annotated[3].IsInUse == false);
    }
}
