-- When the provider first refused to refresh a stored token (revoked on the provider's own page, expired,
-- or unreadable). Null while the token still refreshes.
--
-- YouTube API Services Developer Policies III.D.2: when the owner revokes PBA's access on Google's page, or a
-- token can no longer be refreshed, the YouTube data stored under that consent must be deleted within 30
-- days. PBA's twice-daily consent check stamps this column and deletes the data 25 days after every YouTube token
-- has stopped working, unless the owner reconnects first.
--
-- Run this BEFORE deploying the code that reads it: the new code queries the column on every credential read,
-- for every platform, and fails without it. Nullable and additive: existing rows mean "still refreshing", so
-- nothing is backfilled and no deletion clock starts until the first consent check.
START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261225050841_AddCredentialRefreshFailedSince') THEN
    ALTER TABLE "PlatformCredentials" ADD "RefreshFailedSince" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261225050841_AddCredentialRefreshFailedSince') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261225050841_AddCredentialRefreshFailedSince', '10.0.7');
    END IF;
END $EF$;
COMMIT;

