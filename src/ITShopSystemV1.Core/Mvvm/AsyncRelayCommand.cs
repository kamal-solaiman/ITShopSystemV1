using System.ComponentModel;
using System.Windows.Input;

namespace ITShopSystemV1.Core.Mvvm;

/// <summary>
/// Asynchronous ICommand implementation with execution state tracking and optional cancellation support.
/// </summary>
public sealed class AsyncRelayCommand : ObservableObject, ICommand
{
    private readonly Func<object?, CancellationToken, Task> _executeAsync;
    private readonly Predicate<object?>? _canExecute;
    private readonly Action<Exception>? _onException;
    private CancellationTokenSource? _cancellationTokenSource;
    private bool _isExecuting;

    public AsyncRelayCommand(
        Func<CancellationToken, Task> executeAsync,
        Func<bool>? canExecute = null,
        Action<Exception>? onException = null)
        : this(
            (_, ct) => executeAsync(ct),
            canExecute is null ? null : _ => canExecute(),
            onException)
    {
        ArgumentNullException.ThrowIfNull(executeAsync);
    }

    public AsyncRelayCommand(
        Func<Task> executeAsync,
        Func<bool>? canExecute = null,
        Action<Exception>? onException = null)
        : this(
            (_, _) => executeAsync(),
            canExecute is null ? null : _ => canExecute(),
            onException)
    {
        ArgumentNullException.ThrowIfNull(executeAsync);
    }

    public AsyncRelayCommand(
        Func<object?, CancellationToken, Task> executeAsync,
        Predicate<object?>? canExecute = null,
        Action<Exception>? onException = null)
    {
        _executeAsync = executeAsync ?? throw new ArgumentNullException(nameof(executeAsync));
        _canExecute = canExecute;
        _onException = onException;
    }

    public event EventHandler? CanExecuteChanged;

    public bool IsExecuting
    {
        get => _isExecuting;
        private set
        {
            if (SetProperty(ref _isExecuting, value))
            {
                RaiseCanExecuteChanged();
            }
        }
    }

    public bool CanExecute(object? parameter) => !IsExecuting && (_canExecute?.Invoke(parameter) ?? true);

    public async void Execute(object? parameter)
    {
        await ExecuteAsync(parameter);
    }

    public async Task ExecuteAsync(object? parameter = null)
    {
        if (!CanExecute(parameter))
        {
            return;
        }

        _cancellationTokenSource?.Dispose();
        _cancellationTokenSource = new CancellationTokenSource();
        IsExecuting = true;

        try
        {
            await _executeAsync(parameter, _cancellationTokenSource.Token);
        }
        catch (OperationCanceledException)
        {
            // Expected when cancelled by user or navigation lifecycle.
        }
        catch (Exception ex)
        {
            if (_onException is not null)
            {
                _onException(ex);
            }
            else
            {
                throw;
            }
        }
        finally
        {
            _cancellationTokenSource?.Dispose();
            _cancellationTokenSource = null;
            IsExecuting = false;
        }
    }

    public void Cancel()
    {
        _cancellationTokenSource?.Cancel();
    }

    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
