using System;
using System.Collections.Generic;
using System.Text;

namespace AuditLog.BLL.Models
{
    public sealed class AuditIntegrityResult
    {
        public bool IsValid { get; set; }

        public bool OriginalEventChainValid { get; set; } = true;

        public bool IsFullyVerified =>
            IsValid &&
            OriginalEventChainValid &&
            UnverifiedLegacyRedactionCount == 0;

        public string RedactionContentStatus { get; set; } = "NotPresent";

        public long VerifiedRedactionCount { get; set; }

        public long UnverifiedLegacyRedactionCount { get; set; }

        public long InvalidRedactionCount { get; set; }

        public long TotalRecords { get; set; }

        public long VerifiedRecords { get; set; }

        public long? FailedRecordId { get; set; }

        public string Message { get; set; } = string.Empty;
    }
}
