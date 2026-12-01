# Test Execution and Coverage

## Latest verified test run

- Run: 2026-12-01
- Target framework: .NET 10
- Discovered: **222**
- Passed: **222**
- Failed: **0**
- Skipped: **0**
- SQL Server integration tests: **16 passed, 0 failed, 0 skipped**.
- Full-suite TRX: [full-suite.trx](../AuditLog.Tests/AuditLog.Tests/TestResults/meaningful-bll-coverage-20261201-2120/full-suite.trx)
- Cobertura report: [coverage.cobertura.xml](../AuditLog.Tests/AuditLog.Tests/TestResults/meaningful-bll-coverage-20261201-2120/67e26600-a908-4071-9647-44c3f9ea8332/coverage.cobertura.xml)

The previous full-suite attempt passed 214 tests and failed one SQL integration
test on a SQL command timeout (`SqlException`, error -2) while creating an
event in `AccountAuthorization_ScopesReadsExportsAndRedactionInSqlServer`.
That run is preserved in
[AuditLog.Tests-20261201-historical-migration-full.trx](../AuditLog.Tests/AuditLog.Tests/TestResults/20261201-historical-migration-full/AuditLog.Tests-20261201-historical-migration-full.trx).
The current 222/222 full-suite run, including all 16 SQL Server integration
tests, is recorded in the TRX linked above.

The integration tests use a real SQL Server database. The fixture creates a
uniquely named disposable database (`AuditLogIntegration_<id>`), applies
scripts `001`, `002`, `003`, `004`, `006`, `007`, and `008`, runs the tests,
and drops the database afterward.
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
The latest full-suite run used the opt-in configuration against LocalDB; all
16 SQL integration tests passed. No production database was used.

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

The latest SQL validation is against disposable LocalDB databases. It does not
represent a migration run against an application, shared-development, or
production database.

## Latest coverage collection

The fresh report was collected during the successful 222-test full-suite run,
including all 16 SQL Server integration tests.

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

- The new migration test covers a synthetic populated pre-008 schema, not a
  historical production database snapshot. Upgrade paths from other schema
  frontiers are not verified; concurrent database writers are not stress-tested.
- Legacy redaction content with a null stored hash remains readable but cannot
  be independently verified; no historical hashes are inferred or backfilled.
- The export proof is recomputed in tests, but bundles are not digitally
  signed or externally anchored.
- Shared claim-based account assignment does not provide a production
  database-backed account lookup or external identity-provider validation.
