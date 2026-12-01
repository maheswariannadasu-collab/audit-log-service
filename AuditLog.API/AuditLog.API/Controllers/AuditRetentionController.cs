using AuditLog.API.Auth;
using AuditLog.BLL.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using AuditLog.API.Errors;

namespace AuditLog.API.Controllers
{
    [ApiController]
    [Route("api/audit-retention")]
    [EnableRateLimiting("api-general")]
    public class AuditRetentionController : ControllerBase
    {
        private readonly IAuditRetentionService _retentionService;

        public AuditRetentionController(
            IAuditRetentionService retentionService)
        {
            _retentionService = retentionService;
        }

        [HttpPost("archive")]
        [Authorize(Policy = JwtPolicyNames.RetentionManage)]
        public async Task<IActionResult> ArchiveExpiredEvents(
            CancellationToken cancellationToken,
            string? accountId = null)
        {
            if (!AccountAccess.TryResolveAccountScope(
                    User,
                    accountId,
                    out var effectiveAccountId,
                    out _))
            {
                return ApiProblemDetailsFactory.Status(
                    HttpContext, 403, "Forbidden",
                    "The token is not authorized for this account.");
            }

            var archivedCount =
                await _retentionService.ArchiveExpiredEventsAsync(
                    cancellationToken,
                    effectiveAccountId);

            return Ok(new
            {
                Message = "Retention process completed.",
                ArchivedRecords = archivedCount
            });
        }
    }
}