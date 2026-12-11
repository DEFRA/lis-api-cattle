--liquibase formatted sql

-- Test container seed data. Runs after the schema changelogs; never run against a shared environment.

--changeset cedric.brasey:testcontainer-001-eartags runAlways:true context:TESTCONTAINER
--comment: 20 usable (NEW) ear tags for each of the holdings 22/001/0001 to 22/007/0007 (herd marks 220001 to 220007), e.g. UK220001700001 to UK220001700020
insert into eartag.eartag (tag, status, cph, herd, order_type, order_date, status_changed_by)
select 'UK' || herd.mark || '7' || lpad(tag.n::text, 5, '0'),
       1,                       -- NEW
       '22/' || lpad(holding.n::text, 3, '0') || '/'  || lpad(holding.n::text, 4, '0'),
       herd.mark,
       1,                       -- CONVENTIONAL
       '2026-09-01T09:00:00Z',
       'testcontainer'
from generate_series(1, 7) as holding(n)                                   -- outer loop: holdings
       cross join lateral (select '22' || lpad(holding.n::text, 4, '0') as mark) as herd
       cross join generate_series(1, 20) as tag(n)                         -- inner loop: tags per holding
on conflict (tag) do nothing;
--rollback delete from eartag.eartag where tag ~ '^UK22000[1-7]7[0-9]{5}$' and status_changed_by = 'testcontainer';
