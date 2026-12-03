<#
.SYNOPSIS
  Fills a LOCAL development database with made-up customer inquiries, so the Command Center
  has something to show. Never real people, never a server other than this computer.

.DESCRIPTION
  Refuses to run unless -Server is this computer (localhost, 127.0.0.1, ::1 or LocalDB)
  and the database is not MB-Prod. (The Development environment only accepts a database
  named MB-Dev, so a local container's database is usually called MB-Dev too; the
  this-computer check is what keeps the VPS's MB-Dev out of reach.) Every synthetic request uses an @example.test email
  address and a 555-01xx phone number, so it can never reach a real person, and a re-run
  first removes the previous synthetic rows (only those).

  It creates no Command Center account: create the owner with
  `dotnet run --project MopBoss.Server -- provision-owner` (see docs/PHASE4_IMPLEMENTATION.md).

  Authentication: integrated, or SQLCMDUSER / SQLCMDPASSWORD set in this shell.

.EXAMPLE
  $env:SQLCMDUSER = 'sa'; $env:SQLCMDPASSWORD = '<local container password>'
  ./database/Seed-SyntheticData.ps1 -Server '127.0.0.1,14333' -Database MB-Dev -TrustServerCertificate
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Server,
    [Parameter(Mandatory)][string]$Database,
    [ValidateRange(1, 200)][int]$Count = 24,
    [switch]$TrustServerCertificate,
    [string]$Sqlcmd = 'sqlcmd'
)
$ErrorActionPreference = 'Stop'

$hostPart = ($Server -replace '^tcp:', '' -split ',')[0].Trim().ToLowerInvariant()
$local = @('localhost', '127.0.0.1', '::1', '[::1]', '.', '(local)')
if (-not ($local -contains $hostPart -or $hostPart -like '(localdb)\*')) {
    throw "Refusing: '$Server' is not this computer. Synthetic data is for local databases only."
}
if ($Database -ieq 'MB-Prod') { throw 'Refusing: never seed MB-Prod.' }
if ($Database -notmatch '^[A-Za-z0-9_-]{1,64}$') { throw 'Database name has unexpected characters.' }

$sql = @'
SET NOCOUNT ON;
SET XACT_ABORT ON;
DECLARE @Count int = $(Count);
BEGIN TRANSACTION;

-- Remove earlier synthetic rows only (marked by the reserved .test email domain).
DECLARE @old TABLE (Id uniqueidentifier PRIMARY KEY);
INSERT INTO @old SELECT Id FROM dbo.QuoteRequests WHERE Email LIKE '%@example.test';
DELETE a FROM dbo.QuoteActivity a JOIN @old o ON o.Id = a.QuoteRequestId;
DELETE k FROM dbo.IdempotencyKeys k JOIN @old o ON o.Id = k.QuoteRequestId;
DELETE n FROM dbo.NotificationOutbox n JOIN @old o ON o.Id = n.QuoteRequestId;
DELETE q FROM dbo.QuoteRequests q JOIN @old o ON o.Id = q.Id;

DECLARE @first TABLE (n int, v nvarchar(20));
INSERT INTO @first VALUES (0,N'Avery'),(1,N'Jordan'),(2,N'Casey'),(3,N'Riley'),(4,N'Morgan'),(5,N'Taylor'),(6,N'Quinn'),(7,N'Rowan');
DECLARE @last TABLE (n int, v nvarchar(20));
INSERT INTO @last VALUES (0,N'Sample'),(1,N'Example'),(2,N'Testing'),(3,N'Placeholder'),(4,N'Demo');
DECLARE @svc TABLE (n int, k varchar(40), v nvarchar(60));
INSERT INTO @svc VALUES (0,'residential',N'Residential Cleaning'),(1,'deep',N'Deep Cleaning'),(2,'move-in-move-out',N'Move-In / Move-Out'),(3,'recurring',N'Recurring Housekeeping'),(4,'specialty',N'Specialty Cleaning');
DECLARE @status TABLE (n int, v varchar(20));
INSERT INTO @status VALUES (0,'New'),(1,'New'),(2,'Contacted'),(3,'WalkthroughScheduled'),(4,'WalkthroughCompleted'),(5,'Quoted'),(6,'Scheduled'),(7,'Completed'),(8,'Cancelled');

DECLARE @alphabet char(31) = '23456789ABCDEFGHJKMNPQRSTUVWXYZ';
DECLARE @i int = 0;
WHILE @i < @Count
BEGIN
    DECLARE @id uniqueidentifier = NEWID();
    DECLARE @created datetimeoffset = DATEADD(HOUR, -(@i * 19 + 2), SYSUTCDATETIME());
    DECLARE @st varchar(20) = (SELECT v FROM @status WHERE n = @i % 9);
    DECLARE @ref varchar(12) = 'MB-' + (
        SELECT STRING_AGG(SUBSTRING(@alphabet, 1 + ABS(CHECKSUM(NEWID())) % 31, 1), '')
        FROM (VALUES (1),(2),(3),(4),(5),(6)) d(x));
    DECLARE @name nvarchar(60) = (SELECT v FROM @first WHERE n = @i % 8) + N' ' + (SELECT v FROM @last WHERE n = @i % 5);

    INSERT INTO dbo.QuoteRequests
        (Id, Reference, CreatedAtUtc, UpdatedAtUtc, PayloadHash, Status, ServiceKey, Service, Name, Phone, Email,
         PreferredContact, Location, Notes, QuotedPrice, WalkthroughAtUtc, PropertyAddress, InspectionNotes,
         ScheduledForUtc, AppointmentDetails, FollowUpDueUtc, CancelReason)
    SELECT @id, @ref, @created, @created, CONVERT(char(64), HASHBYTES('SHA2_256', CONVERT(varchar(36), @id)), 2), @st,
        s.k, s.v,
        @name,
        N'(513) 555-01' + RIGHT('0' + CAST(@i % 100 AS varchar(2)), 2),
        LOWER(REPLACE(@name, N' ', N'.')) + N'@example.test',
        CASE @i % 3 WHEN 0 THEN 'Call' WHEN 1 THEN 'Text' ELSE 'Email' END,
        CASE @i % 3 WHEN 0 THEN N'Mason' WHEN 1 THEN N'4520' + CAST(@i % 10 AS nvarchar(1)) ELSE N'West Chester' END,
        CASE WHEN @i % 2 = 0 THEN N'Synthetic test inquiry. Three-bedroom house, two cats.' ELSE N'Synthetic test inquiry. Looking for help before a move.' END,
        CASE WHEN @st IN ('Quoted','Scheduled','Completed') THEN 120 + (@i % 5) * 35 END,
        CASE WHEN @st IN ('WalkthroughScheduled') THEN DATEADD(DAY, 1 + @i % 4, SYSUTCDATETIME())
             WHEN @st IN ('WalkthroughCompleted','Quoted','Scheduled','Completed') THEN DATEADD(DAY, -2, @created) END,
        CASE WHEN @st NOT IN ('New','Contacted','Cancelled') THEN N'1' + CAST(@i % 10 AS nvarchar(1)) + N'0 Example Lane, Mason, OH 45040' END,
        CASE WHEN @st IN ('WalkthroughCompleted','Quoted','Scheduled','Completed') THEN N'Synthetic: three bedrooms, two baths, pet hair in the living room.' END,
        CASE WHEN @st = 'Scheduled' THEN DATEADD(DAY, 3 + @i % 5, SYSUTCDATETIME()) END,
        CASE WHEN @st = 'Scheduled' THEN N'Synthetic: key under the mat, two cleaners.' END,
        CASE WHEN @st IN ('Contacted','WalkthroughCompleted','Quoted') THEN DATEADD(DAY, (@i % 3) - 1, SYSUTCDATETIME()) END,
        CASE WHEN @st = 'Cancelled' THEN N'Synthetic: customer found another date' END
    FROM @svc s WHERE s.n = @i % 5;

    INSERT INTO dbo.NotificationOutbox
        (Id, QuoteRequestId, Kind, Status, Attempts, NextAttemptAtUtc, SentAtUtc, LastError, CreatedAtUtc, UpdatedAtUtc, ConcurrencyStamp)
    VALUES (NEWID(), @id, 'QuoteReceived',
        CASE WHEN @i % 9 = 4 THEN 'Failed' ELSE 'Sent' END, CASE WHEN @i % 9 = 4 THEN 8 ELSE 1 END, @created,
        CASE WHEN @i % 9 = 4 THEN NULL ELSE @created END,
        CASE WHEN @i % 9 = 4 THEN N'Synthetic: the mail server refused the connection.' END,
        @created, @created, NEWID());

    IF @st <> 'New'
        INSERT INTO dbo.QuoteActivity (QuoteRequestId, Kind, FromStatus, ToStatus, Text, CreatedAtUtc)
        VALUES (@id, 'StatusChanged', 'New', @st, NULL, DATEADD(HOUR, 3, @created));
    SET @i += 1;
END;
COMMIT TRANSACTION;
SELECT COUNT(*) AS SyntheticRequests FROM dbo.QuoteRequests WHERE Email LIKE '%@example.test';
'@

$file = New-TemporaryFile
try {
    Set-Content -LiteralPath $file -Value $sql -Encoding utf8
    $arguments = @('-S', $Server, '-d', $Database, '-b', '-I', '-N', '-l', '30', '-v', "Count=$Count", '-i', $file.FullName)
    if ($TrustServerCertificate) { $arguments += '-C' }
    & $Sqlcmd @arguments
    if ($LASTEXITCODE -ne 0) { throw "sqlcmd stopped with exit code $LASTEXITCODE." }
    Write-Host "Added $Count synthetic requests to $Database on $Server."
}
finally {
    Remove-Item -LiteralPath $file -ErrorAction SilentlyContinue
}
