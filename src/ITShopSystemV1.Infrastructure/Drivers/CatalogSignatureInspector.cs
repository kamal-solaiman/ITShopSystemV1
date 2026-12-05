using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace ITShopSystemV1.Infrastructure.Drivers;

/// <summary>
/// Read-only Win32 Crypt32/WinTrust signature inspector for driver .cat and .sys files.
/// </summary>
public sealed class CatalogSignatureInspector : IDriverSignatureInspector
{
    private const uint CertQueryObjectFile = 1;
    private const uint CertQueryContentFlagPkcs7Signed = 1u << 8;
    private const uint CertQueryContentFlagPkcs7SignedEmbed = 1u << 10;
    private const uint CertQueryFormatFlagAll = 0xE;
    private const uint CertNameSimpleDisplayType = 4;
    private const uint X509AsnEncoding = 0x00000001;
    private const uint Pkcs7AsnEncoding = 0x00010000;
    private const uint CmsgSignerCertInfoParam = 7;

    private const uint WtdUiNone = 2;
    private const uint WtdRevokeNone = 0;
    private const uint WtdChoiceFile = 1;
    private const uint WtdStateActionVerify = 1;
    private const uint WtdStateActionClose = 2;
    private const uint WtdRevocationCheckNone = 0x00000010;
    private const uint WtdCacheOnlyUrlRetrieval = 0x00000040;

    private static readonly Guid WinTrustActionGenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    public string InspectSignature(
        string packageDirectory,
        string catalogFileName,
        IReadOnlyList<string> packageFiles,
        bool isOnlineTarget)
    {
        var candidatePath = ResolveSignatureFile(packageDirectory, catalogFileName, packageFiles);
        if (string.IsNullOrWhiteSpace(candidatePath) || !File.Exists(candidatePath))
        {
            return string.IsNullOrWhiteSpace(catalogFileName)
                ? "No Catalog Specified"
                : $"Catalog Missing ({catalogFileName})";
        }

        if (!OperatingSystem.IsWindows())
        {
            return $"Catalog Present ({Path.GetFileName(candidatePath)}; signature check requires Windows)";
        }

        var isCatalog = candidatePath.EndsWith(".cat", StringComparison.OrdinalIgnoreCase);
        var signerName = TryReadSignerSubjectName(candidatePath);

        if (!isOnlineTarget)
        {
            if (!string.IsNullOrWhiteSpace(signerName))
            {
                return isCatalog
                    ? $"Signed by {signerName} (Offline Catalog)"
                    : $"Signed by {signerName} (Offline Binary)";
            }

            return isCatalog
                ? $"Catalog Present ({Path.GetFileName(candidatePath)}; unsigned or unreadable)"
                : "Unsigned / Unverified";
        }

        // For live Windows targets, verify trust via WinVerifyTrust (revocation checks disabled for speed/offline safety).
        var trustResult = VerifyTrustOfflineRevocation(candidatePath);
        if (trustResult == 0)
        {
            return !string.IsNullOrWhiteSpace(signerName)
                ? $"Verified ({signerName})"
                : "Verified";
        }

        if (!string.IsNullOrWhiteSpace(signerName))
        {
            return $"Signed ({signerName} — Unverified: 0x{trustResult:X8})";
        }

        return isCatalog
            ? $"Catalog Present ({Path.GetFileName(candidatePath)}; unverified: 0x{trustResult:X8})"
            : "Unsigned";
    }

    private static string? ResolveSignatureFile(
        string packageDirectory,
        string catalogFileName,
        IReadOnlyList<string> packageFiles)
    {
        if (string.IsNullOrWhiteSpace(packageDirectory))
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(catalogFileName))
        {
            var directCat = Path.Combine(packageDirectory, catalogFileName);
            if (File.Exists(directCat))
            {
                return directCat;
            }

            var matchedCat = packageFiles.FirstOrDefault(f =>
                string.Equals(Path.GetFileName(f), Path.GetFileName(catalogFileName), StringComparison.OrdinalIgnoreCase));
            if (matchedCat is not null)
            {
                var full = Path.Combine(packageDirectory, matchedCat);
                if (File.Exists(full))
                {
                    return full;
                }
            }
        }

        var anyCat = packageFiles.FirstOrDefault(f => f.EndsWith(".cat", StringComparison.OrdinalIgnoreCase));
        if (anyCat is not null)
        {
            var full = Path.Combine(packageDirectory, anyCat);
            if (File.Exists(full))
            {
                return full;
            }
        }

        var anySys = packageFiles.FirstOrDefault(f => f.EndsWith(".sys", StringComparison.OrdinalIgnoreCase));
        if (anySys is not null)
        {
            var full = Path.Combine(packageDirectory, anySys);
            if (File.Exists(full))
            {
                return full;
            }
        }

        return null;
    }

    private static string TryReadSignerSubjectName(string filePath)
    {
        var hStore = IntPtr.Zero;
        var hMsg = IntPtr.Zero;
        var pCertInfoBuffer = IntPtr.Zero;
        var pCertContext = IntPtr.Zero;

        try
        {
            if (!CryptQueryObject(
                    CertQueryObjectFile,
                    filePath,
                    CertQueryContentFlagPkcs7Signed | CertQueryContentFlagPkcs7SignedEmbed,
                    CertQueryFormatFlagAll,
                    0,
                    out _,
                    out _,
                    out _,
                    out hStore,
                    out hMsg,
                    IntPtr.Zero))
            {
                return string.Empty;
            }

            if (hStore == IntPtr.Zero || hMsg == IntPtr.Zero)
            {
                return string.Empty;
            }

            uint cbData = 0;
            if (!CryptMsgGetParam(hMsg, CmsgSignerCertInfoParam, 0, IntPtr.Zero, ref cbData) || cbData == 0)
            {
                return string.Empty;
            }

            pCertInfoBuffer = Marshal.AllocHGlobal((int)cbData);
            if (!CryptMsgGetParam(hMsg, CmsgSignerCertInfoParam, 0, pCertInfoBuffer, ref cbData))
            {
                return string.Empty;
            }

            pCertContext = CertGetSubjectCertificateFromStore(
                hStore,
                X509AsnEncoding | Pkcs7AsnEncoding,
                pCertInfoBuffer);

            if (pCertContext == IntPtr.Zero)
            {
                return string.Empty;
            }

            var sb = new StringBuilder(256);
            var charCount = CertGetNameStringW(
                pCertContext,
                CertNameSimpleDisplayType,
                0,
                IntPtr.Zero,
                sb,
                (uint)sb.Capacity);

            return charCount > 1 ? sb.ToString().Trim() : string.Empty;
        }
        catch
        {
            return string.Empty;
        }
        finally
        {
            if (pCertContext != IntPtr.Zero) CertFreeCertificateContext(pCertContext);
            if (pCertInfoBuffer != IntPtr.Zero) Marshal.FreeHGlobal(pCertInfoBuffer);
            if (hStore != IntPtr.Zero) CertCloseStore(hStore, 0);
            if (hMsg != IntPtr.Zero) CryptMsgClose(hMsg);
        }
    }

    private static int VerifyTrustOfflineRevocation(string filePath)
    {
        var pFilePath = IntPtr.Zero;
        var pFileInfo = IntPtr.Zero;
        var pWinTrustData = IntPtr.Zero;
        var actionGuid = WinTrustActionGenericVerifyV2;

        try
        {
            pFilePath = Marshal.StringToCoTaskMemUni(filePath);
            var fileInfo = new WinTrustFileInfo
            {
                cbStruct = (uint)Marshal.SizeOf<WinTrustFileInfo>(),
                pcwszFilePath = pFilePath,
                hFile = IntPtr.Zero,
                pgKnownSubject = IntPtr.Zero
            };

            pFileInfo = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFileInfo>());
            Marshal.StructureToPtr(fileInfo, pFileInfo, false);

            var data = new WinTrustData
            {
                cbStruct = (uint)Marshal.SizeOf<WinTrustData>(),
                dwUIChoice = WtdUiNone,
                fdwRevocationChecks = WtdRevokeNone,
                dwUnionChoice = WtdChoiceFile,
                pFile = pFileInfo,
                dwStateAction = WtdStateActionVerify,
                dwProvFlags = WtdRevocationCheckNone | WtdCacheOnlyUrlRetrieval
            };

            pWinTrustData = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustData>());
            Marshal.StructureToPtr(data, pWinTrustData, false);

            var result = WinVerifyTrust(IntPtr.Zero, ref actionGuid, pWinTrustData);

            // Release state data handle allocated during verification.
            data = Marshal.PtrToStructure<WinTrustData>(pWinTrustData);
            data.dwStateAction = WtdStateActionClose;
            Marshal.StructureToPtr(data, pWinTrustData, false);
            WinVerifyTrust(IntPtr.Zero, ref actionGuid, pWinTrustData);

            return result;
        }
        catch
        {
            return -1;
        }
        finally
        {
            if (pWinTrustData != IntPtr.Zero) Marshal.FreeHGlobal(pWinTrustData);
            if (pFileInfo != IntPtr.Zero) Marshal.FreeHGlobal(pFileInfo);
            if (pFilePath != IntPtr.Zero) Marshal.FreeCoTaskMem(pFilePath);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustFileInfo
    {
        public uint cbStruct;
        public IntPtr pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustData
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }

    [DllImport("crypt32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptQueryObject(
        uint dwObjectType,
        [MarshalAs(UnmanagedType.LPWStr)] string pvObject,
        uint dwExpectedContentTypeFlags,
        uint dwExpectedFormatTypeFlags,
        uint dwFlags,
        out uint pdwMsgAndCertEncodingType,
        out uint pdwContentType,
        out uint pdwFormatType,
        out IntPtr phCertStore,
        out IntPtr phMsg,
        IntPtr ppvContext);

    [DllImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptMsgGetParam(
        IntPtr hCryptMsg,
        uint dwParamType,
        uint dwIndex,
        IntPtr pvData,
        ref uint pcbData);

    [DllImport("crypt32.dll", SetLastError = true)]
    private static extern IntPtr CertGetSubjectCertificateFromStore(
        IntPtr hCertStore,
        uint dwCertEncodingType,
        IntPtr pCertId);

    [DllImport("crypt32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint CertGetNameStringW(
        IntPtr pCertContext,
        uint dwType,
        uint dwFlags,
        IntPtr pvTypePara,
        [Out] StringBuilder pszNameString,
        uint cchNameString);

    [DllImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CertFreeCertificateContext(IntPtr pCertContext);

    [DllImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CertCloseStore(IntPtr hCertStore, uint dwFlags);

    [DllImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptMsgClose(IntPtr hCryptMsg);

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int WinVerifyTrust(
        IntPtr hwnd,
        ref Guid pgActionID,
        IntPtr pWVTData);
}
