--liquibase formatted sql

-- LREG-1061: everything CTS needs lives in the cts schema, so that retiring CTS means dropping the schema. LIS is the
-- primary record: a registration stays pending until its passport is issued, and CTS's answers only fill in the
-- CTS status on what LIS recorded (animals.cts_status, movements.off_cts_status and on_cts_status).
--
-- cts.requests holds one CTS request per submission and kind (births, moves or deaths), built from the cattle event
-- LIS published for the submission. The payload never holds the CTS Online credentials: they are added when the
-- request is sent.
--
-- Request statuses: pending   stored, not yet accepted by CTS
--                   sent      CTS returned a receipt; its validation results are being fetched
--                   complete  CTS returned a result for every row
--                   failed    CTS rejected the request, or its results can never be fetched

--changeset cedric.brasey:cts-001-schema
--comment: the cts schema and its requests table
create schema if not exists cts;
alter schema cts owner to lis_api_cattle_ddl;

create table cts.requests
(
  id             uuid                     default uuid_generate_v4() not null
    constraint cts_request_pk primary key,
  submission_id  uuid                                                not null,
  kind           text                                                not null,
  txn_id         text                                                not null,
  operation      text                                                not null,
  payload        text                                                not null,
  status         text                     default 'pending'          not null,
  receipt_number bigint,
  sent_at        timestamp with time zone,
  last_polled_at timestamp with time zone,
  poll_count     integer                  default 0                  not null,
  completed_at   timestamp with time zone,
  error_code     text,
  error_text     text,
  created_at     timestamp with time zone default now()              not null,
  updated_at     timestamp with time zone default now()              not null,
  constraint cts_request_submission_kind_unique unique (submission_id, kind),
  constraint cts_request_kind_check check (kind in ('births', 'moves', 'deaths')),
  constraint cts_request_status_check check (status in ('pending', 'sent', 'complete', 'failed'))
);

alter table cts.requests owner to lis_api_cattle_ddl;
--rollback drop table cts.requests;
--rollback drop schema cts;

--changeset cedric.brasey:cts-002-move-requests
--comment: moves the CTS requests and their receipts out of the LIS tables. A request still being polled is left 'sent'
--comment: with no message to fetch its results: it needs a FetchCtsResults message, or reconciling by hand.
insert into cts.requests (id, submission_id, kind, txn_id, operation, payload, status, receipt_number, sent_at,
                         last_polled_at, completed_at, error_text, created_at, updated_at)
select r.id,
       r.submission_id,
       case when s.submission_type = 'move' then 'moves' else 'births' end,
       r.txn_id,
       r.operation,
       r.payload,
       case
         when r.receipt_number is not null and s.completed_at is not null then 'complete'
         when r.receipt_number is not null then 'sent'
         when r.last_error is not null then 'failed'
         else 'pending'
         end,
       r.receipt_number,
       r.sent_at,
       s.cts_last_polled_at,
       case when r.receipt_number is not null then s.completed_at end,
       r.last_error,
       r.created_at,
       coalesce(s.updated_at, r.created_at)
from public.cts_requests r
       join public.submissions s on s.id = r.submission_id;

drop index if exists public.submission_awaiting_cts_results_index;
alter table public.submissions
  drop column cts_receipt_number,
  drop column cts_sent_at,
  drop column cts_last_polled_at;
drop table public.cts_requests;
--rollback create table public.cts_requests (id uuid default uuid_generate_v4() not null constraint cts_request_pk primary key, submission_id uuid not null constraint cts_request_submission_id_fk references public.submissions constraint cts_request_submission_id_unique unique, txn_id text not null constraint cts_request_txn_id_unique unique, operation text not null, payload text not null, created_at timestamp with time zone default now() not null, sent_at timestamp with time zone, receipt_number bigint, last_error text);
--rollback alter table public.cts_requests owner to lis_api_cattle_ddl;
--rollback alter table public.submissions add column cts_receipt_number bigint, add column cts_sent_at timestamp with time zone, add column cts_last_polled_at timestamp with time zone;
--rollback insert into public.cts_requests (id, submission_id, txn_id, operation, payload, created_at, sent_at, receipt_number, last_error) select id, submission_id, txn_id, operation, payload, created_at, sent_at, receipt_number, error_text from cts.requests;
--rollback update public.submissions s set cts_receipt_number = r.receipt_number, cts_sent_at = r.sent_at, cts_last_polled_at = r.last_polled_at from cts.requests r where r.submission_id = s.id;
--rollback create index submission_awaiting_cts_results_index on public.submissions (cts_last_polled_at nulls first, created_at) where completed_at is null and cts_receipt_number is not null;
--rollback delete from cts.requests;

--changeset cedric.brasey:cts-003-lis-cts-status
--comment: the CTS status LIS keeps on what it recorded: pending, sent (CTS returned a receipt), accepted or rejected
--comment: (CTS's validation result), or failed (CTS rejected the whole request)
alter table public.animals
  add column cts_status text,
  add constraint animal_cts_status_check check (cts_status in ('pending', 'sent', 'accepted', 'rejected', 'failed'));

update public.animals a
set cts_status = case
                   when a.status = 'registered' then 'accepted'
                   when exists (select 1 from public.animal_errors e where e.animal_id = a.id and e.source = 'cts') then 'rejected'
                   else 'pending'
  end;

alter table public.movements
  drop constraint movement_off_cts_status_check,
  drop constraint movement_on_cts_status_check,
  add constraint movement_off_cts_status_check check (off_cts_status in ('pending', 'sent', 'accepted', 'rejected', 'failed')),
  add constraint movement_on_cts_status_check check (on_cts_status in ('pending', 'sent', 'accepted', 'rejected', 'failed'));
--rollback update public.movements set off_cts_status = 'sent' where off_cts_status in ('accepted', 'rejected');
--rollback update public.movements set on_cts_status = 'sent' where on_cts_status in ('accepted', 'rejected');
--rollback alter table public.movements drop constraint movement_off_cts_status_check, drop constraint movement_on_cts_status_check, add constraint movement_off_cts_status_check check (off_cts_status in ('pending', 'sent', 'failed')), add constraint movement_on_cts_status_check check (on_cts_status in ('pending', 'sent', 'failed'));
--rollback alter table public.animals drop constraint animal_cts_status_check, drop column cts_status;
