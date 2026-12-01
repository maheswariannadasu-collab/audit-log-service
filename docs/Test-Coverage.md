# Test Execution and Coverage

## Latest verified test run

- Run: 2026-12-01
- Target framework: .NET 10
- Discovered: **214**
- Passed: **214**
- Failed: **0**
- Skipped: **0**
- SQL Server integration tests: **14 passed, 0 failed, 0 skipped**.
- Full-suite TRX: [AuditLog.Tests-20261201-traceability.trx](../AuditLog.Tests/AuditLog.Tests/TestResults/AuditLog.Tests-20261201-traceability.trx)
- Cobertura report: [coverage.cobertura.xml](../AuditLog.Tests/AuditLog.Tests/TestResults/479ad7af-1833-4e9d-8fd0-5557e5e32bc7/coverage.cobertura.xml)

The integration tests use a real SQL Server database. The fixture creates a
uniquely named disposable database (`AuditLogIntegration_<id>`), applies
scripts `001`, `002`, `003`, `004`, `006`, `007`, and `008`, runs the tests,
and drops the database afterward.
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
The latest full-suite run used the opt-in configuration; all 14 SQL integration
tests passed.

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
- Retention updates, preservation of current records, and repeat-run
  idempotency.
- Redaction preview/application, persisted payload replacement and hash
  metadata, duplicate rejection, and integrity verification of redacted data.
- Filtered JSON/CSV/bundle exports and independent recomputation of the bundle
  hash-only chain proof.
- Account-scoped compliance reporting with SQL-backed date filtering and
  pagination.

The engineer previously confirmed migrations `001`–`004` are applied to the
target database and that Scenarios A, B, and C, JWT access, retention,
redaction, export, and database tampering detection have been validated
against SQL Server. This is recorded as engineer-confirmed validation; no
separate target-database run log was supplied for migrations `006` or `007`
or for the latest filtering/validation implementation.

## Latest coverage collection

The fresh report was collected during the 214-test run, including the SQL
Server integration tests.

| Assembly | Line coverage | Branch coverage |
|---|---:|---:|
| All instrumented assemblies | 79.26% (2,278 / 2,874) | 59.60% (447 / 750) |
| AuditLog.API | 64.69% | 39.04% |
| AuditLog.BLL | 99.71% | 97.01% |
| AuditLog.DAL | 91.98% | 82.02% |

Coverage command:

```powershell
dotnet test AuditLog.Tests\AuditLog.Tests\AuditLog.Tests.csproj --collect:"XPlat Code Coverage"
```

The API assembly total includes source-generated OpenAPI and application
startup/registration code. These are assembly-level figures, not
requirement-specific coverage percentages.

## Remaining limitations

- The integration suite does not stress concurrent database writers or test a
  migration upgrade against a historical production database.
- The export proof is recomputed in tests, but bundles are not digitally
  signed or externally anchored.
- Shared claim-based account assignment does not provide a production
  database-backed account lookup or external identity-provider validation.
