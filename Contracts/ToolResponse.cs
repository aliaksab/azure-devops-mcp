namespace azure_devops.Contracts;

public sealed class ToolResponse<T>
{
    public bool Ok { get; init; }

    public string Summary { get; init; } = string.Empty;

    public T? Data { get; init; }

    public IReadOnlyList<ToolError> Errors { get; init; } = [];

    public ToolMeta Meta { get; init; } = new();
}
