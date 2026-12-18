--liquibase formatted sql

-- The baseline. The database is built from scratch: every table has a bigint identity key, and the tables are split
-- into one schema per domain.
--
--   eartag    the ear tags issued to keepers and their lifecycle
--   intake    the bundles exactly as they were received, and what was wrong with their shape
--   cattle    the LIS record of each animal: birth, where it is now, death
--   movement  the journeys between holdings, one row per journey with its off and on sides
--   cts       everything the temporary CTS integration needs, so retiring CTS means dropping the schema
--
-- Foreign keys cross between the core schemas (eartag, intake, cattle, movement). The cts schema takes none: it holds
-- the submission's public reference as a plain value, so it can be dropped without touching LIS.
--
-- Liquibase's own tables stay in public; nothing of the service's lives there.

--changeset cedric.brasey:baseline-001-app-role splitStatements:false
--comment: CDP provisions lis_api_cattle before migrations run, so this does nothing there. The pipeline's throwaway
--comment: database only has the DDL role, so create the app role there (without login) for the grants that follow.
do
$$
begin
    if not exists (select 1 from pg_roles where rolname = 'lis_api_cattle') then
        create role lis_api_cattle nologin;
    end if;
end;
$$;
--rollback select 1;
