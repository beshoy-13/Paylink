namespace PayLink.SharedKernel.Auditing;

public interface IAuditLogger
{
    void Record(AuditEvent auditEvent);
}