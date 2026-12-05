# ITShopSystemV1 — System Architecture

## 1. Overview

`ITShopSystemV1` is a modular, multi-window Windows Desktop application built on **.NET 10** and **WPF** using **MVVM** and **Microsoft.Extensions.DependencyInjection**.

The application shell (`ITShopSystemV1.App`) acts as a host for independent feature modules. Each module owns its own Views, ViewModels, Services, Models, Engines, and XAML Resources and integrates with the main shell strictly through `ITShopSystemV1.Core` contracts.

## 2. Solution Layout

```text
ITShopSystemV1/
├── ITShopSystemV1.sln
├── Directory.Build.props
├── Directory.Packages.props
├── NuGet.Config
├── src/
│   ├── ITShopSystemV1.Core/             # Pure net10.0 contracts, MVVM primitives, models, enums
│   ├── ITShopSystemV1.Infrastructure/   # Serilog, Environment/WinPE, Storage/Windows Detection, Driver Scanning, Extraction & Restoration
│   ├── ITShopSystemV1.Modules.Drivers/  # Self-contained Drivers Management module (UI + Phase 3/4/5/6 Detection, Scanning, Extraction & Restoration)
│   └── ITShopSystemV1.App/              # WPF Host Shell, MainWindow, Home hub, Navigation & Window services
├── tests/
│   ├── ITShopSystemV1.Core.Tests/       # Unit tests for MVVM, Navigation, DI resolution, and Module extensibility
│   └── ITShopSystemV1.Drivers.Tests/    # Unit & integration tests for Drivers UI, Detection, Scanning, Extraction & Restoration
└── Documentation/
    ├── ARCHITECTURE.md
    ├── EXECUTION_PLAN.md
    └── WINPE_COMPATIBILITY_NOTES.md
```

## 3. Build, Release & Runtime Requirements

- **Target Frameworks:** `ITShopSystemV1.Core` targets `net10.0`; `ITShopSystemV1.Infrastructure`, `ITShopSystemV1.Modules.Drivers`, `ITShopSystemV1.App`, and test projects target `net10.0-windows` (`UseWPF=true` on UI/App/test assemblies; `EnableWindowsTargeting=true` in `Directory.Build.props`).
- **Centralized Dependencies:** NuGet package versions are managed strictly via `Directory.Packages.props` (`ManagePackageVersionsCentrally=true`) and restored from `NuGet.Config` (`https://api.nuget.org/v3/index.json`).
- **No Production Mocks:** `AppBootstrapper` wires only real Infrastructure and WPF module implementations; test stubs live strictly inside `tests/`.
- **Logging Output:** `SerilogConfigurator` writes rolling logs (`itshop-.log`) with graceful fallback across `%LocalAppData%\ITShopSystemV1\Logs`, `AppContext.BaseDirectory\Logs`, and `%TEMP%\ITShopSystemV1\Logs`.

## 4. Dependency Rules

- `ITShopSystemV1.Core` depends only on `Microsoft.Extensions.DependencyInjection.Abstractions` (zero UI dependencies).
- `ITShopSystemV1.Infrastructure` depends on `ITShopSystemV1.Core`.
- `ITShopSystemV1.Modules.*` depend on `ITShopSystemV1.Core` (and never on `ITShopSystemV1.App` or on sibling modules).
- `ITShopSystemV1.App` composes Infrastructure and Modules via `AppBootstrapper`.

## 5. Navigation & Multi-Window Mechanism

- **Route Registry (`INavigationRegistry`):** Maps a string `RouteKey` to `(ViewModelType, ViewType, NavigationItem, StandaloneWindowType?)`.
- **View Resolution (`IViewFactory` / `WpfViewFactory`):** Instantiates the registered View and binds its `DataContext` to the DI-resolved ViewModel. No centralized `DataTemplate` switchboard is required in `App.xaml`.
- **Workspace Navigation (`INavigationService`):** Supports asynchronous navigation, back-stack history (`GoBackAsync`), selection synchronization in the sidebar, and `INavigableViewModel` lifecycle callbacks (`OnNavigatedToAsync` / `OnNavigatedFromAsync`).
- **Multi-Window Support (`IWindowService`):** Any module declaring a `StandaloneWindowType` can be opened in an independent secondary window from either the Home hub or the MainWindow header.

## 6. Adding a New Module in the Future

1. Create a new project `src/ITShopSystemV1.Modules.<Name>` referencing `ITShopSystemV1.Core`.
2. Implement `IApplicationModule`:
   - Expose `ModuleDescriptor`.
   - Register module Views, ViewModels, and Services in `RegisterServices`.
   - Register module route(s) and optional standalone Window in `RegisterNavigation`.
3. Add the module instance to `AppBootstrapper.CreateDefaultModules()`.
4. `MainWindow`, `MainWindowViewModel`, `HomeView`, and `NavigationService` require **zero edits** — the new module automatically appears in the sidebar and Home hub.
