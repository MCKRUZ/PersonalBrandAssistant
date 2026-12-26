-- Format Predictor owner channels (slice 8): three new tables, never edited once written, no data, and one
-- widened check on three existing tables.
--
-- New tables: OwnerPredictions (the odds locked when the owner registers a channel that has not posted yet),
-- OwnerPredictionScores (each prediction's one score, once its result is due) and OwnerChannelNotes (the owner's
-- own notes). A BEFORE UPDATE trigger on each table rejects any edit; deletes (retention, cascades) still work.
--
-- Changed: the FIXTURE_ ID check on CohortChannels, CohortVideos and DiscoveryHits now covers the owner's
-- synthetic source (3) as well as the study's (1). Existing rows keep passing: no row has source 3 yet.
--
-- Idempotent: generated with `dotnet ef migrations script ... --idempotent`, so each block is guarded
-- by its migration ID in __EFMigrationsHistory and re-running it does nothing.
--
-- Covers ONLY 20261226133310_AddFormatPredictorOwner. scripts/migrate-add-format-predictor.sql,
-- -tracking.sql, -labelling.sql, -results.sql, -live.sql and -models.sql must already be applied, in that order.
--
-- Not applied anywhere. Do not run it on the Mac Mini without the owner's go-ahead.

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261226133310_AddFormatPredictorOwner') THEN
    ALTER TABLE "DiscoveryHits" DROP CONSTRAINT "CK_DiscoveryHits_FixtureIdPrefix";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261226133310_AddFormatPredictorOwner') THEN
    ALTER TABLE "CohortVideos" DROP CONSTRAINT "CK_CohortVideos_FixtureIdPrefix";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261226133310_AddFormatPredictorOwner') THEN
    ALTER TABLE "CohortChannels" DROP CONSTRAINT "CK_CohortChannels_FixtureIdPrefix";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261226133310_AddFormatPredictorOwner') THEN
    CREATE TABLE "OwnerChannelNotes" (
        "Id" uuid NOT NULL,
        "CohortChannelId" uuid NOT NULL,
        "WrittenAt" timestamp with time zone NOT NULL DEFAULT (now()),
        "Text" character varying(500) NOT NULL,
        "Source" integer NOT NULL,
        CONSTRAINT "PK_OwnerChannelNotes" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_OwnerChannelNotes_CohortChannels_CohortChannelId" FOREIGN KEY ("CohortChannelId") REFERENCES "CohortChannels" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261226133310_AddFormatPredictorOwner') THEN
    CREATE TABLE "OwnerPredictions" (
        "Id" uuid NOT NULL,
        "CohortChannelId" uuid NOT NULL,
        "Kind" integer NOT NULL,
        "ModelVersionId" uuid,
        "Level" bigint NOT NULL,
        "FormatId" uuid,
        "PlannedLength" integer NOT NULL,
        "Probability" double precision NOT NULL,
        "Low" double precision NOT NULL,
        "High" double precision NOT NULL,
        "Channels" integer NOT NULL,
        "Successes" integer,
        "Failures" integer,
        "Epoch" date,
        "OutcomeSettingsJson" jsonb NOT NULL,
        "OutcomeSettingsHash" character varying(64) NOT NULL,
        "InputsJson" jsonb NOT NULL,
        "PredictedAt" timestamp with time zone NOT NULL DEFAULT (now()),
        "Source" integer NOT NULL,
        CONSTRAINT "PK_OwnerPredictions" PRIMARY KEY ("Id"),
        CONSTRAINT "CK_OwnerPredictions_CountsOnlyForBaselines" CHECK (("Kind" = 2) = ("Successes" IS NULL) AND ("Kind" = 2) = ("Failures" IS NULL)),
        CONSTRAINT "CK_OwnerPredictions_ProbabilityInRange" CHECK ("Probability" >= 0 AND "Probability" <= 1 AND "Low" >= 0 AND "High" <= 1 AND "Low" <= "High"),
        CONSTRAINT "CK_OwnerPredictions_VersionOnlyForModelA" CHECK (("Kind" = 2) = ("ModelVersionId" IS NOT NULL)),
        CONSTRAINT "FK_OwnerPredictions_CohortChannels_CohortChannelId" FOREIGN KEY ("CohortChannelId") REFERENCES "CohortChannels" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261226133310_AddFormatPredictorOwner') THEN
    CREATE TABLE "OwnerPredictionScores" (
        "Id" uuid NOT NULL,
        "OwnerPredictionId" uuid NOT NULL,
        "ScoredAt" timestamp with time zone NOT NULL DEFAULT (now()),
        "Ending" integer NOT NULL,
        "Reached" boolean,
        "Brier" double precision,
        "WorstCaseBrier" double precision NOT NULL,
        "StoppedPosting" boolean NOT NULL,
        "ViewCountEpochsJson" jsonb NOT NULL,
        "Source" integer NOT NULL,
        CONSTRAINT "PK_OwnerPredictionScores" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_OwnerPredictionScores_OwnerPredictions_OwnerPredictionId" FOREIGN KEY ("OwnerPredictionId") REFERENCES "OwnerPredictions" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261226133310_AddFormatPredictorOwner') THEN
    ALTER TABLE "DiscoveryHits" ADD CONSTRAINT "CK_DiscoveryHits_FixtureIdPrefix" CHECK ("Source" NOT IN (1, 3) OR left("ChannelId", 8) = 'FIXTURE_');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261226133310_AddFormatPredictorOwner') THEN
    ALTER TABLE "CohortVideos" ADD CONSTRAINT "CK_CohortVideos_FixtureIdPrefix" CHECK ("Source" NOT IN (1, 3) OR left("VideoId", 8) = 'FIXTURE_');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261226133310_AddFormatPredictorOwner') THEN
    ALTER TABLE "CohortChannels" ADD CONSTRAINT "CK_CohortChannels_FixtureIdPrefix" CHECK ("Source" NOT IN (1, 3) OR left("ChannelId", 8) = 'FIXTURE_');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261226133310_AddFormatPredictorOwner') THEN
    CREATE INDEX "IX_OwnerChannelNotes_CohortChannelId_WrittenAt" ON "OwnerChannelNotes" ("CohortChannelId", "WrittenAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261226133310_AddFormatPredictorOwner') THEN
    CREATE UNIQUE INDEX "IX_OwnerPredictions_CohortChannelId_Kind_Level" ON "OwnerPredictions" ("CohortChannelId", "Kind", "Level");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261226133310_AddFormatPredictorOwner') THEN
    CREATE INDEX "IX_OwnerPredictions_PredictedAt" ON "OwnerPredictions" ("PredictedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261226133310_AddFormatPredictorOwner') THEN
    CREATE UNIQUE INDEX "IX_OwnerPredictionScores_OwnerPredictionId" ON "OwnerPredictionScores" ("OwnerPredictionId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261226133310_AddFormatPredictorOwner') THEN
    CREATE INDEX "IX_OwnerPredictionScores_ScoredAt" ON "OwnerPredictionScores" ("ScoredAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261226133310_AddFormatPredictorOwner') THEN
    CREATE TRIGGER "TR_OwnerPredictions_RejectUpdate" BEFORE UPDATE ON "OwnerPredictions" FOR EACH ROW EXECUTE FUNCTION format_predictor_reject_update();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261226133310_AddFormatPredictorOwner') THEN
    CREATE TRIGGER "TR_OwnerPredictionScores_RejectUpdate" BEFORE UPDATE ON "OwnerPredictionScores" FOR EACH ROW EXECUTE FUNCTION format_predictor_reject_update();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261226133310_AddFormatPredictorOwner') THEN
    CREATE TRIGGER "TR_OwnerChannelNotes_RejectUpdate" BEFORE UPDATE ON "OwnerChannelNotes" FOR EACH ROW EXECUTE FUNCTION format_predictor_reject_update();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261226133310_AddFormatPredictorOwner') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261226133310_AddFormatPredictorOwner', '10.0.7');
    END IF;
END $EF$;
COMMIT;

