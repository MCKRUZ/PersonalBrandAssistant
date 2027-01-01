START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20270101202728_AddIdeaSightings') THEN
    ALTER TABLE "Ideas" ADD "HeardAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20270101202728_AddIdeaSightings') THEN
    CREATE TABLE "IdeaSightings" (
        "Id" uuid NOT NULL,
        "IdeaId" uuid NOT NULL,
        "IdeaSourceId" uuid,
        "ReporterKey" character varying(250) NOT NULL,
        "ReporterName" character varying(200) NOT NULL,
        "Url" text,
        "PublishedAt" timestamp with time zone NOT NULL,
        "SeenAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_IdeaSightings" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_IdeaSightings_IdeaSources_IdeaSourceId" FOREIGN KEY ("IdeaSourceId") REFERENCES "IdeaSources" ("Id") ON DELETE SET NULL,
        CONSTRAINT "FK_IdeaSightings_Ideas_IdeaId" FOREIGN KEY ("IdeaId") REFERENCES "Ideas" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20270101202728_AddIdeaSightings') THEN
    CREATE UNIQUE INDEX "IX_IdeaSightings_IdeaId_ReporterKey" ON "IdeaSightings" ("IdeaId", "ReporterKey");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20270101202728_AddIdeaSightings') THEN
    CREATE INDEX "IX_IdeaSightings_IdeaSourceId" ON "IdeaSightings" ("IdeaSourceId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20270101202728_AddIdeaSightings') THEN
    CREATE INDEX "IX_IdeaSightings_SeenAt" ON "IdeaSightings" ("SeenAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20270101202728_AddIdeaSightings') THEN
    INSERT INTO "IdeaSightings"
        ("Id", "IdeaId", "IdeaSourceId", "ReporterKey", "ReporterName", "Url", "PublishedAt", "SeenAt")
    SELECT gen_random_uuid(), i."Id", i."IdeaSourceId",
           CASE WHEN i."IdeaSourceId" IS NULL
                THEN 'sender:' || lower(trim(i."SourceName"))
                ELSE 'feed:' || i."IdeaSourceId" END,
           i."SourceName", i."Url", i."DetectedAt", COALESCE(i."EmbeddedAt", i."DetectedAt")
    FROM "Ideas" i;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20270101202728_AddIdeaSightings') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20270101202728_AddIdeaSightings', '10.0.7');
    END IF;
END $EF$;
COMMIT;

