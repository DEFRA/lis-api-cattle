--liquibase formatted sql

-- LREG-982: the ear tag lifecycle.
--
-- Statuses (where a tag is now):      NEW, USED, CANCELLED, DEAD
-- Transitions (recorded in history):  use        NEW       -> USED
--                                     cancel     NEW       -> CANCELLED
--                                     reinstate  CANCELLED -> NEW
--                                     death      USED      -> DEAD
--                                     resurrect  DEAD      -> USED
-- Replica is not a status: the feed reports that a living animal's tag was reprinted with the same number, which
-- only increments eartag.reprint_count. REINSTATEMENT and REPLICA remain as order types, which describe how a tag was
-- ordered, not where it is now.

--changeset cedric.brasey:eartag-009-lifecycle-statuses
--comment: replace the REINSTATEMENT and REPLICA statuses (they are transitions, not states) with USED and DEAD
--preconditions onFail:HALT onError:HALT
--precondition-sql-check expectedResult:0 select count(*) from eartag.eartag where status in (3, 4)
--precondition-sql-check expectedResult:0 select count(*) from eartag.eartag_history where status in (3, 4) or previous_status in (3, 4)
update eartag.status set code = 'CANCELLED', description = 'Cancelled' where id = 2;
update eartag.status set code = 'USED', description = 'Used' where id = 3;
update eartag.status set code = 'DEAD', description = 'Dead' where id = 4;
--rollback update eartag.status set code = 'REPLICA', description = 'Replica' where id = 4;
--rollback update eartag.status set code = 'REINSTATEMENT', description = 'Re-instatement' where id = 3;
--rollback update eartag.status set code = 'CANCEL', description = 'Cancel' where id = 2;

--changeset cedric.brasey:eartag-010-transition-audit
--comment: the reason for and author of the current status (copied into history by the trigger), and the reprint count
alter table eartag.eartag
  add column status_reason     character varying,
  add column status_changed_by character varying,
  add column reprint_count     integer not null default 0,
  add constraint eartag_reprint_count_check check (reprint_count >= 0);

alter table eartag.eartag_history
  add column reason     character varying,
  add column changed_by character varying;
--rollback alter table eartag.eartag_history drop column changed_by, drop column reason;
--rollback alter table eartag.eartag drop constraint eartag_reprint_count_check, drop column reprint_count, drop column status_changed_by, drop column status_reason;

--changeset cedric.brasey:eartag-011-trigger-records-audit splitStatements:false
--comment: the transition triggers now use a function that also copies the reason and author into history
-- A new function rather than "create or replace" of record_status_transition, so the rollback only has to point the
-- triggers back at the original: Liquibase splits rollback SQL on semicolons, which breaks any $$ function body.
create function eartag.record_status_transition_with_audit() returns trigger
  language plpgsql as
$$
begin
insert into eartag.eartag_history (eartag_id, previous_status, status, reason, changed_by)
values (new.id, case when tg_op = 'UPDATE' then old.status end, new.status, new.status_reason, new.status_changed_by);
return null;
end;
$$;

drop trigger eartag_status_insert_history on eartag.eartag;
create trigger eartag_status_insert_history
  after insert on eartag.eartag
  for each row execute function eartag.record_status_transition_with_audit();

drop trigger eartag_status_update_history on eartag.eartag;
create trigger eartag_status_update_history
  after update of status on eartag.eartag
  for each row when (old.status is distinct from new.status)
    execute function eartag.record_status_transition_with_audit();
--rollback drop trigger eartag_status_update_history on eartag.eartag;
--rollback create trigger eartag_status_update_history after update of status on eartag.eartag for each row when (old.status is distinct from new.status) execute function eartag.record_status_transition();
--rollback drop trigger eartag_status_insert_history on eartag.eartag;
--rollback create trigger eartag_status_insert_history after insert on eartag.eartag for each row execute function eartag.record_status_transition();
--rollback drop function eartag.record_status_transition_with_audit();
