# Requirement-to-Test Traceability

## Evidence baseline

Latest results supplied for 2026-12-02:

- SQL Server integration: **19 passed, 0 failed, 0 skipped** in **5.3
  seconds**; build succeeded. The fresh TRX,
  [sql-integration-final.trx](../AuditLog.Tests/AuditLog.Tests/TestResults/sql-integration-final/sql-integration-final.trx),
  confirms all 19 passed.
- Full suite: **226 passed, 0 failed, 0 skipped** in **8.0 seconds**; build
  succeeded. This result is recorded from the supplied run summary; a
  corresponding fresh full-suite TRX was not found in `TestResults`.

The documentation update did not run tests. Earlier failed runs remain
historical evidence:

- Full-suite TRX: **207 passed, 19 failed, 0 skipped**:
  [full-suite-after.trx](../AuditLog.Tests/AuditLog.Tests/TestResults/integrity-scan-final/full-suite-after.trx)
- Separate SQL-filter TRX: **0 passed, 19 failed, 0 skipped**:
  [sql-integration-after.trx](../AuditLog.Tests/AuditLog.Tests/TestResults/integrity-scan-final/sql-integration-after.trx)
- SQL-only recovery attempt: **0 passed, 19 failed, 0 skipped** during
  `CREATE DATABASE`:
  [sql-integration-recovery.trx](../AuditLog.Tests/AuditLog.Tests/TestResults/sql-integration-recovery-20261201/sql-integration-recovery.trx)
- Focused integrity-service tests: **15 passed**:
  [integrity-service-focused.trx](../AuditLog.Tests/AuditLog.Tests/TestResults/integrity-scan-final/integrity-service-focused.trx)
- Historical successful full-suite TRX: **222 passed, 0 failed, 0 skipped**,
  including 16 SQL integration tests:
  [full-suite.trx](../AuditLog.Tests/AuditLog.Tests/TestResults/meaningful-bll-coverage-20261201-2120/full-suite.trx)
- Historical Cobertura:
  [coverage.cobertura.xml](../AuditLog.Tests/AuditLog.Tests/TestResults/meaningful-bll-coverage-20261201-2120/67e26600-a908-4071-9647-44c3f9ea8332/coverage.cobertura.xml)
- The earlier migration run and retry remain available in their respective
  TRX files under
  [TestResults](../AuditLog.Tests/AuditLog.Tests/TestResults/).
- SQL integration implementation and test methods: [SqlServerApiIntegrationTests.cs](../AuditLog.Tests/AuditLog.Tests/SqlServerApiIntegrationTests.cs)

Cobertura reports assembly-level line/branch coverage only; these figures do
not prove coverage of an individual requirement. The coverage figures below
come from the historical 222-test run, not the latest source revision.
The requirement rows list tests present in the current source; the historical
run predates some current SQL integration cases. Historical pass labels apply
only to tests that were present in that run. The latest SQL TRX confirms all
19 current SQL integration cases passed; the full-suite result is reported
without a corresponding fresh TRX artifact.

| Assembly | Line | Branch |
|---|---:|---:|
| All instrumented assemblies | 79.40% (2,382/3,000) | 61.78% (498/806) |
| API | 64.83% | 39.36% |
| BLL | 97.09% | 95.65% |
| DAL | 92.02% | 82.22% |

## Traceability

| ID | Requirement and component | Existing tests (class and exact method) | Historical 222-test run | Relevant coverage evidence (line/branch) | Requirement status |
|---|---|---|---|---|---|
| AUTH-01 | Local JWT issuance, credential validation, token validation; `/auth/token` and protected endpoints | [JwtAuthorizationTests.cs](../AuditLog.Tests/AuditLog.Tests/JwtAuthorizationTests.cs): `ValidCredentialsForEachConfiguredDemoUser_IssueConfiguredToken`, `IncorrectAdministratorPassword_ReturnsUnauthorized`, `MissingTokenCredentials_ReturnBadRequestWithoutToken`, `AuditWriterCredentialsCannotGenerateAdministratorToken`, `EmptyPassword_IsRejected`, `UnknownUsername_ReturnsUnauthorized`, `RequestingAdministratorPermissions_DoesNotGrantThem`, `InjectingAnotherAccountId_DoesNotChangeConfiguredAssignment`, `DemoAuthentication_IsDisabledOutsideDevelopmentAndTest`, `ExpiredToken_ReturnsUnauthorized`, `MalformedBearerToken_ReturnsUnauthorizedWithoutData`, `WrongAudience_ReturnsUnauthorized`, `WrongIssuer_ReturnsUnauthorized`, `InvalidSignature_ReturnsUnauthorized`, `AnonymousProtectedEndpoints_ReturnUnauthorizedWithoutData`; [SqlServerApiIntegrationTests.cs](../AuditLog.Tests/AuditLog.Tests/SqlServerApiIntegrationTests.cs): `EveryApiEndpoint_RejectsMissingAndInvalidTokens` | Passed in full run | API assembly: 64.83% / 39.36% | **Covered** for configured local demo JWT; production identity-provider integration is outside this implementation and unverified. |
| AUTH-02 | Permission policies, account ownership/BOLA/IDOR, explicit administrator rule; audit, export, redaction, retention endpoints | [JwtAuthorizationTests.cs](../AuditLog.Tests/AuditLog.Tests/JwtAuthorizationTests.cs): `EventById_DoesNotReturnAnotherAccountsEvent`, `CollectionQuery_CannotChangeAccountThroughQueryParameter`, `ExportFormats_OnlyIncludeTheClaimedAccountsRecords`, `EventCreation_UsesClaimedAccountAndRejectsAnotherAccount`, `Redaction_CannotAccessAnotherAccountsEventAndUsesJwtActor`, `Retention_UsesClaimedAccountAndRejectsAccountOverride`, `Administrator_CanSelectOtherAccountOnlyWithManagePermission`; [SqlServerApiIntegrationTests.cs](../AuditLog.Tests/AuditLog.Tests/SqlServerApiIntegrationTests.cs): `AccountAuthorization_ScopesReadsExportsAndRedactionInSqlServer`, `RetentionEndpoint_ArchivesOnlyTheClaimedAccountForNonAdmin` | Passed in full run | API 64.83% / 39.36%; DAL 92.02% / 82.22% | **Covered** for JWT `accountId` ownership and configured administrator permission. Production account-directory mapping is not tested. |
| EVENT-01 | Event creation, retrieval, collection filtering, idempotency; `/api/audit-events` | [ApiControllerTests.cs](../AuditLog.Tests/AuditLog.Tests/ApiControllerTests.cs): `Create_ReturnsCreatedAndForwardsEvent`, `GetById_ReturnsRedactedEventAndHashes`, `Query_ReturnsPageWithMappedEvents`; [AuditEventQueryServiceTests.cs](../AuditLog.Tests/AuditLog.Tests/AuditEventQueryServiceTests.cs): `QueryAsync_ForwardsAccountActionSearchAndSorting`; [SqlServerApiIntegrationTests.cs](../AuditLog.Tests/AuditLog.Tests/SqlServerApiIntegrationTests.cs): `CreateReadAndFilterEvents_PersistThroughSqlServer`, `CreateEventWithIdempotencyKey_ReplaysOriginalAuditEvent` | Passed in full run | API 64.83% / 39.36%; BLL 97.09% / 95.65%; DAL 92.02% / 82.22% | **Covered**, including SQL persistence and idempotent replay/conflict behavior. |
| EXPORT-01 | JSON, CSV, bundle exports and account scoping; `/api/audit-export/*` | [AuditScenarioBServiceTests.cs](../AuditLog.Tests/AuditLog.Tests/AuditScenarioBServiceTests.cs): `ExportJsonAsync_DoesNotInventHashForLegacyRedaction`, `ExportJsonAsync_PreservesStoredRedactionHash`, `ExportJsonAsync_ForwardsAccountScopeToRepository`, `ExportCsvAsync_EscapesFieldsAndIncludesHeaders`, `ExportBundleAsync_IncludesFilteredEventsAndChainProof`; [SqlServerApiIntegrationTests.cs](../AuditLog.Tests/AuditLog.Tests/SqlServerApiIntegrationTests.cs): `ExportEndpoints_ReturnFilteredDataAndVerifiableChainProof`, `AccountAuthorization_ScopesReadsExportsAndRedactionInSqlServer` | Passed in full run | API 64.83% / 39.36%; BLL 97.09% / 95.65%; DAL 92.02% / 82.22% | **Covered** for account/filter-scoped event data and independently recomputed global-chain proof metadata. The SQL test also confirms unrelated records do not enter exported payload collections, while the proof spans the global chain prefix through the latest match. Legacy redaction hashes are not synthesized. The proof is not digitally signed or externally anchored. |
| REDACT-RET-01 | Redaction and retention behavior, ownership, and persistence | [AuditScenarioBServiceTests.cs](../AuditLog.Tests/AuditLog.Tests/AuditScenarioBServiceTests.cs): `ApplyRedactionAsync_RemovesSelectedValueAndReturnsReplacement`, `ArchiveExpiredEventsAsync_UsesConfiguredRetentionWindow`, `ArchiveExpiredEventsAsync_ForwardsAccountScope`; [SqlServerApiIntegrationTests.cs](../AuditLog.Tests/AuditLog.Tests/SqlServerApiIntegrationTests.cs): `RedactionEndpoint_OverwritesStoredPayloadAndRetainsChainValidity`, `RetentionEndpoint_ArchivesOnlyExpiredEventsAndIsIdempotent`, `RetentionEndpoint_ArchivesOnlyTheClaimedAccountForNonAdmin` | Passed in full run | BLL 97.09% / 95.65%; DAL 92.02% / 82.22% | **Covered** for exercised service and SQL paths. |
| INTEGRITY-01 | Hash-chain verification and tamper detection, including redacted content | [AuditIntegrityServiceTests.cs](../AuditLog.Tests/AuditLog.Tests/AuditIntegrityServiceTests.cs): `VerifyAsync_AcceptsIntactChain`, `VerifyAsync_ReportsFirstRecordWithChangedPayload`, `VerifyAsync_ReportsPreviousHashMismatch`, `VerifyAsync_ReportsRecordHashMismatch`, `VerifyAsync_AcceptsRedactedPayloadWithOriginalChainHash`, `VerifyAsync_DetectsChangedRedactedPayload`, `VerifyAsync_DetectsRedactionTablePayloadTampering`, `VerifyAsync_ReportsLegacyRedactionAsUnverified`, `VerifyAsync_ReportsPartiallyVerifiedRedactions`, `VerifyAsync_DetectsChangedLegacyEventPayload`, `VerifyAsync_ReportsMalformedRedactionJsonAsInvalid`; [SqlServerApiIntegrationTests.cs](../AuditLog.Tests/AuditLog.Tests/SqlServerApiIntegrationTests.cs): `BothIntegrityRoutes_VerifySqlServerChain`, `IntegrityEndpoint_DetectsSqlServerPayloadTampering`, `IntegrityEndpoint_DetectsTamperingWithRedactedSqlPayload`, `IntegrityEndpoint_IdentifiesLegacyRedactionAsUnverified` | Passed in full run | API 64.83% / 39.36%; BLL 97.09% / 95.65%; DAL 92.02% / 82.22% | **Partially Covered**: current redaction hashes and table-payload tampering are checked; pre-004 redacted content remains explicitly unverified because no historical hash exists. |
| COMPLY-01 | Account-scoped compliance reporting, date filtering, pagination | [ComplianceReportServiceTests.cs](../AuditLog.Tests/AuditLog.Tests/ComplianceReportServiceTests.cs): `GetAccountAccessReportAsync_FiltersByAccountAndMapsResults`, `GetAccountAccessReportAsync_MapsEmptyPageAndNormalizesDateBounds`; [ApiControllerTests.cs](../AuditLog.Tests/AuditLog.Tests/ApiControllerTests.cs): `GetAccountAccessReport_ReturnsReport`; [SqlServerApiIntegrationTests.cs](../AuditLog.Tests/AuditLog.Tests/SqlServerApiIntegrationTests.cs): `ComplianceReport_FiltersAccountDateRangeAndPagination` | Passed in full run | API 64.83% / 39.36%; BLL 97.09% / 95.65%; DAL 92.02% / 82.22% | **Covered** for tested SQL-backed report filters and paging. |
| DB-01 | SQL persistence and schema migrations | [SqlServerApiIntegrationTests.cs](../AuditLog.Tests/AuditLog.Tests/SqlServerApiIntegrationTests.cs): `CreateReadAndFilterEvents_PersistThroughSqlServer`, `OwnershipMigration_IsIdempotentAndBackfillsOnlyDefinitiveOwnership`, `OwnershipMigration_UpgradesHistoricalDatabaseWithoutLosingEvents`; fixture applies `001`, `002`, `003`, `004`, `006`, `007`, and `008` to disposable databases | Passed in full run; historical upgrade test passed | DAL 92.02% / 82.22% | **Partially Covered**: the new test upgrades a synthetic populated schema through `007` to `008` and verifies preservation, definitive ownership backfill, and account-scoped reads. The assignment explicitly requires the ownership schema migration; this historical-upgrade regression is additional quality assurance. It does not establish compatibility with production snapshots or other schema frontiers. |
| TEST-01 | Unit/integration suite execution and coverage evidence | [SqlServerApiIntegrationTests.cs](../AuditLog.Tests/AuditLog.Tests/SqlServerApiIntegrationTests.cs) (19 SQL integration methods); latest and historical runs linked above | Historical: 222/222, SQL 16/16. Latest reported full suite: 226/226; latest SQL TRX: 19/19 | Historical overall: 79.40% / 61.78% | **Covered for the reported run outcome**: automated suite and SQL execution passed; the full-suite TRX artifact is not present for independent result-file verification. Coverage figures remain historical. |
| EVID-01 | Owner attestation and AI-use evidence | No automated test applies. Documentary evidence: [ATTESTATION.md](../ATTESTATION.md) and [AI-Usage-Log.md](AI-Usage-Log.md) | Documentation review; owner approval still pending | Not applicable | **Partially Covered**: the AI log records available evidence; the attestation still requires owner review/confirmation for the current revision. |

## Remaining gaps

- The migration test uses synthetic rows in a disposable database; it does
  not verify an actual historical production snapshot or upgrade paths from
  other schema frontiers. The concurrent-writer regression passed in the
  latest SQL run, but production-scale concurrency has not been validated.
  Production identity-provider integration and production account-directory
  mapping are also unverified.
- Legacy redaction content without a stored hash is intentionally reported as
  unverified; integrity of that historical redacted representation cannot be
  established from current database evidence.
- The AI usage log and attestation record the latest results. The attestation
  remains subject to project-owner review and confirmation.
- Coverage figures are assembly aggregates. They should not be interpreted as
  per-requirement proof or as validation of untested edge cases.
