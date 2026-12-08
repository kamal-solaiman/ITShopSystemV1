using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Infrastructure.Drivers;
using ITShopSystemV1.Infrastructure.FileSystem;
using ITShopSystemV1.Infrastructure.Logging;
using ITShopSystemV1.Infrastructure.Services;
using ITShopSystemV1.Infrastructure.Storage;
using ITShopSystemV1.Infrastructure.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;

namespace ITShopSystemV1.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructureServices(
        this IServiceCollection services,
        Serilog.ILogger serilogLogger,
        string logDirectory)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(serilogLogger);

        services.AddSingleton(serilogLogger);
        services.AddSingleton<IAppLogger, SerilogAppLogger>();

        services.AddLogging(builder =>
        {
            builder.ClearProviders();
            builder.AddSerilog(serilogLogger, dispose: false);
        });

        services.AddSingleton<IFileSystemService, FileSystemService>();
        services.AddSingleton<IEnvironmentInfoService>(_ => new EnvironmentInfoService(logDirectory));
        services.AddSingleton<ISystemHardwareProbe, WindowsNativeHardwareProbe>();
        services.AddSingleton<ISystemHardwareInfoService, SystemHardwareInfoService>();
        services.AddSingleton<IModuleCatalog, ModuleCatalog>();

        // Phase 3: Read-only Storage Discovery & Windows Detection Engine
        services.AddSingleton<INativeStorageProbe, WindowsNativeStorageProbe>();
        services.AddSingleton<IBitLockerProbe, WindowsBitLockerProbe>();
        services.AddSingleton<IStorageDiscoveryService, StorageDiscoveryService>();
        services.AddSingleton<IPeMetadataReader, PeMetadataReader>();
        services.AddSingleton<IOfflineRegistryReader, OfflineRegistryHiveReader>();
        services.AddSingleton<ICurrentWindowsRegistryReader, CurrentWindowsRegistryReader>();
        services.AddSingleton<IWindowsDetectionService, WindowsDetectionService>();

        // Phase 4: Read-only Driver Scanning Engine
        services.AddSingleton<IInfParser, WindowsInfParser>();
        services.AddSingleton<IDriverClassifier, DriverClassificationService>();
        services.AddSingleton<IDriverSignatureInspector, CatalogSignatureInspector>();
        services.AddSingleton<IOnlineDriverEnumerator, WindowsOnlineDriverEnumerator>();
        services.AddSingleton<IInstalledDriverUsageReader, WindowsInstalledDriverUsageReader>();
        services.AddSingleton<IDriverScanningService, DriverScanningService>();

        // Phase 5: Driver Extraction Engine & Organized Backup
        services.AddSingleton<IOnlinePackageResolver, WindowsOnlinePackageResolver>();
        services.AddSingleton<IPackageIntegrityVerifier, DriverPackageVerifier>();
        services.AddSingleton<IDiskSpaceProvider, SystemDiskSpaceProvider>();
        services.AddSingleton<IMachineModelResolver, MachineModelResolver>();
        services.AddSingleton<IBackupManifestWriter, JsonBackupManifestWriter>();
        services.AddSingleton<IDriverExtractionService, DriverExtractionService>();

        // Phase 6: Driver Restoration Engine
        services.AddSingleton<IDriverBackupReader, DriverBackupReader>();
        services.AddSingleton<IDriverCompatibilityChecker, DriverCompatibilityChecker>();
        services.AddSingleton<IDriverInstallCommandExecutor, WindowsDriverInstallCommandExecutor>();
        services.AddSingleton<IDriverRestorationService, DriverRestorationService>();

        return services;
    }
}
