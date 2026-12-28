namespace FastAction.Services;

public sealed class ConfigErrorEventArgs(string message) : EventArgs
{
    public string Message { get; } = message;
}
