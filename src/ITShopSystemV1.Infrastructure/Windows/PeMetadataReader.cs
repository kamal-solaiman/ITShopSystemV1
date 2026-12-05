using System.Diagnostics;
using System.IO;

namespace ITShopSystemV1.Infrastructure.Windows;

/// <summary>
/// Read-only PE COFF header and FileVersionInfo reader.
/// </summary>
public sealed class PeMetadataReader : IPeMetadataReader
{
    private const ushort PeMachineI386 = 0x014C;
    private const ushort PeMachineAmd64 = 0x8664;
    private const ushort PeMachineArm64 = 0xAA64;

    public PeBinaryMetadata ReadMetadata(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return new PeBinaryMetadata();
        }

        var arch = ReadPeMachineArchitecture(filePath);
        var fileVersion = string.Empty;
        var productVersion = string.Empty;

        try
        {
            if (OperatingSystem.IsWindows())
            {
                var info = FileVersionInfo.GetVersionInfo(filePath);
                fileVersion = info.FileVersion?.Trim() ?? string.Empty;
                productVersion = info.ProductVersion?.Trim() ?? string.Empty;
            }
        }
        catch
        {
            // Ignore missing/unreadable version resource; PE machine arch may still succeed.
        }

        return new PeBinaryMetadata
        {
            Architecture = arch,
            FileVersion = fileVersion,
            ProductVersion = productVersion
        };
    }

    private static string ReadPeMachineArchitecture(string filePath)
    {
        try
        {
            using var stream = new FileStream(
                filePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);

            if (stream.Length < 64)
            {
                return "Unavailable";
            }

            using var reader = new BinaryReader(stream);
            if (reader.ReadUInt16() != 0x5A4D) // "MZ"
            {
                return "Unavailable";
            }

            stream.Seek(0x3C, SeekOrigin.Begin);
            var peHeaderOffset = reader.ReadInt32();
            if (peHeaderOffset < 0 || peHeaderOffset + 6 > stream.Length)
            {
                return "Unavailable";
            }

            stream.Seek(peHeaderOffset, SeekOrigin.Begin);
            if (reader.ReadUInt32() != 0x00004550) // "PE\0\0"
            {
                return "Unavailable";
            }

            var machine = reader.ReadUInt16();
            return machine switch
            {
                PeMachineAmd64 => "x64",
                PeMachineArm64 => "ARM64",
                PeMachineI386 => "x86",
                _ => $"Unknown (0x{machine:X4})"
            };
        }
        catch
        {
            return "Unavailable";
        }
    }
}
