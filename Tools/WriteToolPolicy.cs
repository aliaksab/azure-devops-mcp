using System.Text.Json.Nodes;
using azure_devops.Contracts;
using azure_devops.Services;
using Microsoft.Extensions.Logging;

namespace azure_devops.Tools;

internal static class WriteToolPolicy
{
    public static IReadOnlyDictionary<string, string>? BuildHeaders(string? idempotencyKey)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return null;
        }

        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Idempotency-Key"] = idempotencyKey
        };
    }

    public static ToolResponse<JsonNode?>? EvaluateOrDeny(
        string operation,
        string requestId,
        string project,
        bool confirm,
        string? idempotencyKey,
        IWriteSafetyGate writeSafetyGate,
        ILogger logger)
    {
        if (!confirm)
        {
            var decision = new WriteSafetyDecision
            {
                Allowed = false,
                Reason = "Write operation requires confirm=true."
            };

            return BuildDeniedResponse(operation, requestId, project, idempotencyKey, decision, writeSafetyGate, logger);
        }

        var policyDecision = writeSafetyGate.CanExecute(operation, project);
        if (!policyDecision.Allowed)
        {
            return BuildDeniedResponse(operation, requestId, project, idempotencyKey, policyDecision, writeSafetyGate, logger);
        }

        var allowedAudit = writeSafetyGate.BuildAuditEvent(requestId, operation, project, policyDecision);
        LogAuditEvent(allowedAudit, idempotencyKey, logger);

        return null;
    }

    private static ToolResponse<JsonNode?> BuildDeniedResponse(
        string operation,
        string requestId,
        string project,
        string? idempotencyKey,
        WriteSafetyDecision decision,
        IWriteSafetyGate writeSafetyGate,
        ILogger logger)
    {
        var auditEvent = writeSafetyGate.BuildAuditEvent(requestId, operation, project, decision);
        LogAuditEvent(auditEvent, idempotencyKey, logger);

        return ToolResponses.Error(
            code: "policy_denied",
            message: "Write operation blocked by policy.",
            requestId: requestId,
            details: new
            {
                operation,
                project,
                reason = decision.Reason,
                idempotencyKey
            });
    }

    private static void LogAuditEvent(
        WriteAuditEvent auditEvent,
        string? idempotencyKey,
        ILogger logger)
    {
        logger.LogInformation(
            "Write audit: requestId={RequestId} operation={Operation} project={Project} allowed={Allowed} reason={Reason} idempotencyKey={IdempotencyKey}",
            auditEvent.RequestId,
            auditEvent.Operation,
            auditEvent.Project,
            auditEvent.Allowed,
            auditEvent.Reason,
            idempotencyKey);
    }
}
