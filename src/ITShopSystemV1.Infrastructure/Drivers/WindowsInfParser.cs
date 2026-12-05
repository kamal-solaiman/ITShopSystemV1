using System.Globalization;
using System.IO;
using System.Text;

namespace ITShopSystemV1.Infrastructure.Drivers;

/// <summary>
/// Pure managed, strictly read-only Windows .inf parser handling UTF-16LE/UTF-8/ANSI encodings,
/// line continuations ('\'), quoted strings, [Strings] token substitution, [Version],
/// [Manufacturer], platform-decorated [Models] sections, and Hardware ID extraction.
/// </summary>
public sealed class WindowsInfParser : IInfParser
{
    private const int MaxHardwareIdsPerInf = 250;

    public ParsedInfMetadata Parse(string infPath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(infPath) || !File.Exists(infPath))
        {
            return new ParsedInfMetadata
            {
                ParsedSuccessfully = false,
                InfPath = infPath ?? string.Empty,
                InfFileName = string.IsNullOrWhiteSpace(infPath) ? string.Empty : Path.GetFileName(infPath),
                ErrorMessage = "INF file does not exist."
            };
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            var rawLines = ReadInfLines(infPath, cancellationToken);
            var logicalLines = MergeContinuations(rawLines, cancellationToken);
            var sections = ParseSections(logicalLines, cancellationToken);

            var strings = BuildStringsLookup(sections);

            // [Version]
            var versionSection = GetSectionLines(sections, "Version");
            var versionValues = ParseKeyValueLines(versionSection);

            var signature = ResolveValue(GetValue(versionValues, "Signature"), strings);
            var hasWinNtSig = signature.Contains("$WINDOWS NT$", StringComparison.OrdinalIgnoreCase) ||
                              signature.Contains("$CHICAGO$", StringComparison.OrdinalIgnoreCase);

            var driverClass = ResolveValue(GetValue(versionValues, "Class"), strings);
            var classGuid = ResolveValue(GetValue(versionValues, "ClassGuid"), strings);
            var provider = ResolveValue(GetValue(versionValues, "Provider"), strings);

            var (driverDate, driverVersion) = ParseDriverVer(GetValue(versionValues, "DriverVer"));
            var catalogFile = ResolveCatalogFile(versionValues, strings);

            // [Manufacturer] -> Models sections
            var mfgSection = GetSectionLines(sections, "Manufacturer");
            var (manufacturerName, modelTargets, archSet) = ParseManufacturerSection(mfgSection, strings);

            if (string.IsNullOrWhiteSpace(manufacturerName))
            {
                manufacturerName = provider;
            }

            // Collect device descriptions and Hardware IDs from referenced [Models] sections
            var (driverName, deviceDescriptions, hardwareIds) = ParseModelsSections(sections, modelTargets, strings, cancellationToken);

            // Collect referenced files from [SourceDisksFiles*]
            var referencedFiles = ParseReferencedFiles(sections);

            // Fallback architecture hint from CatalogFile.* keys if [Manufacturer] lacked NT decorations
            if (archSet.Count == 0)
            {
                if (versionValues.ContainsKey("CatalogFile.ntamd64")) archSet.Add("x64");
                if (versionValues.ContainsKey("CatalogFile.ntarm64")) archSet.Add("ARM64");
                if (versionValues.ContainsKey("CatalogFile.ntx86")) archSet.Add("x86");
            }

            var archHint = archSet.Count switch
            {
                0 => string.Empty,
                1 => archSet.First(),
                _ => string.Join(" / ", archSet.OrderBy(a => a, StringComparer.OrdinalIgnoreCase))
            };

            return new ParsedInfMetadata
            {
                ParsedSuccessfully = true,
                InfPath = infPath,
                InfFileName = Path.GetFileName(infPath),
                DriverName = driverName,
                ProviderName = provider,
                ManufacturerName = manufacturerName,
                Version = driverVersion,
                Date = driverDate,
                DriverClass = driverClass,
                ClassGuid = classGuid,
                CatalogFile = catalogFile,
                ArchitectureHint = archHint,
                SupportedArchitectures = archSet.ToArray(),
                HardwareIds = hardwareIds,
                DeviceDescriptions = deviceDescriptions,
                ReferencedFiles = referencedFiles,
                HasWindowsNtSignature = hasWinNtSig
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (UnauthorizedAccessException ex)
        {
            return new ParsedInfMetadata
            {
                ParsedSuccessfully = false,
                InfPath = infPath,
                InfFileName = Path.GetFileName(infPath),
                ErrorMessage = $"Access denied reading INF: {ex.Message}"
            };
        }
        catch (Exception ex)
        {
            return new ParsedInfMetadata
            {
                ParsedSuccessfully = false,
                InfPath = infPath,
                InfFileName = Path.GetFileName(infPath),
                ErrorMessage = $"Failed parsing INF: {ex.Message}"
            };
        }
    }

    private static List<string> ReadInfLines(string infPath, CancellationToken cancellationToken)
    {
        using var stream = new FileStream(
            infPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);

        var length = stream.Length;
        if (length == 0)
        {
            return [];
        }

        // Read small BOM/encoding probe first.
        var probeLen = (int)Math.Min(512, length);
        var probe = new byte[probeLen];
        var read = stream.Read(probe, 0, probeLen);
        stream.Seek(0, SeekOrigin.Begin);

        var encoding = DetectEncoding(probe.AsSpan(0, read));
        using var reader = new StreamReader(stream, encoding, detectEncodingFromByteOrderMarks: true);

        var lines = new List<string>();
        while (reader.ReadLine() is { } line)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lines.Add(line);
        }

        return lines;
    }

    private static Encoding DetectEncoding(ReadOnlySpan<byte> probe)
    {
        if (probe.Length >= 2)
        {
            if (probe[0] == 0xFF && probe[1] == 0xFE) return Encoding.Unicode;
            if (probe[0] == 0xFE && probe[1] == 0xFF) return Encoding.BigEndianUnicode;
        }

        if (probe.Length >= 3 && probe[0] == 0xEF && probe[1] == 0xBB && probe[2] == 0xBF)
        {
            return Encoding.UTF8;
        }

        // Heuristic for un-BOMmed UTF-16LE INF files (even indices ASCII, odd indices 0x00).
        if (probe.Length >= 6)
        {
            var oddZeroCount = 0;
            var pairs = Math.Min(probe.Length / 2, 64);
            for (var i = 0; i < pairs; i++)
            {
                if (probe[(i * 2) + 1] == 0 && probe[i * 2] != 0)
                {
                    oddZeroCount++;
                }
            }

            if (oddZeroCount > pairs / 2)
            {
                return Encoding.Unicode;
            }
        }

        return Encoding.UTF8;
    }

    private static List<string> MergeContinuations(List<string> rawLines, CancellationToken cancellationToken)
    {
        var result = new List<string>(rawLines.Count);
        var sb = new StringBuilder();

        foreach (var raw in rawLines)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var clean = StripCommentOutsideQuotes(raw).Trim();
            if (clean.Length == 0)
            {
                if (sb.Length > 0)
                {
                    result.Add(sb.ToString());
                    sb.Clear();
                }

                continue;
            }

            if (clean.EndsWith('\\'))
            {
                sb.Append(clean[..^1].TrimEnd());
                sb.Append(' ');
            }
            else
            {
                if (sb.Length > 0)
                {
                    sb.Append(clean);
                    result.Add(sb.ToString());
                    sb.Clear();
                }
                else
                {
                    result.Add(clean);
                }
            }
        }

        if (sb.Length > 0)
        {
            result.Add(sb.ToString().Trim());
        }

        return result;
    }

    private static Dictionary<string, List<string>> ParseSections(
        List<string> lines,
        CancellationToken cancellationToken)
    {
        var sections = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        List<string>? currentSection = null;

        foreach (var line in lines)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (line.StartsWith('[') && line.EndsWith(']') && line.Length >= 3)
            {
                var sectionName = line[1..^1].Trim();
                if (!sections.TryGetValue(sectionName, out currentSection))
                {
                    currentSection = [];
                    sections[sectionName] = currentSection;
                }

                continue;
            }

            currentSection?.Add(line);
        }

        return sections;
    }

    private static Dictionary<string, string> BuildStringsLookup(Dictionary<string, List<string>> sections)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // Apply localized fallback sections first, then [Strings.0409], then [Strings] so invariant/0409 win.
        var orderedNames = sections.Keys
            .Where(k => k.StartsWith("Strings", StringComparison.OrdinalIgnoreCase))
            .OrderBy(k =>
                k.Equals("Strings", StringComparison.OrdinalIgnoreCase) ? 2 :
                k.Equals("Strings.0409", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
            .ThenBy(k => k, StringComparer.OrdinalIgnoreCase);

        foreach (var secName in orderedNames)
        {
            foreach (var kv in ParseKeyValueLines(sections[secName]))
            {
                map[kv.Key] = Unquote(kv.Value);
            }
        }

        return map;
    }

    private static Dictionary<string, string> ParseKeyValueLines(IReadOnlyList<string> lines)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines)
        {
            var eqIdx = FindEqualsOutsideQuotes(line);
            if (eqIdx <= 0)
            {
                continue;
            }

            var key = Unquote(line[..eqIdx].Trim());
            var val = line[(eqIdx + 1)..].Trim();
            if (!string.IsNullOrWhiteSpace(key))
            {
                dict[key] = val;
            }
        }

        return dict;
    }

    private static (string Manufacturer, List<string> ModelSectionNames, HashSet<string> Architectures) ParseManufacturerSection(
        List<string> lines,
        Dictionary<string, string> strings)
    {
        var firstManufacturer = string.Empty;
        var modelSections = new List<string>();
        var architectures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var line in lines)
        {
            var eqIdx = FindEqualsOutsideQuotes(line);
            if (eqIdx <= 0)
            {
                continue;
            }

            var rawMfg = line[..eqIdx].Trim();
            var resolvedMfg = ResolveValue(rawMfg, strings);
            if (string.IsNullOrWhiteSpace(firstManufacturer) && !string.IsNullOrWhiteSpace(resolvedMfg))
            {
                firstManufacturer = resolvedMfg;
            }

            var rhsParts = SplitCsvOutsideQuotes(line[(eqIdx + 1)..]);
            if (rhsParts.Count == 0)
            {
                continue;
            }

            var baseModelSection = Unquote(rhsParts[0]).Trim();
            if (string.IsNullOrWhiteSpace(baseModelSection))
            {
                continue;
            }

            if (rhsParts.Count == 1)
            {
                modelSections.Add(baseModelSection);
            }
            else
            {
                for (var i = 1; i < rhsParts.Count; i++)
                {
                    var targetDec = Unquote(rhsParts[i]).Trim();
                    if (string.IsNullOrWhiteSpace(targetDec))
                    {
                        continue;
                    }

                    modelSections.Add($"{baseModelSection}.{targetDec}");

                    if (targetDec.StartsWith("NTamd64", StringComparison.OrdinalIgnoreCase))
                    {
                        architectures.Add("x64");
                    }
                    else if (targetDec.StartsWith("NTarm64", StringComparison.OrdinalIgnoreCase))
                    {
                        architectures.Add("ARM64");
                    }
                    else if (targetDec.StartsWith("NTx86", StringComparison.OrdinalIgnoreCase))
                    {
                        architectures.Add("x86");
                    }
                    else if (targetDec.StartsWith("NTia64", StringComparison.OrdinalIgnoreCase))
                    {
                        architectures.Add("IA64");
                    }
                }

                // Also keep base section in case INF omits decorated section header.
                modelSections.Add(baseModelSection);
            }
        }

        return (firstManufacturer, modelSections.Distinct(StringComparer.OrdinalIgnoreCase).ToList(), architectures);
    }

    private static (string DriverName, List<string> DeviceDescriptions, List<string> HardwareIds) ParseModelsSections(
        Dictionary<string, List<string>> sections,
        List<string> modelTargets,
        Dictionary<string, string> strings,
        CancellationToken cancellationToken)
    {
        var firstDriverName = string.Empty;
        var descriptions = new List<string>();
        var seenDescriptions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hwIds = new List<string>();
        var seenHwIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var matchedSections = new List<string>();
        foreach (var target in modelTargets)
        {
            foreach (var sectionKey in sections.Keys)
            {
                if (sectionKey.Equals(target, StringComparison.OrdinalIgnoreCase) ||
                    sectionKey.StartsWith(target + ".", StringComparison.OrdinalIgnoreCase))
                {
                    matchedSections.Add(sectionKey);
                }
            }
        }

        foreach (var secKey in matchedSections.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            foreach (var line in sections[secKey])
            {
                cancellationToken.ThrowIfCancellationRequested();

                var eqIdx = FindEqualsOutsideQuotes(line);
                if (eqIdx <= 0)
                {
                    continue;
                }

                var rawDesc = line[..eqIdx].Trim();
                var resolvedDesc = ResolveValue(rawDesc, strings);
                if (!string.IsNullOrWhiteSpace(resolvedDesc) && !resolvedDesc.StartsWith('%'))
                {
                    if (string.IsNullOrWhiteSpace(firstDriverName))
                    {
                        firstDriverName = resolvedDesc;
                    }

                    if (descriptions.Count < MaxHardwareIdsPerInf && seenDescriptions.Add(resolvedDesc))
                    {
                        descriptions.Add(resolvedDesc);
                    }
                }

                var rhsFields = SplitCsvOutsideQuotes(line[(eqIdx + 1)..]);
                // Format: InstallSection [, HardwareId [, CompatibleId...]]
                for (var i = 1; i < rhsFields.Count; i++)
                {
                    if (hwIds.Count >= MaxHardwareIdsPerInf)
                    {
                        break;
                    }

                    var hwid = ResolveValue(rhsFields[i], strings).Trim();
                    if (!string.IsNullOrWhiteSpace(hwid) &&
                        hwid != "*" &&
                        seenHwIds.Add(hwid))
                    {
                        hwIds.Add(hwid);
                    }
                }
            }
        }

        return (firstDriverName, descriptions, hwIds);
    }

    private static List<string> ParseReferencedFiles(Dictionary<string, List<string>> sections)
    {
        var files = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var kvp in sections)
        {
            if (!kvp.Key.StartsWith("SourceDisksFiles", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var line in kvp.Value)
            {
                var eqIdx = FindEqualsOutsideQuotes(line);
                if (eqIdx <= 0)
                {
                    continue;
                }

                var fileName = Unquote(line[..eqIdx].Trim());
                if (!string.IsNullOrWhiteSpace(fileName) && seen.Add(fileName))
                {
                    files.Add(fileName);
                }
            }
        }

        return files;
    }

    private static (string Date, string Version) ParseDriverVer(string rawDriverVer)
    {
        if (string.IsNullOrWhiteSpace(rawDriverVer))
        {
            return (string.Empty, string.Empty);
        }

        var parts = SplitCsvOutsideQuotes(rawDriverVer);
        var rawDate = parts.Count >= 1 ? Unquote(parts[0]).Trim() : string.Empty;
        var rawVer = parts.Count >= 2 ? Unquote(parts[1]).Trim() : string.Empty;

        var formattedDate = rawDate;
        if (!string.IsNullOrWhiteSpace(rawDate) &&
            DateTime.TryParseExact(
                rawDate,
                ["MM/dd/yyyy", "M/d/yyyy", "yyyy-MM-dd"],
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var parsedDate))
        {
            formattedDate = parsedDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        return (formattedDate, rawVer);
    }

    private static string ResolveCatalogFile(
        Dictionary<string, string> versionValues,
        Dictionary<string, string> strings)
    {
        string[] candidates =
        [
            "CatalogFile.ntamd64",
            "CatalogFile.ntarm64",
            "CatalogFile.ntx86",
            "CatalogFile.NT",
            "CatalogFile"
        ];

        foreach (var key in candidates)
        {
            var raw = GetValue(versionValues, key);
            if (!string.IsNullOrWhiteSpace(raw))
            {
                return ResolveValue(raw, strings);
            }
        }

        return string.Empty;
    }

    private static List<string> GetSectionLines(Dictionary<string, List<string>> sections, string name) =>
        sections.TryGetValue(name, out var list) ? list : [];

    private static string GetValue(Dictionary<string, string> dict, string key) =>
        dict.TryGetValue(key, out var val) ? val : string.Empty;

    private static string ResolveValue(string raw, Dictionary<string, string> strings)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var unquoted = Unquote(raw.Trim());
        if (!unquoted.Contains('%'))
        {
            return unquoted.Trim();
        }

        var sb = new StringBuilder(unquoted.Length);
        var i = 0;
        while (i < unquoted.Length)
        {
            if (unquoted[i] == '%')
            {
                if (i + 1 < unquoted.Length && unquoted[i + 1] == '%')
                {
                    sb.Append('%');
                    i += 2;
                    continue;
                }

                var closeIdx = unquoted.IndexOf('%', i + 1);
                if (closeIdx > i + 1)
                {
                    var token = unquoted[(i + 1)..closeIdx];
                    if (strings.TryGetValue(token, out var replacement))
                    {
                        sb.Append(replacement);
                    }
                    else
                    {
                        sb.Append('%').Append(token).Append('%');
                    }

                    i = closeIdx + 1;
                    continue;
                }
            }

            sb.Append(unquoted[i]);
            i++;
        }

        return sb.ToString().Trim();
    }

    private static string Unquote(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[^1] == '"')
        {
            return trimmed[1..^1];
        }

        return trimmed;
    }

    private static string StripCommentOutsideQuotes(string line)
    {
        var inQuotes = false;
        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (ch == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (ch == ';' && !inQuotes)
            {
                return line[..i];
            }
        }

        return line;
    }

    private static int FindEqualsOutsideQuotes(string line)
    {
        var inQuotes = false;
        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (ch == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (ch == '=' && !inQuotes)
            {
                return i;
            }
        }

        return -1;
    }

    private static List<string> SplitCsvOutsideQuotes(string text)
    {
        var items = new List<string>();
        var inQuotes = false;
        var start = 0;

        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (ch == ',' && !inQuotes)
            {
                items.Add(text[start..i].Trim());
                start = i + 1;
            }
        }

        if (start <= text.Length)
        {
            items.Add(text[start..].Trim());
        }

        return items;
    }
}
