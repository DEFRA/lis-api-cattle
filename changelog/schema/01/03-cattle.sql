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
-- breed and sex are lookups the animal points at, in place of the free text the keeper sent (which
-- intake.submission_animal still keeps exactly as received). Their rows are in changelog/data.
-- cattle.breed comes from the CTS breed table (CT_BREEDS), numbered from 1 in breed code order (not CTS's BRD_ID; the
-- code is what links a breed to CTS). is_available is CTS status 1 (status 2 marks a breed replaced by another code:
-- DE by DEX, for example), and is_dairy is CTS type D.
--
-- animal_identity holds every ear tag the animal has been known by, each valid from one date to another; valid_to
-- is null on the current one, and animal.ear_tag is a copy of it, kept in step by the application. An animal is found
-- by any of its tags through this table. A tag only ever identifies one animal. eartag_id links the tag to the
-- issued tag in eartag.eartag, and is null for a tag LIS did not issue: an imported animal's foreign tag, say.
-- identity_type says what kind of tag it is (UK or foreign), from cattle.identity_type; its rows are in changelog/data.
--
-- animal_relationship links a calf to its genetic dam, surrogate dam and sire, one row each, of the kind
-- cattle.relationship_type names (its rows are in changelog/data). related_ear_tag is the parent's tag as declared, in
-- CTS form; related_animal_id is the parent's animal record, null while LIS holds no animal by that tag (it is linked
-- when that animal is registered). A sire may be given by name alone. The calves of a dam or sire are found through
-- related_animal_id, and an animal's ancestry by following related_animal_id up, generation by generation.
--
-- animal_error holds the rules an animal broke, from LIS validation (api) or CTS (cts), with the same CTWS codes and
-- text, and the value that broke the rule when there is one (a breed code that matched no breed, for example). A value
-- that matches no lookup leaves the animal's column null. An error never stops the animal being recorded.

--changeset cedric.brasey:baseline-cattle-001-schema
create schema if not exists cattle;
alter schema cattle owner to lis_api_cattle_ddl;
grant usage on schema cattle to lis_api_cattle;
alter default privileges for role lis_api_cattle_ddl in schema cattle
  grant select, insert, update, delete on tables to lis_api_cattle;
alter default privileges for role lis_api_cattle_ddl in schema cattle
  grant usage, select on sequences to lis_api_cattle;
--rollback drop schema cattle;

--changeset cedric.brasey:baseline-cattle-002-sex
create table cattle.sex
(
  id          smallint not null,
  description text     not null,
  constraint sex_pk primary key (id),
  constraint sex_description_unique unique (description)
);
--rollback drop table cattle.sex;

--changeset cedric.brasey:baseline-cattle-003-breed
create table cattle.breed
(
  id           integer               not null,
  code         character varying(5)  not null,
  description  character varying(40) not null,
  is_dairy     boolean               not null,
  is_available boolean               not null,
  constraint breed_pk primary key (id),
  constraint breed_code_unique unique (code)
);
--rollback drop table cattle.breed;

--changeset cedric.brasey:baseline-cattle-004-animal
create table cattle.animal
(
  id                    bigint                   not null generated always as identity,
  ear_tag               text                     not null,
  status                text                     not null default 'pending',
  cts_status            text,
  date_birth            date,
  sex_id                smallint                 not null default 0,
  breed_id              integer,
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
  constraint animal_sex_id_fk foreign key (sex_id) references cattle.sex (id),
  constraint animal_breed_id_fk foreign key (breed_id) references cattle.breed (id),
  constraint animal_status_check check (status in ('pending', 'registered', 'error', 'dead')),
  constraint animal_cts_status_check check (cts_status in ('pending', 'sent', 'accepted', 'rejected', 'failed'))
);

create index animal_submission_id_index on cattle.animal (submission_id);
create index animal_current_cph_index on cattle.animal (current_cph);
create index animal_breed_id_index on cattle.animal (breed_id);
--rollback drop table cattle.animal;

--changeset cedric.brasey:baseline-cattle-005-identity-type
create table cattle.identity_type
(
  id          smallint not null,
  code        text     not null,
  description text     not null,
  constraint identity_type_pk primary key (id),
  constraint identity_type_code_unique unique (code)
);
--rollback drop table cattle.identity_type;

--changeset cedric.brasey:baseline-cattle-006-animal-identity
create table cattle.animal_identity
(
  id               bigint                   not null generated always as identity,
  animal_id        bigint                   not null,
  identity_type_id smallint                 not null,
  ear_tag          text                     not null,
  eartag_id        bigint,
  valid_from       date                     not null,
  valid_to         date,
  created_at       timestamp with time zone not null default now(),
  constraint animal_identity_pk primary key (id),
  constraint animal_identity_animal_id_fk foreign key (animal_id) references cattle.animal (id),
  constraint animal_identity_identity_type_id_fk foreign key (identity_type_id) references cattle.identity_type (id),
  constraint animal_identity_eartag_id_fk foreign key (eartag_id) references eartag.eartag (id),
  constraint animal_identity_ear_tag_unique unique (ear_tag),
  constraint animal_identity_eartag_id_unique unique (eartag_id),
  constraint animal_identity_valid_range_check check (valid_to is null or valid_to >= valid_from)
);

create index animal_identity_animal_id_index on cattle.animal_identity (animal_id);
-- An animal has one current tag at most.
create unique index animal_identity_current_unique on cattle.animal_identity (animal_id) where valid_to is null;
--rollback drop table cattle.animal_identity;

--changeset cedric.brasey:baseline-cattle-007-relationship-type
create table cattle.relationship_type
(
  id          smallint not null,
  code        text     not null,
  description text     not null,
  constraint relationship_type_pk primary key (id),
  constraint relationship_type_code_unique unique (code)
);
--rollback drop table cattle.relationship_type;

--changeset cedric.brasey:baseline-cattle-008-animal-relationship
create table cattle.animal_relationship
(
  id                   bigint                   not null generated always as identity,
  animal_id            bigint                   not null,
  relationship_type_id smallint                 not null,
  related_ear_tag      text,
  related_animal_id    bigint,
  related_name         text,
  created_at           timestamp with time zone not null default now(),
  constraint animal_relationship_pk primary key (id),
  constraint animal_relationship_animal_id_fk foreign key (animal_id) references cattle.animal (id),
  constraint animal_relationship_relationship_type_id_fk foreign key (relationship_type_id) references cattle.relationship_type (id),
  constraint animal_relationship_related_animal_id_fk foreign key (related_animal_id) references cattle.animal (id),
  constraint animal_relationship_animal_id_relationship_type_id_unique unique (animal_id, relationship_type_id),
  constraint animal_relationship_related_check check (related_ear_tag is not null or related_name is not null)
);

-- The calves of a dam or sire.
create index animal_relationship_related_animal_id_index on cattle.animal_relationship (related_animal_id, relationship_type_id);
-- The calves of a parent LIS holds no animal for, and the rows waiting to be linked when it is registered.
create index animal_relationship_related_ear_tag_index on cattle.animal_relationship (related_ear_tag);
--rollback drop table cattle.animal_relationship;

--changeset cedric.brasey:baseline-cattle-009-animal-error
create table cattle.animal_error
(
  id            bigint                   not null generated always as identity,
  animal_id     bigint                   not null,
  error_code    text                     not null,
  error_text    text                     not null,
  source        text                     not null,
  invalid_value text,
  created_at    timestamp with time zone not null default now(),
  constraint animal_error_pk primary key (id),
  constraint animal_error_animal_id_fk foreign key (animal_id) references cattle.animal (id),
  constraint animal_error_source_check check (source in ('cts', 'api')),
  constraint animal_error_animal_id_error_code_unique unique (animal_id, error_code)
);
--rollback drop table cattle.animal_error;

--changeset cedric.brasey:baseline-cattle-010-grants
--comment: the default privileges cover tables the DDL role creates; this also covers a run as any other role
grant select, insert, update, delete on all tables in schema cattle to lis_api_cattle;
grant usage, select on all sequences in schema cattle to lis_api_cattle;
--rollback revoke usage, select on all sequences in schema cattle from lis_api_cattle;
--rollback revoke select, insert, update, delete on all tables in schema cattle from lis_api_cattle;
