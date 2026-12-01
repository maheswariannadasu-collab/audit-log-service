using AuditLog.API.Auth;
using AuditLog.BLL.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using AuditLog.API.Errors;

namespace AuditLog.API.Controllers
{
    [ApiController]
    [Route("api/audit-integrity")]
    [Route("audit")]
    [EnableRateLimiting("api-general")]
    public class AuditIntegrityController : ControllerBase
    {
        private readonly IAuditIntegrityService _integrityService;

        public AuditIntegrityController(
            IAuditIntegrityService integrityService)
        {
            _integrityService = integrityService;
        }

        [HttpGet("verify")]
        [Authorize(Policy = JwtPolicyNames.IntegrityVerify)]
        public async Task<IActionResult> Verify(
            CancellationToken cancellationToken)
        {
            var result = await _integrityService.VerifyAsync(
                cancellationToken);

            if (!result.IsValid)
            {
                return ApiProblemDetailsFactory.Status(
                    HttpContext, 409, "Conflict",
                    result.Message,
                    new Dictionary<string, string[]>(StringComparer.Ordinal)
                    {
                        ["integrity"] = [result.Message],
                        ["originalEventChain"] =
                            [result.OriginalEventChainValid ? "verified" : "invalid"],
                        ["redactionContent"] =
                            [result.RedactionContentStatus],
                        ["fullyVerified"] =
                            [result.IsFullyVerified ? "true" : "false"]
                    });
            }

            return Ok(result);
        }
    }
}
