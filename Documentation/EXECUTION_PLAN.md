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

## Phase 7 — Reporting, Testing & Optimization
- Export structured reports in `TXT`, `CSV`, `JSON`, and `HTML` alongside Serilog execution logs.
- Comprehensive end-to-end Windows/WinPE validation, large DriverStore performance tuning, and Release publishing.
