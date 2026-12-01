# Test Execution and Coverage

## Latest automated test run

The latest Copilot-controlled full-suite run was performed on 2026-12-01 with
SQL Server integration enabled:

- Target framework: .NET 10
- Total: **226**
- Passed: **207**
- Failed: **19**
- Skipped: **0**
- Duration: **31.55 seconds**
- TRX: [full-suite-after.trx](../AuditLog.Tests/AuditLog.Tests/TestResults/integrity-scan-final/full-suite-after.trx)

All 19 SQL Server integration cases failed during LocalDB connection or
fixture/database setup. They did not reach their test assertions. The build
completed, and the 207 non-SQL tests passed. The full suite is therefore not a
passing validation.

The separate SQL integration filter recorded **0 passed, 19 failed, 0
skipped** in [sql-integration-after.trx](../AuditLog.Tests/AuditLog.Tests/TestResults/integrity-scan-final/sql-integration-after.trx).
The targeted concurrent-writer test also failed before executing its body
during fixture setup; see
[concurrent-writers-post-full-retry.trx](../AuditLog.Tests/AuditLog.Tests/TestResults/integrity-scan-final/concurrent-writers-post-full-retry.trx).
Focused `AuditIntegrityServiceTests` passed **15/15** in
[integrity-service-focused.trx](../AuditLog.Tests/AuditLog.Tests/TestResults/integrity-scan-final/integrity-service-focused.trx).

LocalDB diagnostics during these attempts reported a buffer-pool memory error,
slow database recovery, and login/database-creation timeouts. These failures
are recorded as test-environment setup failures, not successful SQL
application-level validation.

## Historical successful test and coverage run

The earlier Copilot-controlled run on 2026-12-01 passed **222/222**, including
**16 SQL Server integration tests**. This is historical evidence and does not
supersede the later failed run:

- TRX: [full-suite.trx](../AuditLog.Tests/AuditLog.Tests/TestResults/meaningful-bll-coverage-20261201-2120/full-suite.trx)
- Cobertura: [coverage.cobertura.xml](../AuditLog.Tests/AuditLog.Tests/TestResults/meaningful-bll-coverage-20261201-2120/67e26600-a908-4071-9647-44c3f9ea8332/coverage.cobertura.xml)

The developer also reported earlier manual validation against a target SQL
Server. No command output or result artifact was supplied for those checks;
they are distinguished from the Copilot-controlled test runs in
[AI-Usage-Log.md](AI-Usage-Log.md).

The integration tests use a real SQL Server database. The fixture creates a
uniquely named disposable database (`AuditLogIntegration_<id>`), applies
scripts `001`, `002`, `003`, `004`, `006`, `007`, and `008`, runs the tests,
and drops the database afterward when fixture cleanup completes.
The historical ownership migration test also creates and drops its own
disposable `AuditLogUpgrade_<id>` database. It applies scripts through `007`,
inserts three synthetic pre-008 audit records, applies `008`, and verifies
record preservation, ownership backfill, and account-scoped reads.
The admin connection's initial catalog is `master` only so the fixture can
create and drop databases. Tests do not run against `master` or the
application's `AuditLogDB` database.

The admin connection string must connect to `master` on a dedicated test SQL
Server instance and have permission to create and drop databases. For Windows
LocalDB:

```powershell
$env:AUDITLOG_RUN_SQLSERVER_INTEGRATION_TESTS = "true"
$env:AUDITLOG_SQLSERVER_ADMIN_CONNECTION_STRING = "Server=(localdb)\MSSQLLocalDB;Database=master;Trusted_Connection=True;TrustServerCertificate=True;Encrypt=False"
dotnet test AuditLog.Tests\AuditLog.Tests\AuditLog.Tests.csproj
```

Both variables are required to run the SQL Server integration tests. Do not
point the admin connection at a production or shared development instance.
The historical 16/16 run used the opt-in configuration against disposable
LocalDB databases. The latest run did not complete fixture setup; no production
database was used.

To run only the SQL Server integration tests, use the same environment
variables and add:

```powershell
dotnet test AuditLog.Tests\AuditLog.Tests\AuditLog.Tests.csproj --filter Category=SqlServerIntegration
```

## SQL Server integration coverage

The [integration test suite](../AuditLog.Tests/AuditLog.Tests/SqlServerApiIntegrationTests.cs)
uses the real API and SQL repositories. It covers:

- Missing and invalid JWTs across the protected controller route/method
  combinations, including the database health endpoint.
- Database health success without authentication.
- Event insertion, retrieval, filtered querying, and SQL-backed pagination.
- Both integrity verification routes and direct database payload tampering.
- Redaction-table payload tampering and explicit unverified status for legacy
  redactions with a null content hash.
- Retention updates, preservation of current records, and repeat-run
  idempotency.
- Redaction preview/application, persisted payload replacement and hash
  metadata, duplicate rejection, and integrity verification of redacted data.
- Filtered JSON/CSV/bundle exports and independent recomputation of the bundle
  hash-only chain proof.
- Account-scoped compliance reporting with SQL-backed date filtering and
  pagination.
- Migration `008` from a synthetic populated schema through `007`, including
  definitive `ACCOUNT` ownership backfill, preservation of event IDs/payloads/
  hashes, and denial of account-scoped reads for unassigned events.

The latest SQL run targeted disposable LocalDB databases, but failed during
connection/fixture setup before the test bodies executed. Earlier successful
SQL tests also used disposable LocalDB databases. Neither run represents a
migration against an application, shared-development, or production database.

## Latest collected coverage (historical)

The report below was collected during the historical successful 222-test
full-suite run, including 16 SQL Server integration tests. No coverage report
was collected during the later 226-test run or after the subsequent integrity
streaming change.

| Assembly | Line coverage | Branch coverage |
|---|---:|---:|
| All instrumented assemblies | 79.40% (2,382 / 3,000) | 61.78% (498 / 806) |
| AuditLog.API | 64.83% | 39.36% |
| AuditLog.BLL | 97.09% | 95.65% |
| AuditLog.DAL | 92.02% | 82.22% |

Coverage command:

```powershell
dotnet test AuditLog.Tests\AuditLog.Tests\AuditLog.Tests.csproj --collect:"XPlat Code Coverage"
```

The API assembly total includes source-generated OpenAPI and application
startup/registration code. These are assembly-level figures, not
requirement-specific coverage percentages.

## Remaining limitations

- The migration test covers a synthetic populated pre-008 schema, not a
  historical production database snapshot. Upgrade paths from other schema
  frontiers are not verified.
- The concurrent-writer regression test is present, but the latest SQL run
  failed during fixture setup before it could execute.
- Legacy redaction content with a null stored hash remains readable but cannot
  be independently verified; no historical hashes are inferred or backfilled.
- The export proof is recomputed in tests, but bundles are not digitally
  signed or externally anchored.
- Shared claim-based account assignment does not provide a production
  database-backed account lookup or external identity-provider validation.
