namespace ITShopSystemV1.Infrastructure.Drivers;

/// <summary>
/// Read-only inspection of driver package catalog (.cat) and embedded (.sys/.dll) digital signatures.
/// Distinguishes live host trust verification from offline package signature inspection.
/// </summary>
public interface IDriverSignatureInspector
{
    string InspectSignature(
        string packageDirectory,
        string catalogFileName,
        IReadOnlyList<string> packageFiles,
        bool isOnlineTarget);
}
