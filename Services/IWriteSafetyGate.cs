using azure_devops.Contracts;

namespace azure_devops.Services;

public interface IWriteSafetyGate
{
    WriteSafetyDecision CanExecute(string operation, string? project);

    WriteAuditEvent BuildAuditEvent(string requestId, string operation, string? project, WriteSafetyDecision decision);
}
