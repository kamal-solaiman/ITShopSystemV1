using System.IO;
using System.Runtime.InteropServices;
using ITShopSystemV1.Core.Interfaces;
using Microsoft.Win32;

namespace ITShopSystemV1.Infrastructure.Windows;

/// <summary>
/// Live Windows OS metadata reader using RegistryView.Registry64 and Win32 system directories.
/// </summary>
public sealed class CurrentWindowsRegistryReader : ICurrentWindowsRegistryReader
{
    private readonly IAppLogger _logger;

    public CurrentWindowsRegistryReader(IAppLogger logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public CurrentWindowsSnapshot ReadCurrentWindows()
    {
        if (!OperatingSystem.IsWindows())
        {
            return new CurrentWindowsSnapshot
            {
                IsSupportedPlatform = false
            };
        }

        var systemDirectory = Environment.SystemDirectory;
        var windowsDirectory = !string.IsNullOrWhiteSpace(systemDirectory)
            ? Directory.GetParent(systemDirectory)?.FullName ?? string.Empty
            : string.Empty;

        if (string.IsNullOrWhiteSpace(windowsDirectory))
        {
            windowsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        }

        var systemDrive = !string.IsNullOrWhiteSpace(windowsDirectory)
            ? Path.GetPathRoot(windowsDirectory)?.TrimEnd('\\') ?? string.Empty
            : string.Empty;

        var productName = string.Empty;
        var editionId = string.Empty;
        var displayVersion = string.Empty;
        var releaseId = string.Empty;
        var buildNumber = string.Empty;
        uint? ubr = null;
        uint? major = null;
        uint? minor = null;
        var currentVersion = string.Empty;
        var installationType = string.Empty;
        var isWinPe = false;

        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var cvKey = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", writable: false);
            if (cvKey is not null)
            {
                productName = cvKey.GetValue("ProductName")?.ToString()?.Trim() ?? string.Empty;
                editionId = cvKey.GetValue("EditionID")?.ToString()?.Trim() ?? string.Empty;
                displayVersion = cvKey.GetValue("DisplayVersion")?.ToString()?.Trim() ?? string.Empty;
                releaseId = cvKey.GetValue("ReleaseId")?.ToString()?.Trim() ?? string.Empty;
                buildNumber = (cvKey.GetValue("CurrentBuildNumber") ?? cvKey.GetValue("CurrentBuild"))?.ToString()?.Trim() ?? string.Empty;
                currentVersion = cvKey.GetValue("CurrentVersion")?.ToString()?.Trim() ?? string.Empty;
                installationType = cvKey.GetValue("InstallationType")?.ToString()?.Trim() ?? string.Empty;

                ubr = TryReadDword(cvKey.GetValue("UBR"));
                major = TryReadDword(cvKey.GetValue("CurrentMajorVersionNumber"));
                minor = TryReadDword(cvKey.GetValue("CurrentMinorVersionNumber"));
            }

            using var miniNtKey = hklm.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\MiniNT", writable: false);
            isWinPe = miniNtKey is not null ||
                      string.Equals(installationType, "WindowsPE", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            _logger.Warning("Failed reading live Windows registry keys; falling back to OS APIs: {Message}", ex.Message);
        }

        if (string.IsNullOrWhiteSpace(buildNumber))
        {
            buildNumber = Environment.OSVersion.Version.Build.ToString();
        }

        if (!major.HasValue)
        {
            major = (uint)Environment.OSVersion.Version.Major;
            minor = (uint)Environment.OSVersion.Version.Minor;
        }

        var arch = RuntimeInformation.OSArchitecture switch
        {
            Architecture.X64 => "x64",
            Architecture.Arm64 => "ARM64",
            Architecture.X86 => "x86",
            _ => RuntimeInformation.OSArchitecture.ToString()
        };

        return new CurrentWindowsSnapshot
        {
            IsSupportedPlatform = true,
            WindowsDirectory = windowsDirectory,
            SystemDirectory = systemDirectory,
            SystemDrive = systemDrive,
            ProductName = productName,
            EditionId = editionId,
            DisplayVersion = displayVersion,
            ReleaseId = releaseId,
            CurrentBuildNumber = buildNumber,
            UpdateBuildRevision = ubr,
            MajorVersion = major,
            MinorVersion = minor,
            CurrentVersion = currentVersion,
            Architecture = arch,
            InstallationType = installationType,
            IsWinPE = isWinPe
        };
    }

    private static uint? TryReadDword(object? value) => value switch
    {
        int i when i >= 0 => (uint)i,
        uint u => u,
        string s when uint.TryParse(s, out var parsed) => parsed,
        _ => null
    };
}
