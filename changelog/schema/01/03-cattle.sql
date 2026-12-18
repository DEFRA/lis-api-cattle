--liquibase formatted sql

-- The LIS master record for each animal (LREG-1003), created 'pending' when the registration bundle that names it is
-- received and linked to the submission and submission animal that created it. An ear tag is never issued to two
-- animals, so it identifies the record across every submission.
--
-- current_cph and current_cph_since are a cached copy of the animal's movements: where it is now. birth_cph and the
-- death columns are kept apart from it. The dead status drives the animal's ear tag.
--
-- cts_status is the CTS status LIS keeps on what it recorded: pending, sent (CTS returned a receipt), accepted or
-- rejected (CTS's validation result), or failed (CTS rejected the whole request). CTS only enriches the record.
--
-- animal_error holds the rules an animal broke, from LIS validation (api) or CTS (cts), with the same CTWS codes and
-- text. An error never stops the animal being recorded.

--changeset cedric.brasey:baseline-cattle-001-schema
create schema cattle;
alter schema cattle owner to lis_api_cattle_ddl;
grant usage on schema cattle to lis_api_cattle;
alter default privileges for role lis_api_cattle_ddl in schema cattle
  grant select, insert, update, delete on tables to lis_api_cattle;
alter default privileges for role lis_api_cattle_ddl in schema cattle
  grant usage, select on sequences to lis_api_cattle;
--rollback drop schema cattle;

--changeset cedric.brasey:baseline-cattle-002-animal
create table cattle.animal
(
  id                    bigint                   not null generated always as identity,
  ear_tag               text                     not null,
  status                text                     not null default 'pending',
  cts_status            text,
  date_birth            date,
  sex                   text,
  breed                 text,
  dam_type              text,
  dam_genetic_ear_tag   text,
  dam_surrogate_ear_tag text,
  sire_ear_tag          text,
  sire_name             text,
  submission_id         bigint                   not null,
  submission_animal_id  bigint                   not null,
  birth_cph             text,
  current_cph           text,
  current_cph_since     date,
  date_of_death         date,
  death_cph             text,
  death_reason          text,
  created_at            timestamp with time zone not null default now(),
  updated_at            timestamp with time zone,
  constraint animal_pk primary key (id),
  constraint animal_ear_tag_unique unique (ear_tag),
  constraint animal_submission_animal_id_unique unique (submission_animal_id),
  constraint animal_submission_id_fk foreign key (submission_id) references intake.submission (id),
  constraint animal_submission_animal_id_fk foreign key (submission_animal_id) references intake.submission_animal (id),
  constraint animal_status_check check (status in ('pending', 'registered', 'error', 'dead')),
  constraint animal_cts_status_check check (cts_status in ('pending', 'sent', 'accepted', 'rejected', 'failed'))
);

create index animal_submission_id_index on cattle.animal (submission_id);
create index animal_current_cph_index on cattle.animal (current_cph);
--rollback drop table cattle.animal;

--changeset cedric.brasey:baseline-cattle-003-animal-error
create table cattle.animal_error
(
  id         bigint                   not null generated always as identity,
  animal_id  bigint                   not null,
  error_code text                     not null,
  error_text text                     not null,
  source     text                     not null,
  created_at timestamp with time zone not null default now(),
  constraint animal_error_pk primary key (id),
  constraint animal_error_animal_id_fk foreign key (animal_id) references cattle.animal (id),
  constraint animal_error_source_check check (source in ('cts', 'api')),
  constraint animal_error_animal_id_error_code_unique unique (animal_id, error_code)
);
--rollback drop table cattle.animal_error;

--changeset cedric.brasey:baseline-cattle-004-grants
--comment: the default privileges cover tables the DDL role creates; this also covers a run as any other role
grant select, insert, update, delete on all tables in schema cattle to lis_api_cattle;
grant usage, select on all sequences in schema cattle to lis_api_cattle;
--rollback revoke usage, select on all sequences in schema cattle from lis_api_cattle;
--rollback revoke select, insert, update, delete on all tables in schema cattle from lis_api_cattle;
