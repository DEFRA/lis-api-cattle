--liquibase formatted sql

-- Preload data for cattle.relationship_type. Runs on every Liquibase update (runAlways) and is
-- safe to run again: rows are inserted, or updated where they differ.

--changeset cedric.brasey:data-cattle-relationship-type runAlways:true runOnChange:true

-- Deletes: rows to remove go here, before the upsert, so a code they free can be reused. A row still referenced
-- by another table cannot be deleted; retire it instead where the table has a flag for that.
-- delete from cattle.relationship_type where id in (...);

insert into cattle.relationship_type as relationship_type (id, code, description)
values (1, 'GENETIC_DAM', 'Genetic dam'),
       (2, 'SURROGATE_DAM', 'Surrogate dam'),
       (3, 'SIRE', 'Sire')
on conflict (id) do update
set code = excluded.code,
    description = excluded.description
where (relationship_type.code, relationship_type.description) is distinct from (excluded.code, excluded.description);
--rollback empty
