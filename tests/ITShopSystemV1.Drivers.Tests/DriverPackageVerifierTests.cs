using System.IO;
using System.Text;
using ITShopSystemV1.Infrastructure.Drivers;
using Xunit;

namespace ITShopSystemV1.Drivers.Tests;

public sealed class DriverPackageVerifierTests : IDisposable
{
    private readonly string _rootDir;
    private readonly DriverPackageVerifier _verifier = new();

    public DriverPackageVerifierTests()
    {
        _rootDir = Path.Combine(Path.GetTempPath(), $"itshop-verify-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_rootDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_rootDir))
        {
            Directory.Delete(_rootDir, recursive: true);
        }
    }

    [Fact]
    public async Task VerifyAsync_ValidPackageWithInfCatSysAndMatchingSha256_Succeeds()
    {
        var srcDir = Path.Combine(_rootDir, "src");
        var dstDir = Path.Combine(_rootDir, "dst");
        Directory.CreateDirectory(srcDir);
        Directory.CreateDirectory(dstDir);

        var files = new[]
        {
            ("driver.inf", Encoding.UTF8.GetBytes("[Version]\nClass=Display")),
            ("driver.cat", [1, 2, 3, 4, 5]),
            ("driver.sys", [10, 20, 30, 40, 50, 60])
        };

        var expectations = new List<ExtractedFileExpectation>();
        foreach (var (name, bytes) in files)
        {
            var s = Path.Combine(srcDir, name);
            var d = Path.Combine(dstDir, name);
            File.WriteAllBytes(s, bytes);
            File.WriteAllBytes(d, bytes);
            expectations.Add(new ExtractedFileExpectation(s, d, name, bytes.Length));
        }

        var result = await _verifier.VerifyAsync(expectations, expectCatalogFile: true, verifySha256: true);

        Assert.True(result.IsValid);
        Assert.True(result.VerifiedInfPresent);
        Assert.True(result.VerifiedCatPresent);
        Assert.Equal(1, result.VerifiedSysCount);
        Assert.True(result.Sha256Verified);
        Assert.Equal(3, result.FileHashes.Count);
        Assert.All(result.FileHashes, h => Assert.False(string.IsNullOrWhiteSpace(h.Sha256)));
    }

    [Fact]
    public async Task VerifyAsync_HashMismatch_FailsVerification()
    {
        var srcDir = Path.Combine(_rootDir, "src2");
        var dstDir = Path.Combine(_rootDir, "dst2");
        Directory.CreateDirectory(srcDir);
        Directory.CreateDirectory(dstDir);

        var srcInf = Path.Combine(srcDir, "test.inf");
        var dstInf = Path.Combine(dstDir, "test.inf");
        File.WriteAllBytes(srcInf, [1, 2, 3, 4]);
        File.WriteAllBytes(dstInf, [1, 2, 3, 9]);

        var result = await _verifier.VerifyAsync(
            [new ExtractedFileExpectation(srcInf, dstInf, "test.inf", 4)],
            expectCatalogFile: false,
            verifySha256: true);

        Assert.False(result.IsValid);
        Assert.Contains("SHA-256", result.FailureReason);
    }

    [Fact]
    public async Task VerifyAsync_MissingCatalogWhenExpected_FailsVerification()
    {
        var srcDir = Path.Combine(_rootDir, "src3");
        var dstDir = Path.Combine(_rootDir, "dst3");
        Directory.CreateDirectory(srcDir);
        Directory.CreateDirectory(dstDir);

        var srcInf = Path.Combine(srcDir, "test.inf");
        var dstInf = Path.Combine(dstDir, "test.inf");
        File.WriteAllBytes(srcInf, [1, 2, 3]);
        File.WriteAllBytes(dstInf, [1, 2, 3]);

        var result = await _verifier.VerifyAsync(
            [new ExtractedFileExpectation(srcInf, dstInf, "test.inf", 3)],
            expectCatalogFile: true,
            verifySha256: false);

        Assert.False(result.IsValid);
        Assert.False(result.VerifiedCatPresent);
    }

    [Fact]
    public async Task VerifyAsync_PrecomputedSourceHashMatchingDestination_SucceedsWithoutRereadingSource()
    {
        var srcDir = Path.Combine(_rootDir, "src-pre");
        var dstDir = Path.Combine(_rootDir, "dst-pre");
        Directory.CreateDirectory(srcDir);
        Directory.CreateDirectory(dstDir);

        var bytes = new byte[] { 1, 2, 3, 4 };
        var srcInf = Path.Combine(srcDir, "test.inf");
        var dstInf = Path.Combine(dstDir, "test.inf");
        File.WriteAllBytes(dstInf, bytes);
        // Source file intentionally absent: the precomputed hash must be trusted instead of re-reading it.
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));

        var result = await _verifier.VerifyAsync(
            [new ExtractedFileExpectation(srcInf, dstInf, "test.inf", bytes.Length, hash)],
            expectCatalogFile: false,
            verifySha256: true);

        Assert.True(result.IsValid);
        Assert.Equal(hash, result.FileHashes[0].Sha256);
    }

    [Fact]
    public async Task VerifyAsync_PrecomputedSourceHashDiffersFromDestination_FailsVerification()
    {
        var srcDir = Path.Combine(_rootDir, "src-pre2");
        var dstDir = Path.Combine(_rootDir, "dst-pre2");
        Directory.CreateDirectory(srcDir);
        Directory.CreateDirectory(dstDir);

        var srcInf = Path.Combine(srcDir, "test.inf");
        var dstInf = Path.Combine(dstDir, "test.inf");
        File.WriteAllBytes(dstInf, [1, 2, 3, 9]);
        var wrongHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(new byte[] { 1, 2, 3, 4 }));

        var result = await _verifier.VerifyAsync(
            [new ExtractedFileExpectation(srcInf, dstInf, "test.inf", 4, wrongHash)],
            expectCatalogFile: false,
            verifySha256: true);

        Assert.False(result.IsValid);
        Assert.Contains("SHA-256", result.FailureReason);
    }
}
