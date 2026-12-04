namespace ITShopSystemV1.Core.Interfaces;

/// <summary>
/// Application-wide structured logging abstraction backed by Serilog.
/// </summary>
public interface IAppLogger
{
    void Debug(string messageTemplate, params object?[] propertyValues);
    void Information(string messageTemplate, params object?[] propertyValues);
    void Warning(string messageTemplate, params object?[] propertyValues);
    void Error(string messageTemplate, params object?[] propertyValues);
    void Error(Exception? exception, string messageTemplate, params object?[] propertyValues);
    void Fatal(Exception? exception, string messageTemplate, params object?[] propertyValues);
}
