using ITShopSystemV1.Core.Enums;

namespace ITShopSystemV1.Infrastructure.Drivers;

/// <summary>
/// Classifies a parsed driver package into a functional hardware category.
/// </summary>
public interface IDriverClassifier
{
    DriverPackageCategory Classify(
        string driverClass,
        string classGuid,
        string driverName,
        string providerName,
        IReadOnlyList<string> hardwareIds);
}
