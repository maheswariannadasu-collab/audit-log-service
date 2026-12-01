-- Persist account ownership independently from resource type and resource ID.

IF COL_LENGTH('dbo.AuditEvents', 'AccountId') IS NULL
BEGIN
    ALTER TABLE dbo.AuditEvents
    ADD AccountId NVARCHAR(150) NULL;
END;
GO

UPDATE dbo.AuditEvents
SET AccountId = ResourceId
WHERE AccountId IS NULL
  AND UPPER(ResourceType) = 'ACCOUNT'
  AND NULLIF(LTRIM(RTRIM(ResourceId)), '') IS NOT NULL;
GO

IF NOT EXISTS
(
    SELECT 1
    FROM sys.indexes
    WHERE object_id = OBJECT_ID('dbo.AuditEvents')
      AND name = 'IX_AuditEvents_AccountId_EventTimestampUtc'
)
BEGIN
    CREATE INDEX IX_AuditEvents_AccountId_EventTimestampUtc
    ON dbo.AuditEvents (AccountId, EventTimestampUtc, Id);
END;
GO
