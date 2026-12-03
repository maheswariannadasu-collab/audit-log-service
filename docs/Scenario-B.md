# Scenario B – Retention, Redaction, and Verifiable Export

## Requirement and implementation status

Scenario B extends the append-only audit log with configurable archival,
structured payload redaction, and targeted export.

| Capability | Implemented behavior |
|---|---|
| Retention | `POST /api/audit-retention/archive` marks records older than the configured `AuditRetention:RetentionDays` as archived. Rows remain in the chain, so verification includes archived records. Repeated runs only update unarchived rows. |
| Redaction | `POST /api/audit-redaction/apply` replaces configured payload fields in the live `AuditEvents.PayloadJson` row, stores redaction metadata, and retains the original content hash as the chain anchor. |
| Export | `GET /api/audit-export/bundle` exports records selected by `actorId` or `resourceId`, with optional UTC date bounds, event hashes, genesis hash, chain tip, and hash-only proof records through the latest selected event. |
| Existing exports | JSON and CSV routes remain available and now accept optional `actorId` and `resourceId` filters. They include payload and complete hash fields. |

`fromUtc` is inclusive and `toUtc` is exclusive. A bundle request must specify
at least one of `actorId` or `resourceId`. If both are supplied, both filters
apply.

## Access control

Scenario B endpoints require JWT Bearer authentication:

- Retention: `audit.retention.manage`
- Redaction preview and apply: `audit.redaction.manage`
- JSON/CSV/bundle export: `audit.export.read`

Missing or invalid tokens receive HTTP 401. Valid tokens without the required
permission receive HTTP 403. Read, export, and write permissions remain
separate.

## Redaction design and trade-offs

For a new redaction, the service:

1. Reads the original event and applies the configured field replacements.
2. Computes a hash of the redacted event representation.
3. In one SQL transaction, overwrites `AuditEvents.PayloadJson` and records
   redaction metadata plus the redacted-content hash.

The original `ContentHash` and `RecordHash` are not changed. Verification
checks the original event chain against its original content-hash anchor. For
redactions with a stored `RedactedContentHash`, it also verifies both the live
payload and the associated `AuditEventRedactions.RedactedPayloadJson` against
that hash.

Redaction rows created before migration 004 have no
`RedactedContentHash`. Their redacted content remains readable and exportable,
but is reported as `UnverifiedLegacy`; it is not included in a fully verified
integrity result. No historical hash is inferred or backfilled. A later
redaction operation can establish a new stored hash, but cannot prove the
integrity of the earlier redacted content.

Integrity responses retain `IsValid` for compatibility and add
`OriginalEventChainValid`, `RedactionContentStatus`,
`VerifiedRedactionCount`, `UnverifiedLegacyRedactionCount`,
`InvalidRedactionCount`, and `IsFullyVerified`. A legacy-only result may have
`IsValid: true` for its original chain while explicitly returning
`IsFullyVerified: false`.

Overwriting the current row does not guarantee erasure from SQL transaction
logs, backups, or previously exported files. The original content hash also
remains as a chain anchor. Do not log passwords or credentials in the first
place; production use needs a defined backup/crypto-erasure policy and
appropriate key management.

## Export bundle verification

The bundle has two collections:

- `events`: event data restricted to the authorized account and the requested
  actor, resource, and date filters. Each item includes its content,
  redacted-content (when applicable), previous, and record hashes.
- `chainProof`: hash-only rows for the global chain prefix from genesis through
  the latest matching exported event.

The proof prefix may include hash and ID metadata for unrelated or
cross-account records that occur before the latest matching event. It does not
contain payloads or event data for those unrelated records. This is an
intentional global-chain design limitation, not an account-authorization or
payload-disclosure defect: the `events` collection remains account- and
filter-scoped.

A recipient can validate the proof in ascending ID order by starting with
`genesisHash`, checking each `previousHash` against the previous record hash,
and recomputing each record hash as
`SHA256(previousHash bytes || contentHash bytes)`. For each exported event, the recipient also recomputes its canonical content
hash and compares it with `contentHash`, or `redactedContentHash` when a
stored redaction hash is present. Legacy redactions export a
`redactionContentStatus` of `UnverifiedLegacy` and do not receive a
synthesized hash. `HashPresent` means the export includes a stored redaction
hash; it is not itself an integrity-verification result.

This prototype does not digitally sign or externally anchor the bundle. The
chain proof detects ordinary payload/link changes, but a party able to rewrite
the entire bundle can recompute its hashes. A production design should publish
or sign chain checkpoints with a separately protected key.

## Database setup

Apply the available scripts in this order: `001`, `002`, `003`, `004`, `006`,
`007`, and `008` (`005` is not present). Script `004` adds the redacted-content
hash used by verification and export; script `006` adds server-verified JWT
actor attribution; script `007` adds audit-event idempotency storage; and
script `008` adds persisted account ownership. No script removes old redaction
values from backups or transaction logs.

## Validation

Unit tests cover retention-window calculation, redaction replacement and hash
generation, export bundle construction/filtering, bundle filter validation,
and verification of redacted chain records. SQL Server integration tests
exercise the API against a disposable database and verify retention state and
idempotency, persisted redacted payload and hash metadata, duplicate-redaction
handling, JSON/CSV/bundle exports, and hash-proof recomputation. The suite also
directly changes stored payload data and verifies that chain checking detects
the tampering.

Run the integration suite as documented in
[Test-Coverage.md](Test-Coverage.md). Earlier target-database checks were
developer-reported; no command output or result artifact was supplied for
those manual checks. They are not current automated validation evidence.

## Status and remaining limitations

The retention, redaction, and export APIs and their regression tests are
present. The latest reported full suite passed 226/226 tests, including all
19 SQL integration tests. Earlier LocalDB setup failures associated with
resource exhaustion remain documented as historical evidence in
[Test-Coverage.md](Test-Coverage.md). Hash-only bundle proofs were exercised
by the tests, but bundles are not digitally signed or externally anchored.
Redaction does not erase historical values from SQL backups or transaction
logs.
