namespace azure_devops.Contracts;

public sealed class ToolError
{
    public string Code { get; init; } = string.Empty;

    public string Message { get; init; } = string.Empty;

    public object? Details { get; init; }
}
