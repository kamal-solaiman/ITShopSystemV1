using ITShopSystemV1.Core.Models;

namespace ITShopSystemV1.Core.Interfaces;

/// <summary>
/// Read-only inspection of host hardware, manufacturer/OEM identifiers, BIOS/firmware, baseboard, CPU, and RAM.
/// </summary>
public interface ISystemHardwareInfoService
{
    SystemHardwareInfo GetSystemHardwareInfo();
    Task<SystemHardwareInfo> GetSystemHardwareInfoAsync(CancellationToken cancellationToken = default);
}
