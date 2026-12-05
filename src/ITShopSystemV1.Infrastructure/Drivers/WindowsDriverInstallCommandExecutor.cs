using System.Diagnostics;
using System.IO;
using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Core.Interfaces;

namespace ITShopSystemV1.Infrastructure.Drivers;

/// <summary>
/// Executes official Windows package-level driver servicing commands:
/// - Online live OS: pnputil.exe /add-driver &lt;inf&gt; /install
/// - Offline Windows: dism.exe /English /Image:&lt;root&gt; /Add-Driver /Driver:&lt;inf&gt;
/// Never passes /force or /ForceUnsigned and never bypasses signature enforcement.
/// </summary>
public sealed class WindowsDriverInstallCommandExecutor : IDriverInstallCommandExecutor
{
    private const string OnlineMethodName = "PnPUtil (pnputil.exe /add-driver /install)";
    private const string OfflineMethodName = "DISM Offline Servicing (dism.exe /Image /Add-Driver)";

    private readonly IAppLogger _logger;

    public WindowsDriverInstallCommandExecutor(IAppLogger logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<DriverInstallCommandOutcome> InstallOnlinePackageAsync(
        string infPath,
        CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows())
        {
            return new DriverInstallCommandOutcome
            {
                Status = DriverPackageRestorationStatus.Failed,
                Method = OnlineMethodName,
                ErrorText = "Online driver installation via PnPUtil is supported only on Windows."
            };
        }

        if (string.IsNullOrWhiteSpace(infPath) || !File.Exists(infPath))
        {
            return new DriverInstallCommandOutcome
            {
                Status = DriverPackageRestorationStatus.Failed,
                Method = OnlineMethodName,
                ErrorText = $"Driver INF file does not exist: '{infPath}'."
            };
        }

        var pnputilPath = ResolveSystemToolPath("pnputil.exe");
        var psi = new ProcessStartInfo
        {
            FileName = pnputilPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add("/add-driver");
        psi.ArgumentList.Add(infPath);
        psi.ArgumentList.Add("/install");

        var (exitCode, stdout, stderr) = await RunProcessAsync(psi, cancellationToken).ConfigureAwait(false);
        var combinedOutput = CombineOutput(stdout, stderr);
        var warnings = new List<string>();

        if (exitCode == 0)
        {
            return new DriverInstallCommandOutcome
            {
                Status = DriverPackageRestorationStatus.Installed,
                Method = OnlineMethodName,
                ExitCode = exitCode,
                OutputText = combinedOutput
            };
        }

        if (exitCode == 3010)
        {
            warnings.Add("Windows requested a system reboot to complete driver activation (exit code 3010).");
            return new DriverInstallCommandOutcome
            {
                Status = DriverPackageRestorationStatus.Installed,
                Method = OnlineMethodName,
                ExitCode = exitCode,
                OutputText = combinedOutput,
                Warnings = warnings
            };
        }

        if (exitCode == 259)
        {
            warnings.Add("PnPUtil returned exit code 259: driver is already up to date or no matching device requires installation.");
            return new DriverInstallCommandOutcome
            {
                Status = DriverPackageRestorationStatus.Skipped,
                Method = OnlineMethodName,
                ExitCode = exitCode,
                OutputText = combinedOutput,
                Warnings = warnings
            };
        }

        var attentionNeeded = IsElevationOrPolicyError(exitCode, combinedOutput);
        return new DriverInstallCommandOutcome
        {
            Status = attentionNeeded
                ? DriverPackageRestorationStatus.RequiresAttention
                : DriverPackageRestorationStatus.Failed,
            Method = OnlineMethodName,
            ExitCode = exitCode,
            OutputText = combinedOutput,
            ErrorText = BuildFailureSummary("PnPUtil", exitCode, combinedOutput)
        };
    }

    public async Task<DriverInstallCommandOutcome> AddOfflinePackageAsync(
        string offlineImageRoot,
        string infPath,
        CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows())
        {
            return new DriverInstallCommandOutcome
            {
                Status = DriverPackageRestorationStatus.Failed,
                Method = OfflineMethodName,
                ErrorText = "Offline driver servicing via DISM is supported only on Windows / WinPE."
            };
        }

        if (string.IsNullOrWhiteSpace(offlineImageRoot) || !Directory.Exists(offlineImageRoot))
        {
            return new DriverInstallCommandOutcome
            {
                Status = DriverPackageRestorationStatus.Failed,
                Method = OfflineMethodName,
                ErrorText = $"Offline Windows image root does not exist: '{offlineImageRoot}'."
            };
        }

        if (!Directory.Exists(Path.Combine(offlineImageRoot, "Windows")))
        {
            return new DriverInstallCommandOutcome
            {
                Status = DriverPackageRestorationStatus.Failed,
                Method = OfflineMethodName,
                ErrorText = $"Offline Windows image root '{offlineImageRoot}' does not contain a Windows directory."
            };
        }

        if (IsHostOsImageRoot(offlineImageRoot))
        {
            return new DriverInstallCommandOutcome
            {
                Status = DriverPackageRestorationStatus.Failed,
                Method = OfflineMethodName,
                ErrorText = $"Safety abort: '{offlineImageRoot}' resolves to the currently running host Windows root. Offline servicing refused."
            };
        }

        if (string.IsNullOrWhiteSpace(infPath) || !File.Exists(infPath))
        {
            return new DriverInstallCommandOutcome
            {
                Status = DriverPackageRestorationStatus.Failed,
                Method = OfflineMethodName,
                ErrorText = $"Driver INF file does not exist: '{infPath}'."
            };
        }

        var dismPath = ResolveSystemToolPath("dism.exe");
        var psi = new ProcessStartInfo
        {
            FileName = dismPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add("/English");
        psi.ArgumentList.Add($"/Image:{offlineImageRoot}");
        psi.ArgumentList.Add("/Add-Driver");
        psi.ArgumentList.Add($"/Driver:{infPath}");

        var (exitCode, stdout, stderr) = await RunProcessAsync(psi, cancellationToken).ConfigureAwait(false);
        var combinedOutput = CombineOutput(stdout, stderr);
        var warnings = new List<string>();

        if (exitCode == 0)
        {
            return new DriverInstallCommandOutcome
            {
                Status = DriverPackageRestorationStatus.AddedToOfflineImage,
                Method = OfflineMethodName,
                ExitCode = exitCode,
                OutputText = combinedOutput
            };
        }

        if (exitCode == 3010)
        {
            warnings.Add("DISM staged the driver package into the offline image; activation completes when the target OS boots (exit code 3010).");
            return new DriverInstallCommandOutcome
            {
                Status = DriverPackageRestorationStatus.AddedToOfflineImage,
                Method = OfflineMethodName,
                ExitCode = exitCode,
                OutputText = combinedOutput,
                Warnings = warnings
            };
        }

        var attentionNeeded = IsElevationOrPolicyError(exitCode, combinedOutput);
        return new DriverInstallCommandOutcome
        {
            Status = attentionNeeded
                ? DriverPackageRestorationStatus.RequiresAttention
                : DriverPackageRestorationStatus.Failed,
            Method = OfflineMethodName,
            ExitCode = exitCode,
            OutputText = combinedOutput,
            ErrorText = BuildFailureSummary("DISM", exitCode, combinedOutput)
        };
    }

    private async Task<(int ExitCode, string Stdout, string Stderr)> RunProcessAsync(
        ProcessStartInfo psi,
        CancellationToken cancellationToken)
    {
        using var process = new Process { StartInfo = psi };
        try
        {
            if (!process.Start())
            {
                return (-1, string.Empty, $"Failed to start '{psi.FileName}'.");
            }

            var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);

            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            var outputs = await Task.WhenAll(stdoutTask, stderrTask).ConfigureAwait(false);
            return (process.ExitCode, outputs[0], outputs[1]);
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (Exception ex)
            {
                _logger.Warning("Failed terminating cancelled driver process {Tool}: {Message}", psi.FileName, ex.Message);
            }

            throw;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error executing {Tool}.", psi.FileName);
            return (-1, string.Empty, ex.Message);
        }
    }

    private static string ResolveSystemToolPath(string exeName)
    {
        var sys32 = Environment.SystemDirectory;
        if (!string.IsNullOrWhiteSpace(sys32))
        {
            var full = Path.Combine(sys32, exeName);
            if (File.Exists(full))
            {
                return full;
            }
        }

        return exeName;
    }

    private static bool IsHostOsImageRoot(string offlineImageRoot)
    {
        try
        {
            var hostWin = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (string.IsNullOrWhiteSpace(hostWin))
            {
                return false;
            }

            var hostRoot = Directory.GetParent(hostWin.TrimEnd('\\', '/'))?.FullName;
            if (string.IsNullOrWhiteSpace(hostRoot))
            {
                return false;
            }

            var normCandidate = Path.GetFullPath(offlineImageRoot).TrimEnd('\\', '/');
            var normHost = Path.GetFullPath(hostRoot).TrimEnd('\\', '/');
            return string.Equals(normCandidate, normHost, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsElevationOrPolicyError(int exitCode, string output)
    {
        if (exitCode is 5 or 740 or -536870332 or -536870333 or -2146500025)
        {
            return true;
        }

        return output.Contains("Access is denied", StringComparison.OrdinalIgnoreCase) ||
               output.Contains("elevated permissions", StringComparison.OrdinalIgnoreCase) ||
               output.Contains("requires elevation", StringComparison.OrdinalIgnoreCase) ||
               output.Contains("unsigned", StringComparison.OrdinalIgnoreCase) ||
               output.Contains("digital signature", StringComparison.OrdinalIgnoreCase) ||
               output.Contains("0x800f0247", StringComparison.OrdinalIgnoreCase) ||
               output.Contains("0x800f0242", StringComparison.OrdinalIgnoreCase);
    }

    private static string CombineOutput(string stdout, string stderr)
    {
        var parts = new[] { stdout?.Trim(), stderr?.Trim() }
            .Where(s => !string.IsNullOrWhiteSpace(s));
        return string.Join(Environment.NewLine, parts);
    }

    private static string BuildFailureSummary(string toolName, int exitCode, string output)
    {
        var firstLine = output
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(l => l.Contains("Error", StringComparison.OrdinalIgnoreCase) ||
                                 l.Contains("Failed", StringComparison.OrdinalIgnoreCase))
            ?? output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()
            ?? "No diagnostic output returned.";

        return $"{toolName} exited with code {exitCode}: {firstLine}";
    }
}
