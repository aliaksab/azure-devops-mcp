using azure_devops.Configuration;
using azure_devops.Contracts;

namespace azure_devops.Services;

public sealed class WriteSafetyGate(AzureDevOpsOptions options) : IWriteSafetyGate
{
    public WriteSafetyDecision CanExecute(string operation, string? project)
    {
        if (!options.EnableWriteTools)
        {
            return new WriteSafetyDecision
            {
                Allowed = false,
                Reason = "Write tools are disabled by AZDO_ENABLE_WRITE_TOOLS=false."
            };
        }

        if (string.IsNullOrWhiteSpace(project))
        {
            return new WriteSafetyDecision
            {
                Allowed = false,
                Reason = $"Operation '{operation}' requires a project to evaluate allowlist policy."
            };
        }

        if (options.WriteProjectAllowlist.Count == 0)
        {
            return new WriteSafetyDecision
            {
                Allowed = false,
                Reason = "Write tools require AZDO_WRITE_PROJECT_ALLOWLIST to include at least one project."
            };
        }

        var allowed = options.WriteProjectAllowlist.Contains(project, StringComparer.OrdinalIgnoreCase);
        return new WriteSafetyDecision
        {
            Allowed = allowed,
            Reason = allowed
                ? "Project is allowed by write policy."
                : $"Project '{project}' is not in AZDO_WRITE_PROJECT_ALLOWLIST."
        };
    }

    public WriteAuditEvent BuildAuditEvent(string requestId, string operation, string? project, WriteSafetyDecision decision)
    {
        return new WriteAuditEvent
        {
            TimestampUtc = DateTimeOffset.UtcNow,
            RequestId = requestId,
            Operation = operation,
            Project = project,
            Allowed = decision.Allowed,
            Reason = decision.Reason
        };
    }
}
