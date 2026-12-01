using AuditLog.BLL.Interfaces;
using AuditLog.BLL.Models;
using System.Security.Cryptography;
using System.Text.Json;

namespace AuditLog.BLL.Services
{
    public sealed class AuditIntegrityService : IAuditIntegrityService
    {
        private readonly IAuditIntegrityRepository _repository;
        private readonly AuditHashingService _hashingService;

        public AuditIntegrityService(
            IAuditIntegrityRepository repository,
            AuditHashingService hashingService)
        {
            _repository = repository;
            _hashingService = hashingService;
        }

        public async Task<AuditIntegrityResult> VerifyAsync(
            CancellationToken cancellationToken = default)
        {
            var result = new AuditIntegrityResult
            {
                IsValid = true,
                TotalRecords = 0,
                VerifiedRecords = 0
            };

            byte[] expectedPreviousHash =
                _hashingService.CreateGenesisHash();

            await foreach (var integrityRecord in
                _repository.StreamForIntegrityCheckAsync(cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();

                result.TotalRecords = integrityRecord.TotalRecords;
                var record = integrityRecord.Event;
                var wasValidBeforeRecord = result.IsValid;

                if (!CryptographicOperations.FixedTimeEquals(
                        expectedPreviousHash,
                        record.PreviousHash))
                {
                    result.OriginalEventChainValid = false;
                    RecordFailure(result, record.Id, "Previous hash mismatch.");
                }

                var hasRedaction =
                    integrityRecord.RedactedPayloadJson is not null;
                var redactionFailed = false;

                void RecordRedactionFailure(string message)
                {
                    if (!redactionFailed)
                    {
                        result.InvalidRedactionCount++;
                        redactionFailed = true;
                    }

                    RecordFailure(result, record.Id, message);
                }

                if (hasRedaction &&
                    integrityRecord.RedactedContentHash is null)
                {
                    result.UnverifiedLegacyRedactionCount++;
                }
                else if (!hasRedaction &&
                         integrityRecord.RedactedContentHash is not null)
                {
                    RecordRedactionFailure(
                        "Redaction hash exists without redacted content.");
                }

                try
                {
                    using var document =
                        JsonDocument.Parse(record.PayloadJson);

                    var auditEvent = CreateAuditEvent(
                        record,
                        document.RootElement);
                    byte[] calculatedContentHash =
                        _hashingService.ComputeContentHash(auditEvent);

                    if (hasRedaction &&
                        integrityRecord.RedactedContentHash is null)
                    {
                        if (!CryptographicOperations.FixedTimeEquals(
                                calculatedContentHash,
                                record.ContentHash))
                        {
                            result.OriginalEventChainValid = false;
                            RecordFailure(
                                result,
                                record.Id,
                                "Content hash mismatch.");
                        }
                    }
                    else if (integrityRecord.RedactedContentHash is not null)
                    {
                        var matchesStoredCurrentPayloadHash =
                            CryptographicOperations.FixedTimeEquals(
                                calculatedContentHash,
                                integrityRecord.RedactedContentHash);
                        if (!matchesStoredCurrentPayloadHash)
                        {
                            RecordRedactionFailure(
                                "Redacted content hash mismatch.");
                        }

                        if (integrityRecord.RedactedPayloadJson is null)
                        {
                            RecordRedactionFailure(
                                "Redaction hash exists without redacted content.");
                        }
                        else
                        {
                            using var redactedDocument =
                                JsonDocument.Parse(
                                    integrityRecord.RedactedPayloadJson);
                            var redactedEvent = CreateAuditEvent(
                                record,
                                redactedDocument.RootElement);
                            var calculatedRedactionHash =
                                _hashingService.ComputeContentHash(
                                    redactedEvent);

                            if (!CryptographicOperations.FixedTimeEquals(
                                    calculatedRedactionHash,
                                    integrityRecord.RedactedContentHash))
                            {
                                RecordRedactionFailure(
                                    "Redacted content hash mismatch.");
                            }
                            else if (matchesStoredCurrentPayloadHash)
                            {
                                result.VerifiedRedactionCount++;
                            }
                        }
                    }
                    else if (!CryptographicOperations.FixedTimeEquals(
                                 calculatedContentHash,
                                 record.ContentHash))
                    {
                        result.OriginalEventChainValid = false;
                        RecordFailure(
                            result,
                            record.Id,
                            "Content hash mismatch.");
                    }
                }
                catch (JsonException)
                {
                    if (integrityRecord.RedactedContentHash is not null)
                    {
                        RecordRedactionFailure(
                            "Invalid redacted payload JSON.");
                    }
                    else
                    {
                        result.OriginalEventChainValid = false;
                        RecordFailure(
                            result,
                            record.Id,
                            "Invalid original payload JSON.");
                    }
                }
                catch (ArgumentException)
                {
                    if (integrityRecord.RedactedContentHash is not null)
                    {
                        RecordRedactionFailure("Invalid hash data.");
                    }
                    else
                    {
                        result.OriginalEventChainValid = false;
                        RecordFailure(
                            result,
                            record.Id,
                            "Invalid hash data.");
                    }
                }

                try
                {
                    var calculatedRecordHash =
                        _hashingService.ComputeRecordHash(
                            record.PreviousHash,
                            record.ContentHash);

                    if (!CryptographicOperations.FixedTimeEquals(
                            calculatedRecordHash,
                            record.RecordHash))
                    {
                        result.OriginalEventChainValid = false;
                        RecordFailure(
                            result,
                            record.Id,
                            "Record hash mismatch.");
                    }
                }
                catch (ArgumentException)
                {
                    result.OriginalEventChainValid = false;
                    RecordFailure(result, record.Id, "Invalid hash data.");
                }

                expectedPreviousHash = record.RecordHash;

                if (wasValidBeforeRecord && result.IsValid)
                {
                    result.VerifiedRecords++;
                }
            }

            result.RedactionContentStatus =
                GetRedactionContentStatus(result);
            if (result.IsValid)
            {
                result.Message = result.UnverifiedLegacyRedactionCount > 0
                    ? $"Audit hash chain verification successful; " +
                      $"{result.UnverifiedLegacyRedactionCount} legacy " +
                      "redaction record(s) have unverified redacted content."
                    : "Audit hash chain verification successful.";
            }

            return result;
        }

        private static AuditEventData CreateAuditEvent(
            AuditEventRecord record,
            JsonElement payload) =>
            new()
            {
                EventType = record.EventType,
                ActorId = record.ActorId,
                CreatedBySubject = record.CreatedBySubject,
                CreatedByDisplayName = record.CreatedByDisplayName,
                ResourceType = record.ResourceType,
                ResourceId = record.ResourceId,
                Payload = payload,
                EventTimestampUtc = new DateTimeOffset(
                    DateTime.SpecifyKind(
                        record.EventTimestampUtc,
                        DateTimeKind.Utc))
            };

        private static string GetRedactionContentStatus(
            AuditIntegrityResult result)
        {
            if (result.InvalidRedactionCount > 0)
            {
                return "Invalid";
            }

            if (result.UnverifiedLegacyRedactionCount > 0 &&
                result.VerifiedRedactionCount > 0)
            {
                return "PartiallyVerified";
            }

            if (result.UnverifiedLegacyRedactionCount > 0)
            {
                return "UnverifiedLegacy";
            }

            return result.VerifiedRedactionCount > 0
                ? "Verified"
                : "NotPresent";
        }

        private static void RecordFailure(
            AuditIntegrityResult result,
            long recordId,
            string message)
        {
            result.IsValid = false;
            result.FailedRecordId ??= recordId;
            if (string.IsNullOrEmpty(result.Message))
            {
                result.Message = message;
            }
        }
    }
}
