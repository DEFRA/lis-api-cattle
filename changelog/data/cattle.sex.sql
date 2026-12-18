--liquibase formatted sql

-- Preload data for cattle.sex. Runs on every Liquibase update (runAlways) and is
-- safe to run again: rows are inserted, or updated where they differ.

--changeset cedric.brasey:data-cattle-sex runAlways:true runOnChange:true

-- Deletes: rows to remove go here, before the upsert, so a code they free can be reused. A row still referenced
-- by another table cannot be deleted; retire it instead where the table has a flag for that.
-- delete from cattle.sex where id in (...);

insert into cattle.sex as sex (id, description)
values (0, 'Unknown'),
       (1, 'Male'),
       (2, 'Female')
on conflict (id) do update
set description = excluded.description
where (sex.description) is distinct from (excluded.description);
--rollback empty
