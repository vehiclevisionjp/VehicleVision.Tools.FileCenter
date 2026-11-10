-- Operator-reviewed additive migration. Back up and verify the target database first.
-- No existing Identity/user/data column is changed. Do not run automatically on startup.
BEGIN TRANSACTION;
IF OBJECT_ID(N'AspNetUserPasskeys', N'U') IS NULL
BEGIN
  CREATE TABLE [AspNetUserPasskeys] (
    [CredentialId] varbinary(1024) NOT NULL,
    [UserId] nvarchar(128) NOT NULL,
    [Data] nvarchar(max) NOT NULL,
    CONSTRAINT [PK_AspNetUserPasskeys] PRIMARY KEY NONCLUSTERED ([CredentialId]),
    CONSTRAINT [FK_AspNetUserPasskeys_AspNetUsers_UserId] FOREIGN KEY ([UserId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE CASCADE
  );
  CREATE INDEX [IX_AspNetUserPasskeys_UserId] ON [AspNetUserPasskeys] ([UserId]);
END;
IF OBJECT_ID(N'PasskeyCeremonies', N'U') IS NULL
BEGIN
  CREATE TABLE [PasskeyCeremonies] (
    [Id] nvarchar(64) NOT NULL CONSTRAINT [PK_PasskeyCeremonies] PRIMARY KEY,
    [Purpose] nvarchar(32) NOT NULL, [UserId] nvarchar(128) NULL,
    [SessionHash] nvarchar(64) NOT NULL, [BrowserHash] nvarchar(64) NOT NULL, [StampHash] nvarchar(64) NOT NULL,
    [CredentialHash] nvarchar(64) NULL, [ProtectedState] nvarchar(max) NOT NULL,
    [CreatedUtc] datetime2 NOT NULL, [ExpiresUtc] datetime2 NOT NULL
  );
  CREATE INDEX [IX_PasskeyCeremonies_ExpiresUtc] ON [PasskeyCeremonies] ([ExpiresUtc]);
END;
IF OBJECT_ID(N'TicketRevocations', N'U') IS NULL
BEGIN
  CREATE TABLE [TicketRevocations] (
    [Id] nvarchar(64) NOT NULL CONSTRAINT [PK_TicketRevocations] PRIMARY KEY,
    [RevokedUtc] datetime2 NOT NULL
  );
END;
COMMIT;
