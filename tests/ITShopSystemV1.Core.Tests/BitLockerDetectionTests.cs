using System.Text;
using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Infrastructure.Storage;
using Xunit;

namespace ITShopSystemV1.Core.Tests;

public sealed class BitLockerDetectionTests
{
    [Fact]
    public void ManageBdeOutputParser_ParsesProtectedDecryptedLockedSuspendedWaitingAndEncryptingVolumes()
    {
        const string sample = """
            BitLocker Drive Encryption: Configuration Tool version 10.0.22621
            Copyright (C) 2013 Microsoft Corporation. All rights reserved.

            Volume C: [Windows]
            [OS Volume]

                Size:                 475.84 GB
                BitLocker Version:    2.0
                Conversion Status:    Used Space Only Encrypted
                Percentage Encrypted: 100.0%
                Encryption Method:    XTS-AES 128
                Protection Status:    Protection On
                Lock Status:          Unlocked
                Key Protectors:
                    TPM
                    Numerical Password

            Volume D: [Data]
            [Data Volume]

                Size:                 454.99 GB
                BitLocker Version:    None
                Conversion Status:    Fully Decrypted
                Percentage Encrypted: 0.0%
                Encryption Method:    None
                Protection Status:    Protection Off
                Lock Status:          Unlocked
                Key Protectors:       None Found

            Volume E: [Label Unknown]
            [Data Volume]

                Size:                 Unknown GB
                BitLocker Version:    2.0
                Conversion Status:    Unknown
                Percentage Encrypted: Unknown%
                Encryption Method:    XTS-AES 256
                Protection Status:    Unknown
                Lock Status:          Locked
                Key Protectors:
                    Numerical Password

            Volume \\?\Volume{12345678-1234-1234-1234-1234567890ab}\ [Backup]
            [Data Volume]

                Size:                 200.00 GB
                BitLocker Version:    2.0
                Conversion Status:    Fully Encrypted
                Percentage Encrypted: 100.0%
                Encryption Method:    XTS-AES 256
                Protection Status:    Protection Off
                Lock Status:          Unlocked
                Key Protectors:
                    TPM

            Volume F: [OEM]
            [Data Volume]

                BitLocker Version:    2.0
                Conversion Status:    Used Space Only Encrypted
                Percentage Encrypted: 100.0%
                Encryption Method:    XTS-AES 128
                Protection Status:    Protection Off
                Lock Status:          Unlocked
                Key Protectors:       None Found

            Volume G: [Work]
            [Data Volume]

                BitLocker Version:    2.0
                Conversion Status:    Encryption in Progress
                Percentage Encrypted: 42,5%
                Encryption Method:    XTS-AES 128
                Protection Status:    Protection Off
                Lock Status:          Unlocked
                Key Protectors:       None Found
            """;

        var entries = ManageBdeOutputParser.Parse(sample);
        Assert.Equal(6, entries.Count);

        var c = entries.Single(e => e.DriveLetter == "C:");
        Assert.Equal(BitLockerStatus.Protected, c.Info.Status);
        Assert.Equal(100.0, c.Info.EncryptionPercentage);
        Assert.Equal("XTS-AES 128", c.Info.EncryptionMethod);
        Assert.Equal(new[] { "TPM", "Numerical Password" }, c.Info.KeyProtectors);

        var d = entries.Single(e => e.DriveLetter == "D:");
        Assert.Equal(BitLockerStatus.Off, d.Info.Status);
        Assert.Equal(string.Empty, d.Info.EncryptionMethod);
        Assert.Empty(d.Info.KeyProtectors);

        var eVol = entries.Single(e => e.DriveLetter == "E:");
        Assert.Equal(BitLockerStatus.Locked, eVol.Info.Status);
        Assert.True(eVol.Info.IsLocked);
        Assert.Equal("XTS-AES 256", eVol.Info.EncryptionMethod);

        var guidVol = entries.Single(e => e.VolumeGuidPath.Contains("12345678-1234-1234-1234-1234567890ab", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(BitLockerStatus.Suspended, guidVol.Info.Status);

        var f = entries.Single(e => e.DriveLetter == "F:");
        Assert.Equal(BitLockerStatus.WaitingForActivation, f.Info.Status);

        var g = entries.Single(e => e.DriveLetter == "G:");
        Assert.Equal(BitLockerStatus.Encrypting, g.Info.Status);
        Assert.Equal(42.5, g.Info.EncryptionPercentage);
    }

    [Fact]
    public void ManageBdeOutputParser_IgnoresEmptyOrUnrecognizedOutput()
    {
        Assert.Empty(ManageBdeOutputParser.Parse(null));
        Assert.Empty(ManageBdeOutputParser.Parse("ERROR: An attempt to access a required resource was denied."));
    }

    [Fact]
    public void BitLockerBootSectorInspector_RecognizesFveAndPlainFileSystemSignatures()
    {
        Assert.Equal(BootSectorSignatureKind.BitLockerFve, BitLockerBootSectorInspector.Inspect(BuildSector("-FVE-FS-")));
        Assert.Equal(BootSectorSignatureKind.PlainNtfs, BitLockerBootSectorInspector.Inspect(BuildSector("NTFS    ")));
        Assert.Equal(BootSectorSignatureKind.PlainExFat, BitLockerBootSectorInspector.Inspect(BuildSector("EXFAT   ")));
        Assert.Equal(BootSectorSignatureKind.PlainRefs, BitLockerBootSectorInspector.Inspect(BuildSector("ReFS\0\0\0\0")));
        Assert.Equal(BootSectorSignatureKind.PlainFat, BitLockerBootSectorInspector.Inspect(BuildSector("MSDOS5.0")));
        Assert.Equal(BootSectorSignatureKind.Unknown, BitLockerBootSectorInspector.Inspect(new byte[4]));
    }

    private static byte[] BuildSector(string oem8)
    {
        var sector = new byte[512];
        sector[0] = 0xEB;
        sector[1] = 0x58;
        sector[2] = 0x90;
        var bytes = Encoding.ASCII.GetBytes(oem8);
        Array.Copy(bytes, 0, sector, 3, Math.Min(8, bytes.Length));
        return sector;
    }
}
