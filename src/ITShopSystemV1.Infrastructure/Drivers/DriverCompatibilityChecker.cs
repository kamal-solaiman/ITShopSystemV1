using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Core.Models;

namespace ITShopSystemV1.Infrastructure.Drivers;

/// <summary>
/// Evaluates driver architecture, integrity, signature state, hardware associations,
/// metadata completeness, and existing installed driver versions before restoration.
/// </summary>
public sealed class DriverCompatibilityChecker : IDriverCompatibilityChecker
{
    public DriverCompatibilityEvaluation Evaluate(
        BackupDiscoveryPackage package,
        WindowsInstallation targetWindows,
        IReadOnlyList<DriverPackageInfo>? existingInstalledPackages = null)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(targetWindows);

        var warnings = new List<string>();
        var blocking = new List<string>();

        // 1. Integrity & file validation
        if (!package.IsValidForRestoration || package.ValidationErrors.Count > 0)
        {
            foreach (var err in package.ValidationErrors)
            {
                blocking.Add(err);
            }

            if (blocking.Count == 0)
            {
                blocking.Add("Backup package failed validation or is missing required files.");
            }
        }

        if (!package.IsVerified)
        {
            warnings.Add(string.IsNullOrWhiteSpace(package.ManifestVerificationStatus)
                ? "Package is not verified against a signed manifest."
                : $"Package verification status: {package.ManifestVerificationStatus}.");
        }

        // 2. Architecture comparison
        var targetArch = NormalizeArch(targetWindows.SystemInfo.Architecture);
        var driverArchTokens = ParseDriverArchTokens(package.Architecture);

        var archKnown = !string.IsNullOrWhiteSpace(targetArch) && driverArchTokens.Count > 0;
        var matchesArch = false;
        var archMismatch = false;

        if (archKnown)
        {
            if (driverArchTokens.Contains("ALL", StringComparer.OrdinalIgnoreCase))
            {
                matchesArch = true;
            }
            else if (driverArchTokens.Contains(targetArch, StringComparer.OrdinalIgnoreCase))
            {
                matchesArch = true;
            }
            else
            {
                archMismatch = true;
                blocking.Add($"Architecture mismatch: package targets {package.Architecture}, but target Windows is {targetArch}.");
            }
        }
        else
        {
            warnings.Add(string.IsNullOrWhiteSpace(targetArch)
                ? "Target Windows architecture could not be determined; compatibility cannot be guaranteed."
                : "Driver package architecture could not be verified from INF or binary headers.");
        }

        // 3. Hardware associations & metadata completeness
        var hasHardware = package.AssociatedHardwareIds.Count > 0;
        if (!hasHardware)
        {
            warnings.Add("No Hardware ID associations were found in manifest or INF.");
        }

        if (string.IsNullOrWhiteSpace(package.DriverClass) ||
            string.Equals(package.DriverClass, "Unavailable", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(package.Provider) ||
            string.Equals(package.Provider, "Unavailable", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(package.Version) ||
            string.Equals(package.Version, "Unavailable", StringComparison.OrdinalIgnoreCase))
        {
            warnings.Add("Package is missing one or more metadata fields (Class, Provider, or Version).");
        }

        // 4. Signature information
        if (string.IsNullOrWhiteSpace(package.DigitalSignature) ||
            package.DigitalSignature.Contains("Unsigned", StringComparison.OrdinalIgnoreCase) ||
            package.DigitalSignature.Contains("No Catalog", StringComparison.OrdinalIgnoreCase) ||
            package.DigitalSignature.Contains("Catalog Missing", StringComparison.OrdinalIgnoreCase) ||
            package.DigitalSignature.Contains("Unverified", StringComparison.OrdinalIgnoreCase) ||
            package.DigitalSignature.Contains("Unavailable", StringComparison.OrdinalIgnoreCase))
        {
            warnings.Add($"Digital signature notice: {package.DigitalSignature}. Windows driver signature enforcement will not be bypassed.");
        }

        // 5. Existing installed driver comparison (downgrade guard)
        var existingVersion = string.Empty;
        var isOlder = false;
        if (existingInstalledPackages is not null && existingInstalledPackages.Count > 0)
        {
            var match = FindExistingMatch(package, existingInstalledPackages);
            if (match is not null && !string.IsNullOrWhiteSpace(match.Version))
            {
                existingVersion = match.Version;
                if (TryParseVersion(package.Version, out var backupVer) &&
                    TryParseVersion(match.Version, out var installedVer))
                {
                    if (backupVer < installedVer)
                    {
                        isOlder = true;
                        warnings.Add($"Backup driver version ({package.Version}) is older than the currently installed version ({match.Version}).");
                    }
                    else if (backupVer == installedVer)
                    {
                        warnings.Add($"Same driver version ({package.Version}) is already present on the target Windows installation.");
                    }
                }
            }
        }

        // 6. Final compatibility status
        DriverCompatibilityStatus status;
        bool isEligible;
        string summary;

        if (blocking.Count > 0 || archMismatch)
        {
            status = DriverCompatibilityStatus.Incompatible;
            isEligible = false;
            summary = blocking[0];
        }
        else if (!archKnown)
        {
            status = DriverCompatibilityStatus.UnknownCompatibility;
            isEligible = true;
            summary = warnings.Count > 0 ? warnings[0] : "Compatibility unknown; review carefully before restoring.";
        }
        else if (warnings.Count > 0)
        {
            status = DriverCompatibilityStatus.CompatibleWithWarnings;
            isEligible = true;
            summary = $"Compatible ({targetArch}) with {warnings.Count} warning(s).";
        }
        else
        {
            status = DriverCompatibilityStatus.Compatible;
            isEligible = true;
            summary = $"Compatible with {targetArch} target.";
        }

        return new DriverCompatibilityEvaluation
        {
            PackageId = package.PackageId,
            Status = status,
            IsEligible = isEligible,
            Summary = summary,
            TargetArchitecture = string.IsNullOrWhiteSpace(targetArch) ? "Unavailable" : targetArch,
            DriverArchitecture = string.IsNullOrWhiteSpace(package.Architecture) ? "Unavailable" : package.Architecture,
            MatchesTargetArchitecture = matchesArch,
            HasHardwareAssociations = hasHardware,
            ExistingInstalledVersion = existingVersion,
            IsOlderThanInstalled = isOlder,
            Warnings = warnings,
            BlockingReasons = blocking
        };
    }

    private static DriverPackageInfo? FindExistingMatch(
        BackupDiscoveryPackage backupPkg,
        IReadOnlyList<DriverPackageInfo> installed)
    {
        if (!string.IsNullOrWhiteSpace(backupPkg.OriginalInf))
        {
            var byOriginal = installed.FirstOrDefault(p =>
                !string.IsNullOrWhiteSpace(p.OriginalInfName) &&
                string.Equals(p.OriginalInfName, backupPkg.OriginalInf, StringComparison.OrdinalIgnoreCase) &&
                (string.IsNullOrWhiteSpace(backupPkg.ClassGuid) ||
                 string.IsNullOrWhiteSpace(p.ClassGuid) ||
                 string.Equals(p.ClassGuid, backupPkg.ClassGuid, StringComparison.OrdinalIgnoreCase)));

            if (byOriginal is not null)
            {
                return byOriginal;
            }
        }

        if (!string.IsNullOrWhiteSpace(backupPkg.PublishedInf))
        {
            var byPublished = installed.FirstOrDefault(p =>
                string.Equals(p.PublishedInfName, backupPkg.PublishedInf, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(p.InfName, backupPkg.PublishedInf, StringComparison.OrdinalIgnoreCase));

            if (byPublished is not null)
            {
                return byPublished;
            }
        }

        return null;
    }

    private static bool TryParseVersion(string raw, out Version version)
    {
        version = new Version(0, 0);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var token = raw.Split([' ', '-', ','], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return !string.IsNullOrWhiteSpace(token) && Version.TryParse(token, out version!);
    }

    private static string NormalizeArch(string arch)
    {
        if (string.IsNullOrWhiteSpace(arch) ||
            string.Equals(arch, "Unavailable", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(arch, "Unknown", StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        var trimmed = arch.Trim();
        if (trimmed.Contains("amd64", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("x64", StringComparison.OrdinalIgnoreCase))
        {
            return "x64";
        }
        if (trimmed.Contains("arm64", StringComparison.OrdinalIgnoreCase))
        {
            return "ARM64";
        }
        if (trimmed.Contains("x86", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("i386", StringComparison.OrdinalIgnoreCase))
        {
            return "x86";
        }

        return string.Empty;
    }

    private static List<string> ParseDriverArchTokens(string rawArch)
    {
        var tokens = new List<string>();
        if (string.IsNullOrWhiteSpace(rawArch) ||
            string.Equals(rawArch, "Unavailable", StringComparison.OrdinalIgnoreCase))
        {
            return tokens;
        }

        foreach (var part in rawArch.Split(['/', ',', ';', ' '], StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.Equals("All", StringComparison.OrdinalIgnoreCase) ||
                part.Equals("Any", StringComparison.OrdinalIgnoreCase))
            {
                tokens.Add("ALL");
                continue;
            }

            var norm = NormalizeArch(part);
            if (!string.IsNullOrWhiteSpace(norm) && !tokens.Contains(norm, StringComparer.OrdinalIgnoreCase))
            {
                tokens.Add(norm);
            }
        }

        return tokens;
    }
}
