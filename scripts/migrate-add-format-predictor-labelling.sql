-- Format Predictor labelling (slice 4): five new tables and one new column, schema only, no data.
--
-- New: VideoLabels, LabellerVersionRecords, LabellingCalls, LabelCheckSamples, LabelCheckItems, with their
-- indexes (including IX_LabelCheckSamples_OneOpenPerVersion, a partial unique index) and foreign keys.
-- Changed: CohortVideos gains a nullable TitleChangedAt column. Purely additive: nothing is dropped or rewritten.
--
-- Idempotent: generated with `dotnet ef migrations script ... --idempotent`, so each block is guarded
-- by its migration ID in __EFMigrationsHistory and re-running it does nothing.
--
-- Covers ONLY 20261223171326_AddFormatPredictorLabelling. scripts/migrate-add-format-predictor.sql and
-- scripts/migrate-add-format-predictor-tracking.sql must already be applied, in that order.
--
-- Not applied anywhere. Do not run it on the Mac Mini without the owner's go-ahead.

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261223171326_AddFormatPredictorLabelling') THEN
    ALTER TABLE "CohortVideos" ADD "TitleChangedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261223171326_AddFormatPredictorLabelling') THEN
    CREATE TABLE "LabelCheckSamples" (
        "Id" uuid NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "Seed" integer NOT NULL,
        "LabellerVersion" character varying(32) NOT NULL,
        "RequestedSize" integer NOT NULL,
        "DrawnSize" integer NOT NULL,
        "EligibleVideos" integer NOT NULL,
        "EligibleChannels" integer NOT NULL,
        "Source" integer NOT NULL,
        "ClosedAt" timestamp with time zone,
        "FormatAgreements" integer,
        "StoryAgreements" integer,
        "BothAgreements" integer,
        "Answered" integer,
        "Excluded" integer,
        "Gate" integer,
        CONSTRAINT "PK_LabelCheckSamples" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261223171326_AddFormatPredictorLabelling') THEN
    CREATE TABLE "LabellerVersionRecords" (
        "Source" integer NOT NULL,
        "LabellerVersion" character varying(32) NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "PromptHash" character varying(64) NOT NULL,
        "FormatIds" jsonb NOT NULL,
        "CheckGate" integer,
        "CheckClosedAt" timestamp with time zone,
        "CheckSampleId" uuid,
        CONSTRAINT "PK_LabellerVersionRecords" PRIMARY KEY ("Source", "LabellerVersion")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261223171326_AddFormatPredictorLabelling') THEN
    CREATE TABLE "LabellingCalls" (
        "Id" uuid NOT NULL,
        "At" timestamp with time zone NOT NULL,
        "QuotaDay" date NOT NULL,
        "CohortVideoId" uuid NOT NULL,
        "LabellerVersion" character varying(32) NOT NULL,
        "Source" integer NOT NULL,
        CONSTRAINT "PK_LabellingCalls" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261223171326_AddFormatPredictorLabelling') THEN
    CREATE TABLE "VideoLabels" (
        "Id" uuid NOT NULL,
        "CohortVideoId" uuid NOT NULL,
        "LabellerVersion" character varying(32) NOT NULL,
        "RequestedModel" character varying(128) NOT NULL,
        "PromptHash" character varying(64) NOT NULL,
        "Calls" integer NOT NULL,
        "Attempts" integer NOT NULL,
        "CallFailures" integer NOT NULL,
        "FirstAttemptAt" timestamp with time zone NOT NULL,
        "LastAttemptAt" timestamp with time zone,
        "LastError" character varying(32),
        "ExhaustedAt" timestamp with time zone,
        "LabelledAt" timestamp with time zone,
        "FormatDefinitionId" uuid,
        "IsNoneOfThese" boolean NOT NULL,
        "StoryType" integer,
        "Source" integer NOT NULL,
        CONSTRAINT "PK_VideoLabels" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_VideoLabels_CohortVideos_CohortVideoId" FOREIGN KEY ("CohortVideoId") REFERENCES "CohortVideos" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_VideoLabels_FormatDefinitions_FormatDefinitionId" FOREIGN KEY ("FormatDefinitionId") REFERENCES "FormatDefinitions" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261223171326_AddFormatPredictorLabelling') THEN
    CREATE TABLE "LabelCheckItems" (
        "SampleId" uuid NOT NULL,
        "Position" integer NOT NULL,
        "CohortVideoId" uuid,
        "CreatedAt" timestamp with time zone NOT NULL,
        "LlmFormatDefinitionId" uuid,
        "LlmIsNoneOfThese" boolean NOT NULL,
        "LlmStoryType" integer,
        "LlmFailed" boolean NOT NULL,
        "OwnerFormatDefinitionId" uuid,
        "OwnerIsNoneOfThese" boolean NOT NULL,
        "OwnerStoryType" integer,
        "AnsweredAt" timestamp with time zone,
        "DroppedAt" timestamp with time zone,
        "DropReason" integer,
        "Source" integer NOT NULL,
        CONSTRAINT "PK_LabelCheckItems" PRIMARY KEY ("SampleId", "Position"),
        CONSTRAINT "FK_LabelCheckItems_CohortVideos_CohortVideoId" FOREIGN KEY ("CohortVideoId") REFERENCES "CohortVideos" ("Id") ON DELETE SET NULL,
        CONSTRAINT "FK_LabelCheckItems_FormatDefinitions_LlmFormatDefinitionId" FOREIGN KEY ("LlmFormatDefinitionId") REFERENCES "FormatDefinitions" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_LabelCheckItems_FormatDefinitions_OwnerFormatDefinitionId" FOREIGN KEY ("OwnerFormatDefinitionId") REFERENCES "FormatDefinitions" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_LabelCheckItems_LabelCheckSamples_SampleId" FOREIGN KEY ("SampleId") REFERENCES "LabelCheckSamples" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261223171326_AddFormatPredictorLabelling') THEN
    CREATE INDEX "IX_LabelCheckItems_CohortVideoId" ON "LabelCheckItems" ("CohortVideoId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261223171326_AddFormatPredictorLabelling') THEN
    CREATE INDEX "IX_LabelCheckItems_CreatedAt" ON "LabelCheckItems" ("CreatedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261223171326_AddFormatPredictorLabelling') THEN
    CREATE INDEX "IX_LabelCheckItems_LlmFormatDefinitionId" ON "LabelCheckItems" ("LlmFormatDefinitionId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261223171326_AddFormatPredictorLabelling') THEN
    CREATE INDEX "IX_LabelCheckItems_OwnerFormatDefinitionId" ON "LabelCheckItems" ("OwnerFormatDefinitionId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261223171326_AddFormatPredictorLabelling') THEN
    CREATE INDEX "IX_LabelCheckSamples_CreatedAt" ON "LabelCheckSamples" ("CreatedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261223171326_AddFormatPredictorLabelling') THEN
    CREATE UNIQUE INDEX "IX_LabelCheckSamples_OneOpenPerVersion" ON "LabelCheckSamples" ("Source", "LabellerVersion") WHERE "ClosedAt" IS NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261223171326_AddFormatPredictorLabelling') THEN
    CREATE INDEX "IX_LabellingCalls_At" ON "LabellingCalls" ("At");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261223171326_AddFormatPredictorLabelling') THEN
    CREATE INDEX "IX_LabellingCalls_QuotaDay_Source" ON "LabellingCalls" ("QuotaDay", "Source");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261223171326_AddFormatPredictorLabelling') THEN
    CREATE UNIQUE INDEX "IX_VideoLabels_CohortVideoId_LabellerVersion" ON "VideoLabels" ("CohortVideoId", "LabellerVersion");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261223171326_AddFormatPredictorLabelling') THEN
    CREATE INDEX "IX_VideoLabels_FirstAttemptAt" ON "VideoLabels" ("FirstAttemptAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261223171326_AddFormatPredictorLabelling') THEN
    CREATE INDEX "IX_VideoLabels_FormatDefinitionId" ON "VideoLabels" ("FormatDefinitionId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261223171326_AddFormatPredictorLabelling') THEN
    CREATE INDEX "IX_VideoLabels_Source" ON "VideoLabels" ("Source");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261223171326_AddFormatPredictorLabelling') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261223171326_AddFormatPredictorLabelling', '10.0.7');
    END IF;
END $EF$;
COMMIT;

