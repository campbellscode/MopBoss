/*
  Data retention for Mop Boss. THIS DELETES DATA. See docs/PHASE4_IMPLEMENTATION.md,
  "Data retention", for the policy this script carries out.

  Policy (defaults; the owner must confirm the periods before launch):
    - Command Center audit events: kept 13 months (they hold truncated admin networks (/24, /48)
      and photo file names, never customer details).
    - Ended Command Center sessions (signed out or idle): kept 90 days.
    - Discarded website drafts: kept 12 months (no personal data; tidiness only).
    - Quote requests that are Completed or Cancelled and untouched for 3 years: deleted
      with their history, notification and idempotency rows. Open requests are never
      deleted. Customers may also ask to be deleted sooner (see "delete-one" below).
    - Photos: archived photos are removed by hand (database row stays archived; delete
      the folder Media:Root/<first two characters>/<PublicId> only after a backup).

  How to use: select ONE section (from BEGIN to END) and run only that.
    1. Run it as it is: it only COUNTS what would be deleted and changes nothing.
    2. Set @Apply = 1 and @Expected to the count from step 1, and run it again.
       It deletes inside a transaction and rolls back unless exactly @Expected rows match.
  Use an operator identity (the runtime identity has no DELETE permission by design).
  Take a backup first. Run with stop-on-error (sqlcmd -b).
*/
SET QUOTED_IDENTIFIER ON; -- required for tables with filtered indexes (sqlcmd defaults to OFF)
SET ANSI_NULLS ON;
GO

-- BEGIN audit-and-sessions ---------------------------------------------------------
DECLARE @AuditMonths int = 13, @SessionDays int = 90, @DraftMonths int = 12;
DECLARE @Apply bit = 0, @Expected int = NULL; -- @Expected: audit + sessions + drafts
DECLARE @AuditBefore datetimeoffset = DATEADD(MONTH, -@AuditMonths, SYSUTCDATETIME());
DECLARE @SessionBefore datetimeoffset = DATEADD(DAY, -@SessionDays, SYSUTCDATETIME());
DECLARE @DraftBefore datetimeoffset = DATEADD(MONTH, -@DraftMonths, SYSUTCDATETIME());

DECLARE @audit int = (SELECT COUNT(*) FROM dbo.AdminAuditEvents WHERE OccurredAtUtc < @AuditBefore);
DECLARE @sessions int = (SELECT COUNT(*) FROM dbo.AdminSessions
    WHERE (RevokedAtUtc IS NOT NULL AND RevokedAtUtc < @SessionBefore) OR LastSeenAtUtc < @SessionBefore);
DECLARE @drafts int = (SELECT COUNT(*) FROM dbo.ContentRevisions WHERE State = 'Discarded' AND UpdatedAtUtc < @DraftBefore);
SELECT @audit AS AuditEvents, @sessions AS EndedSessions, @drafts AS DiscardedDrafts, @audit + @sessions + @drafts AS Total;

IF @Apply = 1
BEGIN
    IF @Expected IS NULL OR @Expected <> @audit + @sessions + @drafts
        THROW 50020, N'audit-and-sessions: @Expected must equal Total from a dry run. Nothing changed.', 1;
    BEGIN TRANSACTION;
    DELETE FROM dbo.AdminAuditEvents WHERE OccurredAtUtc < @AuditBefore;
    DECLARE @deleted int = @@ROWCOUNT;
    DELETE FROM dbo.AdminSessions
    WHERE (RevokedAtUtc IS NOT NULL AND RevokedAtUtc < @SessionBefore) OR LastSeenAtUtc < @SessionBefore;
    SET @deleted += @@ROWCOUNT;
    DELETE FROM dbo.ContentRevisions WHERE State = 'Discarded' AND UpdatedAtUtc < @DraftBefore;
    SET @deleted += @@ROWCOUNT;
    IF @deleted <> @Expected
    BEGIN
        ROLLBACK TRANSACTION;
        THROW 50021, N'audit-and-sessions: row count changed since the dry run. Rolled back.', 1;
    END;
    COMMIT TRANSACTION;
    SELECT @deleted AS Deleted;
END;
-- END audit-and-sessions
GO

-- BEGIN old-requests ---------------------------------------------------------------
DECLARE @Years int = 3;
DECLARE @ApplyRequests bit = 0, @ExpectedRequests int = NULL;
DECLARE @Before datetimeoffset = DATEADD(YEAR, -@Years, SYSUTCDATETIME());

DECLARE @old TABLE (Id uniqueidentifier PRIMARY KEY);
INSERT INTO @old (Id)
SELECT Id FROM dbo.QuoteRequests
WHERE Status IN ('Completed', 'Cancelled') AND UpdatedAtUtc < @Before;
SELECT COUNT(*) AS RequestsToDelete FROM @old;

IF @ApplyRequests = 1
BEGIN
    IF @ExpectedRequests IS NULL OR @ExpectedRequests <> (SELECT COUNT(*) FROM @old)
        THROW 50030, N'old-requests: @ExpectedRequests must equal the dry-run count. Nothing changed.', 1;
    BEGIN TRANSACTION;
    DELETE a FROM dbo.QuoteActivity a JOIN @old o ON o.Id = a.QuoteRequestId;
    DELETE k FROM dbo.IdempotencyKeys k JOIN @old o ON o.Id = k.QuoteRequestId;
    DELETE n FROM dbo.NotificationOutbox n JOIN @old o ON o.Id = n.QuoteRequestId;
    DELETE q FROM dbo.QuoteRequests q JOIN @old o ON o.Id = q.Id;
    IF @@ROWCOUNT <> @ExpectedRequests
    BEGIN
        ROLLBACK TRANSACTION;
        THROW 50031, N'old-requests: count changed since the dry run. Rolled back.', 1;
    END;
    COMMIT TRANSACTION;
    SELECT @ExpectedRequests AS RequestsDeleted;
END;
-- END old-requests
GO

-- BEGIN delete-one -----------------------------------------------------------------
-- A customer asked to be forgotten: deletes ONE request (any status) and its rows.
DECLARE @Reference varchar(12) = NULL; -- e.g. 'MB-7K3Q9X'
IF @Reference IS NULL THROW 50040, N'delete-one: set @Reference first. Nothing changed.', 1;
DECLARE @Id uniqueidentifier = (SELECT Id FROM dbo.QuoteRequests WHERE Reference = @Reference);
IF @Id IS NULL THROW 50041, N'delete-one: no request with that reference. Nothing changed.', 1;
BEGIN TRANSACTION;
DELETE FROM dbo.QuoteActivity WHERE QuoteRequestId = @Id;
DELETE FROM dbo.IdempotencyKeys WHERE QuoteRequestId = @Id;
DELETE FROM dbo.NotificationOutbox WHERE QuoteRequestId = @Id;
DELETE FROM dbo.QuoteRequests WHERE Id = @Id;
IF @@ROWCOUNT <> 1
BEGIN
    ROLLBACK TRANSACTION;
    THROW 50042, N'delete-one: expected exactly one request. Rolled back.', 1;
END;
COMMIT TRANSACTION;
-- Audit events refer to it only by reference (MB-...), which identifies no one by itself.
-- END delete-one
GO
