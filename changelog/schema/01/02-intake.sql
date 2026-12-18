--liquibase formatted sql

-- The bundles exactly as they were received (registration and move bundles share the tables), each animal in them,
-- and what was wrong with each animal's shape.
--
-- A submission has two identifiers. id is internal: every other table joins on it. reference is public: the API
-- creates it when it accepts the bundle (before anything is stored), returns it to the caller, and puts it on every
-- message and event about the bundle. CTS uses it as the transaction id and CADS as the idempotency key, so it stays
-- unique across rebuilds of the database, where id starts again from 1.

--changeset cedric.brasey:baseline-intake-001-schema
create schema if not exists intake;
alter schema intake owner to lis_api_cattle_ddl;
grant usage on schema intake to lis_api_cattle;
alter default privileges for role lis_api_cattle_ddl in schema intake
  grant select, insert, update, delete on tables to lis_api_cattle;
alter default privileges for role lis_api_cattle_ddl in schema intake
  grant usage, select on sequences to lis_api_cattle;
--rollback drop schema intake;

--changeset cedric.brasey:baseline-intake-002-submission
create table intake.submission
(
  id                    bigint                   not null generated always as identity,
  reference             uuid                     not null default gen_random_uuid(),
  submission_type       text                     not null,
  client_reference      text                     not null,
  county_parish_holding text                     not null,
  submitted_by          text                     not null,
  status                text                     not null default 'submitted',
  correlation_id        text,
  error_code            text,
  error_text            text,
  created_at            timestamp with time zone not null default now(),
  updated_at            timestamp with time zone,
  completed_at          timestamp with time zone,
  constraint submission_pk primary key (id),
  constraint submission_reference_unique unique (reference),
  constraint submission_type_check check (submission_type in ('registration', 'move')),
  constraint submission_status_check
    check (status in ('pending', 'submitted', 'processing', 'complete', 'complete_with_errors', 'error'))
);

create index submission_client_reference_index on intake.submission (client_reference);
create index submission_county_parish_holding_index on intake.submission (county_parish_holding);
--rollback drop table intake.submission;

--changeset cedric.brasey:baseline-intake-003-submission-animal
create table intake.submission_animal
(
  id                    bigint not null generated always as identity,
  submission_id         bigint not null,
  status                text   not null,
  ear_tag               text   not null,
  date_birth            date,
  sex                   text,
  breed                 text,
  dam_type              text,
  dam_genetic_ear_tag   text,
  dam_surrogate_ear_tag text,
  sire_ear_tag          text,
  sire_name             text,
  constraint submission_animal_pk primary key (id),
  constraint submission_animal_submission_id_fk foreign key (submission_id) references intake.submission (id),
  constraint submission_animal_status_check
    check (status in ('pending', 'submitted', 'processing', 'complete', 'error'))
);

create index submission_animal_submission_id_index on intake.submission_animal (submission_id);
--rollback drop table intake.submission_animal;

--changeset cedric.brasey:baseline-intake-004-submission-animal-error
create table intake.submission_animal_error
(
  id                   bigint                   not null generated always as identity,
  submission_animal_id bigint                   not null,
  error_code           text                     not null,
  error_text           text                     not null,
  created_at           timestamp with time zone not null default now(),
  created_by           text,
  updated_at           timestamp with time zone,
  updated_by           text,
  constraint submission_animal_error_pk primary key (id),
  constraint submission_animal_error_submission_animal_id_fk
    foreign key (submission_animal_id) references intake.submission_animal (id)
);

create index submission_animal_error_submission_animal_id_index
  on intake.submission_animal_error (submission_animal_id);
--rollback drop table intake.submission_animal_error;

--changeset cedric.brasey:baseline-intake-005-grants
--comment: the default privileges cover tables the DDL role creates; this also covers a run as any other role
grant select, insert, update, delete on all tables in schema intake to lis_api_cattle;
grant usage, select on all sequences in schema intake to lis_api_cattle;
--rollback revoke usage, select on all sequences in schema intake from lis_api_cattle;
--rollback revoke select, insert, update, delete on all tables in schema intake from lis_api_cattle;
