namespace azure_devops.Contracts;

public sealed class PagingMeta
{
    public int? Top { get; init; }

    public string? ContinuationToken { get; init; }

    public bool HasMore { get; init; }
}
