using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace ITShopSystemV1.Infrastructure.Windows;

/// <summary>
/// Pure managed, strictly read-only parser for Windows offline registry hive ("regf") files.
/// Never calls RegLoadKey and never opens hives with write access.
/// </summary>
public sealed class OfflineRegistryHiveReader : IOfflineRegistryReader
{
    private const int BaseHeaderSize = 4096;
    private const uint InvalidOffset = 0xFFFFFFFF;
    private const int MaxCellBytes = 1024 * 1024;
    private const int MaxSubListDepth = 8;

    private static readonly string[] TargetKeyPath =
    [
        "Microsoft",
        "Windows NT",
        "CurrentVersion"
    ];

    public OfflineWindowsRegistryMetadata ReadSoftwareCurrentVersion(
        string softwareHivePath,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(softwareHivePath) || !File.Exists(softwareHivePath))
        {
            return new OfflineWindowsRegistryMetadata
            {
                HiveParsed = false,
                ErrorMessage = "SOFTWARE hive file was not found."
            };
        }

        try
        {
            using var stream = new FileStream(
                softwareHivePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);

            if (stream.Length < BaseHeaderSize + 16)
            {
                return new OfflineWindowsRegistryMetadata
                {
                    HiveParsed = false,
                    ErrorMessage = "SOFTWARE hive file is truncated or too small."
                };
            }

            var header = new byte[BaseHeaderSize];
            ReadExactly(stream, header);

            if (header[0] != (byte)'r' || header[1] != (byte)'e' || header[2] != (byte)'g' || header[3] != (byte)'f')
            {
                return new OfflineWindowsRegistryMetadata
                {
                    HiveParsed = false,
                    ErrorMessage = "SOFTWARE file does not have a valid regf signature."
                };
            }

            var currentCellOffset = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(0x24, 4));
            if (currentCellOffset == InvalidOffset)
            {
                return new OfflineWindowsRegistryMetadata
                {
                    HiveParsed = false,
                    ErrorMessage = "SOFTWARE hive has no root key cell."
                };
            }

            foreach (var segment in TargetKeyPath)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var nkPayload = ReadCellPayload(stream, currentCellOffset);
                if (nkPayload is null || !IsKeyNode(nkPayload))
                {
                    return new OfflineWindowsRegistryMetadata
                    {
                        HiveParsed = false,
                        ErrorMessage = $"Failed to read key node while navigating to '{segment}'."
                    };
                }

                var nextOffset = FindSubKeyOffset(stream, nkPayload, segment, new HashSet<uint>(), 0, cancellationToken);
                if (!nextOffset.HasValue)
                {
                    return new OfflineWindowsRegistryMetadata
                    {
                        HiveParsed = false,
                        ErrorMessage = $"Key '{segment}' was not found in offline SOFTWARE hive."
                    };
                }

                currentCellOffset = nextOffset.Value;
            }

            var targetPayload = ReadCellPayload(stream, currentCellOffset);
            if (targetPayload is null || !IsKeyNode(targetPayload))
            {
                return new OfflineWindowsRegistryMetadata
                {
                    HiveParsed = false,
                    ErrorMessage = "Target CurrentVersion key cell is invalid."
                };
            }

            var values = ReadKeyValues(stream, targetPayload, cancellationToken);

            return new OfflineWindowsRegistryMetadata
            {
                HiveParsed = true,
                ProductName = GetStringValue(values, "ProductName"),
                EditionId = GetStringValue(values, "EditionID"),
                DisplayVersion = GetStringValue(values, "DisplayVersion"),
                ReleaseId = GetStringValue(values, "ReleaseId"),
                CurrentBuildNumber = FirstNonEmpty(
                    GetStringValue(values, "CurrentBuildNumber"),
                    GetStringValue(values, "CurrentBuild")),
                UpdateBuildRevision = GetDwordValue(values, "UBR"),
                MajorVersion = GetDwordValue(values, "CurrentMajorVersionNumber"),
                MinorVersion = GetDwordValue(values, "CurrentMinorVersionNumber"),
                CurrentVersion = GetStringValue(values, "CurrentVersion"),
                InstallationType = GetStringValue(values, "InstallationType"),
                PathName = GetStringValue(values, "PathName")
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (UnauthorizedAccessException ex)
        {
            return new OfflineWindowsRegistryMetadata
            {
                HiveParsed = false,
                ErrorMessage = $"Access denied reading offline SOFTWARE hive: {ex.Message}"
            };
        }
        catch (Exception ex)
        {
            return new OfflineWindowsRegistryMetadata
            {
                HiveParsed = false,
                ErrorMessage = $"Unable to parse offline SOFTWARE hive: {ex.Message}"
            };
        }
    }

    private static uint? FindSubKeyOffset(
        Stream stream,
        byte[] nkPayload,
        string targetName,
        HashSet<uint> visitedLists,
        int depth,
        CancellationToken cancellationToken)
    {
        if (nkPayload.Length < 76 || depth > MaxSubListDepth)
        {
            return null;
        }

        var subKeyCount = BinaryPrimitives.ReadUInt32LittleEndian(nkPayload.AsSpan(20, 4));
        var subKeysListOffset = BinaryPrimitives.ReadUInt32LittleEndian(nkPayload.AsSpan(28, 4));
        if (subKeyCount == 0 || subKeysListOffset == InvalidOffset)
        {
            return null;
        }

        return SearchSubKeyList(stream, subKeysListOffset, targetName, visitedLists, depth, cancellationToken);
    }

    private static uint? SearchSubKeyList(
        Stream stream,
        uint listOffset,
        string targetName,
        HashSet<uint> visitedLists,
        int depth,
        CancellationToken cancellationToken)
    {
        if (depth > MaxSubListDepth || listOffset == InvalidOffset || !visitedLists.Add(listOffset))
        {
            return null;
        }

        var listPayload = ReadCellPayload(stream, listOffset);
        if (listPayload is null || listPayload.Length < 4)
        {
            return null;
        }

        var sig0 = (char)listPayload[0];
        var sig1 = (char)listPayload[1];
        var count = BinaryPrimitives.ReadUInt16LittleEndian(listPayload.AsSpan(2, 2));

        if (sig0 == 'l' && (sig1 == 'f' || sig1 == 'h'))
        {
            for (var i = 0; i < count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var entryPos = 4 + (i * 8);
                if (entryPos + 8 > listPayload.Length)
                {
                    break;
                }

                var childOffset = BinaryPrimitives.ReadUInt32LittleEndian(listPayload.AsSpan(entryPos, 4));
                if (MatchesKeyName(stream, childOffset, targetName))
                {
                    return childOffset;
                }
            }
        }
        else if (sig0 == 'l' && sig1 == 'i')
        {
            for (var i = 0; i < count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var entryPos = 4 + (i * 4);
                if (entryPos + 4 > listPayload.Length)
                {
                    break;
                }

                var childOffset = BinaryPrimitives.ReadUInt32LittleEndian(listPayload.AsSpan(entryPos, 4));
                if (MatchesKeyName(stream, childOffset, targetName))
                {
                    return childOffset;
                }
            }
        }
        else if (sig0 == 'r' && sig1 == 'i')
        {
            for (var i = 0; i < count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var entryPos = 4 + (i * 4);
                if (entryPos + 4 > listPayload.Length)
                {
                    break;
                }

                var subListOffset = BinaryPrimitives.ReadUInt32LittleEndian(listPayload.AsSpan(entryPos, 4));
                var match = SearchSubKeyList(stream, subListOffset, targetName, visitedLists, depth + 1, cancellationToken);
                if (match.HasValue)
                {
                    return match;
                }
            }
        }

        return null;
    }

    private static bool MatchesKeyName(Stream stream, uint nkOffset, string targetName)
    {
        var childPayload = ReadCellPayload(stream, nkOffset);
        if (childPayload is null || !IsKeyNode(childPayload) || childPayload.Length < 76)
        {
            return false;
        }

        var flags = BinaryPrimitives.ReadUInt16LittleEndian(childPayload.AsSpan(2, 2));
        var nameLength = BinaryPrimitives.ReadUInt16LittleEndian(childPayload.AsSpan(72, 2));
        if (76 + nameLength > childPayload.Length)
        {
            return false;
        }

        var isCompressed = (flags & 0x0020) != 0;
        var keyName = DecodeName(childPayload.AsSpan(76, nameLength), isCompressed);
        return string.Equals(keyName, targetName, StringComparison.OrdinalIgnoreCase);
    }

    private static Dictionary<string, (uint DataType, byte[] Data)> ReadKeyValues(
        Stream stream,
        byte[] nkPayload,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<string, (uint DataType, byte[] Data)>(StringComparer.OrdinalIgnoreCase);
        if (nkPayload.Length < 44)
        {
            return result;
        }

        var valueCount = BinaryPrimitives.ReadUInt32LittleEndian(nkPayload.AsSpan(36, 4));
        var valueListOffset = BinaryPrimitives.ReadUInt32LittleEndian(nkPayload.AsSpan(40, 4));
        if (valueCount == 0 || valueListOffset == InvalidOffset || valueCount > 10000)
        {
            return result;
        }

        var listPayload = ReadCellPayload(stream, valueListOffset);
        if (listPayload is null)
        {
            return result;
        }

        var maxEntries = Math.Min((int)valueCount, listPayload.Length / 4);
        for (var i = 0; i < maxEntries; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var vkOffset = BinaryPrimitives.ReadUInt32LittleEndian(listPayload.AsSpan(i * 4, 4));
            var vkPayload = ReadCellPayload(stream, vkOffset);
            if (vkPayload is null || vkPayload.Length < 20)
            {
                continue;
            }

            if (vkPayload[0] != (byte)'v' || vkPayload[1] != (byte)'k')
            {
                continue;
            }

            var nameLength = BinaryPrimitives.ReadUInt16LittleEndian(vkPayload.AsSpan(2, 2));
            var rawDataLength = BinaryPrimitives.ReadUInt32LittleEndian(vkPayload.AsSpan(4, 4));
            var dataOffsetField = vkPayload.AsSpan(8, 4);
            var dataType = BinaryPrimitives.ReadUInt32LittleEndian(vkPayload.AsSpan(12, 4));
            var flags = BinaryPrimitives.ReadUInt16LittleEndian(vkPayload.AsSpan(16, 2));

            if (20 + nameLength > vkPayload.Length)
            {
                continue;
            }

            var isCompressed = (flags & 0x0001) != 0;
            var name = nameLength == 0
                ? string.Empty
                : DecodeName(vkPayload.AsSpan(20, nameLength), isCompressed);

            var isInline = (rawDataLength & 0x80000000) != 0;
            var actualLength = (int)(rawDataLength & 0x7FFFFFFF);
            if (actualLength < 0 || actualLength > MaxCellBytes)
            {
                continue;
            }

            byte[] dataBytes;
            if (isInline)
            {
                var inlineCount = Math.Min(actualLength, 4);
                dataBytes = dataOffsetField[..inlineCount].ToArray();
            }
            else if (actualLength == 0)
            {
                dataBytes = Array.Empty<byte>();
            }
            else
            {
                var dataCellOffset = BinaryPrimitives.ReadUInt32LittleEndian(dataOffsetField);
                var dataPayload = ReadCellPayload(stream, dataCellOffset);
                if (dataPayload is null)
                {
                    continue;
                }

                var copyCount = Math.Min(actualLength, dataPayload.Length);
                dataBytes = dataPayload.AsSpan(0, copyCount).ToArray();
            }

            result[name] = (dataType, dataBytes);
        }

        return result;
    }

    private static byte[]? ReadCellPayload(Stream stream, uint relativeOffset)
    {
        if (relativeOffset == InvalidOffset)
        {
            return null;
        }

        var absoluteOffset = BaseHeaderSize + (long)relativeOffset;
        if (absoluteOffset < BaseHeaderSize || absoluteOffset + 4 > stream.Length)
        {
            return null;
        }

        stream.Seek(absoluteOffset, SeekOrigin.Begin);
        Span<byte> sizeBytes = stackalloc byte[4];
        if (!TryReadExactly(stream, sizeBytes))
        {
            return null;
        }

        var rawSize = BinaryPrimitives.ReadInt32LittleEndian(sizeBytes);
        var cellSize = rawSize < 0 ? -rawSize : rawSize;
        if (cellSize <= 4 || cellSize > MaxCellBytes)
        {
            return null;
        }

        var payloadSize = cellSize - 4;
        if (absoluteOffset + 4 + payloadSize > stream.Length)
        {
            payloadSize = (int)(stream.Length - (absoluteOffset + 4));
            if (payloadSize <= 0)
            {
                return null;
            }
        }

        var payload = new byte[payloadSize];
        if (!TryReadExactly(stream, payload))
        {
            return null;
        }

        return payload;
    }

    private static bool IsKeyNode(byte[] payload) =>
        payload.Length >= 2 && payload[0] == (byte)'n' && payload[1] == (byte)'k';

    private static string DecodeName(ReadOnlySpan<byte> bytes, bool isCompressed) =>
        isCompressed ? Encoding.Latin1.GetString(bytes) : Encoding.Unicode.GetString(bytes);

    private static string GetStringValue(
        IReadOnlyDictionary<string, (uint DataType, byte[] Data)> values,
        string name)
    {
        if (!values.TryGetValue(name, out var entry) || entry.Data.Length == 0)
        {
            return string.Empty;
        }

        if (entry.DataType is 1 or 2)
        {
            return Encoding.Unicode.GetString(entry.Data).TrimEnd('\0').Trim();
        }

        return string.Empty;
    }

    private static uint? GetDwordValue(
        IReadOnlyDictionary<string, (uint DataType, byte[] Data)> values,
        string name)
    {
        if (!values.TryGetValue(name, out var entry) || entry.Data.Length < 4)
        {
            return null;
        }

        if (entry.DataType == 4)
        {
            return BinaryPrimitives.ReadUInt32LittleEndian(entry.Data);
        }

        return null;
    }

    private static string FirstNonEmpty(params string[] candidates) =>
        candidates.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c)) ?? string.Empty;

    private static void ReadExactly(Stream stream, byte[] buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = stream.Read(buffer, total, buffer.Length - total);
            if (read == 0)
            {
                throw new EndOfStreamException("Unexpected end of registry hive stream.");
            }

            total += read;
        }
    }

    private static bool TryReadExactly(Stream stream, Span<byte> buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = stream.Read(buffer[total..]);
            if (read == 0)
            {
                return false;
            }

            total += read;
        }

        return true;
    }
}
