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

## Phase 3 — Windows Detection
- Storage disk/partition enumeration (GPT/MBR, HDD/SSD/NVMe/USB, volumes without drive letters).
- Automatic and manual Windows installation detection (`SYSTEM`, `SOFTWARE`, `DriverStore`, `INF`, Edition/Version/Build/Architecture).
- Live Current Windows Mode vs Offline Windows Mode.

## Phase 4 — Driver Scanning Engine
- `DriverStore\FileRepository`, `Windows\INF`, `Windows\System32\drivers`, DriverDatabase/Registry correlation.
- Custom INF parser + catalog/signature/architecture metadata extraction.
- Extensible classification engine (Display, Audio, Network, Bluetooth, Chipset, Storage, USB, HID, Keyboard, Mouse, Printer, Camera, Monitor, System, Firmware, Other).

## Phase 5 — Driver Extraction & Verification
- Extract All / Selected / Single / By Category / By Manufacturer into `K.IT DriverStore Backup\` hierarchy.
- Preserve complete packages and original filenames without merging.
- Verify file presence, size, SHA-256 hash, INF/CAT integrity, and operation statuses (`Success`, `PartialSuccess`, `Failed`, `Skipped`, `VerificationFailed`).

## Phase 6 — Reporting
- Export structured reports in `TXT`, `CSV`, `JSON`, and `HTML` alongside Serilog execution logs.

## Phase 7 — Testing & Optimization
- Comprehensive unit and integration tests (`ITShopSystemV1.Drivers.Tests`), cancellation/error-handling verification, large DriverStore performance tuning, Release build, and WinPE validation.
