-- Format Predictor live collection (slice 6): three new tables and three new columns, no data.
--
-- New tables: CollectorPassRuns (one row per attempt at a quota day's pass), CollectorStepRuns (how each step
-- of an attempt ended, cascading with its pass) and CollectorRetentionRefusals (one row per quota day while
-- retention refused collection). New nullable columns on QuotaLedgerEntries: Step (the collector step that
-- made the call), Requested and Returned (batch calls only: distinct IDs asked for, and how many came back).
--
-- Idempotent: generated with `dotnet ef migrations script ... --idempotent`, so each block is guarded
-- by its migration ID in __EFMigrationsHistory and re-running it does nothing.
--
-- Covers ONLY 20261224051022_AddFormatPredictorLive. scripts/migrate-add-format-predictor.sql,
-- scripts/migrate-add-format-predictor-tracking.sql, scripts/migrate-add-format-predictor-labelling.sql
-- and scripts/migrate-add-format-predictor-results.sql must already be applied, in that order.
--
-- Not applied anywhere. Do not run it on the Mac Mini without the owner's go-ahead.

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224051022_AddFormatPredictorLive') THEN
    ALTER TABLE "QuotaLedgerEntries" ADD "Requested" integer;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224051022_AddFormatPredictorLive') THEN
    ALTER TABLE "QuotaLedgerEntries" ADD "Returned" integer;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224051022_AddFormatPredictorLive') THEN
    ALTER TABLE "QuotaLedgerEntries" ADD "Step" character varying(50);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224051022_AddFormatPredictorLive') THEN
    CREATE TABLE "CollectorPassRuns" (
        "Id" uuid NOT NULL,
        "QuotaDay" date NOT NULL,
        "Source" integer NOT NULL,
        "Attempt" integer NOT NULL,
        "StartedAt" timestamp with time zone NOT NULL,
        "CompletedAt" timestamp with time zone,
        "Settings" jsonb NOT NULL,
        CONSTRAINT "PK_CollectorPassRuns" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224051022_AddFormatPredictorLive') THEN
    CREATE TABLE "CollectorRetentionRefusals" (
        "Id" uuid NOT NULL,
        "QuotaDay" date NOT NULL,
        "Source" integer NOT NULL,
        "Count" integer NOT NULL,
        "FirstAt" timestamp with time zone NOT NULL,
        "LastAt" timestamp with time zone NOT NULL,
        "LastReason" character varying(500) NOT NULL,
        CONSTRAINT "PK_CollectorRetentionRefusals" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224051022_AddFormatPredictorLive') THEN
    CREATE TABLE "CollectorStepRuns" (
        "Id" uuid NOT NULL,
        "CollectorPassRunId" uuid NOT NULL,
        "Step" character varying(50) NOT NULL,
        "Ending" character varying(50) NOT NULL,
        "Due" integer NOT NULL,
        "Done" integer NOT NULL,
        "Refusals" integer NOT NULL,
        "EndedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_CollectorStepRuns" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_CollectorStepRuns_CollectorPassRuns_CollectorPassRunId" FOREIGN KEY ("CollectorPassRunId") REFERENCES "CollectorPassRuns" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224051022_AddFormatPredictorLive') THEN
    CREATE UNIQUE INDEX "IX_CollectorPassRuns_QuotaDay_Source_Attempt" ON "CollectorPassRuns" ("QuotaDay", "Source", "Attempt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224051022_AddFormatPredictorLive') THEN
    CREATE INDEX "IX_CollectorPassRuns_StartedAt" ON "CollectorPassRuns" ("StartedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224051022_AddFormatPredictorLive') THEN
    CREATE INDEX "IX_CollectorRetentionRefusals_LastAt" ON "CollectorRetentionRefusals" ("LastAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224051022_AddFormatPredictorLive') THEN
    CREATE UNIQUE INDEX "IX_CollectorRetentionRefusals_QuotaDay_Source" ON "CollectorRetentionRefusals" ("QuotaDay", "Source");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224051022_AddFormatPredictorLive') THEN
    CREATE UNIQUE INDEX "IX_CollectorStepRuns_CollectorPassRunId_Step" ON "CollectorStepRuns" ("CollectorPassRunId", "Step");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224051022_AddFormatPredictorLive') THEN
    CREATE INDEX "IX_CollectorStepRuns_EndedAt" ON "CollectorStepRuns" ("EndedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224051022_AddFormatPredictorLive') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261224051022_AddFormatPredictorLive', '10.0.7');
    END IF;
END $EF$;
COMMIT;

