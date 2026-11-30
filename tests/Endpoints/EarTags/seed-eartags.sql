-- Ear tag seed data for EarTags.http (LREG-982). Local development only; never run against a shared environment.
--
-- Safe to re-run: it resets every tag below to its starting status and reprint count, so the requests in
-- EarTags.http can be run again from the top. Each reset of a status is recorded in eartag.eartag_history
-- (changed_by 'seed') like any other transition. Needs changelog schema/05 and schema/07 to have been applied.
--
-- Status ids: 1 NEW, 2 CANCELLED, 3 USED, 4 DEAD.
--
-- Holding 22/001/0001 (Oakfield Farm in lis-fake-service):
--   UK220001000001  NEW        -> use
--   UK220001000002  NEW        -> cancel, then reinstate
--   UK220001000003  NEW        available, left alone
--   UK220001000004  CANCELLED  cannot be used (409)
--   UK220001000005  USED       -> death, then resurrect
--   UK220001000006  DEAD       cannot be cancelled (409)
--   UK220001000007  USED       reprinted twice (replicas from the feed)
-- Holding 22/001/0002 (to show the list is per holding):
--   UK220002000001  NEW

insert into eartag.eartag (tag, status, cph, herd, order_type, order_date, status_reason, status_changed_by, reprint_count)
values ('UK220001000001', 1, '22/001/0001', '220001', 1, '2026-09-01T09:00:00Z', null, 'seed', 0),
       ('UK220001000002', 1, '22/001/0001', '220001', 1, '2026-09-01T09:00:00Z', null, 'seed', 0),
       ('UK220001000003', 1, '22/001/0001', '220001', 2, '2026-09-15T09:00:00Z', null, 'seed', 0),
       ('UK220001000004', 2, '22/001/0001', '220001', 1, '2026-09-01T09:00:00Z', 'Lost', 'seed', 0),
       ('UK220001000005', 3, '22/001/0001', '220001', 2, '2026-09-01T09:00:00Z', null, 'seed', 0),
       ('UK220001000006', 4, '22/001/0001', '220001', 2, '2026-09-01T09:00:00Z', null, 'seed', 0),
       ('UK220001000007', 3, '22/001/0001', '220001', 2, '2026-09-01T09:00:00Z', null, 'seed', 2),
       ('UK220002000001', 1, '22/001/0002', '220002', 1, '2026-09-01T09:00:00Z', null, 'seed', 0)
on conflict (tag) do update
    set status            = excluded.status,
        cph               = excluded.cph,
        herd              = excluded.herd,
        order_type        = excluded.order_type,
        order_date        = excluded.order_date,
        status_reason     = excluded.status_reason,
        status_changed_by = excluded.status_changed_by,
        reprint_count     = excluded.reprint_count;
