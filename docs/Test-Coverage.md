# Test Execution and Coverage

## Latest automated test results

The fresh 2026-12-03 Release run at implementation revision
`0167dc231a2870ab4a20e671bd1dec87c8384c18` used SQL Server integration
enabled and produced:

| Run | Total | Passed | Failed | Skipped | Duration | Build |
|---|---:|---:|---:|---:|---:|---|
| Full Release suite with SQL Server integration | 226 | 226 | 0 | 0 | 4 seconds | Succeeded |

The TRX is
[full-suite-final-with-sql-coverage.trx](../TestResults/final-evidence-coverage-20261203/full-suite-final-with-sql-coverage.trx);
it confirms 226 passed, 0 failed, 0 skipped, and 226 executed. The Cobertura
report is
[coverage.cobertura.xml](../TestResults/final-evidence-coverage-20261203/bdd1525c-b17d-430b-a4fd-a30df99f8816/coverage.cobertura.xml).

Fresh aggregate and assembly coverage:

| Assembly | Line coverage | Branch coverage |
|---|---:|---:|
| All instrumented assemblies | 84.34% (2,172 / 2,575) | 62.34% (510 / 818) |
| AuditLog.API | 73.40% | 40.66% |
| AuditLog.BLL | 97.82% | 95.65% |
| AuditLog.DAL | 92.67% | 82.06% |

These figures apply to the fresh 2026-12-03 run and do not establish
production readiness. The earlier 2026-12-02 19/19 SQL and 226/226 full-suite
results, including their 5.3-second and 8.0-second durations, remain historical
evidence. No tests or coverage collection are claimed for this documentation
update.

Earlier failed runs remain useful development evidence. The 2026-12-01
full-suite TRX recorded **207 passed, 19 failed, 0 skipped**:
[full-suite-after.trx](../AuditLog.Tests/AuditLog.Tests/TestResults/integrity-scan-final/full-suite-after.trx).
Its SQL failures occurred during LocalDB fixture startup. Earlier SQL-only
TRXs also recorded connection or database-creation timeouts; the
[recovery attempt](../AuditLog.Tests/AuditLog.Tests/TestResults/sql-integration-recovery-20261201/sql-integration-recovery.trx)
failed all 19 cases at `CREATE DATABASE`.

LocalDB's error log from those attempts recorded buffer allocation failures
and SQL errors 701/802, consistent with resource exhaustion. Later read-only
checks connected to `master`, and the 2026-12-02 SQL integration run passed
after LocalDB recovered. No specific recovery action is attributed here.

The earlier Copilot-controlled 222/222 full-suite run, including 16 SQL
tests, remains historical evidence and is described below.

## Historical successful test and coverage run

The earlier Copilot-controlled run on 2026-12-01 passed **222/222**, including
**16 SQL Server integration tests**. This remains historical evidence and is
superseded by the latest passing results above. The subsequent failed run is
retained below as historical development evidence:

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
The historical 16/16 and 19/19 runs used the opt-in
configuration against disposable LocalDB databases. No production database
was used.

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

The 2026-12-02 SQL run passed against the fixture's disposable LocalDB database.
Earlier failed attempts were associated with LocalDB resource exhaustion and
occurred during connection or database setup. These runs do not represent a
migration against an application, shared-development, or production database.

## Latest collected coverage (historical)

The report below was collected during the historical successful 222-test
full-suite run, including 16 SQL Server integration tests. It is retained as
historical evidence; fresh 84.34%/62.34% coverage appears in the current
results above.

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
- The concurrent-writer regression test passed in the latest SQL integration
  run; this does not establish production-scale performance or availability.
- Legacy redaction content with a null stored hash remains readable but cannot
  be independently verified; no historical hashes are inferred or backfilled.
- The export proof is recomputed in tests, but bundles are not digitally
  signed or externally anchored. Exported event data is account- and
  filter-scoped, while the proof is a hash/ID-only global chain prefix through
  the latest matching event. Unrelated or cross-account records may contribute
  hash/ID metadata to that prefix, but no unrelated payloads are included.
- Shared claim-based account assignment does not provide a production
  database-backed account lookup or external identity-provider validation.
