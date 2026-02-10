namespace azure_devops.Contracts;

public sealed class WriteAuditEvent
{
    public DateTimeOffset TimestampUtc { get; init; }

    public string RequestId { get; init; } = string.Empty;

    public string Operation { get; init; } = string.Empty;

    public string? Project { get; init; }

    public bool Allowed { get; init; }

    public string Reason { get; init; } = string.Empty;
}
