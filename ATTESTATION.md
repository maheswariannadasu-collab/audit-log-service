# AI Assistance and Project Attestation

## Repository and revision information

- **Repository name:** audit-log-service
- **Repository URL:** https://github.com/maheswariannadasu-collab/audit-log-service
- **Current branch:** `main`
- **Implementation and test evidence revision:** `1a1bfffc6842f00bb2e331fb0633216cb68c2435`
- **Current documentation revision:** `d2e0a81dc50eeb925d2301e4b1a00fe4c81db6d8`
- **Fresh test and coverage revision:** `0167dc231a2870ab4a20e671bd1dec87c8384c18`
- **Final attestation revision:** Pending documentation commit
- **Archive SHA-256 digest:** Not applicable; no archive is supplied for this
  task.

The repository name and URL are recorded from Git remote information.
Commit `1a1bfffc6842f00bb2e331fb0633216cb68c2435` is the implementation and
test-evidence revision. Commit `d2e0a81dc50eeb925d2301e4b1a00fe4c81db6d8`
is a documentation-only revision that clarifies export-chain proof scope and
limitations.

## Candidate and assignment details

- **Full name:** Annadasu Umamaheswari
- **Email address:** [maheswari.annadasu@gmail.com](mailto:maheswari.annadasu@gmail.com)
- **Assignment title:** Build an AI-Assisted Software Engineering System — Audit Log Service
- **Project start date:** 25-11-2026
- **Actual submission date:** 03-12-2026

This revision refreshes implementation and validation evidence from repository
source, Git history, TRX results, and Cobertura. It was prepared with AI
assistance. The project-owner attestation below records owner review status;
the historical owner signature is unchanged and does not attest to this
revision.

## AI assistance disclosure

AI assistance supported requirement analysis, implementation, focused tests,
and project documentation for Scenarios A, B, and C. The latest recorded
AI-assisted changes include local JWT/account-ownership hardening, integration
test corrections, and requirement-to-test traceability; see
[AI-Usage-Log.md](docs/AI-Usage-Log.md) for commit-based attribution.
This document uses repository evidence and does not claim that AI independently
approved the implementation. The project owner remains responsible for
reviewing the code and deciding whether it is ready for submission or
deployment.

## Required individual-work attestation

“I, Annadasu Umamaheswari, attest that this submission is my own individual work, completed on my own machine and accounts, and that it honestly reflects my development process and use of AI.”

## Scenario implementation and test evidence

| Scenario | Implemented scope | Test evidence | Current validation status |
|---|---|---|---|
| A – Core audit logging | Event creation and retrieval/query; JWT actor attribution; SQL filtering/sorting/pagination; idempotent writes; hash-chain creation and verification. | [AuditEventWriterServiceTests.cs](AuditLog.Tests/AuditLog.Tests/AuditEventWriterServiceTests.cs), [AuditEventQueryServiceTests.cs](AuditLog.Tests/AuditLog.Tests/AuditEventQueryServiceTests.cs), [AuditHashingServiceTests.cs](AuditLog.Tests/AuditLog.Tests/AuditHashingServiceTests.cs), [AuditIntegrityServiceTests.cs](AuditLog.Tests/AuditLog.Tests/AuditIntegrityServiceTests.cs), JWT/controller tests, and [SQL Server integration tests](AuditLog.Tests/AuditLog.Tests/SqlServerApiIntegrationTests.cs). See [Scenario A](docs/Scenario-A.md). | Fresh SQL-enabled Release run: 226/226 passed. |
| B – Retention, redaction, and export | Configurable archival, payload redaction with a redacted-content hash, JSON/CSV export, and filtered export bundles with chain proof. | [AuditScenarioBServiceTests.cs](AuditLog.Tests/AuditLog.Tests/AuditScenarioBServiceTests.cs), controller/authorization tests, and [SQL Server integration tests](AuditLog.Tests/AuditLog.Tests/SqlServerApiIntegrationTests.cs). See [Scenario B](docs/Scenario-B.md). | Fresh SQL-enabled Release run: 226/226 passed. Redaction does not erase historical backup/log copies; bundles are not signed or externally anchored. |
| C – Compliance reporting | Account-scoped, date-filterable, paginated access reports using the redaction-aware query path. | [ComplianceReportServiceTests.cs](AuditLog.Tests/AuditLog.Tests/ComplianceReportServiceTests.cs), JWT/controller tests, and [SQL Server integration tests](AuditLog.Tests/AuditLog.Tests/SqlServerApiIntegrationTests.cs). See [Scenario C](docs/Scenario-C.md). | Fresh SQL-enabled Release run: 226/226 passed. Production identity-provider integration and database-backed account assignment remain pending. |

The scenarios use local JWT Bearer authentication and permission claims. Account
assignment comes from the JWT `accountId` claim for this assignment. A production
identity provider and database-backed account mapping remain pending.

The API includes fixed-window rate limiting, DataAnnotations validation, and
global ProblemDetails responses for common validation and server statuses.
`/health` is public and is not rate limited; `/health/database` performs the
existing SQL `SELECT 1` check.

## Verified test and coverage evidence

The fresh Release full-suite run at implementation revision
`0167dc231a2870ab4a20e671bd1dec87c8384c18` reports **226 passed, 0 failed,
and 0 skipped** in **4 seconds**, with SQL Server integration enabled and
included. Its TRX is
[full-suite-final-with-sql-coverage.trx](TestResults/final-evidence-coverage-20261203/full-suite-final-with-sql-coverage.trx).

Fresh coverage from that run reports **84.34% line coverage** (2,172 / 2,575)
and **62.34% branch coverage** (510 / 818). Assembly figures are **API 73.40%
line / 40.66% branch**, **BLL 97.82% / 95.65%**, and **DAL 92.67% / 82.06%**.
The Cobertura artifact is
[coverage.cobertura.xml](TestResults/final-evidence-coverage-20261203/bdd1525c-b17d-430b-a4fd-a30df99f8816/coverage.cobertura.xml).

The earlier results supplied for 2026-12-02 remain historical evidence:
**226 passed, 0 failed, 0 skipped** in 8.0 seconds for the full suite, and
**19 passed, 0 failed, 0 skipped** in 5.3 seconds for SQL integration.
The historical SQL result is corroborated by
[sql-integration-final.trx](AuditLog.Tests/AuditLog.Tests/TestResults/sql-integration-final/sql-integration-final.trx).
See [Test-Coverage.md](docs/Test-Coverage.md). Earlier LocalDB failures
associated with resource exhaustion, including SQL errors 701/802, are
historical development evidence.

An earlier Copilot-controlled run passed **222/222**, including 16 SQL Server
integration tests. It is historical evidence, not the latest validation. The
coverage report below is from that earlier run; no coverage report was
collected during the latest full run or after the subsequent integrity
streaming change.

The historical [Cobertura report](AuditLog.Tests/AuditLog.Tests/TestResults/479ad7af-1833-4e9d-8fd0-5557e5e32bc7/coverage.cobertura.xml)
contains these aggregate figures:

| Assembly | Line coverage | Branch coverage |
|---|---:|---:|
| All instrumented assemblies | 79.26% (2,278 / 2,874) | 59.60% (447 / 750) |
| AuditLog.API | 64.69% | 39.04% |
| AuditLog.BLL | 99.71% | 97.01% |
| AuditLog.DAL | 91.98% | 82.02% |

These are assembly-level measures, not proof that every assignment requirement
or edge case is satisfied. The API figure includes source-generated OpenAPI
and application startup code. The run summaries and requirement mapping are
available in [Test-Coverage.md](docs/Test-Coverage.md) and
[Requirement-Test-Traceability.md](docs/Requirement-Test-Traceability.md).

## Remaining validation

- The concurrent-writer regression test passed in the fresh SQL-enabled
  Release run. Production-scale concurrency and availability remain unverified.
- Migration upgrades against historical production database snapshots.
- Production identity-provider integration and database-backed account
  authorization; the local implementation uses claim-based account assignment.
- Production deployment and operational validation.

## Engineering verification

- **Full Release suite with SQL integration:** 226/226 passed, 0 failed, 0 skipped, in 4 seconds.
- **Historical SQL integration run:** 19/19 passed in 5.3 seconds; retained separately from the fresh run.
- **Build status:** The recorded test evidence reports a successful build.
- **SQL evidence:** [sql-integration-final.trx](AuditLog.Tests/AuditLog.Tests/TestResults/sql-integration-final/sql-integration-final.trx) confirms 19/19 passing SQL integration tests.
- **Historical coverage:** Aggregate and assembly coverage figures in this attestation are from an earlier run and are not evidence of the latest test run or production readiness.

Engineering verification establishes only the recorded implementation and test results. It does not establish project-owner review, approval, or acceptance of a revision.

## Project-owner attestation

- **Project owner:** Annadasu Umamaheswari
- **Email address:** [maheswari.annadasu@gmail.com](mailto:maheswari.annadasu@gmail.com)
- **Review status:** Reviewed and approved by project owner for implementation revision `1a1bfffc6842f00bb2e331fb0633216cb68c2435` and current documentation revision `d2e0a81dc50eeb925d2301e4b1a00fe4c81db6d8`.
- **Review date:** 03-12-2026
- **Owner signature:** Umamaheswari A


## Historical project-owner confirmation

The historical confirmation below predates the current documentation and submission revision. It is retained for historical reference and does not independently constitute approval of subsequent implementation, test results, or documentation changes.

- **Project owner:** Annadasu Umamaheswari
- **Project :** Audit Log Service
- **Git Hub Repo Link:** (https://github.com/maheswariannadasu-collab/audit-log-service)
- **Date:** 25-11-2026
- **Signature:** A.Umamaheswari
