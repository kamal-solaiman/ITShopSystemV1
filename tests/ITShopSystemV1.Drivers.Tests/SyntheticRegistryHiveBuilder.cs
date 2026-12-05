using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace ITShopSystemV1.Drivers.Tests;

/// <summary>
/// Builds minimal valid Windows binary "regf" hive files strictly for unit testing read-only offline registry parsing.
/// </summary>
internal static class SyntheticRegistryHiveBuilder
{
    public static void WriteSoftwareHive(
        string outputPath,
        IReadOnlyDictionary<string, object> currentVersionValues)
    {
        var cells = new MemoryStream();

        uint AllocateCell(byte[] payload)
        {
            var offset = (uint)cells.Position;
            var rawSize = 4 + payload.Length;
            var alignedSize = (rawSize + 7) & ~7;

            Span<byte> sizeBuf = stackalloc byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(sizeBuf, -alignedSize);
            cells.Write(sizeBuf);
            cells.Write(payload);

            var padding = alignedSize - rawSize;
            if (padding > 0)
            {
                cells.Write(new byte[padding]);
            }

            return offset;
        }

        uint WriteNk(string name, uint subKeyCount, uint subListOffset, uint valueCount, uint valueListOffset)
        {
            var nameBytes = Encoding.Latin1.GetBytes(name);
            var buf = new byte[76 + nameBytes.Length];
            buf[0] = (byte)'n';
            buf[1] = (byte)'k';
            BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(2, 2), 0x0020);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(20, 4), subKeyCount);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(28, 4), subListOffset);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(36, 4), valueCount);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(40, 4), valueListOffset);
            BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(72, 2), (ushort)nameBytes.Length);
            nameBytes.CopyTo(buf, 76);
            return AllocateCell(buf);
        }

        uint WriteSubKeyListLh(uint childNkOffset)
        {
            var buf = new byte[4 + 8];
            buf[0] = (byte)'l';
            buf[1] = (byte)'h';
            BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(2, 2), 1);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(4, 4), childNkOffset);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(8, 4), 0x12345678);
            return AllocateCell(buf);
        }

        uint WriteVkString(string name, string value)
        {
            var dataBytes = Encoding.Unicode.GetBytes(value + "\0");
            var dataCellOffset = AllocateCell(dataBytes);
            var nameBytes = Encoding.Latin1.GetBytes(name);

            var buf = new byte[20 + nameBytes.Length];
            buf[0] = (byte)'v';
            buf[1] = (byte)'k';
            BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(2, 2), (ushort)nameBytes.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(4, 4), (uint)dataBytes.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(8, 4), dataCellOffset);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(12, 4), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(16, 2), 0x0001);
            nameBytes.CopyTo(buf, 20);
            return AllocateCell(buf);
        }

        uint WriteVkDwordInline(string name, uint value)
        {
            var nameBytes = Encoding.Latin1.GetBytes(name);
            var buf = new byte[20 + nameBytes.Length];
            buf[0] = (byte)'v';
            buf[1] = (byte)'k';
            BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(2, 2), (ushort)nameBytes.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(4, 4), 0x80000004);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(8, 4), value);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(12, 4), 4);
            BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(16, 2), 0x0001);
            nameBytes.CopyTo(buf, 20);
            return AllocateCell(buf);
        }

        var vkOffsets = new List<uint>();
        foreach (var kvp in currentVersionValues)
        {
            if (kvp.Value is uint dword)
            {
                vkOffsets.Add(WriteVkDwordInline(kvp.Key, dword));
            }
            else
            {
                vkOffsets.Add(WriteVkString(kvp.Key, kvp.Value?.ToString() ?? string.Empty));
            }
        }

        var valueListBuf = new byte[vkOffsets.Count * 4];
        for (var i = 0; i < vkOffsets.Count; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(valueListBuf.AsSpan(i * 4, 4), vkOffsets[i]);
        }

        var valueListOffset = vkOffsets.Count > 0 ? AllocateCell(valueListBuf) : 0xFFFFFFFF;

        var currentVersionNk = WriteNk("CurrentVersion", 0, 0xFFFFFFFF, (uint)vkOffsets.Count, valueListOffset);
        var windowsNtList = WriteSubKeyListLh(currentVersionNk);
        var windowsNtNk = WriteNk("Windows NT", 1, windowsNtList, 0, 0xFFFFFFFF);
        var microsoftList = WriteSubKeyListLh(windowsNtNk);
        var microsoftNk = WriteNk("Microsoft", 1, microsoftList, 0, 0xFFFFFFFF);
        var rootList = WriteSubKeyListLh(microsoftNk);
        var rootNk = WriteNk("CMI-CreateHive", 1, rootList, 0, 0xFFFFFFFF);

        var header = new byte[4096];
        header[0] = (byte)'r';
        header[1] = (byte)'e';
        header[2] = (byte)'g';
        header[3] = (byte)'f';
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(0x24, 4), rootNk);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(0x28, 4), (uint)cells.Length);

        var parentDir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrWhiteSpace(parentDir))
        {
            Directory.CreateDirectory(parentDir);
        }

        using var file = File.Create(outputPath);
        file.Write(header);
        cells.Position = 0;
        cells.CopyTo(file);
    }
}
