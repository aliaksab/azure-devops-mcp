namespace azure_devops.Contracts;

public sealed class RepositoryFileInput
{
    public string Path { get; init; } = string.Empty;

    public string? Content { get; init; }

    public string? ContentBase64 { get; init; }

    public string? ContentType { get; init; }

    public bool Overwrite { get; init; }
}
