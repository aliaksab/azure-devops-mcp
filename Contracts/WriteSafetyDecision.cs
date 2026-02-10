namespace azure_devops.Contracts;

public sealed class WriteSafetyDecision
{
    public bool Allowed { get; init; }

    public string Reason { get; init; } = string.Empty;
}
