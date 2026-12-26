-- Format Predictor models (slice 7): six new tables, never edited once written, no data.
--
-- New tables: ModelFeatureSnapshots (one feature record per channel and model, written at day 21 for A and
-- day 30 for B), FormatModelFreezes (one per source: the frozen settings and test plan), FormatModelVersions
-- (the fitted models, stored only here, never in the repo), FormatPredictions (one per model version and test
-- channel, saved before the channel's result is due), FormatModelVerdicts (the one-time score) and
-- FormatVerdictChannels (who was scored). A BEFORE UPDATE trigger on each table rejects any edit; deletes
-- (retention, cascades) still work.
--
-- Idempotent: generated with `dotnet ef migrations script ... --idempotent`, so each block is guarded
-- by its migration ID in __EFMigrationsHistory and re-running it does nothing.
--
-- Covers ONLY 20261224222124_AddFormatPredictorModels. scripts/migrate-add-format-predictor.sql,
-- -tracking.sql, -labelling.sql, -results.sql and -live.sql must already be applied, in that order.
--
-- Not applied anywhere. Do not run it on the Mac Mini without the owner's go-ahead.

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224222124_AddFormatPredictorModels') THEN
    CREATE TABLE "FormatModelFreezes" (
        "Id" uuid NOT NULL,
        "FrozenAt" timestamp with time zone NOT NULL,
        "OutcomeSettingsJson" jsonb NOT NULL,
        "OutcomeSettingsHash" character varying(64) NOT NULL,
        "RangeTail" double precision NOT NULL,
        "AcceptedLabellerVersions" jsonb NOT NULL,
        "FormatIds" jsonb NOT NULL,
        "SlotsPerFormat" integer NOT NULL,
        "TestCloseBy" timestamp with time zone NOT NULL,
        "GraceDays" integer NOT NULL,
        "TrainingChannels" integer NOT NULL,
        "Epoch" date,
        "Source" integer NOT NULL,
        CONSTRAINT "PK_FormatModelFreezes" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224222124_AddFormatPredictorModels') THEN
    CREATE TABLE "ModelFeatureSnapshots" (
        "Id" uuid NOT NULL,
        "CohortChannelId" uuid NOT NULL,
        "Model" integer NOT NULL,
        "AsOfAt" timestamp with time zone NOT NULL,
        "WrittenAt" timestamp with time zone NOT NULL,
        "IsLate" boolean NOT NULL,
        "FeaturesJson" jsonb NOT NULL,
        "Source" integer NOT NULL,
        CONSTRAINT "PK_ModelFeatureSnapshots" PRIMARY KEY ("Id"),
        CONSTRAINT "CK_ModelFeatureSnapshots_ModelIsAOrB" CHECK ("Model" IN (2, 3)),
        CONSTRAINT "FK_ModelFeatureSnapshots_CohortChannels_CohortChannelId" FOREIGN KEY ("CohortChannelId") REFERENCES "CohortChannels" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224222124_AddFormatPredictorModels') THEN
    CREATE TABLE "FormatModelVerdicts" (
        "Id" uuid NOT NULL,
        "FreezeId" uuid NOT NULL,
        "TestClosedAt" timestamp with time zone NOT NULL,
        "CloseReason" integer NOT NULL,
        "ScoredAt" timestamp with time zone NOT NULL,
        "ModelA" integer NOT NULL,
        "ModelB" integer NOT NULL,
        "TestChannels" integer NOT NULL,
        "ScoredChannels" integer NOT NULL,
        "FiguresJson" jsonb NOT NULL,
        "OutcomeSettingsHash" character varying(64) NOT NULL,
        "Source" integer NOT NULL,
        CONSTRAINT "PK_FormatModelVerdicts" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_FormatModelVerdicts_FormatModelFreezes_FreezeId" FOREIGN KEY ("FreezeId") REFERENCES "FormatModelFreezes" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224222124_AddFormatPredictorModels') THEN
    CREATE TABLE "FormatModelVersions" (
        "Id" uuid NOT NULL,
        "FreezeId" uuid NOT NULL,
        "Kind" integer NOT NULL,
        "Level" bigint NOT NULL,
        "TrainingChannels" integer NOT NULL,
        "TrainingSuccesses" integer NOT NULL,
        "FeatureSetVersion" character varying(32) NOT NULL,
        "Seed" integer NOT NULL,
        "Penalty" double precision,
        "ModelJson" jsonb NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "Source" integer NOT NULL,
        CONSTRAINT "PK_FormatModelVersions" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_FormatModelVersions_FormatModelFreezes_FreezeId" FOREIGN KEY ("FreezeId") REFERENCES "FormatModelFreezes" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224222124_AddFormatPredictorModels') THEN
    CREATE TABLE "FormatVerdictChannels" (
        "VerdictId" uuid NOT NULL,
        "CohortChannelId" uuid NOT NULL,
        "Succeeded" boolean NOT NULL,
        "ScoredAt" timestamp with time zone NOT NULL,
        "Source" integer NOT NULL,
        CONSTRAINT "PK_FormatVerdictChannels" PRIMARY KEY ("VerdictId", "CohortChannelId"),
        CONSTRAINT "FK_FormatVerdictChannels_CohortChannels_CohortChannelId" FOREIGN KEY ("CohortChannelId") REFERENCES "CohortChannels" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_FormatVerdictChannels_FormatModelVerdicts_VerdictId" FOREIGN KEY ("VerdictId") REFERENCES "FormatModelVerdicts" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224222124_AddFormatPredictorModels') THEN
    CREATE TABLE "FormatPredictions" (
        "Id" uuid NOT NULL,
        "VersionId" uuid NOT NULL,
        "CohortChannelId" uuid NOT NULL,
        "SnapshotId" uuid NOT NULL,
        "PredictedAt" timestamp with time zone NOT NULL DEFAULT (now()),
        "Probability" double precision NOT NULL,
        "Source" integer NOT NULL,
        CONSTRAINT "PK_FormatPredictions" PRIMARY KEY ("Id"),
        CONSTRAINT "CK_FormatPredictions_ProbabilityInRange" CHECK ("Probability" >= 0 AND "Probability" <= 1),
        CONSTRAINT "FK_FormatPredictions_CohortChannels_CohortChannelId" FOREIGN KEY ("CohortChannelId") REFERENCES "CohortChannels" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_FormatPredictions_FormatModelVersions_VersionId" FOREIGN KEY ("VersionId") REFERENCES "FormatModelVersions" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_FormatPredictions_ModelFeatureSnapshots_SnapshotId" FOREIGN KEY ("SnapshotId") REFERENCES "ModelFeatureSnapshots" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224222124_AddFormatPredictorModels') THEN
    CREATE INDEX "IX_FormatModelFreezes_FrozenAt" ON "FormatModelFreezes" ("FrozenAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224222124_AddFormatPredictorModels') THEN
    CREATE UNIQUE INDEX "IX_FormatModelFreezes_Source" ON "FormatModelFreezes" ("Source");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224222124_AddFormatPredictorModels') THEN
    CREATE UNIQUE INDEX "IX_FormatModelVerdicts_FreezeId" ON "FormatModelVerdicts" ("FreezeId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224222124_AddFormatPredictorModels') THEN
    CREATE INDEX "IX_FormatModelVerdicts_ScoredAt" ON "FormatModelVerdicts" ("ScoredAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224222124_AddFormatPredictorModels') THEN
    CREATE INDEX "IX_FormatModelVersions_CreatedAt" ON "FormatModelVersions" ("CreatedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224222124_AddFormatPredictorModels') THEN
    CREATE UNIQUE INDEX "IX_FormatModelVersions_FreezeId_Kind_Level" ON "FormatModelVersions" ("FreezeId", "Kind", "Level");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224222124_AddFormatPredictorModels') THEN
    CREATE INDEX "IX_FormatPredictions_CohortChannelId" ON "FormatPredictions" ("CohortChannelId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224222124_AddFormatPredictorModels') THEN
    CREATE INDEX "IX_FormatPredictions_PredictedAt" ON "FormatPredictions" ("PredictedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224222124_AddFormatPredictorModels') THEN
    CREATE INDEX "IX_FormatPredictions_SnapshotId" ON "FormatPredictions" ("SnapshotId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224222124_AddFormatPredictorModels') THEN
    CREATE UNIQUE INDEX "IX_FormatPredictions_VersionId_CohortChannelId" ON "FormatPredictions" ("VersionId", "CohortChannelId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224222124_AddFormatPredictorModels') THEN
    CREATE INDEX "IX_FormatVerdictChannels_CohortChannelId" ON "FormatVerdictChannels" ("CohortChannelId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224222124_AddFormatPredictorModels') THEN
    CREATE INDEX "IX_FormatVerdictChannels_ScoredAt" ON "FormatVerdictChannels" ("ScoredAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224222124_AddFormatPredictorModels') THEN
    CREATE UNIQUE INDEX "IX_ModelFeatureSnapshots_CohortChannelId_Model" ON "ModelFeatureSnapshots" ("CohortChannelId", "Model");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224222124_AddFormatPredictorModels') THEN
    CREATE INDEX "IX_ModelFeatureSnapshots_Source" ON "ModelFeatureSnapshots" ("Source");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224222124_AddFormatPredictorModels') THEN
    CREATE INDEX "IX_ModelFeatureSnapshots_WrittenAt" ON "ModelFeatureSnapshots" ("WrittenAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224222124_AddFormatPredictorModels') THEN
    CREATE FUNCTION format_predictor_reject_update() RETURNS trigger LANGUAGE plpgsql AS $$
    BEGIN
        RAISE EXCEPTION '% rows are never edited once saved (slice 7 plan 4.2)', TG_TABLE_NAME;
    END;
    $$;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224222124_AddFormatPredictorModels') THEN
    CREATE TRIGGER "TR_ModelFeatureSnapshots_RejectUpdate" BEFORE UPDATE ON "ModelFeatureSnapshots" FOR EACH ROW EXECUTE FUNCTION format_predictor_reject_update();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224222124_AddFormatPredictorModels') THEN
    CREATE TRIGGER "TR_FormatModelFreezes_RejectUpdate" BEFORE UPDATE ON "FormatModelFreezes" FOR EACH ROW EXECUTE FUNCTION format_predictor_reject_update();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224222124_AddFormatPredictorModels') THEN
    CREATE TRIGGER "TR_FormatModelVersions_RejectUpdate" BEFORE UPDATE ON "FormatModelVersions" FOR EACH ROW EXECUTE FUNCTION format_predictor_reject_update();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224222124_AddFormatPredictorModels') THEN
    CREATE TRIGGER "TR_FormatPredictions_RejectUpdate" BEFORE UPDATE ON "FormatPredictions" FOR EACH ROW EXECUTE FUNCTION format_predictor_reject_update();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224222124_AddFormatPredictorModels') THEN
    CREATE TRIGGER "TR_FormatModelVerdicts_RejectUpdate" BEFORE UPDATE ON "FormatModelVerdicts" FOR EACH ROW EXECUTE FUNCTION format_predictor_reject_update();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224222124_AddFormatPredictorModels') THEN
    CREATE TRIGGER "TR_FormatVerdictChannels_RejectUpdate" BEFORE UPDATE ON "FormatVerdictChannels" FOR EACH ROW EXECUTE FUNCTION format_predictor_reject_update();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261224222124_AddFormatPredictorModels') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261224222124_AddFormatPredictorModels', '10.0.7');
    END IF;
END $EF$;
COMMIT;

