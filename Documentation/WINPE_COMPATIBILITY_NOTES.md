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
