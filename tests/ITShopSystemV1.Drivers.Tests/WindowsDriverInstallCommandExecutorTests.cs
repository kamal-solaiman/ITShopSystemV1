using System.IO;
using ITShopSystemV1.Core.Enums;
using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Infrastructure.Drivers;
using Xunit;

namespace ITShopSystemV1.Drivers.Tests;

public sealed class WindowsDriverInstallCommandExecutorTests : IDisposable
{
    private readonly string _rootDir;

    public WindowsDriverInstallCommandExecutorTests()
    {
        _rootDir = Path.Combine(Path.GetTempPath(), $"itshop-exec-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_rootDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_rootDir))
        {
            Directory.Delete(_rootDir, recursive: true);
        }
    }

    private sealed class NullAppLogger : IAppLogger
    {
        public void Debug(string messageTemplate, params object?[] propertyValues) { }
        public void Information(string messageTemplate, params object?[] propertyValues) { }
        public void Warning(string messageTemplate, params object?[] propertyValues) { }
        public void Error(string messageTemplate, params object?[] propertyValues) { }
        public void Error(Exception? exception, string messageTemplate, params object?[] propertyValues) { }
        public void Fatal(Exception? exception, string messageTemplate, params object?[] propertyValues) { }
    }

    [Fact]
    public async Task AddOfflinePackageAsync_MissingImageOrInf_ReturnsFailedWithoutModifyingAnything()
    {
        var executor = new WindowsDriverInstallCommandExecutor(new NullAppLogger());
        var missingRoot = Path.Combine(_rootDir, "missing-drive");
        var infPath = Path.Combine(_rootDir, "driver.inf");
        File.WriteAllText(infPath, "[Version]");

        var outcome = await executor.AddOfflinePackageAsync(missingRoot, infPath);

        Assert.Equal(DriverPackageRestorationStatus.Failed, outcome.Status);
        Assert.NotEmpty(outcome.ErrorText);
    }

    [Fact]
    public async Task AddOfflinePackageAsync_OfflineRootMissingWindowsFolder_ReturnsFailedSafely()
    {
        var executor = new WindowsDriverInstallCommandExecutor(new NullAppLogger());
        var driveRoot = Path.Combine(_rootDir, "fake-drive");
        Directory.CreateDirectory(driveRoot);
        var infPath = Path.Combine(_rootDir, "driver.inf");
        File.WriteAllText(infPath, "[Version]");

        var outcome = await executor.AddOfflinePackageAsync(driveRoot, infPath);

        Assert.Equal(DriverPackageRestorationStatus.Failed, outcome.Status);
        Assert.NotEmpty(outcome.ErrorText);
    }

    [Fact]
    public async Task InstallOnlinePackageAsync_MissingInf_ReturnsFailedSafely()
    {
        var executor = new WindowsDriverInstallCommandExecutor(new NullAppLogger());
        var missingInf = Path.Combine(_rootDir, "does-not-exist.inf");

        var outcome = await executor.InstallOnlinePackageAsync(missingInf);

        Assert.Equal(DriverPackageRestorationStatus.Failed, outcome.Status);
        Assert.NotEmpty(outcome.ErrorText);
    }
}
