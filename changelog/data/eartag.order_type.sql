--liquibase formatted sql

-- Preload data for eartag.order_type. Runs on every Liquibase update (runAlways) and is
-- safe to run again: rows are inserted, or updated where they differ.

--changeset cedric.brasey:data-eartag-order-type runAlways:true runOnChange:true

-- Deletes: rows to remove go here, before the upsert, so a code they free can be reused. A row still referenced
-- by another table cannot be deleted; retire it instead where the table has a flag for that.
-- delete from eartag.order_type where id in (...);

insert into eartag.order_type as order_type (id, code, description)
values (1, 'CONVENTIONAL', 'Conventional'),
       (2, 'EID', 'EID'),
       (3, 'REINSTATEMENT', 'Reinstatement'),
       (4, 'REPLICA', 'Replica'),
       (5, 'SLAUGHTER', 'Slaughter')
on conflict (id) do update
set code = excluded.code,
    description = excluded.description
where (order_type.code, order_type.description) is distinct from (excluded.code, excluded.description);
--rollback empty
