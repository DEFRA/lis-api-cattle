--liquibase formatted sql

-- Preload data for eartag.status. Runs on every Liquibase update (runAlways) and is
-- safe to run again: rows are inserted, or updated where they differ.

--changeset cedric.brasey:data-eartag-status runAlways:true runOnChange:true

-- Deletes: rows to remove go here, before the upsert, so a code they free can be reused. A row still referenced
-- by another table cannot be deleted; retire it instead where the table has a flag for that.
-- delete from eartag.status where id in (...);

insert into eartag.status as status (id, code, description)
values (1, 'NEW', 'New'),
       (2, 'CANCELLED', 'Cancelled'),
       (3, 'USED', 'Used'),
       (4, 'DEAD', 'Dead')
on conflict (id) do update
set code = excluded.code,
    description = excluded.description
where (status.code, status.description) is distinct from (excluded.code, excluded.description);
--rollback empty
