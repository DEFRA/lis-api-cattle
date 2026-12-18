--liquibase formatted sql

-- LREG-1061: LIS is the primary record of where each animal is. A move bundle is applied to these tables first and
-- then sent to CTS, which is only fed until it is retired.
--
-- One movements row is one journey: the animal comes off one holding (the off side) and goes on to another (the on
-- side). Each side is reported by its own keeper, usually in a different bundle, so each side has its own date,
-- report time, confirmation status, confirmer, submission and CTS sync state.
--
-- Side statuses:  expected   inferred from the other side's report; its own keeper has not reported it
--                 confirmed  reported by its own keeper (a keeper can only confirm their own side)
--                 disputed   its keeper denies it
--                 rejected   turned down; ignored when working out where the animal is
--
-- A birth is a journey with only an on side, at the birth holding. A death is a journey off the owner's holding on to
-- a slaughterhouse or knackers yard; the animal is dead from the moment the off is reported.

--changeset cedric.brasey:movement-001-submission-type
--comment: registration and move bundles share the submissions table; the CTS Birth results poller only takes registrations
alter table public.submissions
  add column submission_type text not null default 'registration',
  add constraint submission_type_check check (submission_type in ('registration', 'move'));
--rollback alter table public.submissions drop constraint submission_type_check, drop column submission_type;

--changeset cedric.brasey:movement-002-animal-location-and-death
--comment: where each animal is now (a cached copy of its movements), and the dead status, which drives the ear tag
alter table public.animals
  add column current_cph       text,
  add column current_cph_since date,
  add column date_of_death     date;

alter table public.animals drop constraint animal_status_check;
alter table public.animals
  add constraint animal_status_check
    check (status in ('pending', 'registered', 'error', 'dead'));

create index animal_current_cph_index on public.animals (current_cph);
--rollback drop index public.animal_current_cph_index;
--rollback alter table public.animals drop constraint animal_status_check;
--rollback alter table public.animals add constraint animal_status_check check (status in ('pending', 'registered', 'error'));
--rollback alter table public.animals drop column date_of_death, drop column current_cph_since, drop column current_cph;

--changeset cedric.brasey:movement-003-movements
--comment: one row per journey, with the off and on sides recorded together
create table public.movements
(
  id                     uuid                     not null default uuid_generate_v4(),
  animal_id              uuid                     not null,
  reason                 text                     not null,

  off_cph                text,
  off_date               date,
  off_reported_at        timestamp with time zone,
  off_status             text,
  off_confirmed_at       timestamp with time zone,
  off_confirmed_by       text,
  off_submission_id      uuid,
  off_cts_status         text,
  off_cts_error          text,

  on_cph                 text,
  on_date                date,
  on_reported_at         timestamp with time zone,
  on_status              text,
  on_confirmed_at        timestamp with time zone,
  on_confirmed_by        text,
  on_submission_id       uuid,
  on_cts_status          text,
  on_cts_error           text,

  last_changed_by        text                     not null,
  created_at             timestamp with time zone not null default now(),
  updated_at             timestamp with time zone,

  constraint movement_pk primary key (id),
  constraint movement_animal_id_fk foreign key (animal_id) references public.animals,
  constraint movement_off_submission_id_fk foreign key (off_submission_id) references public.submissions,
  constraint movement_on_submission_id_fk foreign key (on_submission_id) references public.submissions,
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
  constraint movement_off_cts_status_check check (off_cts_status in ('pending', 'sent', 'failed')),
  constraint movement_on_cts_status_check check (on_cts_status in ('pending', 'sent', 'failed'))
);

alter table public.movements owner to lis_api_cattle_ddl;

create index movement_animal_id_index on public.movements (animal_id);
create index movement_off_submission_id_index on public.movements (off_submission_id);
create index movement_on_submission_id_index on public.movements (on_submission_id);
create index movement_off_cph_index on public.movements (off_cph);
create index movement_on_cph_index on public.movements (on_cph);
--rollback drop table public.movements;

--changeset cedric.brasey:movement-004-history
--comment: every change to a side's status, with who made it
create table public.movement_history
(
  id              uuid                     not null default uuid_generate_v4(),
  movement_id     uuid                     not null,
  side            text                     not null,
  cph             text                     not null,
  previous_status text,
  status          text                     not null,
  changed_by      text                     not null,
  changed_at      timestamp with time zone not null default now(),
  constraint movement_history_pk primary key (id),
  constraint movement_history_movement_id_fk foreign key (movement_id) references public.movements,
  constraint movement_history_side_check check (side in ('off', 'on'))
);

alter table public.movement_history owner to lis_api_cattle_ddl;

create index movement_history_movement_id_index on public.movement_history (movement_id);
--rollback drop table public.movement_history;

--changeset cedric.brasey:movement-005-history-trigger splitStatements:false
--comment: a side's history row is written when the side first appears and whenever its status or holding changes
create function public.record_movement_side_change() returns trigger
  language plpgsql as
$$
begin
  if new.off_status is not null
     and (tg_op = 'INSERT' or old.off_status is distinct from new.off_status or old.off_cph is distinct from new.off_cph) then
    insert into public.movement_history (movement_id, side, cph, previous_status, status, changed_by)
    values (new.id, 'off', new.off_cph, case when tg_op = 'UPDATE' then old.off_status end, new.off_status, new.last_changed_by);
  end if;

  if new.on_status is not null
     and (tg_op = 'INSERT' or old.on_status is distinct from new.on_status or old.on_cph is distinct from new.on_cph) then
    insert into public.movement_history (movement_id, side, cph, previous_status, status, changed_by)
    values (new.id, 'on', new.on_cph, case when tg_op = 'UPDATE' then old.on_status end, new.on_status, new.last_changed_by);
  end if;

  return null;
end;
$$;

create trigger movement_side_history
  after insert or update on public.movements
  for each row execute function public.record_movement_side_change();
--rollback drop trigger movement_side_history on public.movements;
--rollback drop function public.record_movement_side_change();

--changeset cedric.brasey:movement-006-backfill-births
--comment: animals registered through LIS so far are on their birth holding, with a confirmed birth journey
update public.animals a
set current_cph       = s.county_parish_holding,
    current_cph_since = coalesce(a.date_birth, a.created_at::date)
from public.submissions s
where s.id = a.submission_id
  and a.current_cph is null;

insert into public.movements (animal_id, reason, on_cph, on_date, on_reported_at, on_status, on_confirmed_at,
                              on_confirmed_by, on_submission_id, last_changed_by, created_at)
select a.id,
       'birth',
       s.county_parish_holding,
       coalesce(a.date_birth, a.created_at::date),
       s.created_at,
       'confirmed',
       a.created_at,
       s.submitted_by,
       s.id,
       s.submitted_by,
       a.created_at
from public.animals a
       join public.submissions s on s.id = a.submission_id
where not exists (select 1 from public.movements m where m.animal_id = a.id and m.reason = 'birth');
--rollback delete from public.movement_history where movement_id in (select id from public.movements where reason = 'birth');
--rollback delete from public.movements where reason = 'birth';
--rollback update public.animals set current_cph = null, current_cph_since = null;

--changeset cedric.brasey:movement-007-animal-birth-and-death
--comment: the holding each animal was born on, and where, when and why it died, kept apart from where it is now
alter table public.animals
  add column birth_cph    text,
  add column death_cph    text,
  add column death_reason text;

update public.animals a
set birth_cph = m.on_cph
from public.movements m
where m.animal_id = a.id
  and m.reason = 'birth'
  and a.birth_cph is null;
--rollback alter table public.animals drop column death_reason, drop column death_cph, drop column birth_cph;

--changeset cedric.brasey:movement-008-movement-errors
--comment: the rules a journey broke, from LIS validation (api) or CTS (cts); an error never stops the journey being recorded
create table public.movement_errors
(
  id          uuid                     not null default uuid_generate_v4(),
  movement_id uuid                     not null,
  error_code  text                     not null,
  error_text  text                     not null,
  source      text                     not null,
  created_at  timestamp with time zone not null default now(),
  constraint movement_error_pk primary key (id),
  constraint movement_error_movement_id_fk foreign key (movement_id) references public.movements,
  constraint movement_error_source_check check (source in ('cts', 'api')),
  constraint movement_error_movement_id_error_code_unique unique (movement_id, error_code)
);

alter table public.movement_errors owner to lis_api_cattle_ddl;
--rollback drop table public.movement_errors;
