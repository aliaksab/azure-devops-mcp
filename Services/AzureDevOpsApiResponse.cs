namespace azure_devops.Services;

public sealed class AzureDevOpsApiResponse<T>
{
    public required T Data { get; init; }

    public required string RequestId { get; init; }

    public string? ContinuationToken { get; init; }

    public long DurationMs { get; init; }
}
