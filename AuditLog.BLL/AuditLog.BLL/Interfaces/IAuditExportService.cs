
namespace AuditLog.BLL.Interfaces
{
    public interface IAuditExportService
    {
        Task<byte[]> ExportJsonAsync(
            DateTime? fromUtc,
            DateTime? toUtc,
            string? actorId,
            string? resourceId,
            CancellationToken cancellationToken,
            string? accountId = null);

        Task<byte[]> ExportCsvAsync(
            DateTime? fromUtc,
            DateTime? toUtc,
            string? actorId,
            string? resourceId,
            CancellationToken cancellationToken,
            string? accountId = null);

        Task<byte[]> ExportBundleAsync(
            string? actorId,
            string? resourceId,
            DateTime? fromUtc,
            DateTime? toUtc,
            CancellationToken cancellationToken,
            string? accountId = null);
    }
}
