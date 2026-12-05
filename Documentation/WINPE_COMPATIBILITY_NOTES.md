# WinPE & .NET 10 WPF Compatibility Notes

> **Important:** The notes below document known architectural constraints and design mitigations for running .NET 10 + WPF in Windows Preinstallation Environment (WinPE). Actual WinPE runtime compatibility has **not** yet been tested in this repository and must be verified against the target WinPE image (Windows 10/11 ADK WinPE).

## 1. Known Constraints in WinPE

1. **WPF & .NET 10 Runtime Availability**
   - Default WinPE images do not include the .NET 10 Desktop Runtime (`Microsoft.WindowsDesktop.App`).
   - **Mitigation:** Publish `ITShopSystemV1.App` as **Self-Contained** (`win-x64` / `win-arm64`) when targeting WinPE, and verify whether the target WinPE image includes the required Windows GUI / DirectX / DWrite / `WindowsCodecs` DLLs (WinPE-NetFx / WinPE-WMI / standard WinPE vs minimal WinRE).
2. **Graphics & Rendering**
   - WinPE often runs with basic display drivers (`Microsoft Basic Display Adapter`) without hardware Direct3D acceleration.
   - **Mitigation:** Keep XAML styling lightweight without GPU-heavy `Effect` shaders (`DropShadowEffect`, `BlurEffect`). If rendering artifacts occur in WinPE, test `RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly`.
3. **Missing Fonts**
   - Icon fonts such as `Segoe MDL2 Assets` or `Segoe Fluent Icons` may be absent in stripped WinPE images.
   - **Mitigation:** Avoid relying on private-use-area icon fonts as primary UI controls in `AppTheme.xaml` and module views.
4. **Missing / Restricted Windows Subsystems**
   - Services like Windows Update, Print Spooler, Shell COM dialogs, or WMI providers may be missing unless corresponding WinPE optional components are installed.
   - **Mitigation:** Offline driver inspection (Phases 3–4) should read directly from filesystem paths (`DriverStore\FileRepository`, `Windows\INF`, `Windows\System32\drivers`) and offline registry hives rather than assuming live WMI or PnP services are running.
5. **Log & Temp Path Writability**
   - In WinPE, `X:\` is a RAM disk with limited space and standard `%LocalAppData%` profiles may not be writable or persistent.
   - **Mitigation:** `EnvironmentInfoService.DetectWinPE()` checks `HKLM\SYSTEM\CurrentControlSet\Control\MiniNT`, and `SerilogConfigurator.ResolveLogDirectory(isWinPE)` probes writable candidate directories with fallback to `AppContext.BaseDirectory\Logs` or `%TEMP%`.
6. **Source System Protection**
   - All inspection and extraction operations must open source Windows volumes strictly read-only and write outputs only to the user-selected destination (e.g., external USB drive) and application logs.

## 2. Phase 3 Windows Detection Engine — WinPE Behavior & Limitations

1. **Zero WMI Dependency in Storage Discovery**
   - `StorageDiscoveryService` uses Win32 `kernel32.dll` volume APIs (`FindFirstVolumeW`, `GetVolumePathNamesForVolumeNameW`, `GetVolumeInformationW`, `GetDiskFreeSpaceExW`) and `DeviceIoControl` (`IOCTL_VOLUME_GET_VOLUME_DISK_EXTENTS`, `IOCTL_DISK_GET_PARTITION_INFO_EX`, `IOCTL_DISK_GET_DRIVE_LAYOUT_EX`, `IOCTL_STORAGE_QUERY_PROPERTY`) via `WindowsNativeStorageProbe`.
   - It does **not** require the `WinPE-WMI` optional component or the WMI service.
2. **Read-Only Offline Registry Inspection**
   - `OfflineRegistryHiveReader` parses `Windows\System32\Config\SOFTWARE` directly via read-only `FileStream` (`FileAccess.Read`, `FileShare.ReadWrite | FileShare.Delete`) without calling `RegLoadKey`.
   - **Limitation:** Unflushed registry transaction log files (`.LOG1` / `.LOG2`) are not replayed because replaying dirty hives requires modifying or staging copies. If an offline hive was left dirty after an unclean shutdown, some values may reflect the last flushed state or fail verification (`PossibleInstallation`).
3. **WinPE Live OS vs. Target Disk Windows**
   - When booted into WinPE (`X:\Windows`), `CurrentWindowsRegistryReader` detects `HKLM\SYSTEM\CurrentControlSet\Control\MiniNT` / `InstallationType=WindowsPE` and classifies `X:\Windows` as the running WinPE OS while fixed partitions such as `C:\Windows` are discovered under **Offline Windows** so technicians can target the machine's offline OS.
4. **BitLocker, Unlettered Partitions & Permissions**
   - Partitions without drive letters are NOT auto-mounted or assigned letters. If Windows already exposes a readable volume object (`\\?\Volume{...}\`), read-only inspection proceeds via the Volume GUID path; otherwise (e.g., locked BitLocker, MSR, unformatted, or offline volumes), the partition is reported as inaccessible with a clear reason.
   - Standard (non-elevated) Windows users may receive `AccessDenied` for raw `PhysicalDriveN` partition tables or `System32\Config` hives on other Windows installations.
5. **WPF Independence**
   - `IStorageDiscoveryService`, `IWindowsDetectionService`, and `IDriverScanningService` reside in `Core` / `Infrastructure` with zero WPF dependencies, allowing headless CLI or service reuse without UI assemblies.

## 3. Phase 4 Driver Scanning Engine — Online vs. Offline Isolation

1. **Online (`IsCurrentWindows = true`)**
   - Uses `WindowsOnlineDriverEnumerator` (`SetupGetInfDriverStoreLocationW` + read-only `HKLM\SYSTEM\DriverDatabase\DriverInfFiles`) and `CatalogSignatureInspector` (`CryptQueryObject` + `WinVerifyTrust` with offline revocation flags).
2. **Offline / Manual (`IsCurrentWindows = false`)**
   - Strictly isolated from host OS driver registries and `CatRoot` trust stores.
   - Reads the offline target's `Windows\System32\Config\SYSTEM` hive (`DriverDatabase\DriverInfFiles`) strictly read-only via `OfflineRegistryHiveReader`, falling back to INF header correlation against `Windows\INF\oem*.inf` if the offline `SYSTEM` hive is dirty or unreadable.
   - Extracts package-local `.cat` / `.sys` signer names via `CryptQueryObject` without calling host `WinVerifyTrust`, and explicitly records offline scope limitations in `DriverScanResult.Limitations`.

## 4. Phase 5 Driver Extraction Engine — Online vs. Offline Isolation & WinPE Notes

1. **Source Read-Only Guarantee**
   - `DriverExtractionService` opens all source files strictly with `FileAccess.Read` (`FileShare.ReadWrite | FileShare.Delete`), validates that the destination root is never inside the source `WindowsDirectory`, and writes extracted packages exclusively to the user-selected destination using temporary `.itshop_part` files before atomic move.
2. **Online vs. Offline Extraction Workflows**
   - **Online (`IsCurrentWindows = true`)**: Enriches standalone INF packages via `WindowsOnlinePackageResolver` (`SetupGetInfDriverStoreLocationW`) when needed, and extracts complete `DriverStore\FileRepository` packages or INF + referenced binaries without requiring Administrator `dism.exe /online /export-driver` CLI elevation.
   - **Offline / WinPE (`IsCurrentWindows = false`)**: Never invokes `WindowsOnlinePackageResolver` or host `SetupAPI`/`DISM`; resolves package contents strictly from the offline target's `DriverStore\FileRepository` or offline `Windows\INF` + `System32\drivers` / `System32`.
3. **Integrity, Organization & Manifest**
   - `MachineModelResolver` strictly isolates Online (`HKLM\HARDWARE\DESCRIPTION\System\BIOS`) vs. Offline (`Windows\System32\Config\SYSTEM` `SystemInformation`/`ComputerName` read-only) so the live host/WinPE machine identity never leaks into offline backup folder names when inspecting another disk. When offline hardware strings are unavailable or consist of OEM placeholders (`System Product Name`, `To be filled by O.E.M.`), it falls back to the offline `ComputerName` or `Offline_Windows` without fabricating motherboard/model names.
   - `DriverPackageVerifier` validates extracted `.inf` presence, expected `.cat` and `.sys` files, exact byte sizes, and emits streaming SHA-256 `FileHashes` (80 KB buffers for low WinPE memory footprint) persisted into `<Computer_Model>\Backup_Info\Manifest.json`.
   - Destination conflicts (`DetectExistingConflicts`) prompt for explicit confirmation (`Overwrite`, `SkipExisting`, or `Cancel`) before overwriting existing files, while preserving existing non-conflicting category/package folders and merging `Manifest.json`.

## 5. Phase 6 Driver Restoration Engine — Online PnPUtil vs. Offline DISM in WinPE

1. **Online (`IsCurrentWindows = true`)**
   - Uses `pnputil.exe /add-driver <inf> /install` via `WindowsDriverInstallCommandExecutor` (`InstallOnlinePackageAsync`).
   - Requires administrator privileges on standard Windows; if PnPUtil returns access denied (`exit code 5` / `740`) or elevation messages, packages are classified as `RequiresAttention`.
   - Never passes `/force` and never bypasses Windows Driver Signature Enforcement.
2. **Offline / WinPE (`IsCurrentWindows = false`)**
   - Uses `dism.exe /English /Image:<root> /Add-Driver /Driver:<inf>` via `WindowsDriverInstallCommandExecutor` (`AddOfflinePackageAsync`) targeting the exact Phase 3 selected offline Windows installation.
   - Explicitly guards against targeting the currently running host/WinPE `WindowsDirectory` in both `DriverRestorationService` and `WindowsDriverInstallCommandExecutor`.
   - Never passes `/ForceUnsigned` and never boots, activates, or modifies unrelated Windows installations.
   - Note for WinPE images: `dism.exe` is included in standard WinPE; offline servicing requires sufficient free space on the target offline volume and write access to the target partition.

## 6. WinPE Capability Matrix (Code-Audit Classification — Real WinPE Runtime Execution Pending)

| Area | Status (By Code Audit) | Rationale & Required Verification |
| --- | --- | --- |
| App Startup & Logging (`SerilogConfigurator`, `EnvironmentInfoService`) | **Partially Supported (Requires Self-Contained Publish)** | Detects `MiniNT`, avoids hardcoded `%LocalAppData%`, and avoids GPU shader `Effect`s; requires self-contained `net10.0-windows` publish + WinPE GUI/WPF DLL verification. |
| Storage & Partition Discovery (`WindowsNativeStorageProbe`) | **Supported (Zero WMI)** | Uses `kernel32.dll` volume/IOCTL Win32 APIs; works without `WinPE-WMI`. Verify on target WinPE ADK build. |
| Offline Windows Detection (`OfflineRegistryHiveReader`) | **Supported (With Dirty-Hive Caveat)** | Pure managed read-only `regf` parser without `RegLoadKey`; unflushed `.LOG1`/`.LOG2` logs are not replayed. |
| Offline Driver Scanning & Extraction | **Supported** | Reads offline `DriverStore\FileRepository`, `INF`, and `SYSTEM` hive without invoking host SetupAPI or live registry. |
| Online Driver Installation (`pnputil.exe`) | **Unsupported / Not Applicable in WinPE** | Installing drivers into the WinPE RAM disk `X:\Windows` is not the target workflow; in WinPE, select the target disk OS under Offline Windows. |
| Offline Windows Driver Servicing (`dism.exe /Image:... /Add-Driver`) | **Partially Supported** | Uses standard `dism.exe` CLI available in standard WinPE, guarded against host/WinPE `X:\Windows`; requires real WinPE ADK execution testing. |
| Shell COM Folder Picker (`OpenFolderDialog`) | **Partially Supported** | Standard `.NET 10` `Microsoft.Win32.OpenFolderDialog` may behave differently on heavily stripped WinPE images missing shell DLLs; UI also supports manual text path entry as fallback. |
