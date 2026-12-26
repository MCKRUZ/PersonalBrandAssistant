-- Format Predictor tracking (slice 3): seven new tables, schema only, no data.
--
-- CohortVideos, CohortVideoMetadata, CohortVideoFlags, CohortVideoText, CohortVideoSnapshots,
-- CohortVideoOutcomes, CohortChannelTracking, with their indexes, cascading foreign keys and two check
-- constraints (CK_CohortVideos_FixtureIdPrefix, CK_CohortVideoOutcomes_MissingHasNoReading).
-- Purely additive: no existing table changes.
--
-- Idempotent: generated with `dotnet ef migrations script ... --idempotent`, so each block is guarded
-- by its migration ID in __EFMigrationsHistory and re-running it does nothing.
--
-- Covers ONLY 20261222201623_AddFormatPredictorTracking. scripts/migrate-add-format-predictor.sql
-- (20261222165524_AddFormatPredictor, and the migrations its header names) must already be applied.
--
-- Not applied anywhere. Do not run it on the Mac Mini without the owner's go-ahead.

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222201623_AddFormatPredictorTracking') THEN
    CREATE TABLE "CohortChannelTracking" (
        "CohortChannelId" uuid NOT NULL,
        "StartedAt" timestamp with time zone NOT NULL,
        "Source" integer NOT NULL,
        "UploadsChecksSucceeded" integer NOT NULL,
        "UploadsChecksFailed" integer NOT NULL,
        "LastSuccessfulCheckAt" timestamp with time zone,
        "LastUploadsCheckOn" date,
        "WindowClosedAt" timestamp with time zone,
        "ConsecutiveMisses" integer NOT NULL,
        "LastMissAt" timestamp with time zone,
        "AbsentSince" timestamp with time zone,
        "LastChannelCheckOn" date,
        CONSTRAINT "PK_CohortChannelTracking" PRIMARY KEY ("CohortChannelId"),
        CONSTRAINT "FK_CohortChannelTracking_CohortChannels_CohortChannelId" FOREIGN KEY ("CohortChannelId") REFERENCES "CohortChannels" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222201623_AddFormatPredictorTracking') THEN
    CREATE TABLE "CohortVideos" (
        "Id" uuid NOT NULL,
        "VideoId" character varying(64) NOT NULL,
        "CohortChannelId" uuid NOT NULL,
        "FirstSeenAt" timestamp with time zone NOT NULL,
        "SettleBy" timestamp with time zone NOT NULL,
        "EarlySettleBy" timestamp with time zone NOT NULL,
        "Status" integer NOT NULL,
        "ConsecutiveMisses" integer NOT NULL,
        "LastMissAt" timestamp with time zone,
        "LastConfirmedAt" timestamp with time zone,
        "LastSeenAt" timestamp with time zone,
        "AbsentSince" timestamp with time zone,
        "LastConfirmCheckOn" date,
        "VanishedAt" timestamp with time zone,
        "ReappearedAt" timestamp with time zone,
        "PublishTimeMismatch" boolean NOT NULL,
        "LikelyShort" boolean,
        "Source" integer NOT NULL,
        CONSTRAINT "PK_CohortVideos" PRIMARY KEY ("Id"),
        CONSTRAINT "CK_CohortVideos_FixtureIdPrefix" CHECK ("Source" <> 1 OR left("VideoId", 8) = 'FIXTURE_'),
        CONSTRAINT "FK_CohortVideos_CohortChannels_CohortChannelId" FOREIGN KEY ("CohortChannelId") REFERENCES "CohortChannels" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222201623_AddFormatPredictorTracking') THEN
    CREATE TABLE "CohortVideoFlags" (
        "CohortVideoId" uuid NOT NULL,
        "MadeForKids" boolean NOT NULL,
        "CategoryId" character varying(32) NOT NULL,
        "RefreshedAt" timestamp with time zone NOT NULL,
        "Source" integer NOT NULL,
        CONSTRAINT "PK_CohortVideoFlags" PRIMARY KEY ("CohortVideoId"),
        CONSTRAINT "FK_CohortVideoFlags_CohortVideos_CohortVideoId" FOREIGN KEY ("CohortVideoId") REFERENCES "CohortVideos" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222201623_AddFormatPredictorTracking') THEN
    CREATE TABLE "CohortVideoMetadata" (
        "CohortVideoId" uuid NOT NULL,
        "PublishedAt" timestamp with time zone NOT NULL,
        "DurationSeconds" integer NOT NULL,
        "RefreshedAt" timestamp with time zone NOT NULL,
        "Source" integer NOT NULL,
        CONSTRAINT "PK_CohortVideoMetadata" PRIMARY KEY ("CohortVideoId"),
        CONSTRAINT "FK_CohortVideoMetadata_CohortVideos_CohortVideoId" FOREIGN KEY ("CohortVideoId") REFERENCES "CohortVideos" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222201623_AddFormatPredictorTracking') THEN
    CREATE TABLE "CohortVideoOutcomes" (
        "CohortVideoId" uuid NOT NULL,
        "Day" integer NOT NULL,
        "SettledAt" timestamp with time zone NOT NULL,
        "DueAt" timestamp with time zone NOT NULL,
        "Status" integer NOT NULL,
        "AgeHours" double precision,
        "Level1" bigint NOT NULL,
        "Level2" bigint NOT NULL,
        "Level3" bigint NOT NULL,
        "ReachedLevel1" boolean,
        "ReachedLevel2" boolean,
        "ReachedLevel3" boolean,
        "EpochStartedOn" date,
        "CrossedEpochChange" boolean NOT NULL,
        "LikelyShort" boolean,
        "Source" integer NOT NULL,
        CONSTRAINT "PK_CohortVideoOutcomes" PRIMARY KEY ("CohortVideoId", "Day"),
        CONSTRAINT "CK_CohortVideoOutcomes_MissingHasNoReading" CHECK (("Status" = 2 AND "AgeHours" IS NULL AND "ReachedLevel1" IS NULL AND "ReachedLevel2" IS NULL AND "ReachedLevel3" IS NULL) OR ("Status" <> 2 AND "AgeHours" IS NOT NULL AND "ReachedLevel1" IS NOT NULL AND "ReachedLevel2" IS NOT NULL AND "ReachedLevel3" IS NOT NULL)),
        CONSTRAINT "FK_CohortVideoOutcomes_CohortVideos_CohortVideoId" FOREIGN KEY ("CohortVideoId") REFERENCES "CohortVideos" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222201623_AddFormatPredictorTracking') THEN
    CREATE TABLE "CohortVideoSnapshots" (
        "Id" uuid NOT NULL,
        "CohortVideoId" uuid NOT NULL,
        "CapturedOn" date NOT NULL,
        "Views" bigint NOT NULL,
        "Likes" bigint,
        "Comments" bigint,
        "CapturedAt" timestamp with time zone NOT NULL,
        "Source" integer NOT NULL,
        CONSTRAINT "PK_CohortVideoSnapshots" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_CohortVideoSnapshots_CohortVideos_CohortVideoId" FOREIGN KEY ("CohortVideoId") REFERENCES "CohortVideos" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222201623_AddFormatPredictorTracking') THEN
    CREATE TABLE "CohortVideoText" (
        "CohortVideoId" uuid NOT NULL,
        "Title" text NOT NULL,
        "RefreshedAt" timestamp with time zone NOT NULL,
        "Source" integer NOT NULL,
        CONSTRAINT "PK_CohortVideoText" PRIMARY KEY ("CohortVideoId"),
        CONSTRAINT "FK_CohortVideoText_CohortVideos_CohortVideoId" FOREIGN KEY ("CohortVideoId") REFERENCES "CohortVideos" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222201623_AddFormatPredictorTracking') THEN
    CREATE INDEX "IX_CohortChannelTracking_Source" ON "CohortChannelTracking" ("Source");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222201623_AddFormatPredictorTracking') THEN
    CREATE INDEX "IX_CohortChannelTracking_StartedAt" ON "CohortChannelTracking" ("StartedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222201623_AddFormatPredictorTracking') THEN
    CREATE INDEX "IX_CohortVideoFlags_RefreshedAt" ON "CohortVideoFlags" ("RefreshedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222201623_AddFormatPredictorTracking') THEN
    CREATE INDEX "IX_CohortVideoFlags_Source" ON "CohortVideoFlags" ("Source");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222201623_AddFormatPredictorTracking') THEN
    CREATE INDEX "IX_CohortVideoMetadata_RefreshedAt" ON "CohortVideoMetadata" ("RefreshedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222201623_AddFormatPredictorTracking') THEN
    CREATE INDEX "IX_CohortVideoMetadata_Source" ON "CohortVideoMetadata" ("Source");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222201623_AddFormatPredictorTracking') THEN
    CREATE INDEX "IX_CohortVideoOutcomes_SettledAt" ON "CohortVideoOutcomes" ("SettledAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222201623_AddFormatPredictorTracking') THEN
    CREATE INDEX "IX_CohortVideoOutcomes_Source" ON "CohortVideoOutcomes" ("Source");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222201623_AddFormatPredictorTracking') THEN
    CREATE INDEX "IX_CohortVideos_AbsentSince" ON "CohortVideos" ("AbsentSince");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222201623_AddFormatPredictorTracking') THEN
    CREATE INDEX "IX_CohortVideos_CohortChannelId" ON "CohortVideos" ("CohortChannelId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222201623_AddFormatPredictorTracking') THEN
    CREATE INDEX "IX_CohortVideos_EarlySettleBy" ON "CohortVideos" ("EarlySettleBy");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222201623_AddFormatPredictorTracking') THEN
    CREATE INDEX "IX_CohortVideos_FirstSeenAt" ON "CohortVideos" ("FirstSeenAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222201623_AddFormatPredictorTracking') THEN
    CREATE INDEX "IX_CohortVideos_LastConfirmedAt" ON "CohortVideos" ("LastConfirmedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222201623_AddFormatPredictorTracking') THEN
    CREATE INDEX "IX_CohortVideos_SettleBy" ON "CohortVideos" ("SettleBy");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222201623_AddFormatPredictorTracking') THEN
    CREATE INDEX "IX_CohortVideos_Source" ON "CohortVideos" ("Source");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222201623_AddFormatPredictorTracking') THEN
    CREATE INDEX "IX_CohortVideos_Status" ON "CohortVideos" ("Status");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222201623_AddFormatPredictorTracking') THEN
    CREATE UNIQUE INDEX "IX_CohortVideos_VideoId" ON "CohortVideos" ("VideoId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222201623_AddFormatPredictorTracking') THEN
    CREATE INDEX "IX_CohortVideoSnapshots_CapturedAt" ON "CohortVideoSnapshots" ("CapturedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222201623_AddFormatPredictorTracking') THEN
    CREATE UNIQUE INDEX "IX_CohortVideoSnapshots_CohortVideoId_CapturedOn" ON "CohortVideoSnapshots" ("CohortVideoId", "CapturedOn");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222201623_AddFormatPredictorTracking') THEN
    CREATE INDEX "IX_CohortVideoSnapshots_Source" ON "CohortVideoSnapshots" ("Source");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222201623_AddFormatPredictorTracking') THEN
    CREATE INDEX "IX_CohortVideoText_RefreshedAt" ON "CohortVideoText" ("RefreshedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222201623_AddFormatPredictorTracking') THEN
    CREATE INDEX "IX_CohortVideoText_Source" ON "CohortVideoText" ("Source");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261222201623_AddFormatPredictorTracking') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261222201623_AddFormatPredictorTracking', '10.0.7');
    END IF;
END $EF$;
COMMIT;

