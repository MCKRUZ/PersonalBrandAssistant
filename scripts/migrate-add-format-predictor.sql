-- Format Predictor storage (slice 1): nine new tables, schema only, no data.
--
-- FormatDefinitions, DiscoveryRuns, DiscoveryHits, CohortChannels, EnrolmentDecisions,
-- CohortChannelMetadata, CohortChannelSnapshots, QuotaLedgerEntries, RetentionRuns, with their
-- indexes, foreign keys and the two FIXTURE_ check constraints. Purely additive: no existing table changes.
--
-- Idempotent: generated with `dotnet ef migrations script ... --idempotent`, so each block is guarded
-- by its migration ID in __EFMigrationsHistory and re-running it does nothing.
--
-- Covers ONLY 20261222165524_AddFormatPredictor. The repo has no scripts for the two migrations before
-- it (20260826134643_AddHeldMedia, 20260826143532_WidenChannelSnapshotVideoTitle). Before applying,
-- confirm both are already in production's __EFMigrationsHistory.
--
-- Not applied anywhere. Do not run it on the Mac Mini without the owner's go-ahead.
START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222165524_AddFormatPredictor') THEN
    CREATE TABLE "FormatDefinitions" (
        "Id" uuid NOT NULL,
        "Key" character varying(100) NOT NULL,
        "Name" character varying(200) NOT NULL,
        "Description" text NOT NULL,
        "ExpectedLength" integer NOT NULL,
        "SearchQueries" jsonb NOT NULL,
        "AiFeasibility" integer NOT NULL,
        "WorkPerVideo" integer NOT NULL,
        "RatingStatus" integer NOT NULL,
        "IsActive" boolean NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_FormatDefinitions" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222165524_AddFormatPredictor') THEN
    CREATE TABLE "QuotaLedgerEntries" (
        "Id" uuid NOT NULL,
        "QuotaDay" date NOT NULL,
        "Bucket" integer NOT NULL,
        "Method" character varying(100) NOT NULL,
        "Units" integer NOT NULL,
        "Source" integer NOT NULL,
        "Outcome" integer NOT NULL,
        "At" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_QuotaLedgerEntries" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222165524_AddFormatPredictor') THEN
    CREATE TABLE "RetentionRuns" (
        "Id" uuid NOT NULL,
        "StartedAt" timestamp with time zone NOT NULL,
        "CompletedAt" timestamp with time zone,
        "ApprovedAtRun" boolean NOT NULL,
        "ApprovalDependentDeletesSkipped" boolean NOT NULL,
        "DeletedByTable" jsonb NOT NULL,
        "FailedTables" jsonb NOT NULL,
        CONSTRAINT "PK_RetentionRuns" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222165524_AddFormatPredictor') THEN
    CREATE TABLE "CohortChannels" (
        "Id" uuid NOT NULL,
        "ChannelId" character varying(64) NOT NULL,
        "StratumFormatId" uuid NOT NULL,
        "Status" integer NOT NULL,
        "FirstFoundAt" timestamp with time zone NOT NULL,
        "EnrolledAt" timestamp with time zone,
        "AgeAtEnrolmentDays" integer,
        "ReusedAccount" boolean NOT NULL,
        "EvaluationCount" integer NOT NULL,
        "NextEvaluationAt" timestamp with time zone,
        "LastConfirmedAt" timestamp with time zone,
        "Source" integer NOT NULL,
        CONSTRAINT "PK_CohortChannels" PRIMARY KEY ("Id"),
        CONSTRAINT "CK_CohortChannels_FixtureIdPrefix" CHECK ("Source" <> 1 OR left("ChannelId", 8) = 'FIXTURE_'),
        CONSTRAINT "FK_CohortChannels_FormatDefinitions_StratumFormatId" FOREIGN KEY ("StratumFormatId") REFERENCES "FormatDefinitions" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222165524_AddFormatPredictor') THEN
    CREATE TABLE "DiscoveryRuns" (
        "Id" uuid NOT NULL,
        "FormatDefinitionId" uuid NOT NULL,
        "Query" character varying(500) NOT NULL,
        "PublishedAfter" timestamp with time zone NOT NULL,
        "RanAt" timestamp with time zone NOT NULL,
        "ResultCount" integer NOT NULL,
        "Source" integer NOT NULL,
        CONSTRAINT "PK_DiscoveryRuns" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_DiscoveryRuns_FormatDefinitions_FormatDefinitionId" FOREIGN KEY ("FormatDefinitionId") REFERENCES "FormatDefinitions" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222165524_AddFormatPredictor') THEN
    CREATE TABLE "CohortChannelMetadata" (
        "CohortChannelId" uuid NOT NULL,
        "AccountCreatedAt" timestamp with time zone NOT NULL,
        "UploadsPlaylistId" character varying(64) NOT NULL,
        "RefreshedAt" timestamp with time zone NOT NULL,
        "Source" integer NOT NULL,
        CONSTRAINT "PK_CohortChannelMetadata" PRIMARY KEY ("CohortChannelId"),
        CONSTRAINT "FK_CohortChannelMetadata_CohortChannels_CohortChannelId" FOREIGN KEY ("CohortChannelId") REFERENCES "CohortChannels" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222165524_AddFormatPredictor') THEN
    CREATE TABLE "CohortChannelSnapshots" (
        "Id" uuid NOT NULL,
        "CohortChannelId" uuid NOT NULL,
        "CapturedOn" date NOT NULL,
        "Subscribers" bigint,
        "VideoCount" bigint NOT NULL,
        "CapturedAt" timestamp with time zone NOT NULL,
        "Source" integer NOT NULL,
        CONSTRAINT "PK_CohortChannelSnapshots" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_CohortChannelSnapshots_CohortChannels_CohortChannelId" FOREIGN KEY ("CohortChannelId") REFERENCES "CohortChannels" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222165524_AddFormatPredictor') THEN
    CREATE TABLE "EnrolmentDecisions" (
        "Id" uuid NOT NULL,
        "CohortChannelId" uuid NOT NULL,
        "DecidedAt" timestamp with time zone NOT NULL,
        "Outcome" integer NOT NULL,
        "Reasons" jsonb NOT NULL,
        "RulesVersion" character varying(32) NOT NULL,
        "Source" integer NOT NULL,
        CONSTRAINT "PK_EnrolmentDecisions" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_EnrolmentDecisions_CohortChannels_CohortChannelId" FOREIGN KEY ("CohortChannelId") REFERENCES "CohortChannels" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222165524_AddFormatPredictor') THEN
    CREATE TABLE "DiscoveryHits" (
        "Id" uuid NOT NULL,
        "DiscoveryRunId" uuid NOT NULL,
        "Rank" integer NOT NULL,
        "VideoId" character varying(64) NOT NULL,
        "ChannelId" character varying(64) NOT NULL,
        "FoundAt" timestamp with time zone NOT NULL,
        "Source" integer NOT NULL,
        CONSTRAINT "PK_DiscoveryHits" PRIMARY KEY ("Id"),
        CONSTRAINT "CK_DiscoveryHits_FixtureIdPrefix" CHECK ("Source" <> 1 OR left("ChannelId", 8) = 'FIXTURE_'),
        CONSTRAINT "FK_DiscoveryHits_DiscoveryRuns_DiscoveryRunId" FOREIGN KEY ("DiscoveryRunId") REFERENCES "DiscoveryRuns" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222165524_AddFormatPredictor') THEN
    CREATE INDEX "IX_CohortChannelMetadata_RefreshedAt" ON "CohortChannelMetadata" ("RefreshedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222165524_AddFormatPredictor') THEN
    CREATE INDEX "IX_CohortChannelMetadata_Source" ON "CohortChannelMetadata" ("Source");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222165524_AddFormatPredictor') THEN
    CREATE UNIQUE INDEX "IX_CohortChannels_ChannelId" ON "CohortChannels" ("ChannelId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222165524_AddFormatPredictor') THEN
    CREATE INDEX "IX_CohortChannels_FirstFoundAt" ON "CohortChannels" ("FirstFoundAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222165524_AddFormatPredictor') THEN
    CREATE INDEX "IX_CohortChannels_LastConfirmedAt" ON "CohortChannels" ("LastConfirmedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222165524_AddFormatPredictor') THEN
    CREATE INDEX "IX_CohortChannels_Source" ON "CohortChannels" ("Source");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222165524_AddFormatPredictor') THEN
    CREATE INDEX "IX_CohortChannels_StratumFormatId" ON "CohortChannels" ("StratumFormatId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222165524_AddFormatPredictor') THEN
    CREATE INDEX "IX_CohortChannelSnapshots_CapturedAt" ON "CohortChannelSnapshots" ("CapturedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222165524_AddFormatPredictor') THEN
    CREATE UNIQUE INDEX "IX_CohortChannelSnapshots_CohortChannelId_CapturedOn" ON "CohortChannelSnapshots" ("CohortChannelId", "CapturedOn");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222165524_AddFormatPredictor') THEN
    CREATE INDEX "IX_CohortChannelSnapshots_Source" ON "CohortChannelSnapshots" ("Source");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222165524_AddFormatPredictor') THEN
    CREATE INDEX "IX_DiscoveryHits_DiscoveryRunId" ON "DiscoveryHits" ("DiscoveryRunId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222165524_AddFormatPredictor') THEN
    CREATE INDEX "IX_DiscoveryHits_FoundAt" ON "DiscoveryHits" ("FoundAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222165524_AddFormatPredictor') THEN
    CREATE INDEX "IX_DiscoveryHits_Source" ON "DiscoveryHits" ("Source");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222165524_AddFormatPredictor') THEN
    CREATE INDEX "IX_DiscoveryRuns_FormatDefinitionId" ON "DiscoveryRuns" ("FormatDefinitionId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222165524_AddFormatPredictor') THEN
    CREATE INDEX "IX_DiscoveryRuns_RanAt" ON "DiscoveryRuns" ("RanAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222165524_AddFormatPredictor') THEN
    CREATE INDEX "IX_DiscoveryRuns_Source" ON "DiscoveryRuns" ("Source");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222165524_AddFormatPredictor') THEN
    CREATE INDEX "IX_EnrolmentDecisions_CohortChannelId" ON "EnrolmentDecisions" ("CohortChannelId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222165524_AddFormatPredictor') THEN
    CREATE INDEX "IX_EnrolmentDecisions_DecidedAt" ON "EnrolmentDecisions" ("DecidedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222165524_AddFormatPredictor') THEN
    CREATE INDEX "IX_EnrolmentDecisions_Source" ON "EnrolmentDecisions" ("Source");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222165524_AddFormatPredictor') THEN
    CREATE INDEX "IX_FormatDefinitions_CreatedAt" ON "FormatDefinitions" ("CreatedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222165524_AddFormatPredictor') THEN
    CREATE UNIQUE INDEX "IX_FormatDefinitions_Key" ON "FormatDefinitions" ("Key");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222165524_AddFormatPredictor') THEN
    CREATE INDEX "IX_QuotaLedgerEntries_At" ON "QuotaLedgerEntries" ("At");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222165524_AddFormatPredictor') THEN
    CREATE INDEX "IX_QuotaLedgerEntries_QuotaDay_Bucket_Source" ON "QuotaLedgerEntries" ("QuotaDay", "Bucket", "Source");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222165524_AddFormatPredictor') THEN
    CREATE INDEX "IX_QuotaLedgerEntries_Source" ON "QuotaLedgerEntries" ("Source");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222165524_AddFormatPredictor') THEN
    CREATE INDEX "IX_RetentionRuns_StartedAt" ON "RetentionRuns" ("StartedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222165524_AddFormatPredictor') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261222165524_AddFormatPredictor', '10.0.7');
    END IF;
END $EF$;
COMMIT;

