namespace azure_devops.Configuration;

public sealed class AzureDevOpsOptions
{
    public const string ApiVersion = "7.1";

    public string Organization { get; init; } = string.Empty;

    public string Pat { get; init; } = string.Empty;

    public int RequestTimeoutSeconds { get; init; } = 30;

    public int MaxRetries { get; init; } = 3;

    public int RetryBaseDelayMs { get; init; } = 250;

    public int MaxFileContentBytes { get; init; } = 200_000;

    public bool EnableWriteTools { get; init; }

    public IReadOnlyList<string> WriteProjectAllowlist { get; init; } = [];

    public bool LegacyTextOutput { get; init; }

    public static AzureDevOpsOptions FromEnvironment()
    {
        var organization = Environment.GetEnvironmentVariable("AZDO_ORG") ?? string.Empty;
        var pat = Environment.GetEnvironmentVariable("AZDO_PAT") ?? string.Empty;

        var allowlistRaw = Environment.GetEnvironmentVariable("AZDO_WRITE_PROJECT_ALLOWLIST") ?? string.Empty;
        var allowlist = allowlistRaw
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return new AzureDevOpsOptions
        {
            Organization = organization,
            Pat = pat,
            RequestTimeoutSeconds = ParseInt("AZDO_REQUEST_TIMEOUT_SECONDS", 30, min: 1, max: 300),
            MaxRetries = ParseInt("AZDO_MAX_RETRIES", 3, min: 0, max: 10),
            RetryBaseDelayMs = ParseInt("AZDO_RETRY_BASE_DELAY_MS", 250, min: 50, max: 10_000),
            MaxFileContentBytes = ParseInt("AZDO_MAX_FILE_CONTENT_BYTES", 200_000, min: 1_024, max: 10_000_000),
            EnableWriteTools = ParseBool("AZDO_ENABLE_WRITE_TOOLS", false),
            LegacyTextOutput = ParseBool("AZDO_LEGACY_TEXT_OUTPUT", false),
            WriteProjectAllowlist = allowlist
        };
    }

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Organization))
        {
            throw new InvalidOperationException("AZDO_ORG environment variable is not set.");
        }

        if (string.IsNullOrWhiteSpace(Pat))
        {
            throw new InvalidOperationException("AZDO_PAT environment variable is not set.");
        }
    }

    private static int ParseInt(string name, int fallback, int min, int max)
    {
        var raw = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }

        if (!int.TryParse(raw, out var parsed))
        {
            return fallback;
        }

        return Math.Clamp(parsed, min, max);
    }

    private static bool ParseBool(string name, bool fallback)
    {
        var raw = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }

        return bool.TryParse(raw, out var parsed) ? parsed : fallback;
    }
}
