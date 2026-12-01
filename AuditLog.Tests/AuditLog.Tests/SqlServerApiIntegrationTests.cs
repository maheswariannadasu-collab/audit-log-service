using System.Data;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Text.Json;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.IdentityModel.Tokens.Jwt;
using System.Text;
using AuditLog.BLL.Interfaces;
using AuditLog.BLL.Models;
using AuditLog.BLL.Services;
using AuditLog.DAL.Data;
using AuditLog.DAL.Repositories;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;

namespace AuditLog.Tests;

public sealed class SqlServerIntegrationFactAttribute : FactAttribute
{
    public SqlServerIntegrationFactAttribute()
    {
        var enabled = Environment.GetEnvironmentVariable(
            SqlServerDatabaseFixture.EnableIntegrationTestsVariable);
        var connectionString = Environment.GetEnvironmentVariable(
            SqlServerDatabaseFixture.AdminConnectionStringVariable);

        if (!string.Equals(enabled, "true", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(connectionString))
        {
            Skip =
                $"Set {SqlServerDatabaseFixture.EnableIntegrationTestsVariable}=true and " +
                $"provide {SqlServerDatabaseFixture.AdminConnectionStringVariable} " +
                "for an isolated SQL Server test instance.";
        }
    }
}

[Trait("Category", "SqlServerIntegration")]
public sealed class SqlServerApiIntegrationTests
    : IClassFixture<SqlServerDatabaseFixture>, IAsyncLifetime
{
    private readonly SqlServerDatabaseFixture _fixture;
    private readonly HttpClient _client;

    public SqlServerApiIntegrationTests(
        SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
        _client = fixture.Factory.CreateClient();
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue(
                "Bearer",
                JwtAuthorizationApiFactory.CreateToken(
                    "Administrator",
                    "ACCOUNT100"));
    }

    public Task InitializeAsync()
    {
        return _fixture.ResetDatabaseAsync();
    }

    public Task DisposeAsync()
    {
        _client.Dispose();
        return Task.CompletedTask;
    }

    [SqlServerIntegrationFact]
    public async Task EveryApiEndpoint_RejectsMissingAndInvalidTokens()
    {
        var endpoints = new (HttpMethod Method, string Path)[]
        {
            (HttpMethod.Post, "/api/audit-events"),
            (HttpMethod.Get, "/api/audit-events/1"),
            (HttpMethod.Get, "/api/audit-events"),
            (HttpMethod.Get, "/audit/verify"),
            (HttpMethod.Get, "/api/audit-integrity/verify"),
            (HttpMethod.Post, "/api/audit-retention/archive"),
            (HttpMethod.Post, "/api/audit-redaction/preview"),
            (HttpMethod.Post, "/api/audit-redaction/apply"),
            (HttpMethod.Get, "/api/audit-export/json"),
            (HttpMethod.Get, "/api/audit-export/csv"),
            (HttpMethod.Get, "/api/audit-export/bundle"),
            (HttpMethod.Get,
                "/api/compliance-reports/accounts/ACCOUNT100/access"),
        };

        foreach (var endpointGroup in endpoints.Chunk(8))
        {
            using var anonymousFactory =
                new SqlServerApiFactory(_fixture.TestConnectionString);
            using var anonymousClient = anonymousFactory.CreateClient();

            foreach (var endpoint in endpointGroup)
            {
                using var missingKeyRequest = new HttpRequestMessage(
                    endpoint.Method,
                    endpoint.Path);
                using var missingKeyResponse =
                    await anonymousClient.SendAsync(missingKeyRequest);

                Assert.True(
                    missingKeyResponse.StatusCode == HttpStatusCode.Unauthorized,
                    $"{endpoint.Method} {endpoint.Path} without a key returned " +
                    $"{(int)missingKeyResponse.StatusCode}.");

                using var invalidKeyRequest = new HttpRequestMessage(
                    endpoint.Method,
                    endpoint.Path);
                invalidKeyRequest.Headers.Authorization =
                    new AuthenticationHeaderValue(
                        "Bearer",
                        "invalid-integration-test-token");
                using var invalidKeyResponse =
                    await anonymousClient.SendAsync(invalidKeyRequest);

                Assert.True(
                    invalidKeyResponse.StatusCode == HttpStatusCode.Unauthorized,
                    $"{endpoint.Method} {endpoint.Path} with an invalid key returned " +
                    $"{(int)invalidKeyResponse.StatusCode}.");
            }
        }
    }

    [SqlServerIntegrationFact]
    public async Task HealthEndpoint_ReportsSqlServerHealthy()
    {
        using var response = await _client.GetAsync("/health/database");
        var body = await response.Content.ReadAsStringAsync();

        Assert.True(
            response.StatusCode == HttpStatusCode.OK,
            $"Expected 200 but received {(int)response.StatusCode}: {body}");

        using var document = JsonDocument.Parse(body);
        Assert.Equal(
            "Healthy",
            GetProperty(document.RootElement, "status").GetString());
        Assert.Equal(
            "Connected",
            GetProperty(document.RootElement, "database").GetString());
    }

    [SqlServerIntegrationFact]
    public async Task CreateReadAndFilterEvents_PersistThroughSqlServer()
    {
        var actorId = NewIdentifier("actor");
        var resourceId = NewIdentifier("account");
        var eventId = await CreateEventAsync(
            actorId,
            "ACCOUNT",
            resourceId,
            DateTimeOffset.UtcNow,
            new { device = "integration-test", outcome = "success" });
        await CreateEventAsync(
            actorId,
            "ACCOUNT",
            resourceId,
            DateTimeOffset.UtcNow.AddSeconds(1),
            new { device = "second-event", outcome = "success" });

        using var getResponse = await _client.GetAsync(
            $"/api/audit-events/{eventId}");
        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);

        using var getDocument = JsonDocument.Parse(
            await getResponse.Content.ReadAsStringAsync());
        Assert.Equal(
            eventId,
            GetProperty(getDocument.RootElement, "id").GetInt64());
        Assert.Equal(
            "demo-administrator",
            GetProperty(getDocument.RootElement, "actorId").GetString());
        Assert.Equal(
            "integration-test",
            GetProperty(
                GetProperty(getDocument.RootElement, "payload"),
                "device").GetString());
        Assert.Equal(
            "INTEGRATION_TEST_ACTION",
            GetProperty(
                GetProperty(getDocument.RootElement, "payload"),
                "action").GetString());

        var queryPath =
            "/api/audit-events?actorId=demo-administrator" +
            "&resourceId=" + Uri.EscapeDataString(resourceId) +
            "&action=INTEGRATION_TEST_ACTION" +
            "&pageNumber=2&pageSize=1";
        using var queryResponse = await _client.GetAsync(queryPath);
        Assert.Equal(HttpStatusCode.OK, queryResponse.StatusCode);

        using var queryDocument = JsonDocument.Parse(
            await queryResponse.Content.ReadAsStringAsync());
        var items = GetProperty(queryDocument.RootElement, "items");
        Assert.Single(items.EnumerateArray());
        Assert.Equal(
            eventId,
            GetProperty(items[0], "id").GetInt64());
        Assert.Equal(
            2,
            GetProperty(queryDocument.RootElement, "totalCount").GetInt64());
        Assert.Equal(
            2,
            GetProperty(queryDocument.RootElement, "pageNumber").GetInt32());

        using var persistedPayload = JsonDocument.Parse(
            await _fixture.GetEventPayloadAsync(eventId));
        Assert.Equal(
            "INTEGRATION_TEST_ACTION",
            GetProperty(persistedPayload.RootElement, "action").GetString());
        Assert.Equal(
            "integration-test",
            GetProperty(persistedPayload.RootElement, "device").GetString());
    }

    [SqlServerIntegrationFact]
    public async Task BothIntegrityRoutes_VerifySqlServerChain()
    {
        await CreateEventAsync(
            NewIdentifier("actor"),
            "ACCOUNT",
            NewIdentifier("account"),
            DateTimeOffset.UtcNow.AddMinutes(-1),
            new { sequence = 1 });
        await CreateEventAsync(
            NewIdentifier("actor"),
            "ACCOUNT",
            NewIdentifier("account"),
            DateTimeOffset.UtcNow,
            new { sequence = 2 });

        foreach (var path in new[]
                 {
                     "/audit/verify",
                     "/api/audit-integrity/verify"
                 })
        {
            using var response = await _client.GetAsync(path);
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(
                response.StatusCode == HttpStatusCode.OK,
                $"Expected 200 from {path}, got {(int)response.StatusCode}: {body}");

            using var document = JsonDocument.Parse(body);
            Assert.True(GetProperty(
                document.RootElement,
                "isValid").GetBoolean());
            Assert.Equal(
                2,
                GetProperty(
                    document.RootElement,
                    "verifiedRecords").GetInt64());
        }
    }

    [SqlServerIntegrationFact]
    public async Task RetentionEndpoint_ArchivesOnlyExpiredEventsAndIsIdempotent()
    {
        var expiredId = await CreateEventAsync(
            NewIdentifier("actor"),
            "ACCOUNT",
            NewIdentifier("expired"),
            DateTimeOffset.UtcNow.AddDays(-3),
            new { status = "expired" });
        var currentId = await CreateEventAsync(
            NewIdentifier("actor"),
            "ACCOUNT",
            NewIdentifier("current"),
            DateTimeOffset.UtcNow,
            new { status = "current" });

        using var response = await _client.PostAsync(
            "/api/audit-retention/archive",
            content: null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());
        Assert.Equal(
            1,
            GetProperty(document.RootElement, "archivedRecords").GetInt32());
        Assert.True(await _fixture.IsArchivedAsync(expiredId));
        Assert.False(await _fixture.IsArchivedAsync(currentId));

        using var secondResponse = await _client.PostAsync(
            "/api/audit-retention/archive",
            content: null);
        Assert.Equal(HttpStatusCode.OK, secondResponse.StatusCode);
        using var secondDocument = JsonDocument.Parse(
            await secondResponse.Content.ReadAsStringAsync());
        Assert.Equal(
            0,
            GetProperty(secondDocument.RootElement, "archivedRecords").GetInt32());
    }

    [SqlServerIntegrationFact]
    public async Task RetentionEndpoint_ArchivesOnlyTheClaimedAccountForNonAdmin()
    {
        var accountA = NewIdentifier("retention-a");
        var accountB = NewIdentifier("retention-b");
        var expiredEventA = await CreateEventAsync(
            "demo-administrator",
            "ACCOUNT",
            accountA,
            DateTimeOffset.UtcNow.AddDays(-3),
            new { marker = "expired-a" });
        var expiredEventB = await CreateEventAsync(
            "demo-administrator",
            "ACCOUNT",
            accountB,
            DateTimeOffset.UtcNow.AddDays(-3),
            new { marker = "expired-b" });
        var unassignedExpiredEvent = await CreateEventAsync(
            "demo-administrator",
            "ACCOUNT",
            accountA,
            DateTimeOffset.UtcNow.AddDays(-3),
            new { marker = "expired-unassigned" });
        await _fixture.SetEventOwnershipMetadataAsync(
            unassignedExpiredEvent,
            "ACCOUNT",
            accountA,
            null);
        using var request = CreateAuthorizedRequest(
            HttpMethod.Post,
            "/api/audit-retention/archive",
            JwtAuthorizationApiFactory.CreateToken(
                "SecurityOperator",
                accountA));

        using var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(await _fixture.IsArchivedAsync(expiredEventA));
        Assert.False(await _fixture.IsArchivedAsync(expiredEventB));
        Assert.False(await _fixture.IsArchivedAsync(unassignedExpiredEvent));
    }

    [SqlServerIntegrationFact]
    public async Task RedactionEndpoint_OverwritesStoredPayloadAndRetainsChainValidity()
    {
        var secret = "sql-redaction-" + Guid.NewGuid().ToString("N");
        var eventId = await CreateEventAsync(
            NewIdentifier("actor"),
            "ACCOUNT",
            NewIdentifier("account"),
            DateTimeOffset.UtcNow,
            new { password = secret, keep = "visible" });

        using var previewResponse = await _client.PostAsJsonAsync(
            "/api/audit-redaction/preview",
            new { password = secret, keep = "visible" });
        Assert.Equal(HttpStatusCode.OK, previewResponse.StatusCode);
        using var previewDocument = JsonDocument.Parse(
            await previewResponse.Content.ReadAsStringAsync());
        var preview = GetProperty(previewDocument.RootElement, "redactedData");
        Assert.Equal(
            "[REDACTED]",
            GetProperty(preview, "password").GetString());

        var redactionRequest = new
        {
            auditEventId = eventId,
            fieldsToRedact = new[] { "password" },
            reason = "SQL Server integration validation",
            redactedBy = "integration-test"
        };
        using var applyResponse = await _client.PostAsJsonAsync(
            "/api/audit-redaction/apply",
            redactionRequest);
        Assert.Equal(HttpStatusCode.OK, applyResponse.StatusCode);

        var storedPayload = await _fixture.GetEventPayloadAsync(eventId);
        Assert.DoesNotContain(secret, storedPayload, StringComparison.Ordinal);
        Assert.Contains("[REDACTED]", storedPayload, StringComparison.Ordinal);
        Assert.Equal(32, (await _fixture.GetRedactedContentHashAsync(eventId)).Length);

        using var getResponse = await _client.GetAsync(
            $"/api/audit-events/{eventId}");
        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
        using var getDocument = JsonDocument.Parse(
            await getResponse.Content.ReadAsStringAsync());
        Assert.Equal(
            "[REDACTED]",
            GetProperty(
                GetProperty(getDocument.RootElement, "payload"),
                "password").GetString());

        using var verifyResponse = await _client.GetAsync("/audit/verify");
        Assert.Equal(HttpStatusCode.OK, verifyResponse.StatusCode);

        using var duplicateResponse = await _client.PostAsJsonAsync(
            "/api/audit-redaction/apply",
            redactionRequest);
        Assert.Equal(HttpStatusCode.Conflict, duplicateResponse.StatusCode);
    }

    [SqlServerIntegrationFact]
    public async Task CreateEventWithIdempotencyKey_ReplaysOriginalAuditEvent()
    {
        var timestamp = DateTimeOffset.UtcNow;

        using var firstRequest = new HttpRequestMessage(
            HttpMethod.Post,
            "/api/audit-events");
        firstRequest.Headers.Add("Idempotency-Key", "integration-idempotency-key");
        firstRequest.Content = JsonContent.Create(new
        {
            accountId = "ACCOUNT100",
            action = "IDEMPOTENCY_TEST",
            eventType = "IDEMPOTENCY_TEST",
            resourceType = "ACCOUNT",
            resourceId = "ACCOUNT100",
            eventTimestampUtc = timestamp,
            payload = new { attempt = 1 }
        });

        using var firstResponse = await _client.SendAsync(firstRequest);
        Assert.Equal(HttpStatusCode.Created, firstResponse.StatusCode);

        using var firstDocument = JsonDocument.Parse(
            await firstResponse.Content.ReadAsStringAsync());
        var firstId = GetProperty(firstDocument.RootElement, "id").GetInt64();
        Assert.False(
            firstResponse.Headers.Contains("Idempotent-Replayed"));

        using var replayRequest = new HttpRequestMessage(
            HttpMethod.Post,
            "/api/audit-events");
        replayRequest.Headers.Add("Idempotency-Key", "integration-idempotency-key");
        replayRequest.Content = JsonContent.Create(new
        {
            accountId = "ACCOUNT100",
            action = "IDEMPOTENCY_TEST",
            eventType = "IDEMPOTENCY_TEST",
            resourceType = "ACCOUNT",
            resourceId = "ACCOUNT100",
            eventTimestampUtc = timestamp,
            payload = new { attempt = 1 }
        });

        using var replayResponse = await _client.SendAsync(replayRequest);
        Assert.Equal(HttpStatusCode.Created, replayResponse.StatusCode);
        Assert.True(
            replayResponse.Headers.Contains("Idempotent-Replayed"));

        using var replayDocument = JsonDocument.Parse(
            await replayResponse.Content.ReadAsStringAsync());
        Assert.Equal(
            firstId,
            GetProperty(replayDocument.RootElement, "id").GetInt64());

        using var conflictRequest = new HttpRequestMessage(
            HttpMethod.Post,
            "/api/audit-events");
        conflictRequest.Headers.Add(
            "Idempotency-Key",
            "integration-idempotency-key");
        conflictRequest.Content = JsonContent.Create(new
        {
            accountId = "ACCOUNT100",
            action = "IDEMPOTENCY_TEST",
            eventType = "IDEMPOTENCY_TEST",
            resourceType = "ACCOUNT",
            resourceId = "ACCOUNT100",
            eventTimestampUtc = timestamp,
            payload = new { attempt = 2 }
        });

        using var conflictResponse =
            await _client.SendAsync(conflictRequest);
        Assert.Equal(
            HttpStatusCode.Conflict,
            conflictResponse.StatusCode);
    }

    [SqlServerIntegrationFact]
    public async Task IdempotencyKey_CannotReplayAcrossManagedAccounts()
    {
        var accountA = NewIdentifier("idempotency-account-a");
        var accountB = NewIdentifier("idempotency-account-b");
        var timestamp = DateTimeOffset.UtcNow;
        var idempotencyKey = NewIdentifier("cross-account-idempotency");

        using var firstRequest = new HttpRequestMessage(
            HttpMethod.Post,
            "/api/audit-events");
        firstRequest.Headers.Add("Idempotency-Key", idempotencyKey);
        firstRequest.Content = JsonContent.Create(new
        {
            accountId = accountA,
            action = "IDEMPOTENCY_TEST",
            eventType = "IDEMPOTENCY_TEST",
            resourceType = "DOCUMENT",
            resourceId = "DOCUMENT-42",
            eventTimestampUtc = timestamp,
            payload = new { attempt = 1 }
        });

        using var firstResponse = await _client.SendAsync(firstRequest);
        Assert.Equal(HttpStatusCode.Created, firstResponse.StatusCode);
        using var firstDocument = JsonDocument.Parse(
            await firstResponse.Content.ReadAsStringAsync());
        var firstId = GetProperty(firstDocument.RootElement, "id").GetInt64();
        Assert.Equal(accountA, await _fixture.GetEventAccountIdAsync(firstId));

        using var secondRequest = new HttpRequestMessage(
            HttpMethod.Post,
            "/api/audit-events");
        secondRequest.Headers.Add("Idempotency-Key", idempotencyKey);
        secondRequest.Content = JsonContent.Create(new
        {
            accountId = accountB,
            action = "IDEMPOTENCY_TEST",
            eventType = "IDEMPOTENCY_TEST",
            resourceType = "DOCUMENT",
            resourceId = "DOCUMENT-42",
            eventTimestampUtc = timestamp,
            payload = new { attempt = 1 }
        });

        using var secondResponse = await _client.SendAsync(secondRequest);
        Assert.Equal(HttpStatusCode.Conflict, secondResponse.StatusCode);
        Assert.False(secondResponse.Headers.Contains("Idempotent-Replayed"));
        Assert.Equal(1, await CountAuditEventsAsync());
    }

    [SqlServerIntegrationFact]
    public async Task ConcurrentWriters_PreserveAccountOwnershipAndHashChain()
    {
        const int writeCount = 8;
        var accountA = NewIdentifier("concurrent-account-a");
        var accountB = NewIdentifier("concurrent-account-b");
        var events = Enumerable.Range(0, writeCount)
            .Select(index => CreateRepositoryEvent(
                index % 2 == 0 ? accountA : accountB,
                $"concurrent-writer-{index}",
                index))
            .ToArray();
        var repository = new AuditEventRepository(
            _fixture.TestConnectionString,
            new AuditHashingService());
        var startGate = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var writeTasks = events.Select(async auditEvent =>
        {
            await startGate.Task;
            return await repository.InsertAsync(auditEvent);
        }).ToArray();

        startGate.SetResult(true);
        var results = await Task.WhenAll(writeTasks);

        Assert.All(results, result => Assert.False(result.IsReplay));
        Assert.Equal(
            writeCount,
            results.Select(result => result.Id).Distinct().Count());
        Assert.Equal(writeCount, await CountAuditEventsAsync());
        Assert.Equal(writeCount / 2, await CountAuditEventsAsync(accountA));
        Assert.Equal(writeCount / 2, await CountAuditEventsAsync(accountB));

        for (var index = 0; index < results.Length; index++)
        {
            Assert.Equal(
                events[index].AccountId,
                await _fixture.GetEventAccountIdAsync(results[index].Id));
        }

        var accountAEventIds = results
            .Where((_, index) => index % 2 == 0)
            .Select(result => result.Id)
            .Order()
            .ToArray();
        var accountBEventIds = results
            .Where((_, index) => index % 2 != 0)
            .Select(result => result.Id)
            .Order()
            .ToArray();

        Assert.Equal(accountAEventIds, await GetVisibleEventIdsAsync(accountA));
        Assert.Equal(accountBEventIds, await GetVisibleEventIdsAsync(accountB));

        var integrity = await new AuditIntegrityService(
            new AuditIntegrityRepository(_fixture.TestConnectionString),
            new AuditHashingService()).VerifyAsync();

        Assert.True(integrity.IsValid, integrity.Message);
        Assert.True(integrity.OriginalEventChainValid);
        Assert.Equal(writeCount, integrity.TotalRecords);
        Assert.Equal(writeCount, integrity.VerifiedRecords);
    }

    [SqlServerIntegrationFact]
    public async Task FailedIdempotencyInsert_RollsBackAuditEvent()
    {
        const string triggerName = "TR_IntegrationFailIdempotencyInsert";
        await ExecuteTestDatabaseSqlAsync(
            $"IF OBJECT_ID('dbo.{triggerName}', 'TR') IS NOT NULL " +
            $"DROP TRIGGER dbo.{triggerName};");
        await ExecuteTestDatabaseSqlAsync(
            $"""
            CREATE TRIGGER dbo.{triggerName}
            ON dbo.AuditEventIdempotency
            AFTER INSERT
            AS
            BEGIN
                THROW 51000, 'Intentional integration-test failure.', 1;
            END;
            """);

        try
        {
            var repository = new AuditEventRepository(
                _fixture.TestConnectionString,
                new AuditHashingService());
            var auditEvent = CreateRepositoryEvent(
                NewIdentifier("rollback-account"),
                NewIdentifier("rollback-writer"),
                1,
                NewIdentifier("rollback-key"));

            await Assert.ThrowsAsync<SqlException>(
                () => repository.InsertAsync(auditEvent));

            Assert.Equal(0, await CountAuditEventsAsync());
            Assert.Equal(0, await CountIdempotencyRecordsAsync());

            var integrity = await new AuditIntegrityService(
                new AuditIntegrityRepository(_fixture.TestConnectionString),
                new AuditHashingService()).VerifyAsync();
            Assert.True(integrity.IsValid, integrity.Message);
            Assert.Equal(0, integrity.TotalRecords);
        }
        finally
        {
            await ExecuteTestDatabaseSqlAsync(
                $"DROP TRIGGER dbo.{triggerName};");
        }
    }

    [SqlServerIntegrationFact]
    public async Task ExportEndpoints_ReturnFilteredDataAndVerifiableChainProof()
    {
        var targetResource = NewIdentifier("target");
        await CreateEventAsync(
            NewIdentifier("export-before"),
            "ACCOUNT",
            NewIdentifier("other"),
            DateTimeOffset.UtcNow.AddMinutes(-2),
            new { marker = "before" });
        var targetId = await CreateEventAsync(
            "demo-administrator",
            "ACCOUNT",
            targetResource,
            DateTimeOffset.UtcNow.AddMinutes(-1),
            new { marker = "target-export" });
        await CreateEventAsync(
            NewIdentifier("export-after"),
            "ACCOUNT",
            NewIdentifier("other"),
            DateTimeOffset.UtcNow,
            new { marker = "after" });

        var resourceQuery = Uri.EscapeDataString(targetResource);
        using var jsonResponse = await _client.GetAsync(
            $"/api/audit-export/json?resourceId={resourceQuery}");
        Assert.Equal(HttpStatusCode.OK, jsonResponse.StatusCode);
        Assert.Equal(
            "application/json",
            jsonResponse.Content.Headers.ContentType?.MediaType);
        using var jsonDocument = JsonDocument.Parse(
            await jsonResponse.Content.ReadAsStringAsync());
        var jsonEvents = jsonDocument.RootElement.EnumerateArray().ToArray();
        Assert.Single(jsonEvents);
        Assert.Equal(
            targetId,
            GetProperty(jsonEvents[0], "id").GetInt64());

        using var csvResponse = await _client.GetAsync(
            $"/api/audit-export/csv?resourceId={resourceQuery}");
        Assert.Equal(HttpStatusCode.OK, csvResponse.StatusCode);
        Assert.Equal(
            "text/csv",
            csvResponse.Content.Headers.ContentType?.MediaType);
        var csv = await csvResponse.Content.ReadAsStringAsync();
        Assert.Contains("target-export", csv, StringComparison.Ordinal);
        Assert.DoesNotContain("before", csv, StringComparison.Ordinal);
        Assert.DoesNotContain("after", csv, StringComparison.Ordinal);

        using var bundleResponse = await _client.GetAsync(
            $"/api/audit-export/bundle?resourceId={resourceQuery}");
        Assert.Equal(HttpStatusCode.OK, bundleResponse.StatusCode);
        using var bundleDocument = JsonDocument.Parse(
            await bundleResponse.Content.ReadAsStringAsync());
        var bundle = bundleDocument.RootElement;
        var bundleEvents = GetProperty(bundle, "events");
        var chainProof = GetProperty(bundle, "chainProof")
            .EnumerateArray()
            .ToArray();
        Assert.Single(bundleEvents.EnumerateArray());
        Assert.Equal(targetId, GetProperty(bundleEvents[0], "id").GetInt64());
        Assert.Equal(2, chainProof.Length);

        var previousHash = Convert.FromHexString(
            GetProperty(bundle, "genesisHash").GetString()!);
        Assert.All(previousHash, value => Assert.Equal(0, value));

        foreach (var proofRecord in chainProof)
        {
            var recordPreviousHash = Convert.FromHexString(
                GetProperty(proofRecord, "previousHash").GetString()!);
            var contentHash = Convert.FromHexString(
                GetProperty(proofRecord, "contentHash").GetString()!);
            var recordHash = Convert.FromHexString(
                GetProperty(proofRecord, "recordHash").GetString()!);

            Assert.Equal(previousHash, recordPreviousHash);
            var hashInput = new byte[
                recordPreviousHash.Length + contentHash.Length];
            Buffer.BlockCopy(
                recordPreviousHash,
                0,
                hashInput,
                0,
                recordPreviousHash.Length);
            Buffer.BlockCopy(
                contentHash,
                0,
                hashInput,
                recordPreviousHash.Length,
                contentHash.Length);
            Assert.Equal(SHA256.HashData(hashInput), recordHash);
            previousHash = recordHash;
        }

        Assert.Equal(
            Convert.ToHexString(previousHash),
            GetProperty(bundle, "chainTipRecordHash").GetString());
        Assert.Equal(
            GetProperty(chainProof[^1], "recordHash").GetString(),
            GetProperty(bundleEvents[0], "recordHash").GetString());
    }

    [SqlServerIntegrationFact]
    public async Task AccountAuthorization_ScopesReadsExportsAndRedactionInSqlServer()
    {
        var accountA = NewIdentifier("account-a");
        var accountB = NewIdentifier("account-b");
        var ownEventId = await CreateEventAsync(
            "demo-administrator",
            "ACCOUNT",
            accountA,
            DateTimeOffset.UtcNow,
            new { marker = "account-a-marker", password = "own-secret" });
        var otherEventId = await CreateEventAsync(
            "demo-administrator",
            "ACCOUNT",
            accountB,
            DateTimeOffset.UtcNow.AddSeconds(1),
            new { marker = "account-b-secret", password = "other-secret" });
        var unassignedEventId = await CreateEventAsync(
            "demo-administrator",
            "ACCOUNT",
            accountA,
            DateTimeOffset.UtcNow.AddSeconds(2),
            new { marker = "unassigned-secret", password = "unknown-secret" });
        await _fixture.SetEventOwnershipMetadataAsync(
            unassignedEventId,
            "ACCOUNT",
            accountA,
            null);

        var accountReaderToken = JwtAuthorizationApiFactory.CreateToken(
            "Auditor",
            accountA);
        using var ownEventRequest = CreateAuthorizedRequest(
            HttpMethod.Get,
            $"/api/audit-events/{ownEventId}",
            accountReaderToken);
        using var ownEventResponse =
            await _client.SendAsync(ownEventRequest);
        Assert.Equal(HttpStatusCode.OK, ownEventResponse.StatusCode);

        using var otherEventRequest = CreateAuthorizedRequest(
            HttpMethod.Get,
            $"/api/audit-events/{otherEventId}",
            accountReaderToken);
        using var otherEventResponse =
            await _client.SendAsync(otherEventRequest);
        Assert.Equal(HttpStatusCode.NotFound, otherEventResponse.StatusCode);

        using var unassignedEventRequest = CreateAuthorizedRequest(
            HttpMethod.Get,
            $"/api/audit-events/{unassignedEventId}",
            accountReaderToken);
        using var unassignedEventResponse =
            await _client.SendAsync(unassignedEventRequest);
        Assert.Equal(HttpStatusCode.NotFound, unassignedEventResponse.StatusCode);

        using var ownCollectionRequest = CreateAuthorizedRequest(
            HttpMethod.Get,
            "/api/audit-events",
            accountReaderToken);
        using var ownCollectionResponse =
            await _client.SendAsync(ownCollectionRequest);
        var ownCollection = await ownCollectionResponse.Content
            .ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, ownCollectionResponse.StatusCode);
        Assert.Contains("account-a-marker", ownCollection, StringComparison.Ordinal);
        Assert.DoesNotContain("account-b-secret", ownCollection, StringComparison.Ordinal);
        Assert.DoesNotContain("unassigned-secret", ownCollection, StringComparison.Ordinal);

        using var queryOverrideRequest = CreateAuthorizedRequest(
            HttpMethod.Get,
            $"/api/audit-events?accountId={Uri.EscapeDataString(accountB)}",
            accountReaderToken);
        using var queryOverrideResponse =
            await _client.SendAsync(queryOverrideRequest);
        Assert.Equal(HttpStatusCode.Forbidden, queryOverrideResponse.StatusCode);

        using var resourceOverrideRequest = CreateAuthorizedRequest(
            HttpMethod.Get,
            $"/api/audit-events?resourceId={Uri.EscapeDataString(accountB)}",
            accountReaderToken);
        using var resourceOverrideResponse =
            await _client.SendAsync(resourceOverrideRequest);
        var resourceOverrideContent = await resourceOverrideResponse.Content
            .ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, resourceOverrideResponse.StatusCode);
        Assert.DoesNotContain("account-b-secret", resourceOverrideContent,
            StringComparison.Ordinal);

        var exportToken = JwtAuthorizationApiFactory.CreateToken(
            "SecurityOperator",
            accountA);
        foreach (var path in new[]
                 {
                     "/api/audit-export/json",
                     "/api/audit-export/csv",
                     "/api/audit-export/bundle?actorId=demo-administrator"
                 })
        {
            using var exportRequest = CreateAuthorizedRequest(
                HttpMethod.Get,
                path,
                exportToken);
            using var exportResponse =
                await _client.SendAsync(exportRequest);
            var exportContent = await exportResponse.Content
                .ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.OK, exportResponse.StatusCode);
            Assert.Contains("account-a-marker", exportContent,
                StringComparison.Ordinal);
            Assert.DoesNotContain("account-b-secret", exportContent,
                StringComparison.Ordinal);
            Assert.DoesNotContain("unassigned-secret", exportContent,
                StringComparison.Ordinal);
        }

        using var exportOverrideRequest = CreateAuthorizedRequest(
            HttpMethod.Get,
            $"/api/audit-export/json?accountId={Uri.EscapeDataString(accountB)}",
            exportToken);
        using var exportOverrideResponse =
            await _client.SendAsync(exportOverrideRequest);
        Assert.Equal(HttpStatusCode.Forbidden, exportOverrideResponse.StatusCode);

        var redactionToken = JwtAuthorizationApiFactory.CreateToken(
            "SecurityOperator",
            accountA);
        using var redactOtherRequest = CreateAuthorizedRequest(
            HttpMethod.Post,
            "/api/audit-redaction/apply",
            redactionToken,
            JsonContent.Create(new
            {
                auditEventId = otherEventId,
                fieldsToRedact = new[] { "password" },
                reason = "account isolation test",
                redactedBy = "untrusted-caller"
            }));
        using var redactOtherResponse =
            await _client.SendAsync(redactOtherRequest);
        Assert.Equal(HttpStatusCode.NotFound, redactOtherResponse.StatusCode);

        using var redactUnassignedRequest = CreateAuthorizedRequest(
            HttpMethod.Post,
            "/api/audit-redaction/apply",
            redactionToken,
            JsonContent.Create(new
            {
                auditEventId = unassignedEventId,
                fieldsToRedact = new[] { "password" },
                reason = "account isolation test",
                redactedBy = "untrusted-caller"
            }));
        using var redactUnassignedResponse =
            await _client.SendAsync(redactUnassignedRequest);
        Assert.Equal(HttpStatusCode.NotFound, redactUnassignedResponse.StatusCode);

        using var redactOwnRequest = CreateAuthorizedRequest(
            HttpMethod.Post,
            "/api/audit-redaction/apply",
            redactionToken,
            JsonContent.Create(new
            {
                auditEventId = ownEventId,
                fieldsToRedact = new[] { "password" },
                reason = "account isolation test",
                redactedBy = "untrusted-caller"
            }));
        using var redactOwnResponse =
            await _client.SendAsync(redactOwnRequest);
        Assert.Equal(HttpStatusCode.OK, redactOwnResponse.StatusCode);

        var administratorToken = JwtAuthorizationApiFactory.CreateToken(
            "Administrator",
            accountA);
        using var administratorRequest = CreateAuthorizedRequest(
            HttpMethod.Get,
            $"/api/audit-events/{otherEventId}",
            administratorToken);
        using var administratorResponse =
            await _client.SendAsync(administratorRequest);
        Assert.Equal(HttpStatusCode.OK, administratorResponse.StatusCode);
    }

    [SqlServerIntegrationFact]
    public async Task OwnershipMigration_UpgradesHistoricalDatabaseWithoutLosingEvents()
    {
        await using var historicalDatabase =
            await _fixture.CreateIsolatedDatabaseAsync();

        foreach (var migration in new[]
                 {
                     "001_CreateAuditEvents.sql",
                     "002_AddAuditRetentionColumns.sql",
                     "003_CreateAuditEventRedactions.sql",
                     "004_AddRedactedContentHash.sql",
                     "006_AddAuditActorIdentity.sql",
                     "007_CreateAuditEventIdempotency.sql"
                 })
        {
            await historicalDatabase.ApplyMigrationAsync(migration);
        }

        var accountId = NewIdentifier("historical-account");
        var definitions = new[]
        {
            (ResourceType: "ACCOUNT", ResourceId: accountId,
                Marker: "historical-owned-event"),
            (ResourceType: "ACCOUNT", ResourceId: "  ",
                Marker: "historical-blank-owner-event"),
            (ResourceType: "USER", ResourceId: accountId,
                Marker: "historical-non-account-event")
        };
        var expectedEvents = new List<HistoricalAuditEvent>();
        var hashingService = new AuditHashingService();
        var previousHash = hashingService.CreateGenesisHash();

        await using (var connection =
            new SqlConnection(historicalDatabase.ConnectionString))
        {
            await connection.OpenAsync();
            await using var preMigrationSchemaCommand = new SqlCommand(
                "SELECT COL_LENGTH('dbo.AuditEvents', 'AccountId');",
                connection);
            var accountIdColumnLength =
                await preMigrationSchemaCommand.ExecuteScalarAsync();
            Assert.True(
                accountIdColumnLength is null or DBNull,
                "The historical schema unexpectedly contains AccountId.");

            for (var index = 0; index < definitions.Length; index++)
            {
                var definition = definitions[index];
                var payloadJson = JsonSerializer.Serialize(
                    new { marker = definition.Marker });
                using var payloadDocument =
                    JsonDocument.Parse(payloadJson);
                var timestamp = DateTimeOffset.UtcNow.AddSeconds(index);
                var eventData = new AuditLog.BLL.Models.AuditEventData
                {
                    EventType = "HISTORICAL_UPGRADE_TEST",
                    ActorId = "historical-upgrade-test",
                    ResourceType = definition.ResourceType,
                    ResourceId = definition.ResourceId,
                    Payload = payloadDocument.RootElement.Clone(),
                    EventTimestampUtc = timestamp
                };
                var contentHash =
                    hashingService.ComputeContentHash(eventData);
                var recordHash =
                    hashingService.ComputeRecordHash(previousHash, contentHash);

                await using var command = new SqlCommand(
                    """
                    INSERT INTO dbo.AuditEvents
                    (
                        EventType,
                        ActorId,
                        ResourceType,
                        ResourceId,
                        PayloadJson,
                        EventTimestampUtc,
                        ContentHash,
                        PreviousHash,
                        RecordHash
                    )
                    OUTPUT INSERTED.Id
                    VALUES
                    (
                        @EventType,
                        @ActorId,
                        @ResourceType,
                        @ResourceId,
                        @PayloadJson,
                        @EventTimestampUtc,
                        @ContentHash,
                        @PreviousHash,
                        @RecordHash
                    );
                    """,
                    connection);
                command.Parameters.Add("@EventType", SqlDbType.NVarChar, 100)
                    .Value = eventData.EventType;
                command.Parameters.Add("@ActorId", SqlDbType.NVarChar, 150)
                    .Value = eventData.ActorId;
                command.Parameters.Add("@ResourceType", SqlDbType.NVarChar, 100)
                    .Value = eventData.ResourceType;
                command.Parameters.Add("@ResourceId", SqlDbType.NVarChar, 150)
                    .Value = eventData.ResourceId;
                command.Parameters.Add("@PayloadJson", SqlDbType.NVarChar, -1)
                    .Value = payloadJson;
                command.Parameters.Add(
                        "@EventTimestampUtc",
                        SqlDbType.DateTime2)
                    .Value = timestamp.UtcDateTime;
                command.Parameters.Add("@ContentHash", SqlDbType.VarBinary, 32)
                    .Value = contentHash;
                command.Parameters.Add("@PreviousHash", SqlDbType.VarBinary, 32)
                    .Value = previousHash;
                command.Parameters.Add("@RecordHash", SqlDbType.VarBinary, 32)
                    .Value = recordHash;

                var eventId = Convert.ToInt64(
                    await command.ExecuteScalarAsync());
                expectedEvents.Add(new HistoricalAuditEvent(
                    eventId,
                    eventData.ResourceType,
                    eventData.ResourceId,
                    payloadJson,
                    contentHash,
                    previousHash,
                    recordHash,
                    index == 0 ? accountId : null));
                previousHash = recordHash;
            }
        }

        await historicalDatabase.ApplyMigrationAsync(
            "008_AddAuditEventAccountOwnership.sql");

        var actualEvents = await ReadHistoricalEventsAsync(
            historicalDatabase.ConnectionString);
        Assert.Equal(expectedEvents.Count, actualEvents.Count);
        for (var index = 0; index < expectedEvents.Count; index++)
        {
            var expected = expectedEvents[index];
            var actual = actualEvents[index];

            Assert.Equal(expected.Id, actual.Id);
            Assert.Equal(expected.ResourceType, actual.ResourceType);
            Assert.Equal(expected.ResourceId, actual.ResourceId);
            Assert.Equal(expected.PayloadJson, actual.PayloadJson);
            Assert.Equal(expected.ContentHash, actual.ContentHash);
            Assert.Equal(expected.PreviousHash, actual.PreviousHash);
            Assert.Equal(expected.RecordHash, actual.RecordHash);
            Assert.Equal(expected.AccountId, actual.AccountId);
        }

        using var apiFactory =
            new SqlServerApiFactory(historicalDatabase.ConnectionString);
        using var client = apiFactory.CreateClient();
        var readerToken = JwtAuthorizationApiFactory.CreateToken(
            "Auditor",
            accountId);

        foreach (var historicalEvent in actualEvents)
        {
            using var request = CreateAuthorizedRequest(
                HttpMethod.Get,
                $"/api/audit-events/{historicalEvent.Id}",
                readerToken);
            using var response = await client.SendAsync(request);
            var responseBody = await response.Content.ReadAsStringAsync();
            using var payloadDocument =
                JsonDocument.Parse(historicalEvent.PayloadJson);
            var marker = GetProperty(
                payloadDocument.RootElement,
                "marker").GetString()!;

            if (historicalEvent.AccountId is null)
            {
                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
                Assert.DoesNotContain(
                    marker,
                    responseBody,
                    StringComparison.Ordinal);
            }
            else
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Contains(
                    marker,
                    responseBody,
                    StringComparison.Ordinal);
            }
        }
    }

    [SqlServerIntegrationFact]
    public async Task OwnershipMigration_IsIdempotentAndBackfillsOnlyDefinitiveOwnership()
    {
        var knownAccountId = NewIdentifier("known-account");
        var knownOwnershipEventId = await CreateEventAsync(
            "demo-administrator",
            "ACCOUNT",
            knownAccountId,
            DateTimeOffset.UtcNow,
            new { marker = "known-ownership" });
        var blankResourceEventId = await CreateEventAsync(
            "demo-administrator",
            "ACCOUNT",
            NewIdentifier("blank-resource"),
            DateTimeOffset.UtcNow.AddSeconds(1),
            new { marker = "blank-resource" });
        var unrelatedResourceEventId = await CreateEventAsync(
            "demo-administrator",
            "USER",
            NewIdentifier("user-resource"),
            DateTimeOffset.UtcNow.AddSeconds(2),
            new { marker = "unrelated-resource" });
        var explicitlyOwnedEventId = await CreateEventAsync(
            "demo-administrator",
            "ACCOUNT",
            NewIdentifier("resource-owner"),
            DateTimeOffset.UtcNow.AddSeconds(3),
            new { marker = "explicit-owner" });

        await _fixture.SetEventOwnershipMetadataAsync(
            knownOwnershipEventId,
            "ACCOUNT",
            knownAccountId,
            null);
        await _fixture.SetEventOwnershipMetadataAsync(
            blankResourceEventId,
            "ACCOUNT",
            "",
            null);
        await _fixture.SetEventOwnershipMetadataAsync(
            unrelatedResourceEventId,
            "USER",
            NewIdentifier("different-user-resource"),
            null);
        await _fixture.SetEventOwnershipMetadataAsync(
            explicitlyOwnedEventId,
            "ACCOUNT",
            NewIdentifier("different-resource-owner"),
            "trusted-existing-owner");

        await _fixture.ReapplyOwnershipMigrationAsync();

        Assert.Equal(
            knownAccountId,
            await _fixture.GetEventAccountIdAsync(knownOwnershipEventId));
        Assert.Null(await _fixture.GetEventAccountIdAsync(blankResourceEventId));
        Assert.Null(await _fixture.GetEventAccountIdAsync(unrelatedResourceEventId));
        Assert.Equal(
            "trusted-existing-owner",
            await _fixture.GetEventAccountIdAsync(explicitlyOwnedEventId));

        await _fixture.ReapplyOwnershipMigrationAsync();

        Assert.Equal(
            knownAccountId,
            await _fixture.GetEventAccountIdAsync(knownOwnershipEventId));
        Assert.Null(await _fixture.GetEventAccountIdAsync(blankResourceEventId));
        Assert.Null(await _fixture.GetEventAccountIdAsync(unrelatedResourceEventId));
        Assert.Equal(
            "trusted-existing-owner",
            await _fixture.GetEventAccountIdAsync(explicitlyOwnedEventId));
    }

    [SqlServerIntegrationFact]
    public async Task ComplianceReport_FiltersAccountDateRangeAndPagination()
    {
        var accountId = NewIdentifier("account-report");
        var fromUtc = DateTimeOffset.UtcNow.AddHours(-3);
        var includedTime = fromUtc.AddMinutes(30);
        var excludedByDateTime = fromUtc.AddHours(2);
        var firstIncludedEventId = await CreateEventAsync(
            NewIdentifier("report-actor"),
            "ACCOUNT",
            accountId,
            includedTime,
            new { action = "included-first" });
        var secondIncludedEventId = await CreateEventAsync(
            NewIdentifier("report-actor"),
            "ACCOUNT",
            accountId,
            includedTime.AddMinutes(10),
            new { action = "included-second" });
        await CreateEventAsync(
            NewIdentifier("report-actor"),
            "ACCOUNT",
            accountId,
            excludedByDateTime,
            new { action = "outside-range" });
        await CreateEventAsync(
            NewIdentifier("report-actor"),
            "ACCOUNT",
            NewIdentifier("different-account"),
            includedTime,
            new { action = "different-account" });

        var fromQuery = Uri.EscapeDataString(fromUtc.ToString("O"));
        var toQuery = Uri.EscapeDataString(
            fromUtc.AddHours(1).ToString("O"));
        var path =
            $"/api/compliance-reports/accounts/{Uri.EscapeDataString(accountId)}/access" +
            $"?fromUtc={fromQuery}&toUtc={toQuery}&pageNumber=1&pageSize=1";
        using var response = await _client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());
        Assert.Equal(
            accountId,
            GetProperty(document.RootElement, "accountId").GetString());
        Assert.Equal(
            2,
            GetProperty(document.RootElement, "totalCount").GetInt64());
        Assert.Equal(
            1,
            GetProperty(document.RootElement, "pageSize").GetInt32());
        Assert.Equal(
            1,
            GetProperty(document.RootElement, "pageNumber").GetInt32());
        var items = GetProperty(document.RootElement, "items");
        Assert.Single(items.EnumerateArray());
        Assert.Equal(
            secondIncludedEventId,
            GetProperty(items[0], "eventId").GetInt64());
        Assert.Equal(
            "included-second",
            GetProperty(
                GetProperty(items[0], "payload"),
                "action").GetString());

        var secondPagePath = path.Replace(
            "pageNumber=1",
            "pageNumber=2",
            StringComparison.Ordinal);
        using var secondPageResponse =
            await _client.GetAsync(secondPagePath);
        Assert.Equal(HttpStatusCode.OK, secondPageResponse.StatusCode);
        using var secondPageDocument = JsonDocument.Parse(
            await secondPageResponse.Content.ReadAsStringAsync());
        var secondPageItems = GetProperty(
            secondPageDocument.RootElement,
            "items");
        Assert.Single(secondPageItems.EnumerateArray());
        Assert.Equal(
            2,
            GetProperty(
                secondPageDocument.RootElement,
                "pageNumber").GetInt32());
        Assert.Equal(
            firstIncludedEventId,
            GetProperty(secondPageItems[0], "eventId").GetInt64());
    }

    [SqlServerIntegrationFact]
    public async Task IntegrityEndpoint_DetectsSqlServerPayloadTampering()
    {
        var eventId = await CreateEventAsync(
            NewIdentifier("tamper-actor"),
            "ACCOUNT",
            NewIdentifier("tamper-account"),
            DateTimeOffset.UtcNow,
            new { state = "original" });

        await _fixture.UpdateEventPayloadAsync(
            eventId,
            """{"state":"tampered"}""");

        using var response = await _client.GetAsync("/api/audit-integrity/verify");
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());
        Assert.Equal(
            "Content hash mismatch.",
            GetProperty(document.RootElement, "detail").GetString());
        Assert.Equal(
            "invalid",
            GetProperty(
                GetProperty(document.RootElement, "errors"),
                "originalEventChain")
                .EnumerateArray()
                .Single()
                .GetString());
        Assert.Contains(
            "Content hash mismatch.",
            GetProperty(
                GetProperty(document.RootElement, "errors"),
                "integrity")
                .EnumerateArray()
                .Select(error => error.GetString()));
    }

    [SqlServerIntegrationFact]
    public async Task IntegrityEndpoint_DetectsTamperingWithRedactedSqlPayload()
    {
        var eventId = await CreateEventAsync(
            NewIdentifier("redacted-tamper-actor"),
            "ACCOUNT",
            NewIdentifier("redacted-tamper-account"),
            DateTimeOffset.UtcNow,
            new { password = "original-secret" });

        using var redactionResponse = await _client.PostAsJsonAsync(
            "/api/audit-redaction/apply",
            new
            {
                auditEventId = eventId,
                fieldsToRedact = new[] { "password" },
                reason = "Tampering integration test",
                redactedBy = "integration-test"
            });
        Assert.True(
            redactionResponse.StatusCode == HttpStatusCode.OK,
            await redactionResponse.Content.ReadAsStringAsync());

        await _fixture.UpdateRedactedPayloadAsync(
            eventId,
            """{"password":"tampered-secret"}""");

        using var response = await _client.GetAsync("/audit/verify");
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());
        Assert.Equal(
            "Redacted content hash mismatch.",
            GetProperty(document.RootElement, "detail").GetString());
        var errors = GetProperty(document.RootElement, "errors");
        Assert.Equal(
            "verified",
            GetProperty(errors, "originalEventChain")
                .EnumerateArray()
                .Single()
                .GetString());
        Assert.Equal(
            "Invalid",
            GetProperty(errors, "redactionContent")
                .EnumerateArray()
                .Single()
                .GetString());
        Assert.Equal(
            "false",
            GetProperty(errors, "fullyVerified")
                .EnumerateArray()
                .Single()
                .GetString());
        Assert.Contains(
            "Redacted content hash mismatch.",
            GetProperty(
                GetProperty(document.RootElement, "errors"),
                "integrity")
                .EnumerateArray()
                .Select(error => error.GetString()));
    }

    [SqlServerIntegrationFact]
    public async Task IntegrityEndpoint_IdentifiesLegacyRedactionAsUnverified()
    {
        var eventId = await CreateEventAsync(
            NewIdentifier("legacy-redaction-actor"),
            "ACCOUNT",
            NewIdentifier("legacy-redaction-account"),
            DateTimeOffset.UtcNow,
            new { password = "original-secret" });

        using var redactionResponse = await _client.PostAsJsonAsync(
            "/api/audit-redaction/apply",
            new
            {
                auditEventId = eventId,
                fieldsToRedact = new[] { "password" },
                reason = "Legacy redaction integration test",
                redactedBy = "integration-test"
            });
        Assert.True(
            redactionResponse.StatusCode == HttpStatusCode.OK,
            $"Event {eventId}: {await redactionResponse.Content.ReadAsStringAsync()}");

        await _fixture.UpdateEventPayloadAsync(
            eventId,
            """{"password":"original-secret","action":"INTEGRATION_TEST_ACTION"}""");
        await _fixture.ClearRedactedContentHashAsync(eventId);

        using var response = await _client.GetAsync("/audit/verify");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());
        Assert.True(
            GetProperty(document.RootElement, "isValid").GetBoolean());
        Assert.True(
            GetProperty(
                document.RootElement,
                "originalEventChainValid").GetBoolean());
        Assert.False(
            GetProperty(document.RootElement, "isFullyVerified").GetBoolean());
        Assert.Equal(
            "UnverifiedLegacy",
            GetProperty(
                document.RootElement,
                "redactionContentStatus").GetString());
        Assert.Equal(
            1,
            GetProperty(
                document.RootElement,
                "unverifiedLegacyRedactionCount").GetInt64());
    }

    private async Task<long> CreateEventAsync(
        string actorId,
        string resourceType,
        string resourceId,
        DateTimeOffset timestamp,
        object payload)
    {
        using var payloadDocument = JsonDocument.Parse(
            JsonSerializer.Serialize(payload));
        var action = payloadDocument.RootElement.TryGetProperty(
                "action",
                out var payloadAction) &&
            payloadAction.ValueKind == JsonValueKind.String
                ? payloadAction.GetString()!
                : "INTEGRATION_TEST_ACTION";

        using var response = await _client.PostAsJsonAsync(
            "/api/audit-events",
            new
            {
                accountId = resourceId,
                action,
                eventType = "INTEGRATION_TEST_EVENT",
                resourceType,
                resourceId,
                eventTimestampUtc = timestamp,
                payload
            });
        var body = await response.Content.ReadAsStringAsync();

        Assert.True(
            response.StatusCode == HttpStatusCode.Created,
            $"Expected 201 but received {(int)response.StatusCode}: {body}");

        using var document = JsonDocument.Parse(body);
        var id = GetProperty(document.RootElement, "id").GetInt64();
        Assert.True(id > 0, $"Expected a positive event ID: {body}");
        return id;
    }

    private static AuditEventData CreateRepositoryEvent(
        string accountId,
        string subject,
        int requestNumber,
        string? idempotencyKey = null)
    {
        return new AuditEventData
        {
            AccountId = accountId,
            EventType = "CONCURRENCY_TEST",
            ActorId = subject,
            CreatedBySubject = subject,
            CreatedByDisplayName = subject,
            IdempotencyKey = idempotencyKey,
            ResourceType = "ACCOUNT",
            ResourceId = accountId,
            Payload = JsonSerializer.SerializeToElement(
                new { requestNumber }),
            EventTimestampUtc = DateTimeOffset.UtcNow
        };
    }

    private async Task<long> CountAuditEventsAsync(
        string? accountId = null)
    {
        const string sql = """
            SELECT COUNT_BIG(*)
            FROM dbo.AuditEvents
            WHERE @AccountId IS NULL OR AccountId = @AccountId;
            """;

        await using var connection =
            new SqlConnection(_fixture.TestConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.Add("@AccountId", System.Data.SqlDbType.NVarChar, 150)
            .Value = (object?)accountId ?? DBNull.Value;
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private async Task<long> CountIdempotencyRecordsAsync()
    {
        await using var connection =
            new SqlConnection(_fixture.TestConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(
            "SELECT COUNT_BIG(*) FROM dbo.AuditEventIdempotency;",
            connection);
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private async Task ExecuteTestDatabaseSqlAsync(string sql)
    {
        await using var connection =
            new SqlConnection(_fixture.TestConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<long[]> GetVisibleEventIdsAsync(string accountId)
    {
        using var request = CreateAuthorizedRequest(
            HttpMethod.Get,
            "/api/audit-events",
            JwtAuthorizationApiFactory.CreateToken("Auditor", accountId));
        using var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());
        return GetProperty(document.RootElement, "items")
            .EnumerateArray()
            .Select(item => GetProperty(item, "id").GetInt64())
            .Order()
            .ToArray();
    }

    private static string NewIdentifier(string prefix)
    {
        return $"{prefix}-{Guid.NewGuid():N}";
    }

    private static async Task<List<HistoricalAuditEvent>> ReadHistoricalEventsAsync(
        string connectionString)
    {
        const string sql = """
            SELECT
                Id,
                ResourceType,
                ResourceId,
                PayloadJson,
                ContentHash,
                PreviousHash,
                RecordHash,
                AccountId
            FROM dbo.AuditEvents
            ORDER BY Id;
            """;

        var events = new List<HistoricalAuditEvent>();
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();

        while (await reader.ReadAsync())
        {
            events.Add(new HistoricalAuditEvent(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                (byte[])reader["ContentHash"],
                (byte[])reader["PreviousHash"],
                (byte[])reader["RecordHash"],
                reader.IsDBNull(7) ? null : reader.GetString(7)));
        }

        return events;
    }

    private sealed record HistoricalAuditEvent(
        long Id,
        string ResourceType,
        string ResourceId,
        string PayloadJson,
        byte[] ContentHash,
        byte[] PreviousHash,
        byte[] RecordHash,
        string? AccountId);

    private static HttpRequestMessage CreateAuthorizedRequest(
        HttpMethod method,
        string path,
        string token,
        HttpContent? content = null)
    {
        var request = new HttpRequestMessage(method, path)
        {
            Content = content
        };
        request.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    private static JsonElement GetProperty(
        JsonElement element,
        string propertyName)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(
                    property.Name,
                    propertyName,
                    StringComparison.OrdinalIgnoreCase))
            {
                return property.Value;
            }
        }

        throw new InvalidOperationException(
            $"JSON property '{propertyName}' was not present.");
    }
}

public sealed class SqlServerDatabaseFixture : IAsyncLifetime
{
    public const string AdminConnectionStringVariable =
        "AUDITLOG_SQLSERVER_ADMIN_CONNECTION_STRING";
    public const string EnableIntegrationTestsVariable =
        "AUDITLOG_RUN_SQLSERVER_INTEGRATION_TESTS";

    private readonly string _adminConnectionString;
    private bool _databaseCreated;

    public SqlServerDatabaseFixture()
    {
        var configuredConnectionString =
            Environment.GetEnvironmentVariable(
                AdminConnectionStringVariable);
        if (string.IsNullOrWhiteSpace(configuredConnectionString))
        {
            throw new InvalidOperationException(
                $"{AdminConnectionStringVariable} must point to master on a " +
                "dedicated SQL Server test instance.");
        }

        var adminBuilder =
            new SqlConnectionStringBuilder(configuredConnectionString);
        if (!string.Equals(
                adminBuilder.InitialCatalog,
                "master",
                StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrWhiteSpace(adminBuilder.AttachDBFilename))
        {
            throw new InvalidOperationException(
                $"{AdminConnectionStringVariable} must use the master " +
                "database and must not attach a database file.");
        }

        _adminConnectionString = adminBuilder.ConnectionString;
        DatabaseName = $"AuditLogIntegration_{Guid.NewGuid():N}";
        var databaseBuilder = new SqlConnectionStringBuilder(
            _adminConnectionString)
        {
            InitialCatalog = DatabaseName
        };
        TestConnectionString = databaseBuilder.ConnectionString;
    }

    public string DatabaseName { get; }
    public string TestConnectionString { get; }
    public SqlServerApiFactory Factory { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await CreateDatabaseAsync();

        try
        {
            await ApplyMigrationsAsync();
            Factory = new SqlServerApiFactory(TestConnectionString);
        }
        catch
        {
            await DropDatabaseAsync();
            throw;
        }
    }

    public async Task ResetDatabaseAsync()
    {
        const string sql = """
            DELETE FROM dbo.AuditEventIdempotency;
            DELETE FROM dbo.AuditEventRedactions;
            DELETE FROM dbo.AuditEvents;
            DBCC CHECKIDENT ('dbo.AuditEventIdempotency', RESEED, 0);
            DBCC CHECKIDENT ('dbo.AuditEventRedactions', RESEED, 0);
            DBCC CHECKIDENT ('dbo.AuditEvents', RESEED, 1);
            """;

        await ExecuteTestDatabaseCommandAsync(sql);
    }

    internal Task<SqlServerIsolatedDatabase> CreateIsolatedDatabaseAsync()
    {
        return SqlServerIsolatedDatabase.CreateAsync(_adminConnectionString);
    }

    public async Task<string> GetEventPayloadAsync(long eventId)
    {
        await using var connection =
            new SqlConnection(TestConnectionString);
        await connection.OpenAsync();

        await using var command = new SqlCommand(
            "SELECT PayloadJson FROM dbo.AuditEvents WHERE Id = @Id;",
            connection);
        command.Parameters.Add("@Id", SqlDbType.BigInt).Value = eventId;
        var result = await command.ExecuteScalarAsync();

        return result as string
            ?? throw new InvalidOperationException(
                $"Audit event {eventId} was not found in the test database.");
    }

    public async Task<bool> IsArchivedAsync(long eventId)
    {
        await using var connection =
            new SqlConnection(TestConnectionString);
        await connection.OpenAsync();

        await using var command = new SqlCommand(
            "SELECT IsArchived FROM dbo.AuditEvents WHERE Id = @Id;",
            connection);
        command.Parameters.Add("@Id", SqlDbType.BigInt).Value = eventId;
        var result = await command.ExecuteScalarAsync();

        return result is not null and not DBNull &&
            Convert.ToBoolean(result);
    }

    public async Task<string?> GetEventAccountIdAsync(long eventId)
    {
        await using var connection =
            new SqlConnection(TestConnectionString);
        await connection.OpenAsync();

        await using var command = new SqlCommand(
            "SELECT AccountId FROM dbo.AuditEvents WHERE Id = @Id;",
            connection);
        command.Parameters.Add("@Id", SqlDbType.BigInt).Value = eventId;
        var result = await command.ExecuteScalarAsync();

        return result is null or DBNull ? null : (string)result;
    }

    public async Task SetEventOwnershipMetadataAsync(
        long eventId,
        string resourceType,
        string resourceId,
        string? accountId)
    {
        await using var connection =
            new SqlConnection(TestConnectionString);
        await connection.OpenAsync();

        await using var command = new SqlCommand(
            """
            UPDATE dbo.AuditEvents
            SET ResourceType = @ResourceType,
                ResourceId = @ResourceId,
                AccountId = @AccountId
            WHERE Id = @Id;
            """,
            connection);
        command.Parameters.Add("@ResourceType", SqlDbType.NVarChar, 100)
            .Value = resourceType;
        command.Parameters.Add("@ResourceId", SqlDbType.NVarChar, 150)
            .Value = resourceId;
        command.Parameters.Add("@AccountId", SqlDbType.NVarChar, 150)
            .Value = (object?)accountId ?? DBNull.Value;
        command.Parameters.Add("@Id", SqlDbType.BigInt).Value = eventId;

        if (await command.ExecuteNonQueryAsync() != 1)
        {
            throw new InvalidOperationException(
                $"Audit event {eventId} was not found in the test database.");
        }
    }

    public Task ReapplyOwnershipMigrationAsync()
    {
        return ApplyMigrationScriptAsync(
            "008_AddAuditEventAccountOwnership.sql");
    }

    public async Task<byte[]> GetRedactedContentHashAsync(long eventId)
    {
        await using var connection =
            new SqlConnection(TestConnectionString);
        await connection.OpenAsync();

        await using var command = new SqlCommand(
            """
            SELECT RedactedContentHash
            FROM dbo.AuditEventRedactions
            WHERE AuditEventId = @Id;
            """,
            connection);
        command.Parameters.Add("@Id", SqlDbType.BigInt).Value = eventId;
        var result = await command.ExecuteScalarAsync();

        return result as byte[]
            ?? throw new InvalidOperationException(
                $"Redaction hash for event {eventId} was not found.");
    }

    public async Task UpdateEventPayloadAsync(
        long eventId,
        string payloadJson)
    {
        await using var connection =
            new SqlConnection(TestConnectionString);
        await connection.OpenAsync();

        await using var command = new SqlCommand(
            """
            UPDATE dbo.AuditEvents
            SET PayloadJson = @PayloadJson
            WHERE Id = @Id;
            """,
            connection);
        command.Parameters.Add("@PayloadJson", SqlDbType.NVarChar, -1)
            .Value = payloadJson;
        command.Parameters.Add("@Id", SqlDbType.BigInt).Value = eventId;

        if (await command.ExecuteNonQueryAsync() != 1)
        {
            throw new InvalidOperationException(
                $"Audit event {eventId} was not found in the test database.");
        }
    }

    public async Task UpdateRedactedPayloadAsync(
        long eventId,
        string payloadJson)
    {
        await using var connection =
            new SqlConnection(TestConnectionString);
        await connection.OpenAsync();

        await using var command = new SqlCommand(
            """
            UPDATE dbo.AuditEventRedactions
            SET RedactedPayloadJson = @PayloadJson
            WHERE AuditEventId = @Id;
            """,
            connection);
        command.Parameters.Add("@PayloadJson", SqlDbType.NVarChar, -1)
            .Value = payloadJson;
        command.Parameters.Add("@Id", SqlDbType.BigInt).Value = eventId;

        if (await command.ExecuteNonQueryAsync() != 1)
        {
            throw new InvalidOperationException(
                $"Redaction for event {eventId} was not found in the test database.");
        }
    }

    public async Task ClearRedactedContentHashAsync(long eventId)
    {
        await using var connection =
            new SqlConnection(TestConnectionString);
        await connection.OpenAsync();

        await using var command = new SqlCommand(
            """
            UPDATE dbo.AuditEventRedactions
            SET RedactedContentHash = NULL
            WHERE AuditEventId = @Id;
            """,
            connection);
        command.Parameters.Add("@Id", SqlDbType.BigInt).Value = eventId;

        if (await command.ExecuteNonQueryAsync() != 1)
        {
            throw new InvalidOperationException(
                $"Redaction for event {eventId} was not found in the test database.");
        }
    }

    public async Task DisposeAsync()
    {
        if (Factory is not null)
        {
            await Factory.DisposeAsync();
            SqlConnection.ClearAllPools();
        }

        await DropDatabaseAsync();
    }

    private async Task CreateDatabaseAsync()
    {
        await using var connection =
            new SqlConnection(_adminConnectionString);
        await connection.OpenAsync();

        await using var command = new SqlCommand(
            $"CREATE DATABASE [{DatabaseName}];",
            connection);
        await command.ExecuteNonQueryAsync();
        _databaseCreated = true;
    }

    private async Task ApplyMigrationsAsync()
    {
        var migrationFiles = new[]
        {
            "001_CreateAuditEvents.sql",
            "002_AddAuditRetentionColumns.sql",
            "003_CreateAuditEventRedactions.sql",
            "004_AddRedactedContentHash.sql",
            "006_AddAuditActorIdentity.sql",
            "007_CreateAuditEventIdempotency.sql",
            "008_AddAuditEventAccountOwnership.sql"
        };

        foreach (var migrationFile in migrationFiles)
        {
            await ApplyMigrationScriptAsync(migrationFile);
        }
    }

    private async Task ApplyMigrationScriptAsync(string migrationFile)
    {
        await ApplyMigrationScriptAsync(TestConnectionString, migrationFile);
    }

    internal static async Task ApplyMigrationScriptAsync(
        string connectionString,
        string migrationFile)
    {
        var path = Path.Combine(
            AppContext.BaseDirectory,
            "DatabaseScripts",
            migrationFile);
        var script = await File.ReadAllTextAsync(path);
        script = Regex.Replace(
            script,
            @"(?im)^[ \t]*USE[ \t]+\[?AuditLogDb\]?[ \t]*;[ \t]*\r?$",
            string.Empty);

        var batches = Regex.Split(
            script,
            @"(?im)^[ \t]*GO[ \t]*\r?$");

        await using var connection =
            new SqlConnection(connectionString);
        await connection.OpenAsync();

        foreach (var batch in batches)
        {
            if (string.IsNullOrWhiteSpace(batch))
            {
                continue;
            }

            await using var command =
                new SqlCommand(batch, connection)
                {
                    CommandTimeout = 60
                };
            await command.ExecuteNonQueryAsync();
        }
    }

    private async Task ExecuteTestDatabaseCommandAsync(string sql)
    {
        await using var connection =
            new SqlConnection(TestConnectionString);
        await connection.OpenAsync();

        await using var command = new SqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private async Task DropDatabaseAsync()
    {
        if (!_databaseCreated)
        {
            return;
        }

        await using var connection =
            new SqlConnection(_adminConnectionString);
        await connection.OpenAsync();

        await using var command = new SqlCommand(
            $"""
            ALTER DATABASE [{DatabaseName}]
                SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
            DROP DATABASE [{DatabaseName}];
            """,
            connection);
        await command.ExecuteNonQueryAsync();
        _databaseCreated = false;
    }
}

internal sealed class SqlServerIsolatedDatabase : IAsyncDisposable
{
    private readonly string _adminConnectionString;
    private bool _created = true;

    private SqlServerIsolatedDatabase(
        string adminConnectionString,
        string databaseName,
        string connectionString)
    {
        _adminConnectionString = adminConnectionString;
        DatabaseName = databaseName;
        ConnectionString = connectionString;
    }

    public string DatabaseName { get; }
    public string ConnectionString { get; }

    public static async Task<SqlServerIsolatedDatabase> CreateAsync(
        string adminConnectionString)
    {
        var databaseName = $"AuditLogUpgrade_{Guid.NewGuid():N}";
        var databaseBuilder =
            new SqlConnectionStringBuilder(adminConnectionString)
            {
                InitialCatalog = databaseName
            };
        await using var connection =
            new SqlConnection(adminConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(
            $"CREATE DATABASE [{databaseName}];",
            connection);
        await command.ExecuteNonQueryAsync();

        return new SqlServerIsolatedDatabase(
            adminConnectionString,
            databaseName,
            databaseBuilder.ConnectionString);
    }

    public Task ApplyMigrationAsync(string migrationFile)
    {
        return SqlServerDatabaseFixture.ApplyMigrationScriptAsync(
            ConnectionString,
            migrationFile);
    }

    public async ValueTask DisposeAsync()
    {
        if (!_created)
        {
            return;
        }

        using (var poolConnection = new SqlConnection(ConnectionString))
        {
            SqlConnection.ClearPool(poolConnection);
        }

        await using var connection =
            new SqlConnection(_adminConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(
            $"""
            ALTER DATABASE [{DatabaseName}]
                SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
            DROP DATABASE [{DatabaseName}];
            """,
            connection);
        await command.ExecuteNonQueryAsync();
        _created = false;
    }
}

public sealed class SqlServerApiFactory
    : WebApplicationFactory<Program>
{
    private readonly string _connectionString;

    public SqlServerApiFactory(string connectionString)
    {
        _connectionString = connectionString;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:AuditLogDb"] = _connectionString,
                    ["Jwt:Mode"] = "Local",
                    ["Jwt:Issuer"] = JwtAuthorizationApiFactory.Issuer,
                    ["Jwt:Audience"] = JwtAuthorizationApiFactory.Audience,
                    ["Jwt:SigningKey"] = JwtAuthorizationApiFactory.SigningKey,
                    ["AuditRetention:RetentionDays"] = "1"
                });
        });

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<SqlConnectionFactory>();
            services.AddSingleton(
                new SqlConnectionFactory(_connectionString));

            services.RemoveAll<IAuditEventRepository>();
            services.AddScoped<IAuditEventRepository>(serviceProvider =>
                new AuditEventRepository(
                    _connectionString,
                    serviceProvider.GetRequiredService<AuditHashingService>()));

            services.RemoveAll<IAuditRetentionRepository>();
            services.AddScoped<IAuditRetentionRepository>(_ =>
                new AuditRetentionRepository(_connectionString));

            services.RemoveAll<IAuditRedactionRepository>();
            services.AddScoped<IAuditRedactionRepository>(_ =>
                new AuditRedactionRepository(_connectionString));

            services.RemoveAll<IAuditExportRepository>();
            services.AddScoped<IAuditExportRepository>(_ =>
                new AuditExportRepository(_connectionString));

            services.RemoveAll<IAuditIntegrityRepository>();
            services.AddScoped<IAuditIntegrityRepository>(_ =>
                new AuditIntegrityRepository(_connectionString));
        });
    }
}
