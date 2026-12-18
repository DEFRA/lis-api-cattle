--liquibase formatted sql

-- LIS is the primary record of where each animal is (LREG-1061). A move bundle is applied to these tables first and
-- then sent to CTS, which is only fed until it is retired.
--
-- One movement row is one journey: the animal comes off one holding (the off side) and goes on to another (the on
-- side). Each side is reported by its own keeper, usually in a different bundle, so each side has its own date,
-- report time, confirmation status, confirmer, submission and CTS status.
--
-- Side statuses:  expected   inferred from the other side's report; its own keeper has not reported it
--                 confirmed  reported by its own keeper (a keeper can only confirm their own side)
--                 disputed   its keeper denies it
--                 rejected   turned down; ignored when working out where the animal is
--
-- A birth is a journey with only an on side, at the birth holding. A death is a journey off the owner's holding on to
-- a slaughterhouse or knackers yard; the animal is dead from the moment the off is reported.

--changeset cedric.brasey:baseline-movement-001-schema
create schema if not exists movement;
alter schema movement owner to lis_api_cattle_ddl;
grant usage on schema movement to lis_api_cattle;
alter default privileges for role lis_api_cattle_ddl in schema movement
  grant select, insert, update, delete on tables to lis_api_cattle;
alter default privileges for role lis_api_cattle_ddl in schema movement
  grant usage, select on sequences to lis_api_cattle;
--rollback drop schema movement;

--changeset cedric.brasey:baseline-movement-002-movement
create table movement.movement
(
  id                bigint                   not null generated always as identity,
  animal_id         bigint                   not null,
  reason            text                     not null,

  off_cph           text,
  off_date          date,
  off_reported_at   timestamp with time zone,
  off_status        text,
  off_confirmed_at  timestamp with time zone,
  off_confirmed_by  text,
  off_submission_id bigint,
  off_cts_status    text,
  off_cts_error     text,

  on_cph            text,
  on_date           date,
  on_reported_at    timestamp with time zone,
  on_status         text,
  on_confirmed_at   timestamp with time zone,
  on_confirmed_by   text,
  on_submission_id  bigint,
  on_cts_status     text,
  on_cts_error      text,

  last_changed_by   text                     not null,
  created_at        timestamp with time zone not null default now(),
  updated_at        timestamp with time zone,

  constraint movement_pk primary key (id),
  constraint movement_animal_id_fk foreign key (animal_id) references cattle.animal (id),
  constraint movement_off_submission_id_fk foreign key (off_submission_id) references intake.submission (id),
  constraint movement_on_submission_id_fk foreign key (on_submission_id) references intake.submission (id),
  constraint movement_reason_check check (reason in ('birth', 'move', 'death', 'migrated')),
  constraint movement_has_a_side_check check (off_cph is not null or on_cph is not null),
  constraint movement_off_side_check check ((off_cph is null) = (off_status is null)),
  constraint movement_on_side_check check ((on_cph is null) = (on_status is null)),
  constraint movement_off_status_check check (off_status in ('expected', 'confirmed', 'disputed', 'rejected')),
  constraint movement_on_status_check check (on_status in ('expected', 'confirmed', 'disputed', 'rejected')),
  constraint movement_off_confirmed_check
    check (off_status is distinct from 'confirmed' or (off_confirmed_at is not null and off_confirmed_by is not null)),
  constraint movement_on_confirmed_check
    check (on_status is distinct from 'confirmed' or (on_confirmed_at is not null and on_confirmed_by is not null)),
  constraint movement_off_cts_status_check
    check (off_cts_status in ('pending', 'sent', 'accepted', 'rejected', 'failed')),
  constraint movement_on_cts_status_check
    check (on_cts_status in ('pending', 'sent', 'accepted', 'rejected', 'failed'))
);

create index movement_animal_id_index on movement.movement (animal_id);
create index movement_off_submission_id_index on movement.movement (off_submission_id);
create index movement_on_submission_id_index on movement.movement (on_submission_id);
create index movement_off_cph_index on movement.movement (off_cph);
create index movement_on_cph_index on movement.movement (on_cph);
--rollback drop table movement.movement;

--changeset cedric.brasey:baseline-movement-003-history
--comment: every change to a side's status or holding, with who made it; written only by the trigger
create table movement.movement_history
(
  id              bigint                   not null generated always as identity,
  movement_id     bigint                   not null,
  side            text                     not null,
  cph             text                     not null,
  previous_status text,
  status          text                     not null,
  changed_by      text                     not null,
  changed_at      timestamp with time zone not null default now(),
  constraint movement_history_pk primary key (id),
  constraint movement_history_movement_id_fk foreign key (movement_id) references movement.movement (id),
  constraint movement_history_side_check check (side in ('off', 'on'))
);

create index movement_history_movement_id_index on movement.movement_history (movement_id);
--rollback drop table movement.movement_history;

--changeset cedric.brasey:baseline-movement-004-history-trigger splitStatements:false
--comment: a side's history row is written when the side first appears and whenever its status or holding changes
create function movement.record_side_change() returns trigger
  language plpgsql as
$$
begin
  if new.off_status is not null
     and (tg_op = 'INSERT' or old.off_status is distinct from new.off_status or old.off_cph is distinct from new.off_cph) then
    insert into movement.movement_history (movement_id, side, cph, previous_status, status, changed_by)
    values (new.id, 'off', new.off_cph, case when tg_op = 'UPDATE' then old.off_status end, new.off_status, new.last_changed_by);
  end if;

  if new.on_status is not null
     and (tg_op = 'INSERT' or old.on_status is distinct from new.on_status or old.on_cph is distinct from new.on_cph) then
    insert into movement.movement_history (movement_id, side, cph, previous_status, status, changed_by)
    values (new.id, 'on', new.on_cph, case when tg_op = 'UPDATE' then old.on_status end, new.on_status, new.last_changed_by);
  end if;

  return null;
end;
$$;

create trigger movement_side_history
  after insert or update on movement.movement
  for each row execute function movement.record_side_change();
--rollback drop trigger movement_side_history on movement.movement;
--rollback drop function movement.record_side_change();

--changeset cedric.brasey:baseline-movement-005-movement-error
--comment: the rules a journey broke, from LIS validation (api) or CTS (cts); an error never stops the journey being recorded
create table movement.movement_error
(
  id          bigint                   not null generated always as identity,
  movement_id bigint                   not null,
  error_code  text                     not null,
  error_text  text                     not null,
  source      text                     not null,
  created_at  timestamp with time zone not null default now(),
  constraint movement_error_pk primary key (id),
  constraint movement_error_movement_id_fk foreign key (movement_id) references movement.movement (id),
  constraint movement_error_source_check check (source in ('cts', 'api')),
  constraint movement_error_movement_id_error_code_unique unique (movement_id, error_code)
);
--rollback drop table movement.movement_error;

--changeset cedric.brasey:baseline-movement-006-grants
--comment: the default privileges cover tables the DDL role creates; this also covers a run as any other role
grant select, insert, update, delete on all tables in schema movement to lis_api_cattle;
grant usage, select on all sequences in schema movement to lis_api_cattle;
--rollback revoke usage, select on all sequences in schema movement from lis_api_cattle;
--rollback revoke select, insert, update, delete on all tables in schema movement from lis_api_cattle;
