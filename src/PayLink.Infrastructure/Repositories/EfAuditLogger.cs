using PayLink.Infrastructure.Persistence;
using PayLink.SharedKernel.Auditing;

namespace PayLink.Infrastructure.Repositories;

public sealed class EfAuditLogger : IAuditLogger
{
    private readonly PayLinkDbContext _db;

    public EfAuditLogger(PayLinkDbContext db)
    {
        _db = db;
    }
    public void Record(AuditEvent auditEvent)
        => _db.Set<AuditEvent>().Add(auditEvent);
}