--liquibase formatted sql

-- Everything CTS needs lives in the cts schema, so retiring CTS means dropping the schema. LIS is the primary record:
-- a registration stays pending until its passport is issued, and CTS's answers only fill in the CTS status on what LIS
-- recorded (cattle.animal.cts_status, movement.movement.off_cts_status and on_cts_status).
--
-- cts.request holds one CTS request per submission and kind (births, moves or deaths), built from the cattle event
-- LIS published for the submission. submission_reference is the submission's public reference (intake.submission's
-- reference), held as a plain value with no foreign key, and is also the CTS transaction id. The payload never holds
-- the CTS Online credentials: they are added when the request is sent.
--
-- Request statuses: pending   stored, not yet accepted by CTS
--                   sent      CTS returned a receipt; its validation results are being fetched
--                   complete  CTS returned a result for every row
--                   failed    CTS rejected the request, or its results can never be fetched

--changeset cedric.brasey:baseline-cts-001-schema
create schema if not exists cts;
alter schema cts owner to lis_api_cattle_ddl;
grant usage on schema cts to lis_api_cattle;
alter default privileges for role lis_api_cattle_ddl in schema cts
  grant select, insert, update, delete on tables to lis_api_cattle;
alter default privileges for role lis_api_cattle_ddl in schema cts
  grant usage, select on sequences to lis_api_cattle;
--rollback drop schema cts;

--changeset cedric.brasey:baseline-cts-002-request
create table cts.request
(
  id                   bigint                   not null generated always as identity,
  submission_reference uuid                     not null,
  kind                 text                     not null,
  txn_id               text                     not null,
  operation            text                     not null,
  payload              text                     not null,
  status               text                     not null default 'pending',
  receipt_number       bigint,
  sent_at              timestamp with time zone,
  last_polled_at       timestamp with time zone,
  poll_count           integer                  not null default 0,
  completed_at         timestamp with time zone,
  error_code           text,
  error_text           text,
  created_at           timestamp with time zone not null default now(),
  updated_at           timestamp with time zone not null default now(),
  constraint request_pk primary key (id),
  constraint request_submission_reference_kind_unique unique (submission_reference, kind),
  constraint request_kind_check check (kind in ('births', 'moves', 'deaths')),
  constraint request_status_check check (status in ('pending', 'sent', 'complete', 'failed'))
);
--rollback drop table cts.request;

--changeset cedric.brasey:baseline-cts-003-grants
--comment: the default privileges cover tables the DDL role creates; this also covers a run as any other role
grant select, insert, update, delete on all tables in schema cts to lis_api_cattle;
grant usage, select on all sequences in schema cts to lis_api_cattle;
--rollback revoke usage, select on all sequences in schema cts from lis_api_cattle;
--rollback revoke select, insert, update, delete on all tables in schema cts from lis_api_cattle;
