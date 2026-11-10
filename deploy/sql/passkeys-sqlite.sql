-- Operator-reviewed additive migration. Back up and verify the target database first.
-- No existing Identity/user/data column is changed. Do not run automatically on startup.
BEGIN IMMEDIATE;
CREATE TABLE IF NOT EXISTS "AspNetUserPasskeys" (
  "CredentialId" BLOB NOT NULL CONSTRAINT "PK_AspNetUserPasskeys" PRIMARY KEY,
  "UserId" TEXT NOT NULL, "Data" TEXT NOT NULL,
  CONSTRAINT "FK_AspNetUserPasskeys_AspNetUsers_UserId" FOREIGN KEY ("UserId") REFERENCES "AspNetUsers" ("Id") ON DELETE CASCADE
);
CREATE INDEX IF NOT EXISTS "IX_AspNetUserPasskeys_UserId" ON "AspNetUserPasskeys" ("UserId");
CREATE TABLE IF NOT EXISTS "PasskeyCeremonies" (
  "Id" TEXT NOT NULL CONSTRAINT "PK_PasskeyCeremonies" PRIMARY KEY,
  "Purpose" TEXT NOT NULL, "UserId" TEXT NULL, "SessionHash" TEXT NOT NULL, "BrowserHash" TEXT NOT NULL,
  "StampHash" TEXT NOT NULL, "CredentialHash" TEXT NULL, "ProtectedState" TEXT NOT NULL,
  "CreatedUtc" TEXT NOT NULL, "ExpiresUtc" TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS "IX_PasskeyCeremonies_ExpiresUtc" ON "PasskeyCeremonies" ("ExpiresUtc");
CREATE TABLE IF NOT EXISTS "TicketRevocations" (
  "Id" TEXT NOT NULL CONSTRAINT "PK_TicketRevocations" PRIMARY KEY,
  "RevokedUtc" TEXT NOT NULL
);
COMMIT;
