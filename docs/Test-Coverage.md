# Test Execution and Coverage

## Latest verified test run

- Run: 2026-12-01
- Target framework: .NET 10
- Discovered: **214**
- Passed: **200**
- Failed: **0**
- Skipped: **14**
- All 14 skipped tests require SQL Server integration configuration. The
  required SQL Server instance was unavailable, so SQL integration tests remain
  unverified; no SQL integration results are claimed.
- Full-suite TRX: [AuditLog.Tests-Coverage-20261201-final2.trx](../TestResults/AuditLog.Tests-Coverage-20261201-final2.trx)
- Cobertura report: [coverage.cobertura.xml](../TestResults/3546ed5d-179a-4d26-b1ed-5e7a2f7ff4d1/coverage.cobertura.xml)

The integration tests use a real SQL Server database. The fixture creates a
uniquely named disposable database (`AuditLogIntegration_<id>`), applies
database scripts `001`–`008`, runs the tests, and drops the database afterward.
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

The report includes the 200 tests that executed; SQL-backed tests were skipped.
Repository SQL query, mapping, and mutation paths therefore remain largely
uncovered.

| Assembly | Line coverage | Branch coverage |
|---|---:|---:|
| All instrumented assemblies | 58.35% (1,677 / 2,874) | 38.53% (289 / 750) |
| AuditLog.API | 62.36% | 36.30% |
| AuditLog.BLL | 98.30% | 95.52% |
| AuditLog.DAL | 3.04% | 1.12% |

Coverage command:

```powershell
dotnet test AuditLog.Tests\AuditLog.Tests\AuditLog.Tests.csproj --collect:"XPlat Code Coverage"
```

The API assembly total includes source-generated OpenAPI and application
startup/registration code. SQL-backed repository behavior requires the
configured SQL Server integration suite to execute before its DAL coverage can
be measured meaningfully.

## Remaining limitations

- The integration suite does not stress concurrent database writers.
- The database health endpoint's unavailable-database response is covered by
  the existing request tests; the healthy SQL Server response is covered by
  the integration suite.
- The export proof is recomputed in tests, but bundles are not digitally
  signed or externally anchored.
- Shared claim-based account assignment does not provide a production
  database-backed account lookup or external identity-provider validation.
