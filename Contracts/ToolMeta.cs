namespace azure_devops.Contracts;

public sealed class ToolMeta
{
    public string RequestId { get; init; } = string.Empty;

    public string ApiVersion { get; init; } = string.Empty;

    public long DurationMs { get; set; }

    public PagingMeta? Paging { get; init; }
}
