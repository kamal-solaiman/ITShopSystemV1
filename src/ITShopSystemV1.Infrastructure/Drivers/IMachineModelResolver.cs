using ITShopSystemV1.Core.Models;

namespace ITShopSystemV1.Infrastructure.Drivers;

/// <summary>
/// Resolves a reliable, non-fabricated computer/motherboard folder identifier for driver backups.
/// Strictly separates online host hardware identification from offline target identification.
/// </summary>
public interface IMachineModelResolver
{
    string ResolveComputerModelFolderName(WindowsInstallation target, string? overrideModel = null);
}
