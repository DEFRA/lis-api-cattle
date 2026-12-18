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
-- only increments eartag.reprint_count. REINSTATEMENT and REPLICA are order types, which describe how a tag was
-- ordered, not where it is now.

--changeset cedric.brasey:baseline-eartag-001-schema
create schema eartag;
alter schema eartag owner to lis_api_cattle_ddl;
grant usage on schema eartag to lis_api_cattle;
alter default privileges for role lis_api_cattle_ddl in schema eartag
  grant select, insert, update, delete on tables to lis_api_cattle;
alter default privileges for role lis_api_cattle_ddl in schema eartag
  grant usage, select on sequences to lis_api_cattle;
--rollback drop schema eartag;

--changeset cedric.brasey:baseline-eartag-002-lookups
--comment: status and order_type lookups. Ids are assigned explicitly so they match in every environment.
create table eartag.status
(
  id          smallint          not null,
  code        character varying not null,
  description character varying,
  constraint status_pk primary key (id),
  constraint status_code_unique unique (code)
);

insert into eartag.status (id, code, description)
values (1, 'NEW', 'New'),
       (2, 'CANCELLED', 'Cancelled'),
       (3, 'USED', 'Used'),
       (4, 'DEAD', 'Dead');

create table eartag.order_type
(
  id          smallint          not null,
  code        character varying not null,
  description character varying,
  constraint order_type_pk primary key (id),
  constraint order_type_code_unique unique (code)
);

insert into eartag.order_type (id, code, description)
values (1, 'CONVENTIONAL', 'Conventional'),
       (2, 'EID', 'EID'),
       (3, 'REINSTATEMENT', 'Reinstatement'),
       (4, 'REPLICA', 'Replica'),
       (5, 'SLAUGHTER', 'Slaughter');
--rollback drop table eartag.order_type;
--rollback drop table eartag.status;

--changeset cedric.brasey:baseline-eartag-003-manufacturer
--comment: external_id is the manufacturer's id in the feed; it is not unique there, so it is indexed but not constrained
create table eartag.manufacturer
(
  id          bigint            not null generated always as identity,
  external_id character varying not null,
  name        character varying not null,
  constraint manufacturer_pk primary key (id)
);

create index manufacturer_external_id_index on eartag.manufacturer (external_id);
create index manufacturer_name_index on eartag.manufacturer (name);
--rollback drop table eartag.manufacturer;

--changeset cedric.brasey:baseline-eartag-004-tag-specification
create table eartag.tag_specification
(
  id                bigint            not null generated always as identity,
  external_id       character varying not null,
  is_eid            boolean           not null,
  is_primary        boolean           not null,
  is_slaughter      boolean,
  legacy_code       character varying,
  manufacturer_code character varying,
  tag_class         character varying not null,
  constraint tag_specification_pk primary key (id)
);

create index tag_specification_external_id_index on eartag.tag_specification (external_id);
create index tag_specification_is_eid_index on eartag.tag_specification (is_eid);
create index tag_specification_is_primary_index on eartag.tag_specification (is_primary);
create index tag_specification_is_slaughter_index on eartag.tag_specification (is_slaughter);
create index tag_specification_tag_class_index on eartag.tag_specification (tag_class);
--rollback drop table eartag.tag_specification;

--changeset cedric.brasey:baseline-eartag-005-eartag
--comment: status_reason and status_changed_by describe the current status, and are copied into history by the trigger
create table eartag.eartag
(
  id                   bigint                   not null generated always as identity,
  tag                  character varying        not null,
  status               smallint                 not null,
  country              integer,
  cph                  character varying        not null,
  herd                 character varying,
  for_tag              integer,
  order_type           smallint,
  order_date           timestamp with time zone,
  defra_ref            character varying,
  colour               integer,
  manufacturer_id      bigint,
  tag_specification_id bigint,
  status_reason        character varying,
  status_changed_by    character varying,
  reprint_count        integer                  not null default 0,
  constraint eartag_pk primary key (id),
  constraint eartag_tag_unique unique (tag),
  constraint eartag_cph_format_check check (cph ~ '^[0-9]{2}/[0-9]{3}/[0-9]{4}$'),
  constraint eartag_reprint_count_check check (reprint_count >= 0),
  constraint eartag_status_fk foreign key (status) references eartag.status (id),
  constraint eartag_order_type_fk foreign key (order_type) references eartag.order_type (id),
  constraint eartag_manufacturer_id_fk foreign key (manufacturer_id) references eartag.manufacturer (id),
  constraint eartag_tag_specification_id_fk foreign key (tag_specification_id) references eartag.tag_specification (id)
);

-- Serves: select tag from eartag where cph = ? and status = ? order by tag (index-only scan).
-- Also covers cph-only lookups.
create index eartag_cph_status_tag_index on eartag.eartag (cph, status, tag);
create index eartag_manufacturer_id_index on eartag.eartag (manufacturer_id);
create index eartag_tag_specification_id_index on eartag.eartag (tag_specification_id);
--rollback drop table eartag.eartag;

--changeset cedric.brasey:baseline-eartag-006-eartag-history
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

--changeset cedric.brasey:baseline-eartag-007-history-triggers splitStatements:false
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

--changeset cedric.brasey:baseline-eartag-008-grants
--comment: the default privileges cover tables the DDL role creates; this also covers a run as any other role
grant select, insert, update, delete on all tables in schema eartag to lis_api_cattle;
grant usage, select on all sequences in schema eartag to lis_api_cattle;
--rollback revoke usage, select on all sequences in schema eartag from lis_api_cattle;
--rollback revoke select, insert, update, delete on all tables in schema eartag from lis_api_cattle;
