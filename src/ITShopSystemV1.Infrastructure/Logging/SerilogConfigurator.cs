using ITShopSystemV1.Core.Common;
using Serilog;
using Serilog.Events;

namespace ITShopSystemV1.Infrastructure.Logging;

/// <summary>
/// Configures structured Serilog logging with WinPE-safe log directory resolution.
/// </summary>
public static class SerilogConfigurator
{
    public static string ResolveLogDirectory(bool isWinPE = false)
    {
        var candidates = new List<string>();

        if (isWinPE)
        {
            candidates.Add(Path.Combine(AppContext.BaseDirectory, "Logs"));
            candidates.Add(Path.Combine(Path.GetTempPath(), AppConstants.ApplicationName, "Logs"));
        }
        else
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(localAppData))
            {
                candidates.Add(Path.Combine(localAppData, AppConstants.ApplicationName, "Logs"));
            }

            candidates.Add(Path.Combine(AppContext.BaseDirectory, "Logs"));
            candidates.Add(Path.Combine(Path.GetTempPath(), AppConstants.ApplicationName, "Logs"));
        }

        foreach (var candidate in candidates)
        {
            if (TryEnsureWritableDirectory(candidate))
            {
                return candidate;
            }
        }

        return Path.GetTempPath();
    }

    public static ILogger CreateLogger(string logDirectory)
    {
        var logFilePath = Path.Combine(logDirectory, "itshopsystem-.log");

        return new LoggerConfiguration()
            .MinimumLevel.Debug()
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .MinimumLevel.Override("System", LogEventLevel.Warning)
            .Enrich.FromLogContext()
            .WriteTo.File(
                path: logFilePath,
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                shared: true,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {Message:lj}{NewLine}{Exception}")
            .CreateLogger();
    }

    private static bool TryEnsureWritableDirectory(string directoryPath)
    {
        try
        {
            Directory.CreateDirectory(directoryPath);
            var probeFile = Path.Combine(directoryPath, $".write-probe-{Guid.NewGuid():N}.tmp");
            File.WriteAllText(probeFile, string.Empty);
            File.Delete(probeFile);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
