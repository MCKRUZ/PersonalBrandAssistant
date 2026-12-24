-- Format Predictor results (slice 5): two new columns and one dropped column on CohortChannels, no data.
--
-- Owner decision Q23: a channel takes its format's slot at first sight, so deferral and the weekly re-check
-- are gone. Dropped: CohortChannels.NextEvaluationAt. Added: CohortChannels.UploadsSeenAtEnrolment (integer)
-- and CohortChannels.UploadsPerWeekAtEnrolment (double precision), both nullable, set only at enrolment.
--
-- Nothing is converted, because no live data exists. A developer database holding Deferred rows (channel
-- Status 1 or decision Outcome 2, from fixture runs before slice 5) is refused by the first block: reset it.
--
-- Idempotent: generated with `dotnet ef migrations script ... --idempotent`, so each block is guarded
-- by its migration ID in __EFMigrationsHistory and re-running it does nothing.
--
-- Covers ONLY 20261223234139_AddFormatPredictorResults. scripts/migrate-add-format-predictor.sql,
-- scripts/migrate-add-format-predictor-tracking.sql and scripts/migrate-add-format-predictor-labelling.sql
-- must already be applied, in that order.
--
-- Not applied anywhere. Do not run it on the Mac Mini without the owner's go-ahead.

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261223234139_AddFormatPredictorResults')
        AND (EXISTS(SELECT 1 FROM "CohortChannels" WHERE "Status" = 1)
            OR EXISTS(SELECT 1 FROM "EnrolmentDecisions" WHERE "Outcome" = 2)) THEN
    RAISE EXCEPTION 'Deferred channels or decisions exist. They only come from fixture runs before slice 5: reset this database instead.';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261223234139_AddFormatPredictorResults') THEN
    ALTER TABLE "CohortChannels" DROP COLUMN "NextEvaluationAt";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261223234139_AddFormatPredictorResults') THEN
    ALTER TABLE "CohortChannels" ADD "UploadsPerWeekAtEnrolment" double precision;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261223234139_AddFormatPredictorResults') THEN
    ALTER TABLE "CohortChannels" ADD "UploadsSeenAtEnrolment" integer;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261223234139_AddFormatPredictorResults') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261223234139_AddFormatPredictorResults', '10.0.7');
    END IF;
END $EF$;
COMMIT;

