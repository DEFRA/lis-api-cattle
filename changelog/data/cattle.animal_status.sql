--liquibase formatted sql

-- Preload data for cattle.animal_status. Runs on every Liquibase update (runAlways) and is
-- safe to run again: rows are inserted, or updated where they differ.

--changeset cedric.brasey:data-cattle-animal-status runAlways:true runOnChange:true

-- Deletes: rows to remove go here, before the upsert, so a code they free can be reused. A row still referenced
-- by another table cannot be deleted; retire it instead where the table has a flag for that.
-- delete from cattle.animal_status where id in (...);

insert into cattle.animal_status as animal_status (id, code, description)
values (0, 'UNKNOWN', 'Unknown'),
       (1, 'NEW', 'New'),
       (2, 'PROCESSING', 'Processing'),
       (3, 'ACTIVE', 'Active'),
       (4, 'SUSPENDED', 'Suspended')
on conflict (id) do update
set code = excluded.code,
    description = excluded.description
where (animal_status.code, animal_status.description) is distinct from (excluded.code, excluded.description);
--rollback empty
