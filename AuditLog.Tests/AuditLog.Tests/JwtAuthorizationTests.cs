using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AuditLog.API.Auth;
using AuditLog.BLL.Interfaces;
using AuditLog.BLL.Models;
using AuditLog.DAL.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;

namespace AuditLog.Tests;

public sealed class JwtAuthorizationTests
    : IClassFixture<JwtAuthorizationApiFactory>
{
    private readonly HttpClient _client;
    private readonly JwtAuthorizationApiFactory _factory;

    public JwtAuthorizationTests(JwtAuthorizationApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Theory]
    [InlineData("GET", "/api/audit-events")]
    [InlineData("GET", "/api/audit-events/321")]
    [InlineData("GET", "/api/audit-export/json")]
    [InlineData("GET", "/api/audit-export/csv")]
    [InlineData("GET", "/api/audit-export/bundle")]
    [InlineData("GET", "/api/compliance-reports/accounts/ACCOUNT100/access")]
    [InlineData("POST", "/api/audit-events")]
    [InlineData("POST", "/api/audit-retention/archive")]
    [InlineData("POST", "/api/audit-redaction/preview")]
    [InlineData("POST", "/api/audit-redaction/apply")]
    [InlineData("GET", "/audit/verify")]
    public async Task AnonymousProtectedEndpoints_ReturnUnauthorizedWithoutData(
        string method,
        string path)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method == "POST")
        {
            request.Content = JsonContent.Create(new { });
        }

        using var response = await _client.SendAsync(request);
        await AssertProblemResponseAsync(
            response,
            HttpStatusCode.Unauthorized,
            "ACCOUNT_A_EVENT",
            "ACCOUNT_B_SECRET");
    }

    [Fact]
    public async Task ExpiredToken_ReturnsUnauthorized()
    {
        using var request = CreateRequest(
            HttpMethod.Get,
            "/api/audit-events",
            JwtAuthorizationApiFactory.CreateToken(
                "Auditor",
                "ACCOUNT100",
                expires: DateTime.UtcNow.AddMinutes(-1)));

        using var response = await _client.SendAsync(request);
        await AssertProblemResponseAsync(
            response,
            HttpStatusCode.Unauthorized,
            "ACCOUNT_A_EVENT",
            "ACCOUNT_B_SECRET");
    }

    [Fact]
    public async Task MalformedBearerToken_ReturnsUnauthorizedWithoutData()
    {
        using var request = CreateRequest(
            HttpMethod.Get,
            "/api/audit-events",
            "not-a-jwt");

        using var response = await _client.SendAsync(request);
        await AssertProblemResponseAsync(
            response,
            HttpStatusCode.Unauthorized,
            "ACCOUNT_A_EVENT",
            "ACCOUNT_B_SECRET");
    }

    [Fact]
    public async Task WrongAudience_ReturnsUnauthorized()
    {
        using var request = CreateRequest(
            HttpMethod.Get,
            "/api/audit-events",
            JwtAuthorizationApiFactory.CreateToken(
                "Auditor",
                "ACCOUNT100",
                audience: "wrong-audience"));

        using var response = await _client.SendAsync(request);
        await AssertProblemResponseAsync(
            response,
            HttpStatusCode.Unauthorized,
            "ACCOUNT_A_EVENT",
            "ACCOUNT_B_SECRET");
    }

    [Fact]
    public async Task WrongIssuer_ReturnsUnauthorized()
    {
        using var request = CreateRequest(
            HttpMethod.Get,
            "/api/audit-events",
            JwtAuthorizationApiFactory.CreateToken(
                "Auditor",
                "ACCOUNT100",
                issuer: "wrong-issuer"));

        using var response = await _client.SendAsync(request);
        await AssertProblemResponseAsync(
            response,
            HttpStatusCode.Unauthorized,
            "ACCOUNT_A_EVENT",
            "ACCOUNT_B_SECRET");
    }

    [Fact]
    public async Task InvalidSignature_ReturnsUnauthorized()
    {
        using var request = CreateRequest(
            HttpMethod.Get,
            "/api/audit-events",
            JwtAuthorizationApiFactory.CreateToken(
                "Auditor",
                "ACCOUNT100",
                signingKey: "different-test-signing-key-that-is-at-least-32-chars"));

        using var response = await _client.SendAsync(request);
        await AssertProblemResponseAsync(
            response,
            HttpStatusCode.Unauthorized,
            "ACCOUNT_A_EVENT",
            "ACCOUNT_B_SECRET");
    }

    [Fact]
    public async Task ValidTokenMissingPermission_ReturnsForbidden()
    {
        using var request = CreateRequest(
            HttpMethod.Get,
            "/api/audit-events",
            JwtAuthorizationApiFactory.CreateToken(
                "AuditWriter",
                "ACCOUNT100"));

        using var response = await _client.SendAsync(request);
        await AssertProblemResponseAsync(
            response,
            HttpStatusCode.Forbidden,
            "ACCOUNT_A_EVENT",
            "ACCOUNT_B_SECRET");
    }

    [Fact]
    public async Task TokenWithoutPermissionClaims_ReturnsForbiddenWithoutData()
    {
        using var request = CreateRequest(
            HttpMethod.Get,
            "/api/audit-events",
            JwtAuthorizationApiFactory.CreateToken(
                "Auditor",
                "ACCOUNT100",
                permissions: []));

        using var response = await _client.SendAsync(request);
        await AssertProblemResponseAsync(
            response,
            HttpStatusCode.Forbidden,
            "ACCOUNT_A_EVENT",
            "ACCOUNT_B_SECRET");
    }

    [Fact]
    public async Task TokenWithoutAccountClaim_CannotReadAccountEvents()
    {
        using var request = CreateRequest(
            HttpMethod.Get,
            "/api/audit-events",
            JwtAuthorizationApiFactory.CreateToken(
                "Auditor",
                "ACCOUNT100",
                includeAccountId: false));

        using var response = await _client.SendAsync(request);
        await AssertProblemResponseAsync(
            response,
            HttpStatusCode.Forbidden,
            "ACCOUNT_A_EVENT",
            "ACCOUNT_B_SECRET");
    }

    [Fact]
    public async Task AdministratorNameWithoutManagePermissionCannotCrossAccounts()
    {
        using var request = CreateRequest(
            HttpMethod.Get,
            "/api/audit-events?accountId=ACCOUNT200",
            JwtAuthorizationApiFactory.CreateToken(
                "Administrator",
                "ACCOUNT100",
                permissions: [JwtPermissions.EventsRead]));

        using var response = await _client.SendAsync(request);
        await AssertProblemResponseAsync(
            response,
            HttpStatusCode.Forbidden,
            "ACCOUNT_A_EVENT",
            "ACCOUNT_B_SECRET");
    }

    [Theory]
    [InlineData("POST", "/api/audit-retention/archive")]
    [InlineData("POST", "/api/audit-redaction/apply")]
    public async Task AdministratorNameWithoutPrivilegedPermissions_IsForbidden(
        string method,
        string path)
    {
        using var request = CreateRequest(
            new HttpMethod(method),
            path,
            JwtAuthorizationApiFactory.CreateToken(
                "Administrator",
                "ACCOUNT100",
                permissions: [JwtPermissions.EventsRead]));
        request.Content = JsonContent.Create(new
        {
            auditEventId = 321,
            fieldsToRedact = new[] { "password" },
            reason = "authorization regression",
            redactedBy = "caller"
        });

        using var response = await _client.SendAsync(request);
        await AssertProblemResponseAsync(
            response,
            HttpStatusCode.Forbidden,
            "ACCOUNT_B_SECRET",
            "secret");
    }

    [Fact]
    public async Task AssignedAccount_ReturnsOk()
    {
        using var request = CreateRequest(
            HttpMethod.Get,
            "/api/compliance-reports/accounts/ACCOUNT100/access",
            JwtAuthorizationApiFactory.CreateToken(
                "ComplianceReader",
                "ACCOUNT100"));

        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task UnassignedAccount_ReturnsForbidden()
    {
        using var request = CreateRequest(
            HttpMethod.Get,
            "/api/compliance-reports/accounts/ACCOUNT200/access",
            JwtAuthorizationApiFactory.CreateToken(
                "ComplianceReader",
                "ACCOUNT100"));

        using var response = await _client.SendAsync(request);
        await AssertProblemResponseAsync(
            response,
            HttpStatusCode.Forbidden,
            "ACCOUNT_A_EVENT",
            "ACCOUNT_B_SECRET");
    }

    [Fact]
    public async Task CrossAccount_ReturnsForbidden()
    {
        using var request = CreateRequest(
            HttpMethod.Get,
            "/api/compliance-reports/accounts/OTHER/access",
            JwtAuthorizationApiFactory.CreateToken(
                "Auditor",
                "ACCOUNT100"));

        using var response = await _client.SendAsync(request);
        await AssertProblemResponseAsync(
            response,
            HttpStatusCode.Forbidden,
            "ACCOUNT_A_EVENT",
            "ACCOUNT_B_SECRET");
    }

    [Theory]
    [InlineData("GET", "/api/audit-events")]
    [InlineData("GET", "/api/audit-export/json")]
    [InlineData("GET", "/api/compliance-reports/accounts/ACCOUNT100/access")]
    public async Task AuditWriter_DeniedReadExportOrReport(
        string method,
        string path)
    {
        using var request = CreateRequest(
            new HttpMethod(method),
            path,
            JwtAuthorizationApiFactory.CreateToken(
                "AuditWriter",
                "ACCOUNT100"));

        using var response = await _client.SendAsync(request);
        await AssertProblemResponseAsync(
            response,
            HttpStatusCode.Forbidden,
            "ACCOUNT_A_EVENT",
            "ACCOUNT_B_SECRET");
    }

    [Theory]
    [InlineData("POST", "/api/audit-events", "{}")]
    [InlineData("POST", "/api/audit-retention/archive", "{}")]
    [InlineData("POST", "/api/audit-redaction/preview", "{}")]
    [InlineData("POST", "/api/audit-redaction/apply", "{}")]
    public async Task Reader_DeniedWriteRetentionOrRedaction(
        string method,
        string path,
        string json)
    {
        using var request = CreateRequest(
            new HttpMethod(method),
            path,
            JwtAuthorizationApiFactory.CreateToken(
                "ComplianceReader",
                "ACCOUNT100"));
        if (!string.IsNullOrWhiteSpace(json))
        {
            request.Content = new StringContent(
                json,
                Encoding.UTF8,
                "application/json");
        }

        using var response = await _client.SendAsync(request);
        await AssertProblemResponseAsync(
            response,
            HttpStatusCode.Forbidden,
            "ACCOUNT_A_EVENT",
            "ACCOUNT_B_SECRET");
    }

    [Fact]
    public async Task HealthEndpoint_IsAccessibleWithoutToken()
    {
        var response = await _client.GetAsync("/health");
        Assert.NotEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.NotEqual(HttpStatusCode.TooManyRequests, response.StatusCode);
    }

    [Fact]
    public async Task Administrator_CanAccessAnotherAccount()
    {
        using var request = CreateRequest(
            HttpMethod.Get,
            "/api/compliance-reports/accounts/ACCOUNT999/access",
            JwtAuthorizationApiFactory.CreateToken(
                "Administrator",
                "ACCOUNT100"));

        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(ConfiguredDemoUsers))]
    public async Task ValidCredentialsForEachConfiguredDemoUser_IssueConfiguredToken(
        string username,
        string accountId)
    {
        using var factory = new JwtAuthorizationApiFactory();
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync(
            "/auth/token",
            new
            {
                username,
                password = JwtAuthorizationApiFactory.TestPassword(username)
            });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var tokenResponse =
            await response.Content.ReadFromJsonAsync<TokenResponse>();
        Assert.NotNull(tokenResponse);

        var token = new JwtSecurityTokenHandler()
            .ReadJwtToken(tokenResponse.AccessToken);
        Assert.Equal($"demo-{username.ToLowerInvariant()}", token.Subject);
        Assert.Equal("AUDITLOG-DEMO", token.Claims
            .Single(claim => claim.Type == "tid").Value);
        Assert.Equal(accountId, token.Claims
            .Single(claim => claim.Type == "accountId").Value);
        Assert.Equal(
            JwtPermissions.DemoUsers[username].OrderBy(permission => permission),
            token.Claims
                .Where(claim => claim.Type == "permissions")
                .Select(claim => claim.Value)
                .OrderBy(permission => permission));
        Assert.False(string.IsNullOrWhiteSpace(token.Id));
        Assert.True(token.Payload.ContainsKey("exp"));
        Assert.True(token.ValidTo > DateTime.UtcNow);
    }

    [Fact]
    public async Task IncorrectAdministratorPassword_ReturnsUnauthorized()
    {
        using var factory = new JwtAuthorizationApiFactory();
        using var client = factory.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/auth/token",
            new { username = "Administrator", password = "incorrect" });

        var content = await response.Content.ReadAsStringAsync();
        await AssertProblemResponseAsync(response, HttpStatusCode.Unauthorized);
        Assert.DoesNotContain("accessToken", content, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("{\"username\":\"AuditWriter\"}")]
    [InlineData("{\"password\":\"test-password-AuditWriter\"}")]
    [InlineData("{}")]
    public async Task MissingTokenCredentials_ReturnBadRequestWithoutToken(
        string body)
    {
        using var factory = new JwtAuthorizationApiFactory();
        using var client = factory.CreateClient();
        using var response = await client.PostAsync(
            "/auth/token",
            new StringContent(body, Encoding.UTF8, "application/json"));

        var content = await response.Content.ReadAsStringAsync();
        await AssertProblemResponseAsync(response, HttpStatusCode.BadRequest);
        Assert.DoesNotContain("accessToken", content, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AuditWriterCredentialsCannotGenerateAdministratorToken()
    {
        using var factory = new JwtAuthorizationApiFactory();
        using var client = factory.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/auth/token",
            new
            {
                username = "Administrator",
                password = JwtAuthorizationApiFactory.TestPassword("AuditWriter")
            });

        var content = await response.Content.ReadAsStringAsync();
        await AssertProblemResponseAsync(response, HttpStatusCode.Unauthorized);
        Assert.DoesNotContain("accessToken", content, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EmptyPassword_IsRejected()
    {
        using var factory = new JwtAuthorizationApiFactory();
        using var client = factory.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/auth/token",
            new { username = "AuditWriter", password = "" });

        await AssertProblemResponseAsync(response, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task UnknownUsername_ReturnsUnauthorized()
    {
        using var factory = new JwtAuthorizationApiFactory();
        using var client = factory.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/auth/token",
            new { username = "UnknownUser", password = "anything" });

        await AssertProblemResponseAsync(response, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task RequestingAdministratorPermissions_DoesNotGrantThem()
    {
        using var factory = new JwtAuthorizationApiFactory();
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync(
            "/auth/token",
            new
            {
                username = "AuditWriter",
                password = JwtAuthorizationApiFactory.TestPassword("AuditWriter"),
                permissions = new[] { JwtPermissions.AccountsManage }
            });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var tokenResponse =
            await response.Content.ReadFromJsonAsync<TokenResponse>();
        Assert.NotNull(tokenResponse);
        var token = new JwtSecurityTokenHandler()
            .ReadJwtToken(tokenResponse.AccessToken);
        Assert.Equal(
            JwtPermissions.DemoUsers["AuditWriter"],
            token.Claims
                .Where(claim => claim.Type == "permissions")
                .Select(claim => claim.Value));
        Assert.DoesNotContain(
            token.Claims,
            claim => claim.Type == "permissions" &&
                claim.Value == JwtPermissions.AccountsManage);

        using var privilegedRequest = CreateRequest(
            HttpMethod.Get,
            "/api/audit-events?accountId=ACCOUNT200",
            tokenResponse.AccessToken);
        using var privilegedResponse = await client.SendAsync(privilegedRequest);
        await AssertProblemResponseAsync(
            privilegedResponse,
            HttpStatusCode.Forbidden,
            "ACCOUNT_A_EVENT",
            "ACCOUNT_B_SECRET");
    }

    [Fact]
    public async Task InjectingAnotherAccountId_DoesNotChangeConfiguredAssignment()
    {
        using var factory = new JwtAuthorizationApiFactory();
        using var client = factory.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/auth/token",
            new
            {
                username = "Auditor",
                password = JwtAuthorizationApiFactory.TestPassword("Auditor"),
                accountId = "ACCOUNT999"
            });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var tokenResponse =
            await response.Content.ReadFromJsonAsync<TokenResponse>();
        Assert.NotNull(tokenResponse);
        var token = new JwtSecurityTokenHandler()
            .ReadJwtToken(tokenResponse.AccessToken);
        Assert.Equal(
            "ACCOUNT100",
            token.Claims.Single(claim => claim.Type == "accountId").Value);
    }

    [Fact]
    public async Task DemoAuthentication_IsDisabledOutsideDevelopmentAndTest()
    {
        using var factory = new JwtAuthorizationApiFactory("Production");
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync(
            "/auth/token",
            new
            {
                username = "Administrator",
                password = JwtAuthorizationApiFactory.TestPassword("Administrator")
            });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var content = await response.Content.ReadAsStringAsync();
        Assert.False(string.IsNullOrWhiteSpace(content));
        Assert.DoesNotContain("accessToken", content, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EventById_DoesNotReturnAnotherAccountsEvent()
    {
        using var request = CreateRequest(
            HttpMethod.Get,
            "/api/audit-events/321",
            JwtAuthorizationApiFactory.CreateToken(
                "Auditor",
                "ACCOUNT100"));

        using var response = await _client.SendAsync(request);

        await AssertProblemResponseAsync(
            response,
            HttpStatusCode.NotFound,
            "ACCOUNT_B_SECRET",
            "DOC-B");
    }

    [Fact]
    public async Task EventById_ReturnsOwnAccountsEvent()
    {
        using var request = CreateRequest(
            HttpMethod.Get,
            "/api/audit-events/320",
            JwtAuthorizationApiFactory.CreateToken(
                "Auditor",
                "ACCOUNT100"));

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(
            "DOC-A",
            await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task CollectionQuery_CannotChangeAccountThroughQueryParameter()
    {
        using var request = CreateRequest(
            HttpMethod.Get,
            "/api/audit-events?accountId=ACCOUNT200",
            JwtAuthorizationApiFactory.CreateToken(
                "Auditor",
                "ACCOUNT100"));

        using var response = await _client.SendAsync(request);
        await AssertProblemResponseAsync(
            response,
            HttpStatusCode.Forbidden,
            "ACCOUNT_A_EVENT",
            "ACCOUNT_B_SECRET");
    }

    [Theory]
    [InlineData("")]
    [InlineData("too-long")]
    public async Task CollectionQuery_RejectsMalformedAccountScope(
        string accountIdInput)
    {
        var accountId = accountIdInput == "too-long"
            ? new string('A', 151)
            : accountIdInput;
        using var request = CreateRequest(
            HttpMethod.Get,
            $"/api/audit-events?accountId={Uri.EscapeDataString(accountId)}",
            JwtAuthorizationApiFactory.CreateToken(
                "Auditor",
                "ACCOUNT100"));

        using var response = await _client.SendAsync(request);
        var content = await response.Content.ReadAsStringAsync();
        if (accountIdInput == "too-long")
        {
            await AssertProblemResponseAsync(
                response,
                HttpStatusCode.BadRequest,
                "ACCOUNT_A_EVENT",
                "ACCOUNT_B_SECRET");
            return;
        }

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("ACCOUNT_A_EVENT", content, StringComparison.Ordinal);
        Assert.DoesNotContain("ACCOUNT_B_SECRET", content, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("too-long")]
    public void AccountAccess_RejectsMalformedRequestedScope(
        string requestedScopeInput)
    {
        var requestedScope = requestedScopeInput == "too-long"
            ? new string('A', 151)
            : requestedScopeInput;
        var user = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("accountId", "ACCOUNT100")
        ],
        "test"));

        var allowed = AccountAccess.TryResolveAccountScope(
            user,
            requestedScope,
            out var effectiveAccountId,
            out var canManageAccounts);

        Assert.False(allowed);
        Assert.Null(effectiveAccountId);
        Assert.False(canManageAccounts);
    }

    [Fact]
    public async Task CollectionQuery_ResourceFiltersCannotReturnAnotherAccountsEvent()
    {
        using var request = CreateRequest(
            HttpMethod.Get,
            "/api/audit-events?resourceId=DOC-B",
            JwtAuthorizationApiFactory.CreateToken(
                "Auditor",
                "ACCOUNT100"));

        var response = await _client.SendAsync(request);
        var content = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain("ACCOUNT_B_SECRET", content);
        Assert.DoesNotContain("DOC-B", content);
    }

    [Fact]
    public async Task Export_UsesTokenAccountEvenWhenResourceFilterTargetsAnotherAccount()
    {
        using var request = CreateRequest(
            HttpMethod.Get,
            "/api/audit-export/json?resourceId=ACCOUNT200",
            JwtAuthorizationApiFactory.CreateToken(
                "SecurityOperator",
                "ACCOUNT100"));

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("ACCOUNT100", _factory.LastExportAccountId);
    }

    [Theory]
    [InlineData("/api/audit-export/json")]
    [InlineData("/api/audit-export/csv")]
    [InlineData("/api/audit-export/bundle?actorId=shared-actor")]
    public async Task ExportFormats_OnlyIncludeTheClaimedAccountsRecords(
        string path)
    {
        using var request = CreateRequest(
            HttpMethod.Get,
            path,
            JwtAuthorizationApiFactory.CreateToken(
                "SecurityOperator",
                "ACCOUNT100"));

        var response = await _client.SendAsync(request);
        var content = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("ACCOUNT_A_EVENT", content);
        Assert.DoesNotContain("ACCOUNT_B_SECRET", content);
        Assert.DoesNotContain("DOC-B", content);
        Assert.Equal("ACCOUNT100", _factory.LastExportAccountId);
    }

    [Theory]
    [InlineData("/api/audit-export/json?accountId=ACCOUNT200")]
    [InlineData("/api/audit-export/csv?accountId=ACCOUNT200")]
    [InlineData("/api/audit-export/bundle?actorId=shared-actor&accountId=ACCOUNT200")]
    public async Task ExportFormats_RejectAnotherAccountsRequestedScope(
        string path)
    {
        using var request = CreateRequest(
            HttpMethod.Get,
            path,
            JwtAuthorizationApiFactory.CreateToken(
                "SecurityOperator",
                "ACCOUNT100"));

        using var response = await _client.SendAsync(request);

        await AssertProblemResponseAsync(
            response,
            HttpStatusCode.Forbidden,
            "ACCOUNT_A_EVENT",
            "ACCOUNT_B_SECRET");
    }

    [Fact]
    public async Task EventCreation_UsesClaimedAccountAndRejectsAnotherAccount()
    {
        var token = JwtAuthorizationApiFactory.CreateToken(
            "AuditWriter",
            "ACCOUNT100");
        using var ownRequest = CreateRequest(
            HttpMethod.Post,
            "/api/audit-events",
            token);
        ownRequest.Content = JsonContent.Create(new
        {
            accountId = "ACCOUNT100",
            action = "view",
            eventType = "DOCUMENT_VIEWED",
            resourceType = "DOCUMENT",
            resourceId = "DOC-A",
            eventTimestampUtc = DateTimeOffset.UtcNow,
            payload = new { outcome = "success" }
        });

        var ownResponse = await _client.SendAsync(ownRequest);

        Assert.Equal(HttpStatusCode.Created, ownResponse.StatusCode);
        Assert.Equal("ACCOUNT100", _factory.LastInsertedAccountId);

        using var otherRequest = CreateRequest(
            HttpMethod.Post,
            "/api/audit-events",
            token);
        otherRequest.Content = JsonContent.Create(new
        {
            accountId = "ACCOUNT200",
            action = "view",
            eventType = "DOCUMENT_VIEWED",
            resourceType = "DOCUMENT",
            resourceId = "DOC-B",
            eventTimestampUtc = DateTimeOffset.UtcNow,
            payload = new { outcome = "success" }
        });

        using var otherResponse = await _client.SendAsync(otherRequest);

        await AssertProblemResponseAsync(
            otherResponse,
            HttpStatusCode.Forbidden,
            "ACCOUNT_A_EVENT",
            "ACCOUNT_B_SECRET");
        Assert.Equal("ACCOUNT100", _factory.LastInsertedAccountId);
    }

    [Fact]
    public async Task EventCreationWithoutSubject_ReturnsUnauthorizedWithoutWriting()
    {
        var insertedEventCount = _factory.InsertedEventCount;
        using var request = CreateRequest(
            HttpMethod.Post,
            "/api/audit-events",
            JwtAuthorizationApiFactory.CreateToken(
                "AuditWriter",
                "ACCOUNT100",
                includeSubject: false));
        request.Content = JsonContent.Create(new
        {
            accountId = "ACCOUNT100",
            action = "view",
            eventType = "DOCUMENT_VIEWED",
            resourceType = "DOCUMENT",
            resourceId = "DOC-A",
            eventTimestampUtc = DateTimeOffset.UtcNow,
            payload = new { marker = "must-not-write" }
        });

        using var response = await _client.SendAsync(request);
        await AssertProblemResponseAsync(
            response,
            HttpStatusCode.Unauthorized,
            "must-not-write");
        Assert.Equal(insertedEventCount, _factory.InsertedEventCount);
    }

    [Fact]
    public async Task Redaction_CannotAccessAnotherAccountsEventAndUsesJwtActor()
    {
        var token = JwtAuthorizationApiFactory.CreateToken(
            "SecurityOperator",
            "ACCOUNT100");
        using var otherRequest = CreateRequest(
            HttpMethod.Post,
            "/api/audit-redaction/apply",
            token);
        otherRequest.Content = JsonContent.Create(new
        {
            auditEventId = 321,
            fieldsToRedact = new[] { "password" },
            reason = "Remove sensitive data",
            redactedBy = "caller-controlled",
            accountId = "ACCOUNT100"
        });

        using var otherResponse = await _client.SendAsync(otherRequest);

        await AssertProblemResponseAsync(
            otherResponse,
            HttpStatusCode.NotFound,
            "secret",
            "ACCOUNT_B_SECRET");
        Assert.Null(_factory.LastRedactedEventId);

        using var ownRequest = CreateRequest(
            HttpMethod.Post,
            "/api/audit-redaction/apply",
            token);
        ownRequest.Content = JsonContent.Create(new
        {
            auditEventId = 320,
            fieldsToRedact = new[] { "password" },
            reason = "Remove sensitive data",
            redactedBy = "caller-controlled"
        });

        var ownResponse = await _client.SendAsync(ownRequest);

        Assert.Equal(HttpStatusCode.OK, ownResponse.StatusCode);
        Assert.Equal(320, _factory.LastRedactedEventId);
        Assert.Equal("demo-securityoperator", _factory.LastRedactedBy);
        Assert.Equal("ACCOUNT100", _factory.LastRedactionAccountId);
    }

    [Fact]
    public async Task RedactionWithoutAccountClaim_ReturnsForbiddenWithoutRedacting()
    {
        using var request = CreateRequest(
            HttpMethod.Post,
            "/api/audit-redaction/apply",
            JwtAuthorizationApiFactory.CreateToken(
                "SecurityOperator",
                "ACCOUNT100",
                includeAccountId: false));
        request.Content = JsonContent.Create(new
        {
            auditEventId = 320,
            fieldsToRedact = new[] { "password" },
            reason = "authorization regression",
            redactedBy = "caller"
        });

        using var response = await _client.SendAsync(request);
        await AssertProblemResponseAsync(
            response,
            HttpStatusCode.Forbidden,
            "secret");
        Assert.Null(_factory.LastRedactedEventId);
    }

    [Fact]
    public async Task RedactionWithoutSubject_ReturnsUnauthorizedWithoutRedacting()
    {
        using var request = CreateRequest(
            HttpMethod.Post,
            "/api/audit-redaction/apply",
            JwtAuthorizationApiFactory.CreateToken(
                "SecurityOperator",
                "ACCOUNT100",
                includeSubject: false));
        request.Content = JsonContent.Create(new
        {
            auditEventId = 320,
            fieldsToRedact = new[] { "password" },
            reason = "authorization regression",
            redactedBy = "caller"
        });

        using var response = await _client.SendAsync(request);
        await AssertProblemResponseAsync(
            response,
            HttpStatusCode.Unauthorized,
            "secret");
        Assert.Null(_factory.LastRedactedEventId);
    }

    [Fact]
    public async Task Retention_UsesClaimedAccountAndRejectsAccountOverride()
    {
        var token = JwtAuthorizationApiFactory.CreateToken(
            "SecurityOperator",
            "ACCOUNT100");
        using var ownRequest = CreateRequest(
            HttpMethod.Post,
            "/api/audit-retention/archive",
            token);

        var ownResponse = await _client.SendAsync(ownRequest);

        Assert.Equal(HttpStatusCode.OK, ownResponse.StatusCode);
        Assert.Equal("ACCOUNT100", _factory.LastRetentionAccountId);

        using var otherRequest = CreateRequest(
            HttpMethod.Post,
            "/api/audit-retention/archive?accountId=ACCOUNT200",
            token);

        using var otherResponse = await _client.SendAsync(otherRequest);

        await AssertProblemResponseAsync(
            otherResponse,
            HttpStatusCode.Forbidden,
            "ACCOUNT_A_EVENT",
            "ACCOUNT_B_SECRET");
        Assert.Equal("ACCOUNT100", _factory.LastRetentionAccountId);
    }

    [Fact]
    public async Task Administrator_CanSelectOtherAccountOnlyWithManagePermission()
    {
        using var adminRequest = CreateRequest(
            HttpMethod.Get,
            "/api/audit-events?accountId=ACCOUNT200",
            JwtAuthorizationApiFactory.CreateToken(
                "Administrator",
                "*"));

        var adminResponse = await _client.SendAsync(adminRequest);
        var adminContent = await adminResponse.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, adminResponse.StatusCode);
        Assert.Contains("ACCOUNT_B_SECRET", adminContent);

        using var wildcardRequest = CreateRequest(
            HttpMethod.Get,
            "/api/audit-events/321",
            JwtAuthorizationApiFactory.CreateToken(
                "Auditor",
                "*"));

        using var wildcardResponse = await _client.SendAsync(wildcardRequest);

        await AssertProblemResponseAsync(
            wildcardResponse,
            HttpStatusCode.NotFound,
            "ACCOUNT_B_SECRET",
            "DOC-B");
    }

    [Fact]
    public async Task ActorSpoofing_IsIgnored()
    {
        using var request = CreateRequest(
            HttpMethod.Post,
            "/api/audit-events",
            JwtAuthorizationApiFactory.CreateToken(
                "AuditWriter",
                "ACCOUNT100"));
        request.Content = JsonContent.Create(new
        {
            AccountId = "ACCOUNT100",
            ActorId = "spoofed-user",
            Action = "view",
            EventType = "TEST_EVENT",
            ResourceType = "ACCOUNT",
            ResourceId = "ACCOUNT100",
            EventTimestampUtc = DateTimeOffset.UtcNow,
            Payload = new { outcome = "success" }
        });

        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("demo-auditwriter", _factory.LastInsertedActor);
        Assert.Equal("ACCOUNT100", _factory.LastInsertedAccountId);
    }

    private static HttpRequestMessage CreateRequest(
        HttpMethod method,
        string path,
        string token)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    private static async Task AssertProblemResponseAsync(
        HttpResponseMessage response,
        HttpStatusCode expectedStatus,
        params string[] forbiddenContent)
    {
        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);

        var content = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(content);
        Assert.Equal((int)expectedStatus,
            document.RootElement.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(
            document.RootElement.GetProperty("title").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(
            document.RootElement.GetProperty("detail").GetString()));

        foreach (var protectedValue in forbiddenContent)
        {
            Assert.DoesNotContain(
                protectedValue,
                content,
                StringComparison.OrdinalIgnoreCase);
        }
    }

    public static IEnumerable<object[]> ConfiguredDemoUsers =>
        JwtAuthorizationApiFactory.ConfiguredDemoUsers;

    private sealed record TokenResponse(
        string AccessToken,
        string TokenType,
        DateTime ExpiresAtUtc);
}

public sealed class JwtAuthorizationApiFactory
    : WebApplicationFactory<Program>
{
    internal const string Issuer = "AuditLog.Local";
    internal const string Audience = "audit-log-api";
    internal const string SigningKey =
        "assignment-only-test-signing-key-32-characters";

    private readonly string _environment;

    public JwtAuthorizationApiFactory() : this("Test")
    {
    }

    internal JwtAuthorizationApiFactory(string environment)
    {
        _environment = environment;
    }

    public string? LastExportAccountId =>
        Services.GetRequiredService<StubAuditExportRepository>()
            .LastAccountId;

    public string? LastInsertedAccountId =>
        Services.GetRequiredService<StubAuditEventRepository>()
            .LastInsertedAccountId;

    public int InsertedEventCount =>
        Services.GetRequiredService<StubAuditEventRepository>()
            .InsertedEventCount;

    public string? LastInsertedActor =>
        Services.GetRequiredService<StubAuditEventRepository>()
            .LastInsertedActor;

    public long? LastRedactedEventId =>
        Services.GetRequiredService<StubAuditRedactionRepository>()
            .LastRedactedEventId;

    public string? LastRedactedBy =>
        Services.GetRequiredService<StubAuditRedactionRepository>()
            .LastRedactedBy;

    public string? LastRedactionAccountId =>
        Services.GetRequiredService<StubAuditRedactionRepository>()
            .LastAccountId;

    public string? LastRetentionAccountId =>
        Services.GetRequiredService<StubAuditRetentionRepository>()
            .LastAccountId;

    public static IEnumerable<object[]> ConfiguredDemoUsers =>
        new[]
        {
            new object[] { "AuditWriter", "ACCOUNT100" },
            new object[] { "Auditor", "ACCOUNT100" },
            new object[] { "ComplianceReader", "ACCOUNT100" },
            new object[] { "SecurityOperator", "ACCOUNT100" },
            new object[] { "Administrator", "*" }
        };

    public static string TestPassword(string username) =>
        $"test-password-{username}";

    public static string CreateToken(
        string username,
        string accountId,
        DateTime? expires = null,
        string? issuer = null,
        string? audience = null,
        string? signingKey = null,
        IEnumerable<string>? permissions = null,
        bool includeAccountId = true,
        bool includeSubject = true)
    {
        var claims = new List<Claim>
        {
            new("tid", "AUDITLOG-DEMO"),
            new("preferred_username", username),
            new("jti", Guid.NewGuid().ToString())
        };
        if (includeSubject)
        {
            claims.Add(new Claim("sub", $"demo-{username.ToLowerInvariant()}"));
        }

        if (includeAccountId)
        {
            claims.Add(new Claim("accountId", accountId));
        }

        claims.AddRange((permissions ?? JwtPermissions.DemoUsers[username]).Select(
            permission => new Claim("permissions", permission)));

        var key = new SymmetricSecurityKey(
            Encoding.UTF8.GetBytes(signingKey ?? SigningKey));
        var credentials = new SigningCredentials(
            key,
            SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: issuer ?? Issuer,
            audience: audience ?? Audience,
            claims: claims,
            notBefore: DateTime.UtcNow.AddMinutes(-60),
            expires: expires ?? DateTime.UtcNow.AddMinutes(30),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(_environment);
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            var settings = new Dictionary<string, string?>
            {
                ["Jwt:Mode"] = "Local",
                ["Jwt:Issuer"] = Issuer,
                ["Jwt:Audience"] = Audience,
                ["Jwt:SigningKey"] = SigningKey,
                ["ConnectionStrings:AuditLogDb"] =
                    "Server=127.0.0.1,1;Connect Timeout=1;Encrypt=False;TrustServerCertificate=True"
            };
            foreach (var (username, accountId) in ConfiguredDemoUsers
                .Select(user => ((string)user[0], (string)user[1])))
            {
                settings[$"Jwt:DemoUsers:{username}:AccountId"] = accountId;
                settings[$"Jwt:DemoUsers:{username}:PasswordHash"] =
                    CreatePasswordHash(TestPassword(username));
            }

            configuration.AddInMemoryCollection(settings);
        });

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<SqlConnectionFactory>();
            services.AddSingleton(new SqlConnectionFactory(
                "Server=127.0.0.1,1;Connect Timeout=1;Encrypt=False;TrustServerCertificate=True"));
            services.RemoveAll<IComplianceReportService>();
            services.AddSingleton<IComplianceReportService,
                StubComplianceReportService>();
            services.RemoveAll<IAuditEventRepository>();
            services.AddSingleton<StubAuditEventRepository>();
            services.AddSingleton<IAuditEventRepository>(
                provider => provider.GetRequiredService<
                    StubAuditEventRepository>());
            services.RemoveAll<IAuditExportRepository>();
            services.AddSingleton<StubAuditExportRepository>();
            services.AddSingleton<IAuditExportRepository>(
                provider => provider.GetRequiredService<
                    StubAuditExportRepository>());
            services.RemoveAll<IAuditRedactionRepository>();
            services.AddSingleton<StubAuditRedactionRepository>();
            services.AddSingleton<IAuditRedactionRepository>(
                provider => provider.GetRequiredService<
                    StubAuditRedactionRepository>());
            services.RemoveAll<IAuditRetentionRepository>();
            services.AddSingleton<StubAuditRetentionRepository>();
            services.AddSingleton<IAuditRetentionRepository>(
                provider => provider.GetRequiredService<
                    StubAuditRetentionRepository>());
        });
    }

    private static string CreatePasswordHash(string password)
    {
        const int iterations = 210_000;
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password),
            salt,
            iterations,
            HashAlgorithmName.SHA256,
            32);
        return $"v1${iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    private sealed class StubComplianceReportService
        : IComplianceReportService
    {
        public Task<ComplianceAccessReportResult>
            GetAccountAccessReportAsync(
                ComplianceAccessReportQuery query,
                CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new ComplianceAccessReportResult
            {
                AccountId = query.AccountId,
                FromUtc = query.FromUtc,
                ToUtc = query.ToUtc,
                PageNumber = query.PageNumber,
                PageSize = query.PageSize
            });
        }
    }

    private sealed class StubAuditEventRepository : IAuditEventRepository
    {
        private static readonly AuditEventRecord AccountAEvent = new()
        {
            Id = 320,
            AccountId = "ACCOUNT100",
            EventType = "ACCOUNT_A_EVENT",
            ActorId = "shared-actor",
            ResourceType = "DOCUMENT",
            ResourceId = "DOC-A",
            PayloadJson = """{"marker":"ACCOUNT_A_EVENT"}""",
            EventTimestampUtc = DateTime.UtcNow,
            ContentHash = [],
            PreviousHash = [],
            RecordHash = []
        };

        private static readonly AuditEventRecord AccountBEvent = new()
        {
            Id = 321,
            AccountId = "ACCOUNT200",
            EventType = "ACCOUNT_B_SECRET",
            ActorId = "shared-actor",
            ResourceType = "DOCUMENT",
            ResourceId = "DOC-B",
            PayloadJson = """{"marker":"ACCOUNT_B_SECRET"}""",
            EventTimestampUtc = DateTime.UtcNow,
            ContentHash = [],
            PreviousHash = [],
            RecordHash = []
        };

        private static readonly AuditEventRecord[] Events =
            [AccountAEvent, AccountBEvent];

        public string? LastInsertedAccountId { get; private set; }

        public string? LastInsertedActor { get; private set; }

        public int InsertedEventCount { get; private set; }

        public Task<AuditEventWriteResult> InsertAsync(
            AuditEventData auditEvent,
            CancellationToken cancellationToken = default)
        {
            InsertedEventCount++;
            LastInsertedAccountId = auditEvent.AccountId;
            LastInsertedActor = auditEvent.ActorId;
            return Task.FromResult(new AuditEventWriteResult
            {
                Id = 322,
                IsReplay = false
            });
        }

        public Task<AuditEventRecord?> GetByIdAsync(
            long id,
            CancellationToken cancellationToken = default,
            string? accountId = null) =>
            Task.FromResult<AuditEventRecord?>(
                Events.SingleOrDefault(record =>
                    record.Id == id &&
                    (accountId is null || record.AccountId == accountId)));

        public Task<AuditEventRecord?> GetRedactedByIdAsync(
            long id,
            CancellationToken cancellationToken = default,
            string? accountId = null) =>
            Task.FromResult<AuditEventRecord?>(
                Events.SingleOrDefault(record =>
                    record.Id == id &&
                    (accountId is null || record.AccountId == accountId)));

        public Task<AuditEventQueryResult> QueryAsync(
            AuditEventQuery query,
            CancellationToken cancellationToken = default) =>
            BuildQueryResult(query);

        private static Task<AuditEventQueryResult> BuildQueryResult(
            AuditEventQuery query)
        {
            var filtered = Events.Where(record =>
                    (query.AccountId is null ||
                     record.AccountId == query.AccountId) &&
                    (query.ResourceId is null ||
                     record.ResourceId == query.ResourceId))
                .ToArray();

            return Task.FromResult(new AuditEventQueryResult
            {
                Items = filtered,
                TotalCount = filtered.Length,
                PageNumber = query.PageNumber,
                PageSize = query.PageSize
            });
        }
    }

    private sealed class StubAuditExportRepository : IAuditExportRepository
    {
        private readonly List<AuditExport> _events =
        [
            CreateExport(320, "ACCOUNT100", "ACCOUNT_A_EVENT", "DOC-A"),
            CreateExport(321, "ACCOUNT200", "ACCOUNT_B_SECRET", "DOC-B")
        ];

        public string? LastAccountId { get; private set; }

        public Task<List<AuditExport>> GetAuditEventsAsync(
            DateTime? fromUtc,
            DateTime? toUtc,
            string? actorId,
            string? resourceId,
            CancellationToken cancellationToken,
            string? accountId = null)
        {
            LastAccountId = accountId;
            var events = _events.Where(record =>
                    (accountId is null || record.AccountId == accountId) &&
                    (actorId is null || record.ActorId == actorId) &&
                    (resourceId is null || record.ResourceId == resourceId))
                .ToList();
            return Task.FromResult(events);
        }

        public Task<List<AuditExportChainRecord>> GetChainProofAsync(
            long throughId,
            CancellationToken cancellationToken) =>
            Task.FromResult(new List<AuditExportChainRecord>());

        private static AuditExport CreateExport(
            long id,
            string accountId,
            string eventType,
            string resourceId)
        {
            using var payload = System.Text.Json.JsonDocument.Parse(
                $$"""{"marker":"{{eventType}}"}""");
            return new AuditExport
            {
                Id = id,
                AccountId = accountId,
                EventType = eventType,
                ActorId = "shared-actor",
                ResourceType = "DOCUMENT",
                ResourceId = resourceId,
                Payload = payload.RootElement.Clone(),
                EventTimestampUtc = DateTime.UtcNow,
                ContentHash = "11",
                PreviousHash = "00",
                RecordHash = "22"
            };
        }
    }

    private sealed class StubAuditRedactionRepository
        : IAuditRedactionRepository
    {
        private static readonly AuditEventRecord[] Events =
        [
            CreateRedactionRecord(320, "ACCOUNT100"),
            CreateRedactionRecord(321, "ACCOUNT200")
        ];

        public long? LastRedactedEventId { get; private set; }

        public string? LastRedactedBy { get; private set; }

        public string? LastAccountId { get; private set; }

        public Task<AuditEventRecord?> GetEventForRedactionAsync(
            long auditEventId,
            CancellationToken cancellationToken,
            string? accountId = null) =>
            Task.FromResult<AuditEventRecord?>(
                Events.SingleOrDefault(record =>
                    record.Id == auditEventId &&
                    (accountId is null || record.AccountId == accountId)));

        public Task SaveRedactionAsync(
            AuditRedactionRequest request,
            string redactedPayloadJson,
            byte[] redactedContentHash,
            CancellationToken cancellationToken,
            string? accountId = null)
        {
            LastRedactedEventId = request.AuditEventId;
            LastRedactedBy = request.RedactedBy;
            LastAccountId = accountId;
            return Task.CompletedTask;
        }

        private static AuditEventRecord CreateRedactionRecord(
            long id,
            string accountId) =>
            new()
            {
                Id = id,
                AccountId = accountId,
                EventType = "ACCOUNT_EVENT",
                ActorId = "shared-actor",
                ResourceType = "DOCUMENT",
                ResourceId = $"DOC-{accountId[^1]}",
                PayloadJson = """{"password":"secret"}""",
                EventTimestampUtc = DateTime.UtcNow,
                ContentHash = [],
                PreviousHash = [],
                RecordHash = []
            };
    }

    private sealed class StubAuditRetentionRepository
        : IAuditRetentionRepository
    {
        public string? LastAccountId { get; private set; }

        public Task<int> ArchiveOlderThanAsync(
            DateTime cutoffUtc,
            CancellationToken cancellationToken,
            string? accountId = null)
        {
            LastAccountId = accountId;
            return Task.FromResult(1);
        }
    }
}
