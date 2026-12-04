using ITShopSystemV1.App.Navigation;
using ITShopSystemV1.Core.Interfaces;
using ITShopSystemV1.Core.Models;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ITShopSystemV1.Core.Tests;

public sealed class NavigationServiceTests
{
    private sealed class NullAppLogger : IAppLogger
    {
        public void Debug(string messageTemplate, params object?[] propertyValues) { }
        public void Information(string messageTemplate, params object?[] propertyValues) { }
        public void Warning(string messageTemplate, params object?[] propertyValues) { }
        public void Error(string messageTemplate, params object?[] propertyValues) { }
        public void Error(Exception? exception, string messageTemplate, params object?[] propertyValues) { }
        public void Fatal(Exception? exception, string messageTemplate, params object?[] propertyValues) { }
    }

    private sealed class StubViewFactory : IViewFactory
    {
        public object CreateView(Type viewType, object viewModel) =>
            new StubView(viewType, viewModel);
    }

    private sealed record StubView(Type ViewType, object ViewModel);

    private sealed class FirstViewModel : INavigableViewModel
    {
        public bool NavigatedToCalled { get; private set; }
        public bool NavigatedFromCalled { get; private set; }
        public object? LastParameter { get; private set; }

        public Task OnNavigatedToAsync(object? parameter = null, CancellationToken cancellationToken = default)
        {
            NavigatedToCalled = true;
            LastParameter = parameter;
            return Task.CompletedTask;
        }

        public Task OnNavigatedFromAsync(CancellationToken cancellationToken = default)
        {
            NavigatedFromCalled = true;
            return Task.CompletedTask;
        }
    }

    private sealed class SecondViewModel : INavigableViewModel
    {
        public object? LastParameter { get; private set; }

        public Task OnNavigatedToAsync(object? parameter = null, CancellationToken cancellationToken = default)
        {
            LastParameter = parameter;
            return Task.CompletedTask;
        }

        public Task OnNavigatedFromAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class DummyViewA;
    private sealed class DummyViewB;

    [Fact]
    public async Task NavigateToAsync_InvokesLifecycleHooks_UpdatesSelection_AndSupportsGoBack()
    {
        var services = new ServiceCollection();
        services.AddTransient<FirstViewModel>();
        services.AddTransient<SecondViewModel>();
        using var provider = services.BuildServiceProvider();

        var registry = new NavigationRegistry();
        registry.RegisterRoute("first", typeof(FirstViewModel), typeof(DummyViewA), new NavigationItem
        {
            RouteKey = "first",
            Title = "First",
            DisplayOrder = 1
        });
        registry.RegisterRoute("second", typeof(SecondViewModel), typeof(DummyViewB), new NavigationItem
        {
            RouteKey = "second",
            Title = "Second",
            DisplayOrder = 2
        });

        var navigationService = new NavigationService(
            provider,
            registry,
            new StubViewFactory(),
            new NullAppLogger());

        var firstOk = await navigationService.NavigateToAsync("first", "init-arg");
        Assert.True(firstOk);
        var firstVm = Assert.IsType<FirstViewModel>(navigationService.CurrentViewModel);
        Assert.True(firstVm.NavigatedToCalled);
        Assert.Equal("init-arg", firstVm.LastParameter);
        Assert.False(navigationService.CanGoBack);
        Assert.True(navigationService.NavigationItems.Single(x => x.RouteKey == "first").IsSelected);

        var secondOk = await navigationService.NavigateToAsync("second", 42);
        Assert.True(secondOk);
        Assert.True(firstVm.NavigatedFromCalled);
        var secondVm = Assert.IsType<SecondViewModel>(navigationService.CurrentViewModel);
        Assert.Equal(42, secondVm.LastParameter);
        Assert.True(navigationService.CanGoBack);
        Assert.False(navigationService.NavigationItems.Single(x => x.RouteKey == "first").IsSelected);
        Assert.True(navigationService.NavigationItems.Single(x => x.RouteKey == "second").IsSelected);

        var backOk = await navigationService.GoBackAsync();
        Assert.True(backOk);
        Assert.Equal("first", navigationService.CurrentRouteKey);
        Assert.False(navigationService.CanGoBack);
    }

    [Fact]
    public async Task NavigateToAsync_UnknownRoute_ReturnsFalse_AndPreservesState()
    {
        using var provider = new ServiceCollection().BuildServiceProvider();
        var registry = new NavigationRegistry();
        var navigationService = new NavigationService(
            provider,
            registry,
            new StubViewFactory(),
            new NullAppLogger());

        var result = await navigationService.NavigateToAsync("nonexistent");

        Assert.False(result);
        Assert.Null(navigationService.CurrentRouteKey);
        Assert.Null(navigationService.CurrentViewModel);
    }
}
