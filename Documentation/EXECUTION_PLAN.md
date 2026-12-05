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

## Phase 6 — Reporting
- Export structured reports in `TXT`, `CSV`, `JSON`, and `HTML` alongside Serilog execution logs.

## Phase 7 — Testing & Optimization
- Comprehensive unit and integration tests (`ITShopSystemV1.Drivers.Tests`), cancellation/error-handling verification, large DriverStore performance tuning, Release build, and WinPE validation.
