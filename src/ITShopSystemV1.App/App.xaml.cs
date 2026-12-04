using System.Windows;
using System.Windows.Threading;
using ITShopSystemV1.Core.Common;
using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Infrastructure.Logging;
using ITShopSystemV1.Infrastructure.Windows;
using Microsoft.Extensions.DependencyInjection;
using Serilog;

namespace ITShopSystemV1.App;

public partial class App : Application
{
    private ServiceProvider? _serviceProvider;
    private ILogger? _serilogLogger;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var isWinPE = EnvironmentInfoService.DetectWinPE();
        var logDirectory = SerilogConfigurator.ResolveLogDirectory(isWinPE);
        _serilogLogger = SerilogConfigurator.CreateLogger(logDirectory);
        Log.Logger = _serilogLogger;

        RegisterGlobalExceptionHandlers();

        try
        {
            _serilogLogger.Information("Starting {ApplicationName} (WinPE: {IsWinPE}, LogDirectory: {LogDirectory}).",
                AppConstants.ApplicationName, isWinPE, logDirectory);

            var services = new ServiceCollection();
            AppBootstrapper.ConfigureServices(services, _serilogLogger, logDirectory);

            _serviceProvider = services.BuildServiceProvider();
            AppBootstrapper.InitializeNavigation(_serviceProvider);

            var mainWindow = _serviceProvider.GetRequiredService<MainWindow>();
            MainWindow = mainWindow;
            mainWindow.Show();

            var navigationService = _serviceProvider.GetRequiredService<INavigationService>();
            await navigationService.NavigateToAsync(AppConstants.HomeRouteKey);
        }
        catch (Exception ex)
        {
            _serilogLogger.Fatal(ex, "Fatal error during application startup.");
            MessageBox.Show(
                $"Failed to start {AppConstants.ApplicationName}:\n{ex.Message}",
                AppConstants.ApplicationName,
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(-1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            if (_serviceProvider is not null)
            {
                var windowService = _serviceProvider.GetService<IWindowService>();
                windowService?.CloseAllSecondaryWindows();
                _serviceProvider.Dispose();
            }

            _serilogLogger?.Information("{ApplicationName} exited cleanly with code {ExitCode}.",
                AppConstants.ApplicationName, e.ApplicationExitCode);
        }
        finally
        {
            Log.CloseAndFlush();
            base.OnExit(e);
        }
    }

    private void RegisterGlobalExceptionHandlers()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _serilogLogger?.Error(e.Exception, "Unhandled UI dispatcher exception.");
        e.Handled = true;
        MessageBox.Show(
            $"An unexpected error occurred:\n{e.Exception.Message}",
            AppConstants.ApplicationName,
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
    }

    private void OnAppDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            _serilogLogger?.Fatal(ex, "Unhandled AppDomain exception (IsTerminating: {IsTerminating}).", e.IsTerminating);
        }
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        _serilogLogger?.Error(e.Exception, "Unobserved task exception.");
        e.SetObserved();
    }
}
