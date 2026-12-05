# ITShopSystemV1 — Phased Execution Plan

## Phase 1 — Project Foundation (Current)
- [x] Create Solution structure (`ITShopSystemV1.sln`, `Directory.Build.props`, `Directory.Packages.props`).
- [x] Configure `.NET 10`, WPF, MVVM primitives, DI, and Serilog logging.
- [x] Implement `MainWindow`, `HomeView`, `NavigationRegistry`, `NavigationService`, and `WindowService`.
- [x] Establish `IApplicationModule` contract and Phase 1 `ITShopSystemV1.Modules.Drivers` shell.
- [x] Add `ITShopSystemV1.Core.Tests` unit tests for MVVM, Navigation, and Module extensibility.
- [ ] **Pending Environment Verification:** Run `dotnet restore`, `dotnet build`, `dotnet test`, and launch `ITShopSystemV1.App` on a Windows environment with `.NET 10 SDK` installed.

## Phase 2 — Drivers UI (Implemented — Pending Windows Build/UI Verification)
- [x] Implement full `DriversWorkspaceView` & `DriversWorkspaceViewModel` inside `ITShopSystemV1.Modules.Drivers` (Windows Selection A, Scan Controls B, Driver Statistics C, Search & Filters D, 10-column Drivers DataGrid + Details Drawer E, Extraction Controls F, Activity Log G).
- [x] Organize module cleanly across `Views/`, `ViewModels/`, `Models/`, `Commands/`, `Converters/`, `Interfaces/`, `Services/`, and `Resources/`.
- [x] Add `ITShopSystemV1.Drivers.Tests` covering preview filtering, search, row selection, details toggle, and manual Windows folder browsing.
- [ ] **Pending Environment Verification:** Run `dotnet build`, `dotnet test`, and visually verify `DriversWorkspaceView` / `DriversWindow` on Windows with `.NET 10 SDK`.

## Phase 3 — Windows Detection (Implemented — Pending Windows Build/UI Verification)
- [x] Storage disk/partition enumeration (GPT/MBR, HDD/SSD/NVMe/USB, volumes without drive letters).
- [x] Automatic and manual Windows installation detection (`SYSTEM`, `SOFTWARE`, `DriverStore`, `INF`, Edition/Version/Build/Architecture).
- [x] Live Current Windows Mode vs Offline Windows Mode.
- [ ] **Pending Environment Verification:** Run `dotnet test` and verify live/offline storage & registry detection on Windows 10/11 and WinPE.

## Phase 4 — Driver Scanning Engine (Implemented — Pending Windows Build/UI Verification)
- [x] Read-only `DriverStore\FileRepository`, `Windows\INF`, and online/offline `DriverDatabase\DriverInfFiles` correlation (`DriverScanningService`).
- [x] Custom multi-encoding INF parser (`WindowsInfParser`), PE/folder/INF architecture detection, and read-only `CryptQueryObject`/`WinVerifyTrust` signature inspector (`CatalogSignatureInspector`).
- [x] Extensible classification engine (`DriverClassificationService`) and ViewModel Scan/Refresh/Cancel/Progress/Source-filter integration.
- [x] Phase 4 unit & ViewModel integration tests in `ITShopSystemV1.Drivers.Tests`.
- [ ] **Pending Environment Verification:** Run `dotnet build`, `dotnet test`, and test live/offline driver scanning on Windows with `.NET 10 SDK`.

## Phase 5 — Driver Extraction & Verification + Intelligent Organization Refinement (Implemented — Pending Windows Build/UI Verification)
- [x] Implement `IDriverExtractionService` / `DriverExtractionService` supporting `All`, `Selected`, and `ByCategory` extraction into `<Destination>\<Computer_Model>\<NN - Category>\<Package_Folder>\` (`01 - Display` .. `16 - Other` via `DriverBackupCategoryMapper`) plus `<Computer_Model>\Backup_Info\Manifest.json` (`JsonBackupManifestWriter`).
- [x] Implement `IMachineModelResolver` / `MachineModelResolver` strictly isolating Online (`HKLM\HARDWARE\DESCRIPTION\System\BIOS`) vs. Offline/Manual (`Windows\System32\Config\SYSTEM` `SystemInformation`/`ComputerName`) identification without fabricating motherboard/model strings or leaking host OS identity.
- [x] Refine `DriverClassificationService` (adding `Volume` and `Processor`, routing touchpads to `Mouse`, keyboards to `Keyboard`, preserving multi-device `DeviceDescriptions`) and enforce package-level deduplication + multi-device association merging in `Manifest.json`.
- [x] Verify extracted package completeness (`DriverPackageVerifier`: `.inf`, `.cat`, `.sys`, byte sizes, and streaming SHA-256 `FileHashes`), destination disk space, conflict confirmation, and incremental manifest preservation across runs.
- [x] Integrate Section F UI controls (`Extract Selected`, `Extract All`, `Extract Category`, `Cancel Extraction`, `Open Backup Folder`, category breakdown chips, verified/incomplete/deduped counts, backup root path, and overwrite confirmation) in `DriversWorkspaceViewModel` & `DriversWorkspaceView.xaml`.
- [x] Add Phase 5 + Refinement unit & ViewModel tests (`DriverPackageVerifierTests`, `DriverExtractionServiceTests`, `DriverClassificationServiceTests`, `MachineModelResolverTests`, `DriversWorkspaceViewModelTests`).
- [ ] **Pending Environment Verification:** Run `dotnet build`, `dotnet test`, and test live/offline extraction on Windows 10/11 and WinPE with `.NET 10 SDK`.

## Phase 6 — Driver Restoration Engine (Implemented — Pending Windows Build/UI Verification)
- [x] Implement `IDriverBackupReader` / `DriverBackupReader` to discover and validate backup directories, read `Backup_Info/Manifest.json` (computer model, creation date, source Windows, categories, package count, verification status), verify `.inf`/package files and streaming SHA-256 hashes, and support safe unverified fallback discovery when a manifest is missing or corrupted.
- [x] Implement `IDriverCompatibilityChecker` / `DriverCompatibilityChecker` evaluating Windows vs. driver architecture, integrity/validation state, metadata & Hardware IDs, digital signature status, and installed driver version downgrade warnings (`Compatible`, `CompatibleWithWarnings`, `Incompatible`, `UnknownCompatibility`).
- [x] Implement `IDriverInstallCommandExecutor` / `WindowsDriverInstallCommandExecutor` and `IDriverRestorationService` / `DriverRestorationService` supporting:
  - **Current (Online) Windows**: `pnputil.exe /add-driver <inf> /install` (never bypassing signature enforcement, never passing `/force`, never modifying Windows directories/registry manually).
  - **Offline Windows**: `dism.exe /English /Image:<root> /Add-Driver /Driver:<inf>` targeting the exact Phase 3 selected offline installation with live-host OS root protection and no `/ForceUnsigned`.
  - **Restoration Modes**: `Restore All` (compatible & eligible), `Restore Selected`, `Restore by Category`, and `Restore by Device` with package deduplication.
- [x] Integrate Phase 6 UI cleanly into `DriversWorkspaceViewModel` & `DriversWorkspaceView.xaml` (`Inspect & Extract` / `Restore Backup` switcher sharing Section A Target Selection and Section G Activity Log, explicit confirmation prompt via `IUserConfirmationService.ConfirmDriverRestoration`, progress & cancellation, compatibility badges, and per-package restoration status).
- [x] Add Phase 6 unit/mock/fixture tests (`DriverBackupReaderTests`, `DriverCompatibilityCheckerTests`, `DriverRestorationServiceTests`, `WindowsDriverInstallCommandExecutorTests`, and `DriversWorkspaceViewModelTests`).
- [ ] **Pending Environment Verification:** Run `dotnet build`, `dotnet test`, and test real online PnPUtil and offline DISM restoration in a disposable Windows 10/11 / WinPE test environment with `.NET 10 SDK`.

## Phase 7 — Final Testing, Optimization & Quality Assurance (Code Audit & Static Checks Complete — Windows Runtime Verification Pending)
- [x] Complete repository-wide audit across Solution, Core, Infrastructure, DI, ViewModels, Views, Win32 APIs, logging, security, and error handling.
- [x] Fixed concrete issues discovered during Phase 7 QA audit:
  - Fixed `CancellationTokenSource` disposal race conditions in `DriversWorkspaceViewModel` (`RefreshDetectionAsync`, `StartScanAsync`, `RefreshInstallationsForSelectedPartitionAsync`) and ensured `IsDetecting`, `CanStartScan`, and `CanStartExtraction` enforce full mutual exclusion.
  - Fixed Serilog wrong-overload calls (`_logger.Error(msg, ex)` -> `_logger.Error(ex, ..., ex.Message)`) and eliminated interpolated string log templates containing `{GUID}` / `{ex.Message}` across `StorageDiscoveryService`, `WindowsNativeStorageProbe`, `CurrentWindowsRegistryReader`, `WindowsDetectionService`, `WindowsOnlineDriverEnumerator`, `WindowsDriverInstallCommandExecutor`, `DriverBackupReader`, and `DriversWorkspaceViewModel`.
  - Added explicit `Windows` subfolder validation in `WindowsDriverInstallCommandExecutor.AddOfflinePackageAsync` before invoking `dism.exe`.
  - Offloaded `DriverBackupReader.ReadAndValidateAsync` onto background threads and ensured corrupted manifests always classify as `BackupValidationStatus.MissingManifestFallback` (unverified).
  - Preserved `DriverPackageCategory` enum values when `JsonBackupManifestWriter` merges incremental manifests.
  - Enabled `DataGrid` row virtualization (`EnableRowVirtualization`, `VirtualizingPanel.IsVirtualizing`, `VirtualizationMode=Recycling`), trimmed long driver names with tooltips in the Restore grid, and aligned the Restore empty-state overlay margin (`1,38,1,1`).
- [x] Added Phase 7 regression tests (`ModuleExtensibilityTests.AppBootstrapper_ResolvesAllShellAndModuleServicesWithoutMissingRegistrations`, `DriversWorkspaceViewModelTests.CancelDetectionAndScan_WhileInFlight_CancelsCleanlyWithoutObjectDisposedException`, and `DriverExtractionServiceTests` category-merge assertions).
- [ ] **Pending Windows Environment Execution:** Run `dotnet restore`, `dotnet build -c Release`, `dotnet test -c Release`, and execute the Windows 10/11/WinPE manual verification matrix on a `.NET 10 SDK` Windows machine.

---

## Build, Installation & Testing Instructions (Windows .NET 10 SDK)

### Prerequisites
- Windows 10 (21H2+) or Windows 11 (x64 or ARM64)
- [.NET 10 SDK](https://dotnet.microsoft.com/) (includes `Microsoft.WindowsDesktop.App` WPF targeting pack)
- NuGet access to `https://api.nuget.org/v3/index.json` (configured in `NuGet.Config`)

### Restore & Build
```powershell
dotnet restore ITShopSystemV1.sln
dotnet build ITShopSystemV1.sln -c Debug
dotnet build ITShopSystemV1.sln -c Release
```

### Run Automated Test Suite
```powershell
dotnet test ITShopSystemV1.sln -c Release --verbosity normal
```

### Publish for Deployment / WinPE
- **Framework-dependent Windows desktop build:**
  ```powershell
  dotnet publish src\ITShopSystemV1.App\ITShopSystemV1.App.csproj -c Release -r win-x64 --self-contained false -o publish\win-x64
  ```
- **Self-contained WinPE / portable build:**
  ```powershell
  dotnet publish src\ITShopSystemV1.App\ITShopSystemV1.App.csproj -c Release -r win-x64 --self-contained true -o publish\winpe-x64
  ```
- To run elevated operations (raw `PhysicalDriveN` partition layouts, offline `System32\Config` hive reads on protected drives, and live `pnputil.exe` driver installation), launch `ITShopSystemV1.exe` as **Administrator** (or inside WinPE where processes run as `SYSTEM`).

### Known Limitations
1. Offline registry reading (`OfflineRegistryHiveReader`) parses flushed `SOFTWARE` and `SYSTEM` hive files directly and does not replay `.LOG1`/`.LOG2` transaction logs from unclean shutdowns.
2. Offline signature inspection (`CatalogSignatureInspector`) inspects package `.cat`/`.sys` signer subjects rather than verifying against the offline disk's `CatRoot` trust store.
3. Live driver installation (`pnputil.exe`) and offline image servicing (`dism.exe`) require Windows/WinPE and Administrator/`SYSTEM` privileges; failed/unsigned packages are reported honestly and never forced (`/force` and `/ForceUnsigned` are never used).
4. Automated compilation (`dotnet build`), unit test execution (`dotnet test`), and real Windows/WinPE hardware testing have **not** been executed in this repository's Linux build sandbox and must be run on Windows before any production release.
