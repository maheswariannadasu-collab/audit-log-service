using AuditLog.BLL.Models;
using System;
using System.Collections.Generic;
using System.Text;

namespace AuditLog.BLL.Interfaces
{
    public interface IAuditEventRepository
    {
        Task<AuditEventWriteResult> InsertAsync(
            AuditEventData auditEvent,
            CancellationToken cancellationToken = default);

        Task<AuditEventRecord?> GetByIdAsync(
            long id,
            CancellationToken cancellationToken = default);

        Task<AuditEventRecord?> GetRedactedByIdAsync(
        long id,
        CancellationToken cancellationToken = default,
        string? accountId = null);

        Task<AuditEventQueryResult> QueryAsync(
            AuditEventQuery query,
            CancellationToken cancellationToken = default);
    }
}
