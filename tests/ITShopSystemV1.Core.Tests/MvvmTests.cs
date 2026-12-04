using ITShopSystemV1.Core.Mvvm;
using Xunit;

namespace ITShopSystemV1.Core.Tests;

public sealed class MvvmTests
{
    private sealed class SampleObservable : ObservableObject
    {
        private string _name = string.Empty;

        public string Name
        {
            get => _name;
            set => SetProperty(ref _name, value);
        }
    }

    [Fact]
    public void ObservableObject_SetProperty_RaisesPropertyChanged_OnlyWhenValueChanges()
    {
        var model = new SampleObservable();
        var raisedProperties = new List<string?>();
        model.PropertyChanged += (_, args) => raisedProperties.Add(args.PropertyName);

        model.Name = "Drivers";
        model.Name = "Drivers";
        model.Name = "Diagnostics";

        Assert.Equal(["Name", "Name"], raisedProperties);
    }

    [Fact]
    public void RelayCommand_RespectsCanExecute_AndRaisesCanExecuteChanged()
    {
        var canRun = false;
        var executed = 0;
        var raised = false;

        var command = new RelayCommand(() => executed++, () => canRun);
        command.CanExecuteChanged += (_, _) => raised = true;

        command.Execute(null);
        Assert.Equal(0, executed);

        canRun = true;
        command.RaiseCanExecuteChanged();
        Assert.True(raised);

        command.Execute(null);
        Assert.Equal(1, executed);
    }

    [Fact]
    public async Task AsyncRelayCommand_PreventsReentrancy_AndSupportsCancellation()
    {
        var started = new TaskCompletionSource();
        var wasCancelled = false;

        var command = new AsyncRelayCommand(async ct =>
        {
            started.TrySetResult();
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
            }
            catch (OperationCanceledException)
            {
                wasCancelled = true;
                throw;
            }
        });

        var runningTask = command.ExecuteAsync();
        await started.Task;

        Assert.True(command.IsExecuting);
        Assert.False(command.CanExecute(null));

        command.Cancel();
        await runningTask;

        Assert.True(wasCancelled);
        Assert.False(command.IsExecuting);
        Assert.True(command.CanExecute(null));
    }

    [Fact]
    public async Task AsyncRelayCommand_RoutesUnhandledException_ToCallback()
    {
        Exception? captured = null;
        var command = new AsyncRelayCommand(
            () => Task.FromException(new InvalidOperationException("Boom")),
            onException: ex => captured = ex);

        await command.ExecuteAsync();

        Assert.IsType<InvalidOperationException>(captured);
        Assert.Equal("Boom", captured!.Message);
        Assert.False(command.IsExecuting);
    }
}
