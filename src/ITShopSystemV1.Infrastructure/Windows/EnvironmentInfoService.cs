using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Core.Models;
using Microsoft.Win32;

namespace ITShopSystemV1.Infrastructure.Windows;

/// <summary>
/// Inspects the runtime environment, including WinPE detection and elevation status.
/// </summary>
public sealed class EnvironmentInfoService : IEnvironmentInfoService
{
    private readonly string _logDirectory;

    public EnvironmentInfoService(string logDirectory)
    {
        _logDirectory = logDirectory ?? string.Empty;
    }

    public static bool DetectWinPE()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            using var miniNtKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\MiniNT");
            return miniNtKey is not null;
        }
        catch
        {
            return false;
        }
    }

    public static bool DetectElevation()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public EnvironmentInfo GetCurrentEnvironment()
    {
        var isWinPE = DetectWinPE();
        var mode = OperatingSystem.IsWindows()
            ? (isWinPE ? RuntimeEnvironmentMode.WinPE : RuntimeEnvironmentMode.StandardWindows)
            : RuntimeEnvironmentMode.Unknown;

        var entryVersion = Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "1.0.0";

        return new EnvironmentInfo
        {
            Mode = mode,
            OperatingSystemDescription = RuntimeInformation.OSDescription,
            Architecture = RuntimeInformation.ProcessArchitecture.ToString(),
            IsElevated = DetectElevation(),
            DotNetVersion = RuntimeInformation.FrameworkDescription,
            ApplicationVersion = entryVersion,
            LogDirectory = _logDirectory,
            MachineName = Environment.MachineName
        };
    }
}
