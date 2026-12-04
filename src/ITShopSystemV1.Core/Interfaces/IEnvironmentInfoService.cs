using ITShopSystemV1.Core.Models;

namespace ITShopSystemV1.Core.Interfaces;

/// <summary>
/// Inspects current runtime environment details including Windows vs WinPE detection.
/// </summary>
public interface IEnvironmentInfoService
{
    EnvironmentInfo GetCurrentEnvironment();
}
