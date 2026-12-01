using System.Security.Claims;

namespace AuditLog.API.Auth;

public static class AccountAccess
{
    public static bool TryResolveAccountScope(
        ClaimsPrincipal user,
        string? requestedAccountId,
        out string? effectiveAccountId,
        out bool canManageAccounts)
    {
        if (requestedAccountId is not null &&
            (string.IsNullOrWhiteSpace(requestedAccountId) ||
             requestedAccountId.Length > 150))
        {
            effectiveAccountId = null;
            canManageAccounts = false;
            return false;
        }

        canManageAccounts = user.FindAll("permissions")
            .Any(claim => claim.Value == JwtPermissions.AccountsManage);

        if (canManageAccounts)
        {
            effectiveAccountId = string.IsNullOrWhiteSpace(requestedAccountId)
                ? null
                : requestedAccountId;
            return true;
        }

        var claimedAccountId = user.FindFirst("accountId")?.Value;
        if (string.IsNullOrWhiteSpace(claimedAccountId) ||
            (!string.IsNullOrWhiteSpace(requestedAccountId) &&
             !string.Equals(
                 claimedAccountId,
                 requestedAccountId,
                 StringComparison.Ordinal)))
        {
            effectiveAccountId = null;
            return false;
        }

        effectiveAccountId = claimedAccountId;
        return true;
    }
}
