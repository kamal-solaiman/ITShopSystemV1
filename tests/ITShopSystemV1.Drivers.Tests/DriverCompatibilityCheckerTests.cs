using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Core.Models;
using ITShopSystemV1.Infrastructure.Drivers;
using Xunit;

namespace ITShopSystemV1.Drivers.Tests;

public sealed class DriverCompatibilityCheckerTests
{
    private readonly DriverCompatibilityChecker _checker = new();

    private static WindowsInstallation CreateTarget(string arch = "x64", string windowsDir = @"C:\Windows") => new()
    {
        Id = "target-win",
        IsCurrentWindows = true,
        Confidence = WindowsDetectionConfidence.ValidInstallation,
        SystemInfo = new WindowsSystemInformation
        {
            ProductName = "Windows 11 Pro",
            Architecture = arch,
            Version = "10.0.22631",
            WindowsDirectory = windowsDir,
            SystemDirectory = windowsDir + @"\System32",
            InstallationPath = windowsDir
        }
    };

    private static BackupDiscoveryPackage CreateBackupPackage(
        string arch = "x64",
        string version = "31.0.101.5186",
        string signature = "Signed (Catalog Verified)",
        bool isValid = true,
        bool isVerified = true) => new()
        {
            PackageId = "pkg-1",
            DriverName = "Intel Iris Xe Graphics",
            Provider = "Intel Corporation",
            DriverClass = "Display",
            OriginalInf = "iigd_dch.inf",
            InfPath = @"D:\Backup\iigd_dch.inf",
            FullPackagePath = @"D:\Backup",
            Architecture = arch,
            Version = version,
            DigitalSignature = signature,
            IsValidForRestoration = isValid,
            IsVerified = isVerified,
            AssociatedHardwareIds = [@"PCI\VEN_8086&DEV_9A49"]
        };

    [Fact]
    public void Evaluate_MatchingArchVerifiedSignedAndNoDowngrade_ReturnsCompatible()
    {
        var eval = _checker.Evaluate(CreateBackupPackage(), CreateTarget("x64"));

        Assert.Equal(DriverCompatibilityStatus.Compatible, eval.Status);
        Assert.True(eval.IsEligible);
        Assert.False(eval.IsOlderThanInstalled);
        Assert.Empty(eval.BlockingReasons);
    }

    [Fact]
    public void Evaluate_MismatchedArchitecture_ReturnsIncompatibleAndIneligible()
    {
        var eval = _checker.Evaluate(CreateBackupPackage(arch: "ARM64"), CreateTarget("x64"));

        Assert.Equal(DriverCompatibilityStatus.Incompatible, eval.Status);
        Assert.False(eval.IsEligible);
        Assert.Contains(eval.BlockingReasons, b => b.Contains("Architecture mismatch", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Evaluate_UnknownTargetOrDriverArchitecture_ReturnsUnknownCompatibilityWithWarning()
    {
        var eval = _checker.Evaluate(CreateBackupPackage(arch: "Unavailable"), CreateTarget("x64"));

        Assert.Equal(DriverCompatibilityStatus.UnknownCompatibility, eval.Status);
        Assert.True(eval.IsEligible);
        Assert.NotEmpty(eval.Warnings);
    }

    [Fact]
    public void Evaluate_UnsignedOrMissingCatalog_ReturnsCompatibleWithWarnings()
    {
        var eval = _checker.Evaluate(
            CreateBackupPackage(signature: "Unsigned / Missing Catalog"),
            CreateTarget("x64"));

        Assert.Equal(DriverCompatibilityStatus.CompatibleWithWarnings, eval.Status);
        Assert.True(eval.IsEligible);
        Assert.Contains(eval.Warnings, w => w.Contains("Signature", StringComparison.OrdinalIgnoreCase) || w.Contains("Unsigned", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Evaluate_OlderBackupDriverThanInstalled_FlagsDowngradeWarning()
    {
        var installed = new[]
        {
            new DriverPackageInfo
            {
                Id = "inst-1",
                DriverName = "Intel Iris Xe Graphics",
                OriginalInfName = "iigd_dch.inf",
                Version = "32.0.101.6000",
                HardwareIds = [@"PCI\VEN_8086&DEV_9A49"]
            }
        };

        var eval = _checker.Evaluate(
            CreateBackupPackage(version: "31.0.101.5186"),
            CreateTarget("x64"),
            installed);

        Assert.Equal(DriverCompatibilityStatus.CompatibleWithWarnings, eval.Status);
        Assert.True(eval.IsOlderThanInstalled);
        Assert.Equal("32.0.101.6000", eval.ExistingInstalledVersion);
        Assert.Contains(eval.Warnings, w => w.Contains("older", StringComparison.OrdinalIgnoreCase) || w.Contains("downgrade", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Evaluate_InvalidPackage_ReturnsIncompatible()
    {
        var pkg = CreateBackupPackage(isValid: false) with
        {
            ValidationErrors = ["Missing required INF file."]
        };

        var eval = _checker.Evaluate(pkg, CreateTarget("x64"));

        Assert.Equal(DriverCompatibilityStatus.Incompatible, eval.Status);
        Assert.False(eval.IsEligible);
    }
}
