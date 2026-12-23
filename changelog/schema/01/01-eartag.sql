--liquibase formatted sql

-- The ear tag lifecycle (LREG-982).
--
-- Statuses (where a tag is now):      NEW, USED, CANCELLED, DEAD
-- Transitions (recorded in history):  use        NEW       -> USED
--                                     cancel     NEW       -> CANCELLED
--                                     reinstate  CANCELLED -> NEW
--                                     death      USED      -> DEAD
--                                     resurrect  DEAD      -> USED
-- Replica is not a status: the feed reports that a living animal's tag was reprinted with the same number, which
-- only raises that ear's eartag_piece.reprint_count. REINSTATEMENT and REPLICA are order types, which describe how a
-- tag was ordered, not where it is now.
--
-- One tag number is two physical tags, one per ear. eartag.eartag holds the number: its status, holding and history.
-- eartag.eartag_piece holds each ear: its tag specification, manufacturer, order and reprint count.

--changeset cedric.brasey:baseline-eartag-001-schema
create schema if not exists eartag;
alter schema eartag owner to lis_api_cattle_ddl;
grant usage on schema eartag to lis_api_cattle;
alter default privileges for role lis_api_cattle_ddl in schema eartag
  grant select, insert, update, delete on tables to lis_api_cattle;
alter default privileges for role lis_api_cattle_ddl in schema eartag
  grant usage, select on sequences to lis_api_cattle;
--rollback drop schema eartag;

--changeset cedric.brasey:baseline-eartag-002-lookups
--comment: status and order_type lookups; their rows are loaded from changelog/data
create table eartag.status
(
  id          smallint          not null,
  code        character varying not null,
  description character varying,
  constraint status_pk primary key (id),
  constraint status_code_unique unique (code)
);

create table eartag.order_type
(
  id          smallint          not null,
  code        character varying not null,
  description character varying,
  constraint order_type_pk primary key (id),
  constraint order_type_code_unique unique (code)
);
--rollback drop table eartag.order_type;
--rollback drop table eartag.status;

--changeset cedric.brasey:baseline-eartag-003-country-colour
--comment: lookups of the codes the LUIS feed sends (UK, Yellow); a code the feed sends that is not here yet is added
create table eartag.country
(
  id   smallint          not null generated always as identity,
  code character varying not null,
  constraint country_pk primary key (id),
  constraint country_code_unique unique (code)
);

create table eartag.colour
(
  id   smallint          not null generated always as identity,
  code character varying not null,
  constraint colour_pk primary key (id),
  constraint colour_code_unique unique (code)
);
--rollback drop table eartag.colour;
--rollback drop table eartag.country;

--changeset cedric.brasey:baseline-eartag-004-manufacturer
--comment: external_id is the LUIS Manufacturer_Id; it is unique, so the feed import can insert with on conflict do nothing
create table eartag.manufacturer
(
  id          bigint            not null generated always as identity,
  external_id character varying not null,
  name        character varying not null,
  constraint manufacturer_pk primary key (id),
  constraint manufacturer_external_id_unique unique (external_id)
);

create index manufacturer_name_index on eartag.manufacturer (name);
--rollback drop table eartag.manufacturer;

--changeset cedric.brasey:baseline-eartag-005-tag-specification
--comment: external_id is the LUIS Approved_Tag_Id; it is unique, so the feed import can insert with on conflict do nothing
--comment: name is the LUIS Tag_Name (Ultra Junior Visual); manufacturer_id is the manufacturer that makes the tag
create table eartag.tag_specification
(
  id                bigint            not null generated always as identity,
  external_id       character varying not null,
  name              character varying,
  manufacturer_id   bigint,
  is_eid            boolean           not null,
  is_primary        boolean           not null,
  is_slaughter      boolean,
  legacy_code       character varying,
  manufacturer_code character varying,
  tag_class         character varying not null,
  constraint tag_specification_pk primary key (id),
  constraint tag_specification_external_id_unique unique (external_id),
  constraint tag_specification_manufacturer_id_fk foreign key (manufacturer_id) references eartag.manufacturer (id)
);

create index tag_specification_manufacturer_id_index on eartag.tag_specification (manufacturer_id);

create index tag_specification_is_eid_index on eartag.tag_specification (is_eid);
create index tag_specification_is_primary_index on eartag.tag_specification (is_primary);
create index tag_specification_is_slaughter_index on eartag.tag_specification (is_slaughter);
create index tag_specification_tag_class_index on eartag.tag_specification (tag_class);
--rollback drop table eartag.tag_specification;

--changeset cedric.brasey:baseline-eartag-006-eartag
--comment: one row per tag number; status_reason and status_changed_by describe the current status, and are copied into history by the trigger
create table eartag.eartag
(
  id                bigint            not null generated always as identity,
  tag               character varying not null,
  status            smallint          not null,
  country           smallint,
  cph               character varying not null,
  herd              character varying,
  colour            smallint,
  status_reason     character varying,
  status_changed_by character varying,
  constraint eartag_pk primary key (id),
  constraint eartag_tag_unique unique (tag),
  constraint eartag_cph_format_check check (cph ~ '^[0-9]{2}/[0-9]{3}/[0-9]{4}$'),
  constraint eartag_status_fk foreign key (status) references eartag.status (id),
  constraint eartag_country_fk foreign key (country) references eartag.country (id),
  constraint eartag_colour_fk foreign key (colour) references eartag.colour (id)
);

-- Serves: select tag from eartag where cph = ? and status = ? order by tag (index-only scan).
-- Also covers cph-only lookups.
create index eartag_cph_status_tag_index on eartag.eartag (cph, status, tag);
--rollback drop table eartag.eartag;

--changeset cedric.brasey:baseline-eartag-007-eartag-piece
--comment: one row per physical tag (ear) of a tag number; for_tag is the LUIS For_Tag, 1 for the first ear and 2 for the second
--comment: reprint_count is the LUIS Tag_Replica_Count for that ear; a replica only raises it and writes no history
create table eartag.eartag_piece
(
  id                   bigint                   not null generated always as identity,
  eartag_id            bigint                   not null,
  for_tag              smallint                 not null,
  tag_specification_id bigint,
  manufacturer_id      bigint,
  order_type           smallint,
  order_date           timestamp with time zone,
  defra_ref            character varying,
  reprint_count        integer                  not null default 0,
  constraint eartag_piece_pk primary key (id),
  constraint eartag_piece_eartag_id_for_tag_unique unique (eartag_id, for_tag),
  constraint eartag_piece_for_tag_check check (for_tag > 0),
  constraint eartag_piece_reprint_count_check check (reprint_count >= 0),
  constraint eartag_piece_eartag_id_fk foreign key (eartag_id) references eartag.eartag (id) on delete cascade,
  constraint eartag_piece_tag_specification_id_fk foreign key (tag_specification_id) references eartag.tag_specification (id),
  constraint eartag_piece_manufacturer_id_fk foreign key (manufacturer_id) references eartag.manufacturer (id),
  constraint eartag_piece_order_type_fk foreign key (order_type) references eartag.order_type (id)
);

create index eartag_piece_tag_specification_id_index on eartag.eartag_piece (tag_specification_id);
create index eartag_piece_manufacturer_id_index on eartag.eartag_piece (manufacturer_id);
--rollback drop table eartag.eartag_piece;

--changeset cedric.brasey:baseline-eartag-008-eartag-history
--comment: one row per status transition; written only by the trigger
create table eartag.eartag_history
(
  id              bigint                   not null generated always as identity,
  eartag_id       bigint                   not null,
  previous_status smallint,
  status          smallint                 not null,
  reason          character varying,
  changed_by      character varying,
  created_at      timestamp with time zone not null default clock_timestamp(),
  constraint eartag_history_pk primary key (id),
  constraint eartag_history_eartag_id_fk foreign key (eartag_id) references eartag.eartag (id) on delete cascade,
  constraint eartag_history_status_fk foreign key (status) references eartag.status (id),
  constraint eartag_history_previous_status_fk foreign key (previous_status) references eartag.status (id)
);

create index eartag_history_eartag_id_created_at_index on eartag.eartag_history (eartag_id, created_at);
--rollback drop table eartag.eartag_history;

--changeset cedric.brasey:baseline-eartag-009-history-triggers splitStatements:false
--comment: a history row is written when a tag is created or its status changes, and only then
create function eartag.record_status_transition() returns trigger
  language plpgsql as
$$
begin
  insert into eartag.eartag_history (eartag_id, previous_status, status, reason, changed_by)
  values (new.id, case when tg_op = 'UPDATE' then old.status end, new.status, new.status_reason, new.status_changed_by);
  return null;
end;
$$;

create trigger eartag_status_insert_history
  after insert on eartag.eartag
  for each row execute function eartag.record_status_transition();

create trigger eartag_status_update_history
  after update of status on eartag.eartag
  for each row when (old.status is distinct from new.status)
  execute function eartag.record_status_transition();

-- History is written only by the transition trigger, so eartag.status always matches the latest entry.
create function eartag.prevent_direct_history_write() returns trigger
  language plpgsql as
$$
begin
  if pg_trigger_depth() < 2 then
    raise exception 'eartag_history is maintained automatically; change eartag.status instead';
  end if;
  return new;
end;
$$;

create trigger eartag_history_no_direct_write
  before insert or update on eartag.eartag_history
  for each row execute function eartag.prevent_direct_history_write();
--rollback drop trigger eartag_history_no_direct_write on eartag.eartag_history;
--rollback drop function eartag.prevent_direct_history_write();
--rollback drop trigger eartag_status_update_history on eartag.eartag;
--rollback drop trigger eartag_status_insert_history on eartag.eartag;
--rollback drop function eartag.record_status_transition();

--changeset cedric.brasey:baseline-eartag-010-grants
--comment: the default privileges cover tables the DDL role creates; this also covers a run as any other role
grant select, insert, update, delete on all tables in schema eartag to lis_api_cattle;
grant usage, select on all sequences in schema eartag to lis_api_cattle;
--rollback revoke usage, select on all sequences in schema eartag from lis_api_cattle;
--rollback revoke select, insert, update, delete on all tables in schema eartag from lis_api_cattle;
