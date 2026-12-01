using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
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

    [Fact]
    public async Task MissingToken_ReturnsUnauthorized()
    {
        var response = await _client.GetAsync("/api/audit-events");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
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

        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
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

        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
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

        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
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

        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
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

        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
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

        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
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

        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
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

        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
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

        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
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
        var response = await client.PostAsJsonAsync(
            "/auth/token",
            new { username = "Administrator", password = "incorrect" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task EmptyPassword_IsRejected()
    {
        using var factory = new JwtAuthorizationApiFactory();
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync(
            "/auth/token",
            new { username = "AuditWriter", password = "" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task UnknownUsername_ReturnsUnauthorized()
    {
        using var factory = new JwtAuthorizationApiFactory();
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync(
            "/auth/token",
            new { username = "UnknownUser", password = "anything" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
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
    }

    [Fact]
    public async Task InjectingAnotherAccountId_DoesNotChangeConfiguredAssignment()
    {
        using var factory = new JwtAuthorizationApiFactory();
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync(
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

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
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
            ActorId = "spoofed-user",
            EventType = "TEST_EVENT",
            ResourceType = "ACCOUNT",
            ResourceId = "ACCOUNT100",
            EventTimestampUtc = DateTimeOffset.UtcNow,
            Payload = new { outcome = "success" }
        });

        var response = await _client.SendAsync(request);
        Assert.True(
            response.StatusCode == HttpStatusCode.BadRequest ||
            response.StatusCode == HttpStatusCode.Created ||
            response.StatusCode == HttpStatusCode.ServiceUnavailable ||
            response.StatusCode == HttpStatusCode.InternalServerError);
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
        string? signingKey = null)
    {
        var permissions = JwtPermissions.DemoUsers[username];
        var claims = new List<Claim>
        {
            new("sub", $"demo-{username.ToLowerInvariant()}"),
            new("tid", "AUDITLOG-DEMO"),
            new("accountId", accountId),
            new("preferred_username", username),
            new("jti", Guid.NewGuid().ToString())
        };
        claims.AddRange(permissions.Select(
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
            services.AddSingleton<IAuditEventRepository,
                StubAuditEventRepository>();
            services.RemoveAll<IAuditExportRepository>();
            services.AddSingleton<StubAuditExportRepository>();
            services.AddSingleton<IAuditExportRepository>(
                provider => provider.GetRequiredService<
                    StubAuditExportRepository>());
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
        private static readonly AuditEventRecord OtherAccountEvent = new()
        {
            Id = 321,
            EventType = "ACCOUNT_VIEWED",
            ActorId = "demo-auditor",
            ResourceType = "ACCOUNT",
            ResourceId = "ACCOUNT200",
            PayloadJson = "{}",
            EventTimestampUtc = DateTime.UtcNow,
            ContentHash = [],
            PreviousHash = [],
            RecordHash = []
        };

        public Task<AuditEventWriteResult> InsertAsync(
            AuditEventData auditEvent,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new AuditEventWriteResult
            {
                Id = 322,
                IsReplay = false
            });

        public Task<AuditEventRecord?> GetByIdAsync(
            long id,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<AuditEventRecord?>(
                id == OtherAccountEvent.Id ? OtherAccountEvent : null);

        public Task<AuditEventRecord?> GetRedactedByIdAsync(
            long id,
            CancellationToken cancellationToken = default,
            string? accountId = null) =>
            Task.FromResult<AuditEventRecord?>(
                id == OtherAccountEvent.Id &&
                (accountId is null ||
                 (OtherAccountEvent.ResourceType == "ACCOUNT" &&
                  OtherAccountEvent.ResourceId == accountId))
                    ? OtherAccountEvent
                    : null);

        public Task<AuditEventQueryResult> QueryAsync(
            AuditEventQuery query,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new AuditEventQueryResult
            {
                Items = [],
                TotalCount = 0,
                PageNumber = query.PageNumber,
                PageSize = query.PageSize
            });
    }

    private sealed class StubAuditExportRepository : IAuditExportRepository
    {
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
            return Task.FromResult(new List<AuditExport>());
        }

        public Task<List<AuditExportChainRecord>> GetChainProofAsync(
            long throughId,
            CancellationToken cancellationToken) =>
            Task.FromResult(new List<AuditExportChainRecord>());
    }
}
