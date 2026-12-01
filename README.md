# AI-Assisted Audit Log Service

A secure, append-only Audit Log Service built using **C#, ASP.NET Core Web API, SQL Server, and ADO.NET**, following an AI-assisted software engineering approach.

The project demonstrates audit logging, data integrity, retention, redaction, export, and compliance-related design while maintaining engineering ownership and validation.

---

## 1. Project Overview

The Audit Log Service provides a centralized mechanism to record, retrieve, and verify application audit events.

The system is designed to:

- Capture user and system activities.
- Store structured audit events in SQL Server.
- Maintain an append-only audit history.
- Protect audit records using SHA-256 hash chaining.
- Detect unauthorized database modifications.
- Support retention, redaction, and bulk export.
- Provide account-scoped compliance reports to authorized readers.
- Support SQL-backed filtering, sorting, and pagination for audit events.
- Provide consistent ProblemDetails responses and fixed-window rate limiting.
- Document assumptions and engineering decisions for compliance requirements.

## 2. Technology Stack

| Technology | Purpose |
|---|---|
| C# | Backend programming language |
| .NET 10 | Application framework |
| ASP.NET Core Web API | REST API development |
| SQL Server Express | Local database |
| Azure SQL Database | Planned cloud database |
| ADO.NET | Database connectivity |
| Microsoft.Data.SqlClient | SQL Server data access |
| SHA-256 | Cryptographic hashing |
| System.Text.Json | JSON serialization |
| xUnit | Automated testing |
| Visual Studio 2022 | Development environment |
| Azure App Service | Planned application hosting |
| Azure Key Vault | Planned secrets management |
| Application Insights | Planned monitoring |

## 3. Architecture

The application follows a layered architecture with separate controllers for different audit functionalities.

### Architecture Diagram

```text
                    Client
                      |
                      v
                AuditLog.API
                      |
                      v
       Scenario A, B, and C API Controllers
              [JWT permission policies]
                      |
                      v
                 AuditLog.BLL
              Business Services
                      |
                      v
                 AuditLog.DAL
                  Repositories
                      |
                      v
                  SQL Server
```

### Layer Responsibilities

**API Layer**
- Handles HTTP requests and responses.
- Uses separate controllers for different functionalities.
- Handles request validation and API responses.

**BLL Layer**
- Contains business logic.
- Defines service interfaces.
- Handles audit processing, hashing, retention, redaction, export, and
  compliance-report operations.

**DAL Layer**
- Contains repository implementations.
- Uses ADO.NET and parameterized SQL queries.
- Handles SQL Server operations.

**Database**
- Stores audit events and redaction records.
- Maintains audit hashes and archival information.

### Project Structure

```text
AuditLogService/
├── AuditLog.API/AuditLog.API/
│   ├── Controllers/
│   ├── Auth/
│   └── AuditLog.API.csproj
├── AuditLog.BLL/AuditLog.BLL/
├── AuditLog.DAL/AuditLog.DAL/
├── AuditLog.Tests/AuditLog.Tests/
├── database/Scripts/
├── docs/
├── ATTESTATION.md
├── README.md
└── AuditLogService.slnx
```

## 4. Implementation Scenarios

The assignment is divided into three scenarios.

### Scenario A – Core Audit Logging

**Objective:** Implement core audit logging and integrity verification.

Implemented functionality:

- Create and retrieve audit events.
- Capture event type, action, actor, resource, payload and timestamp; the
  required top-level action is stored as `payload.action`, and conflicting
  action values are rejected.
- Generate SHA-256 content hashes.
- Maintain hash chaining using previous record hashes.
- Use a genesis hash for the first event.
- Use SQL transactions and `sp_getapplock` for concurrent writes.
- Retrieve audit records for integrity verification.
- Support audit event querying.

**Main Components:**
- AuditEventsController
- AuditIntegrityController
- AuditEventRepository
- AuditHashingService
- AuditIntegrityRepository
- AuditEventQueryService

**Status:** The latest reported full suite passed 226/226 tests; the latest
SQL integration run passed 19/19. Earlier LocalDB resource exhaustion caused
fixture setup failures; see [Test-Coverage.md](docs/Test-Coverage.md) for
current and historical evidence.

### Scenario B – Retention, Redaction and Export

**Objective:** Extend the audit service with audit data management functionality.

**Retention**
- `POST /api/audit-retention/archive` marks records older than the configured
  `AuditRetention:RetentionDays` as archived.
- Archived rows remain in the chain and are included in verification.

**Redaction**
- `POST /api/audit-redaction/apply` replaces configured payload values in the
  live event row and records redaction metadata.
- The original content hash remains the chain anchor; a separate hash verifies
  the current redacted payload.
- Duplicate redaction is rejected, except legacy redaction rows without the new
  redacted-content hash can be upgraded.
- SQL backups and transaction logs may retain historical values; this is not
  secure erasure from backups.

**Export**
- JSON and CSV exports accept optional actor/resource and UTC date filters.
- `GET /api/audit-export/bundle` requires `actorId` or `resourceId` and includes
  selected events, their hashes, genesis/tip values, and a hash-only chain proof.

**Main Components:**
- AuditRetentionController
- AuditRedactionController
- AuditExportController
- AuditRetentionRepository
- AuditRedactionRepository
- AuditExportRepository

**Status:** Retention, redaction, and export APIs and their tests are present.
The latest reported full suite passed 226/226 tests, with all 19 SQL
integration tests passing. Earlier LocalDB resource-exhaustion failures are
preserved in [Test-Coverage.md](docs/Test-Coverage.md). External bundle
signing/anchoring and production deployment validation remain pending.

### Scenario C – Compliance Reporting

**Objective:** Allow authorized compliance readers to review client account
activity by account and date range.

Implemented functionality:

- `GET /api/compliance-reports/accounts/{accountId}/access` filters to
  `ResourceType = ACCOUNT` and the requested account ID.
- Supports optional inclusive `fromUtc`, exclusive `toUtc`, and bounded
  pagination.
- Returns the actor, event type, account, timestamp, and stored payload, using
  the existing redaction-aware query path.
- Protects Scenario A, B, and C API endpoints with local JWT Bearer
  authentication and permission claims.
- Reuses the existing audit-event table and query repository; no new DB
  migration is required.

**Status:** Implemented with unit/API and SQL integration tests. The latest
reported full suite passed 226/226 tests, including the 19 passing SQL
integration tests. Account assignments use the JWT `accountId` claim for this
local assessment; production requires a database-backed assignment lookup.

## 5. Database Design

Database: `AuditLogDb`

### Main Tables

**dbo.AuditEvents**

| Column | Description |
|---|---|
| Id | Unique audit record identifier |
| EventType | Type of activity |
| ActorId | User or system performing the action |
| ResourceType | Type of affected resource |
| ResourceId | Identifier of affected resource |
| AccountId | Persisted server-resolved account owner |
| PayloadJson | Structured event information |
| EventTimestampUtc | Event occurrence timestamp |
| ContentHash | SHA-256 content hash |
| PreviousHash | Previous record hash |
| RecordHash | Current record hash |
| CreatedBySubject | Authenticated JWT subject |
| CreatedByDisplayName | Server-resolved actor display name |
| CreatedAtUtc | Database insertion timestamp |
| IsArchived | Archive status |
| ArchivedAtUtc | Archive timestamp |

**dbo.AuditEventRedactions**

Stores redacted payload information, request metadata, and the hash of the
current redacted payload. `ContentHash` on the event remains the original chain
anchor.

**dbo.AuditEventIdempotency**

Stores idempotency keys and request hashes used to safely replay eligible
event-creation requests.

### Hash Chain Design

Each audit record contains:

- Content hash.
- Previous record hash.
- Current record hash.

```text
ContentHash = SHA256(CanonicalEventJson)

RecordHash = SHA256(PreviousHash + ContentHash)
```

The first record uses a predefined genesis hash.

Hash chaining helps detect modifications to stored audit records. External integrity checkpoints or protected signing keys can further strengthen tamper resistance.

## 6. Local Development Setup

### Prerequisites

- Visual Studio 2022
- .NET 10 SDK
- SQL Server Express
- SQL Server Management Studio
- Git

### Step 1 – Clone Repository

```bash
git clone https://github.com/maheswariannadasu-collab/audit-log-service.git
cd audit-log-service
```

### Step 2 – Restore Dependencies

```bash
dotnet restore
```

### Step 3 – Create Database

```sql
CREATE DATABASE AuditLogDb;
```

Execute the SQL scripts available in:

```text
database/Scripts/
```

Apply the available scripts in this order: `001`, `002`, `003`, `004`, `006`,
`007`, and `008` (`005` is not present). Script `004` adds the redacted content
hash; script `006` adds server-verified JWT actor attribution; script `007`
adds POST audit-event idempotency storage; script `008` adds persisted account
ownership and its query index. It backfills ownership for existing `ACCOUNT`
resources; older events of other resource types remain unassigned and are
available only to principals with `audit.accounts.manage` until assigned
through a trusted migration.

### Step 4 – Configure Connection String

Configure `ConnectionStrings:AuditLogDb` in User Secrets or another trusted
local configuration provider. For LocalDB:

```powershell
dotnet user-secrets set "ConnectionStrings:AuditLogDb" "Server=(localdb)\MSSQLLocalDB;Database=AuditLogDb;Trusted_Connection=True;TrustServerCertificate=True;Encrypt=False" --project AuditLog.API\AuditLog.API\AuditLog.API.csproj
```

For SQL Server Express, substitute your local instance name. Avoid putting
credentials in tracked configuration files.

Configure a local JWT signing key using user secrets. The signing key is not
stored in source control:

```powershell
dotnet user-secrets set "Jwt:SigningKey" "<random-key-of-at-least-32-characters>" --project AuditLog.API\AuditLog.API\AuditLog.API.csproj
```

The local `Jwt:Mode` setting is `Local`; issuer, audience, and authority are
configurable in `appsettings.json`. Local demo authentication is available only
in Development and Test. For each demo user, configure
`Jwt:DemoUsers:<username>:PasswordHash` in user secrets or another trusted
secret store. The value must use the `v1$iterations$salt$hash` format with a
cryptographically random salt and PBKDF2-HMAC-SHA256 (210,000 to 1,000,000
iterations); plaintext passwords are not accepted as configuration. Account
assignments are server-side settings in `Jwt:DemoUsers:<username>:AccountId`.
Permissions are fixed by the server-side role map.

Get a demo token using the configured username and password:

```http
POST /auth/token
Content-Type: application/json

{
  "username": "AuditWriter",
  "password": "<configured-demo-password>"
}
```

The endpoint ignores caller-supplied permissions and account IDs; do not send
either field.

Send the returned token as `Authorization: Bearer <token>`. Missing or invalid
tokens receive HTTP 401; valid tokens without a required permission receive
HTTP 403.

### Step 5 – Build Solution

```bash
dotnet build
```

### Step 6 – Run Application

```bash
dotnet run --project AuditLog.API\AuditLog.API\AuditLog.API.csproj
```

Open Scalar at the development route `/scalar` or retrieve `/openapi/v1.json`
to explore the available APIs.

## 7. API Controllers

The application uses separate controllers to keep responsibilities independent.

| Controller | Responsibility |
|---|---|
| AuditEventsController | Create and retrieve audit events |
| AuditIntegrityController | Verify audit record integrity |
| AuditRetentionController | Manage audit retention |
| AuditRedactionController | Manage payload redaction |
| AuditExportController | Retrieve audit data for export |
| ComplianceReportsController | Retrieve protected account-access reports |

Example working endpoint:

```http
GET /api/audit-events/1
```

Audit-event list query examples:

```http
GET /api/audit-events?accountId=ACC123&page=1&pageSize=50&sortBy=createdAt&sortDir=desc
GET /api/audit-events?action=DEPOSIT&sortDir=asc
GET /api/audit-events?from=2026-01-01&to=2026-01-31&search=Ravi
```

Supported list parameters are `accountId`, `action`, `search`, `from`, `to`,
`actorId`, `resourceType`, `resourceId`, `eventType`, `fromUtc`, `toUtc`,
`sortBy`, `sortDir`, `page`, and `pageSize`. `sortBy` accepts `createdAt`,
`action`, or `accountId`; invalid values default to `createdAt desc`.
`page` defaults to 1, `pageSize` defaults to 50 and is capped at 100.
The response includes `items`, `totalCount`, `pageNumber`, `pageSize`, and
`totalPages`. A query-string `accountId` is not proof of authorization:
non-administrator scope comes from the JWT `accountId` claim. Cross-account
access requires the explicit `audit.accounts.manage` permission.

Authorization tests cover the controller routes. The latest full-suite
results and their SQL Server setup limitation are documented in
[Test-Coverage.md](docs/Test-Coverage.md).

### Rate Limiting

The API uses the built-in ASP.NET Core fixed-window rate limiter:

- `POST /auth/token`: 5 requests per minute per IP.
- `/api/*` with a valid JWT: 100 requests per minute per `sub` claim.
- `/api/*` without a valid JWT: 20 requests per minute per IP.
- `/health` and `/api/health/database` are not rate limited.
- `/openapi` and Scalar documentation endpoints are not rate limited.

Exceeding a limit returns HTTP 429. Token limiting includes `Retry-After: 60`;
API limiting uses a ProblemDetails JSON response.

### Validation and Error Responses

The API uses ASP.NET Core `[ApiController]` DataAnnotations validation and a
consistent ProblemDetails-style response for validation, authentication,
authorization, not-found, conflict, rate-limit, service-unavailable, and
unhandled server errors.

Unhandled exceptions are converted to generic HTTP 500 responses. Stack traces,
SQL details, and internal exception messages are not returned to clients.

## 8. Testing Strategy

### Unit Testing
- Hash generation.
- Record hash generation.
- Genesis hash validation.
- Input validation.
- Integrity verification.
- Compliance account/date filtering, report projection, and JWT validation.
- Domain-controller success, validation, and error responses; database-health
  failure handling.

### API Request Testing
- HTTP-level authorization and request-model validation using the test server.
- Missing and invalid JWTs across protected Scenario A, B, and C endpoints.
- `/health` is public and does not perform a database check.
- `/health/database` performs the SQL `SELECT 1` health check and is not
  protected or rate limited.
- Database-health failure response when SQL Server is unavailable.

### SQL Server Integration Testing

The opt-in integration suite exercises the API against SQL Server, including
JWT authorization, database queries, retention, redaction, exports,
compliance reports, health checks, and tampering detection. The admin
connection uses `master` only for database setup. The suite creates a temporary
database named `AuditLogIntegration_<id>`, applies scripts `001`, `002`, `003`,
`004`, `006`, `007`, and `008`, runs the
tests against it, then drops it. The application's `AuditLogDB` is not used or
modified. Use a dedicated test SQL Server instance, not a production or shared
development instance.

For LocalDB on Windows:

```powershell
$env:AUDITLOG_RUN_SQLSERVER_INTEGRATION_TESTS = "true"
$env:AUDITLOG_SQLSERVER_ADMIN_CONNECTION_STRING = "Server=(localdb)\MSSQLLocalDB;Database=master;Trusted_Connection=True;TrustServerCertificate=True;Encrypt=False"
dotnet test AuditLog.Tests\AuditLog.Tests\AuditLog.Tests.csproj
```

The admin connection must connect to `master` and have permission to create
and drop databases. Without both environment variables, the 19 SQL Server
integration tests are skipped.

### Security Testing
- SQL database tampering detection is covered by hash-chain integration tests.
- Missing and invalid JWTs are rejected across protected route/method
  combinations.
- The database health endpoint remains accessible without authentication.

Latest reported validation on 2026-12-02: the SQL integration run passed
**19/19** in **5.3 seconds**, and the full suite passed **226/226** in
**8.0 seconds**; both builds succeeded. See
[Test-Coverage.md](docs/Test-Coverage.md) for the SQL TRX and prior LocalDB
resource-exhaustion failures. The full-suite result was supplied without a
fresh full-suite TRX artifact in the repository.

## 9. AI-Assisted Engineering Approach

AI tools are used as engineering assistants throughout development.

Usage includes:

- Requirement analysis.
- Architecture suggestions.
- Code generation assistance.
- Code review.
- Test case suggestions.
- Documentation preparation.
- Security and edge-case analysis.

All AI-generated suggestions are reviewed and validated by the engineer before acceptance.

AI usage details are maintained in
[docs/AI-Usage-Log.md](docs/AI-Usage-Log.md).

## 10. Azure Deployment Plan

The planned cloud architecture uses:

| Azure Service | Purpose |
|---|---|
| Azure App Service | API hosting |
| Azure SQL Database | Managed database |
| Azure Key Vault | Secure secrets management |
| Application Insights | Monitoring |

Azure deployment is planned and has not yet been completed.

## 11. Engineering Principles

- Separation of concerns.
- Single Responsibility Principle.
- Repository Pattern.
- Dependency Injection.
- Asynchronous database operations.
- Parameterized SQL queries.
- Append-only audit records.
- Hash-chain integrity.
- Transaction-safe database operations.
- Input validation.
- Structured error handling.
- Human review of AI-generated code.

## 12. Known Limitations

The following areas remain limitations or require further validation:

- The account assignment is currently claim-based through JWT `accountId`.
  Production should replace this mapping with an identity-provider-backed
  database lookup and least-privilege policies.
- The prototype does not digitally sign or externally anchor export bundle
  chain tips.
- Redaction does not erase values from historical SQL backups or transaction
  logs.
- The SQL-backed concurrent-writer regression test passed in the latest
  integration run; production-scale performance and availability remain
  unverified.
- Production Azure deployment.

## 13. Project Status

| Scenario | Status |
|---|---|
| Scenario A – Core Audit Logging | Implemented; latest reported full suite passed 226/226, including SQL 19/19 |
| Scenario B – Retention, Redaction and Export | Implemented; latest reported full suite passed 226/226, including SQL 19/19 |
| Scenario C – Compliance Reporting | Implemented; latest reported full suite passed 226/226, including SQL 19/19 |
| Architecture Documentation | Prepared |
| Automated Testing | Latest reported: full suite 226/226; SQL integration 19/19; both builds succeeded |
| Azure Deployment | Planned |

## 14. Author and Ownership

This project demonstrates practical backend development, SQL Server database design, cryptographic integrity, API development, and responsible AI-assisted software engineering.

All architectural decisions, implementation changes, testing and final deliverables remain under engineer review and ownership.