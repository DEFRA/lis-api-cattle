# lis-api-cattle

Part of the Livestock Information Service (LIS), which lets livestock keepers, owners, agents and
delegates record and manage their animals.

The cattle API is the backend for cattle in LIS. It is a .NET 10 minimal API that returns holdings, the cattle on
them and their ear tags, takes cattle registration and move submissions, and keeps the accounts of signed-in users.
It stores submissions, animals and their journeys in Postgres (LIS is the primary record of each animal), reads
holding and user data from KRDS, and tells CADS and CTS (the Cattle Tracing System) what it recorded.

Deployed on the Core Delivery Platform (CDP). See the
[CDP portal service page](https://portal.cdp-int.defra.cloud/services/lis-api-cattle) for
environments, deployments, logs and metrics.

## Architecture

```text
hub → /cattle → lis-apps-cattle-home → lis-be4fe-cattle-home → this API → KRDS, CADS, CTS
```

- Callers: [lis-be4fe-cattle-home](https://github.com/DEFRA/lis-be4fe-cattle-home) is the only
  caller in the lis-dev stack. It sends the holdings, cattle and user requests on behalf of the
  cattle microsites.
- Authentication: every `/v1` endpoint needs an `x-api-key` header, and `x-cdp-request-id` (see
  [Service-to-service authentication](#service-to-service-authentication) and
  [Correlation ID](#correlation-id)). `/health`, the public OpenAPI document and Scalar are anonymous; the internal
  OpenAPI document needs `x-api-key`.
- Downstream calls:
  - KRDS (keeper, holding and user account data) over HTTP, with Basic credentials (`ClientId` and
    `ClientSecret`). Animal data is read from the API's own `cattle.animal` and `movement.movement` tables, never from CADS.
  - CADS, through the CADS integration: the births, deaths and moves LIS records are posted to it. See
    [Cattle events and CADS notifications](#cattle-events-and-cads-notifications).
  - CTS Web Services (`CtsWeb__Url`): the `TransferDataHex` SOAP operation, for Birth and Movement requests,
    called by `CtsWebClient` in its own assembly (`src/Integrations.Cts`, added by `AddCtsIntegration`). Locally
    this is the lis-fake-service `/cts_ws` fake. See [Messaging](#messaging). CTSWeb runs legacy XML and SOAP
    libraries, so the request matches the CTS proving-facility sender (cts-evidence) byte for byte: the golden files
    in `tests/Api.Tests/Cts/Golden` pin it.
  - AWS SQS (registration and move bundles, CADS notifications, CTS) and SNS (cattle events).
  - Postgres, through Entity Framework Core.

### Endpoints

Every `/v1` endpoint requires the `x-api-key` and `x-cdp-request-id` headers. Two OpenAPI documents are
published per API version, describing the same routes:

- `/openapi/v1.json` (public, anonymous) lists only the endpoints marked `.WithPublicApi()`. Scalar shows this
  document in Development only.
- `/openapi/v1-internal.json` (internal, needs `x-api-key`) lists every endpoint.

`dotnet build api-cattle.slnx` generates both OpenAPI 3.1 documents and copies them to
`artifacts/openapi/v1.json` and `artifacts/openapi/v1-internal.json`, ready for artifact collection.
The Cake build and `dotnet publish` run the same generation step. These files are gitignored.

Endpoints are internal-only until marked. `OpenApiConfigurationTests` lists the operations agreed as public, so a new
public endpoint has to be added there too.

| Method and path | Purpose |
|---|---|
| `GET /v1/holdings` | Search holdings |
| `GET /v1/holdings/{county}/{parish}/{holding}` | Get the holding details |
| `GET /v1/holdings/{county}/{parish}/{holding}/cattle` | Cattle on the holding |
| `GET /v1/holdings/{cph}/cattle` | Cattle on the holding, by CPH |
| `GET /v1/holdings/{county}/{parish}/{holding}/bundles` | Registration bundles for the holding |
| `GET /v1/holdings/{cph}/bundles` | Registration bundles for the holding, by CPH |
| `GET /v1/cattle/{earTag}` | Get the cattle details |
| `GET /v1/holdings/{county}/{parish}/{holding}/ear-tags` | Ear tags issued to the holding, optionally filtered by `status` |
| `GET /v1/ear-tags/{tag}` | Get an ear tag |
| `POST /v1/ear-tags/{tag}/use` | Mark an ear tag used |
| `POST /v1/ear-tags/{tag}/cancel` | Cancel an ear tag (internal) |
| `POST /v1/ear-tags/{tag}/reinstate` | Reinstate a cancelled ear tag (internal) |
| `POST /v1/ear-tags/{tag}/death` | Record that an ear tag's animal has died (internal) |
| `POST /v1/ear-tags/{tag}/resurrect` | Put a dead ear tag back in use (internal) |
| `POST /v1/registrations` | Submit a cattle registration bundle (queued; returns `200` with the bundle ID) |
| `POST /v1/moves` | Submit a cattle move bundle (queued; returns `200` with the bundle ID) |
| `GET /v1/users/{subject}` | Get a user's details and associated CPHs |
| `POST /v1/users` | Create or refresh a user account |
| `GET /health` | Health check (anonymous) |
| `GET /health/detailed` | Database and queue health (anonymous) |

### Service-to-service authentication

Every versioned endpoint (`/v1/...`) requires an `x-api-key` header that matches one of the configured keys,
otherwise it returns `401` problem details. So does the internal OpenAPI document (`/openapi/v1-internal.json`).
`/health`, the public OpenAPI document and Scalar stay anonymous. API keys are interim until AWS STS replaces them;
the endpoints only reference the `ServiceToService` authorisation policy, so STS is added as another scheme on that
policy.

| Setting | Purpose |
|---|---|
| `ApiKeyAuthentication__Keys__0` | Accepted key. Set as a CDP secret; it must equal `CattleApi__ApiKey` in `lis-be4fe-cattle-home`. |
| `ApiKeyAuthentication__Keys__1` | Optional second key, so the key can be rotated without downtime. |

With no key configured the service still starts and answers `/health`, but rejects every API request. Locally,
`development-compose.yml`, `compose.override.yml` and the launch profiles use `local-dev-cattle-api-key`.

### Correlation ID

Every versioned endpoint also requires a single `x-cdp-request-id` header (the
[Correlation ID standard](https://eaflood.atlassian.net/wiki/spaces/LDD/pages/6438093586/Correlation+ID+standard));
without it the request is rejected with `400` problem details carrying `"code": "missing_header"`. CDP and the
BE4FE always send it; `/health`, the OpenAPI documents and Scalar do not need it. The value is:

- echoed on the response and included as `correlationId` in error problem details;
- written as `CorrelationId` on every log line (ECS JSON in CDP, plain text locally);
- forwarded on every upstream call (KRDS, CADS, CTS).

Send your own when calling the API by hand, for example `-H 'x-cdp-request-id: local-test-1'`.

### Upstream resilience and circuit breakers (KRDS)

Calls to KRDS are managed through the Defra Livestock SDK strategy framework (`Defra.Livestock.Sdk.Api.Strategies`). KRDS is called by `KrdsClient` in its own assembly (`src/Integrations.Krds`, added by `AddKrdsIntegration`), which returns KRDS's own models; the API's `KrdsService` checks the API's requests and maps those models to its responses. The client uses:

- **REST strategy factory** (`IRestStrategyFactory<TService>`): handles base URLs, credentials (Basic Auth and optional `x-api-key` developer gateway key), JSON serialization, and HTTP operations.
- **Circuit breaker strategy factory** (`ICircuitBreakerStrategyFactory<TService>`): wraps upstream operations with specific circuit keys:
  - `KrdsClient`:
    - `GetHoldingAsync` &rarr; `"get-holding-from-krds"`
    - `SearchHoldingsAsync` &rarr; `"search-holdings-from-krds"`
    - `GetUserAccountAsync` &rarr; `"get-user-account-from-krds"`
    - `EnsureUserAccountAsync` &rarr; `"ensure-user-account-in-krds"`

The circuit breaker strategy uses the HTTP policy created by `CircuitBreakerPolicyFactory.CreateHttpPolicy()` (`ICircuitBreakerPolicyFactory`) to determine which upstream HTTP errors and exceptions are captured by the circuit breakers, breaking the circuit to prevent cascading failures when upstream services are degraded or failing.

Configurable circuit breaker settings and their defaults:

| Setting | Description | Default |
|---|---|---|
| `CircuitBreakerConsecutiveFailureThreshold` | Number of consecutive captured failures before the circuit opens | `5` (`appsettings.json`) |
| `CircuitBreakerFailureRatio` | Failure ratio (0.0 – 1.0) threshold during the sampling window | `0.5` (`appsettings.json`) |
| `CircuitBreakerSamplingDuration` | Time window in milliseconds over which failure metrics are evaluated | Unset on options; `30000` in `appsettings.json` |
| `CircuitBreakerDurationOfBreak` | Duration in milliseconds that the circuit stays open before transitioning to half-open | `30000` (options and `appsettings.json`) |
| `CircuitBreakerMinimumThroughput` | Minimum number of calls within the sampling window required before ratio thresholds apply | Unset on options; `10` in `appsettings.json` |

The options object has no defaults for sampling duration or minimum throughput; positive values are applied only when configured. When using `CircuitBreakerFailureRatio`, configure both of these settings as well. They can remain unset when only the consecutive-failure threshold is used.

When a circuit breaker is open, calls fail fast by throwing a `CircuitBreakerOpenException` (matching `exception.IsCircuitBreakerOpen()`), which `ApiExceptionHandler` catches and converts into a `503 Service Unavailable` response.

### Global exception handling

Global exceptions are processed centrally by `ApiExceptionHandler`, an implementation of ASP.NET Core's `IExceptionHandler`:

- **RFC 7807 Problem Details**: Unhandled exceptions are converted into standard `ProblemDetails` JSON responses with appropriate HTTP status codes:
  - `400 Bad Request`: `BusinessRuleException`, `ReferenceRuleException`, `RequestValidationException`, `ArgumentException`.
  - `403 Forbidden`: `UnauthorizedAccessException`.
  - `404 Not Found`: `NotFoundException`, `EntityNotFoundException`, `ExistenceRuleException`.
  - `409 Conflict`: `ConflictException`, `ConflictRuleException`.
  - `503 Service Unavailable`: `ServiceUnavailableException`, and any exception where the circuit breaker is open (`exception.IsCircuitBreakerOpen()`, such as `CircuitBreakerOpenException`).
  - `500 Internal Server Error`: All other unhandled exceptions.
- **Correlation and Traceability**: Re-applies the `x-cdp-request-id` response header and includes `correlationId` and `traceId` extension properties in the problem response body.
- **Structured Logging**: Enriches the Serilog `LogContext` with `CorrelationId`, `TraceId`, `Path` (using route templates rather than raw paths to avoid logging sensitive data), and `StatusCode`. Client errors (`< 500`) are logged as warnings, while server errors (`>= 500`, including `503` when the circuit breaker is open) are logged as errors with full exception details.

### Data

The API uses Postgres. In CDP it connects to Aurora with IAM authentication, using separate
read-write and read-only hosts. Locally it uses the connection strings
`ConnectionStrings__ReadWritePostgresConnection` and `ConnectionStrings__ReadOnlyPostgresConnection`.

The schema is managed with Liquibase. The changelog is in [changelog/](changelog), with
`db.changelog.xml` as the entry point, the schema under `changelog/schema/` and the preload data (lookup rows)
under `changelog/data/`. The API does not run migrations itself.

Each file in `changelog/data/` loads one table and runs on every update (`runAlways`), after all the schema
changesets and before the test container seed. Its rows are upserted (inserted, or updated where they differ), so
to change a lookup you edit its file. Rows to remove go in the file's marked delete section, ahead of the upsert.

- Locally with lis-dev: the `lis-api-cattle-liquibase` service downloads the changelog for the API
  version in use (`LIS_API_CATTLE_VERSION`) and applies it before the API starts. See the
  [liquibase image README](https://github.com/DEFRA/lis-dev/blob/main/.tools/liquibase/README.md),
  which also explains how to run a changelog from disk while you write a migration.
- Locally with this repo's compose files: the `liquibase` service applies `./changelog`.
- In CI: every build validates the changelog and applies it to a throwaway Postgres that has only the
  `lis_api_cattle_ddl` role (`build-test-dotnet` in [lis-github-actions](https://github.com/DEFRA/lis-github-actions)).
- In CDP: the publish pipeline uploads the validated changelog to S3 for CDP to apply. See
  `.github/workflows/publish.yml`.
- In the tests: the integration tests apply `changelog/schema` and then `changelog/data` to a Postgres container.

The database was rebuilt from scratch with one baseline (`changelog/schema/01/`): there is no migration from the
earlier uuid schema. Every table has a `bigint` identity key, assigned by the database on insert, and the tables are
split into one schema per domain:

| Schema | Tables | What it holds |
|---|---|---|
| `eartag` | `eartag`, `eartag_piece`, `eartag_history`, `manufacturer`, `tag_specification`, `status`, `order_type`, `country`, `colour` | The ear tag numbers issued to keepers and their lifecycle; one piece per ear with its specification, order and reprint count |
| `intake` | `submission`, `submission_animal`, `submission_animal_error` | The bundles exactly as they were received, and what was wrong with their shape |
| `cattle` | `animal`, `animal_identity`, `animal_relationship`, `animal_error`, `animal_status`, `animal_status_history`, `breed`, `sex`, `identity_type`, `relationship_type` | The LIS record of each animal: the ear tags it is known by, its parents, birth, where it is now, death; and its lookups |
| `movement` | `movement`, `movement_history`, `movement_error` | The journeys between holdings |
| `cts` | `request` | The temporary CTS integration's requests |

`cattle.breed` is loaded from the CTS breed table (CT_BREEDS, numbered from 1 in code order) and `cattle.sex` holds Unknown,
Male and Female. An animal's `breed_id` and `sex_id` point at them. When a registration's breed code names no breed,
the animal is still recorded, with no breed and a `CTWS014` error whose `invalid_value` is the code as sent; the
births event then passes that code on to CTS, which gives its own answer. `intake.submission_animal` keeps the breed
and sex exactly as received.

Liquibase's own tables stay in `public`. Foreign keys cross between the core schemas; the `cts` schema takes none,
so it can be dropped with the integration. SQL always names the schema rather than relying on `search_path`.

A submission has an internal `id` (every other table joins on it) and a public `reference` (a uuid). The API
creates the reference when it accepts a bundle, before anything is stored, and returns it as the bundle's ID. Every
message and event carries it as the submission ID, and it is also the CTS `TxnId` and the CADS idempotency key, so it
stays unique when the database is rebuilt and the internal IDs start again from 1.

Each ear tag an animal is, or was, known by is a `cattle.animal_identity` row, valid from one date to another
(`valid_to` is null on the current one). `cattle.animal.ear_tag` is a copy of the current tag, kept in step by the
application. A tag only ever identifies one animal, and the API finds an animal by any of its tags through this table
(`AnimalFinder`, and the animal locker). `eartag_id` links the tag to the issued tag in `eartag.eartag`; it is null for
a tag LIS did not issue, such as the foreign tag an imported animal arrived with. `identity_type_id` says whether the tag
is UK or foreign (`cattle.identity_type`).

An animal's `status_id` points at `cattle.animal_status`: Unknown (0), New (1), Processing (2), Active (3) and
Suspended (4). A record is created New and the application allows only New → Processing → Active, then Active →
Suspended and back as often as needed (suspension is mostly by hand, though some events may do it). Unknown is for a
record whose state is not known, such as one migrated from older data. Each change takes who made it and, for a
suspension, why (`status_changed_by` and `status_reason` on the animal), and a trigger copies them into
`cattle.animal_status_history`: one row for the status the animal was created in and one per change, as
`eartag.eartag_history` does for ear tags. Nothing else can write to the history. Death is not a status: an animal with a
`date_of_death` is dead, whatever its status, and that is what blocks its moves and makes its ear tag `DEAD`.

A calf's genetic dam, surrogate dam and sire are `cattle.animal_relationship` rows, one each. The parent's tag is kept
as declared (`related_ear_tag`, in CTS form), and `related_animal_id` links the parent's record once LIS holds an
animal by that tag: when the calf is registered, or when the parent is registered later. A sire may be given by name
alone. `AnimalLineage` finds the calves of a dam or sire by any of the parent's tags, and traces an animal's ancestry
back through the generations (a recursive query that ends each branch at a parent LIS holds no record for). The
dam type and parents as the keeper sent them stay on `intake.submission_animal`.

Each animal keeps its birth holding (`birth_cph`), where it is now (`current_cph`) and where it died (`death_cph`,
with `date_of_death` and `death_reason`) in separate columns. Each journey is one `movement.movement` row with an off side
and an on side.

Errors found in an animal or a journey are stored against it, in `cattle.animal_error` and `movement.movement_error` (one row per
error code, with a source of `api` or `cts`). An error never stops the animal or journey being recorded; it is there
to block later actions.

### Messaging

Registration and move bundles are submitted asynchronously. Each submission passes a quality gate first: a surface
check of the request by its FluentValidation validator (`RegistrationBundleRequestValidator`,
`MoveBundleRequestValidator`). A submission that fails it gets `400` problem details and is not queued.

Registration bundles:

- `POST /v1/registrations` checks the bundle, gives it a submission ID, and sends it to the SQS queue in
  `AWS__Queues__Registration__QueueUrl`. It returns `200` with the ID straight away, `400` for a bundle that fails the
  quality gate, or `503` when SQS cannot take the message. Each animal may carry a `death` block (`cph`,
  `dateOfDeath`, `reason`) when it is registered after it died.
- The queue is read by the shared message bus (`src/Messaging`, on AWS.Messaging), which calls
  `RegistrationBundleMessageHandler` with the request's correlation ID restored from the message envelope. Messages
  on this queue are CloudEvents envelopes of type `defra.livestock.cattle.registration-bundle.v1`; anything else
  goes to the dead-letter queue. For each message `RegistrationBundleHandler`, in one transaction keyed by the
  submission ID (so a redelivered message is not stored twice):
  1. stores the bundle and its animals (status `submitted`);
  2. creates a `New` animal record for each animal whose ear tag is not already allocated, places it on the birth
     holding and records its birth journey. An animal whose tag is allocated, or repeated in the bundle, is marked
     `error` (`CTWS192`, `CTWS204`) and gets no record; if every animal is turned down the bundle is `error`;
  3. for an animal with a `death` block, records it `dead` with its death holding, date and reason, and a death
     journey off its birth holding;
  4. marks the ear tag of each new animal record `USED` (then `DEAD` for an animal registered dead), if the tag is in
     the `eartag` table and `NEW`. Any other tag is left unchanged and does not stop the registration.
  The animals stay `New` until their passports are issued (still to be defined). CTS is told about the births
  through the cattle events, after the bundle is stored (`BirthsRecorded`, then `DeathsRecorded` for animals
  registered dead; see [CTS](#cts)).
- The message is deleted only after the bundle is stored. A database failure or an unreadable message leaves it on
  the queue, so SQS delivers it again after the visibility timeout and moves it to the dead-letter queue after the
  queue's `maxReceiveCount`. Each failed attempt is logged as a warning with the correlation ID; the dead-letter
  queue shows as `Degraded` on `GET /health/detailed`.
- Several instances can run: SQS hides a received message from the others, and the unique submission ID stops two
  deliveries of the same bundle both storing it.

Move bundles:

- `POST /v1/moves` checks the shape of the bundle (`MoveBundleRequestValidator`: CPH, `direction` of `on` or `off`,
  one to 1,000 animals each with an ear tag and `dateOfMove`; in a `death` bundle, and only there, each animal has
  a `death` block of `cph`, `dateOfDeath` and `reason`), gives it a submission ID, and sends it to the SQS
  queue in `AWS__Queues__Move__QueueUrl`. It returns `200` with the ID, `400` for a bundle that fails the quality
  gate, or `503` when SQS cannot take the message.
- The queue is read by the message bus in the same way, through `MoveBundleMessageHandler`, as CloudEvents envelopes
  of type `defra.livestock.cattle.move-bundle.v1`. `MoveBundleHandler` applies the bundle to LIS in one transaction,
  with the animals' rows locked: each animal's journey gets the side the bundle reported (an `off` from the holding
  the animal is on, or an `on`, which expects the off from the holding it was on), the animal's holding changes,
  and a death makes the animal and its ear tag dead, recording where, when and why it died as the bundle gave it.
  An animal LIS cannot move is marked `error` with the rule it broke; if every animal is turned down the bundle is `error`. A redelivered bundle is not applied twice. CTS is
  told about the moves and deaths through the cattle events (see [CTS](#cts)).
- The bus extends a message's visibility timeout while it is being handled, so
  `AWS__Queues__{Name}__VisibilityTimeoutSeconds` only needs to outlast the bus's 5-second extension threshold
  (anything under 6 seconds is raised to 6).

#### Cattle events and CADS notifications

Once a bundle is applied in LIS, the bundle's message handler publishes what it recorded to the SNS topic in
`AWS__CattleEventsTopicArn`: `BirthsRecorded` for a registration bundle, and `MovesRecorded` or `DeathsRecorded`
for a move bundle (a death is an `off` move with reason `death`). The contracts are in `src/Messaging/Contracts`.

- Each event is built from what LIS stored for the submission (`CattleEventPublisher`), so it carries LIS's
  recorded facts, not the request.
- It is published on every delivery of the bundle's message, including a redelivery the handler had already
  applied, so an event lost to a failure is sent again. Consumers treat the submission ID as the idempotency key.
- If publishing fails, the bundle's message is retried. If the topic is not set, nothing is published and a
  warning is logged.

The CADS integration (`src/Integrations.Cads`, added by `AddCadsIntegration`) reads the queue in
`CadsNotifications__QueueUrl`, which is subscribed to the topic, and posts each event to CADS (fire and forget):

- Births, moves and deaths go to `CadsApi__BirthsResource`, `CadsApi__MovesResource` and `CadsApi__DeathsResource`,
  with the submission ID in an `Idempotency-Key` header and the correlation ID in `x-cdp-request-id`. The CADS
  contract is not yet agreed: the resources and the payload (the event as published) are placeholders.
- When CADS cannot take a notification, SQS delivers it again, and moves it to the queue's dead-letter queue after
  its `maxReceiveCount`. `GET /health/detailed` reports `queue:cads-notifications` as `Degraded` while that
  dead-letter queue holds messages.
- `Integrations.Cads/Delta` holds the skeleton of the CADS delta of changes. Nothing implements or reads it yet.

#### AWS resources

All in `eu-west-2`. Each queue moves a message to its dead-letter queue after 5 failed receives. Locally,
`compose/start-localstack.sh` creates them in LocalStack.

| Resource | Type | Visibility timeout | Setting |
|---|---|---|---|
| `lis_cattle_events` | SNS topic | — | `AWS__CattleEventsTopicArn` |
| `lis_cattle_registration_bundle` (+ `_dlq`) | SQS | 300s | `AWS__Queues__Registration__QueueUrl`, `…__DeadLetterQueueUrl` |
| `lis_cattle_move_bundle` (+ `_dlq`) | SQS | 300s | `AWS__Queues__Move__QueueUrl`, `…__DeadLetterQueueUrl` |
| `lis_cattle_cads_notifications` (+ `_dlq`) | SQS, subscribed to `lis_cattle_events` | 60s | `CadsNotifications__QueueUrl`, `…__DeadLetterQueueUrl` |
| `lis_cattle_cts` (+ `_dlq`) | SQS | 120s | `CtsQueue__QueueUrl`, `…__DeadLetterQueueUrl` |

In AWS, `lis_cattle_cads_notifications` needs a queue policy allowing `sqs:SendMessage` from the topic, and the
API's role needs `sns:Publish` on the topic, send, receive, delete and change-visibility on the four queues, and
`sqs:GetQueueAttributes` on every queue and dead-letter queue (for `GET /health/detailed`).

### CTS

CTS is told what LIS recorded, and its answers only add to LIS's records: LIS is the primary record. The CTS
integration (`src/Integrations.Cts`, added by `AddCtsIntegration`) is temporary, so it keeps its own tables in the
`cts` schema, which can be dropped with it.

AWS.Messaging routes a message by its type alone, so a second integration in the same process cannot also handle
the cattle events from the topic. CTS therefore takes them in-process: `CattleEventPublisher` hands each event to
every `ICattleEventSubscriber`, and the CTS subscriber puts a `SubmitToCts` message on the CTS queue in
`CtsQueue__QueueUrl`. From then on CTS runs on its own queue, read by the shared message bus:

1. `CtsSubmitter` builds the CTSWeb request from the event (`Register_Births_Asynchronous` for births,
   `Register_Movements_Asynchronous` for moves and deaths, a death being a `Mov` row with `MType` `death` at the
   holding where the animal died; `TxnId` = the submission ID) and stores it in `cts.request`, once per submission
   and kind. The request is stored without its `Authentication` element, so no credentials reach the database.
2. Under a lock on the request row, a request that has not been sent yet is sent through `CtsWebClient`, and the
   receipt or CTS's rejection is saved. When CTS cannot be reached after `CtsWeb__MaxAttempts` attempts, nothing is
   saved and the message is retried; `CTWS807` (already submitted, its receipt lost) is logged for reconciling.
3. A sent request gets a `FetchCtsResults` message, delayed by `CtsQueue__ResultsPollDelaySeconds`.
   `CtsResultsFetcher` asks for the validation results by receipt, records each answered row, and sends another
   delayed message until CTS has answered every row. "Results not ready" (`CTWS806`), CTS being unavailable and
   other CTS errors are asked about again later. A receipt CTS does not recognise (`CTWS002`) is asked about again
   until `CtsQueue__UnknownReceiptMaxAgeHours` after the request was sent, then the request fails.

The answers are recorded on LIS's records by the API's `CtsOutcomeRecorder` (`ICtsOutcomeRecorder`): the
`cts_status` of each animal a registration created, or of the movement side a move bundle reported (`pending`,
`sent`, `accepted`, `rejected` or `failed`), with CTS's errors on the animal (source `cts`) or the movement side. No
other status changes: an animal CTS rejects keeps its status, and a move CTS rejects stands in LIS, for reconciling.
Recording the same answer again changes nothing, and a final answer is never taken back to `sent`.

Each message is retried by SQS until it succeeds and goes to the CTS dead-letter queue after the queue's
`maxReceiveCount`; `GET /health/detailed` reports `queue:cts` as `Degraded` while that queue holds messages.

## Prerequisites

- .NET SDK 10 (`global.json` sets 10.0.0 and allows later feature bands)
- Docker with Docker Compose (for lis-dev, the repo's compose files and the integration tests)
- A local clone of [lis-dev](https://github.com/DEFRA/lis-dev) (recommended, see [Running with lis-dev](#running-with-lis-dev-recommended))

## Setup

### Development

```bash
dotnet restore api-cattle.slnx
dotnet build api-cattle.slnx
```

Configuration comes from `src/Api/appsettings.json`, then `appsettings.Development.json` when
`ASPNETCORE_ENVIRONMENT` is `Development`, then environment variables. In a variable name, use
`__` for the `:` between configuration levels (`KrdsApi__BaseUrl` sets `KrdsApi:BaseUrl`).

The `http` launch profile in `src/Api/Properties/launchSettings.json` sets the local values (port
8091, LocalStack, fake KRDS and CADS, and the local API key).

### Test

The test project needs no extra tools. Tests use xUnit. The integration tests need Docker.

## Running with lis-dev (recommended)

The API only works properly with its Postgres, the Liquibase migration, LocalStack, the fake KRDS
and CADS service (`lis-fake-service`), and its caller `lis-be4fe-cattle-home`.
[lis-dev](https://github.com/DEFRA/lis-dev) runs all of these locally with Docker Compose, so it is
the recommended way to run and work on this repo. Follow its README for the one-time setup.

Start the stack:

```bash
cd lis-dev
docker compose up -d
```

In compose this API is the `lis-api-cattle` service, published on host port 8091 (container port
8085). It starts after Postgres, LocalStack and `lis-api-cattle-liquibase`, which applies this repo's
changelog to the stack's Postgres (database `lis_cattle`, published on host port 5433). Set
`LIS_API_CATTLE_VERSION` to run another image tag and matching migrations.

`.bin/sideload` supports Node.js services only, so this API cannot be sideloaded. To work on it,
stop the container and run the API on your machine against the rest of the stack:

```bash
docker compose stop lis-api-cattle
cd api/cattle
export ASPNETCORE_ENVIRONMENT=Development
export ConnectionStrings__ReadWritePostgresConnection="User ID=lis_api_cattle_ddl;Password=postgres;Host=localhost;Port=5433;Database=lis_cattle;"
export ConnectionStrings__ReadOnlyPostgresConnection="$ConnectionStrings__ReadWritePostgresConnection"
export ApiKeyAuthentication__Keys__0=local-dev-cattle-api-key
export CadsApi__BaseUrl=http://localhost:3010/cads/
export KrdsApi__BaseUrl=http://localhost:3010/krds/
export AWS_REGION=eu-west-2
export AWS_ACCESS_KEY_ID=lis-api-cattle
export AWS_SECRET_ACCESS_KEY=test
export AWS__UseLocalStack=true
export AWS__ServiceUrl=http://localhost:4566
export AWS__Queues__Registration__QueueUrl=http://localhost:4566/000000000000/lis_cattle_registration_bundle
export AWS__Queues__Move__QueueUrl=http://localhost:4566/000000000000/lis_cattle_move_bundle
dotnet run --project src/Api --no-launch-profile --urls http://localhost:8091
```

The values are the ones in `lis-dev/.tools/compose/cattle-api.yml` with the service host names
replaced by `localhost` and the published ports. The `appsettings.Development.json` settings for
the fake client credentials and CTS apply as they are. `ApiKeyAuthentication__Keys__0` is the key
`lis-be4fe-cattle-home` sends. `lis-be4fe-cattle-home` in the stack
reaches the API at `host.docker.internal:8091`, so it needs no change.
When you finish, run `docker compose up -d lis-api-cattle` to go back to the container.

## Running standalone

The repo has its own compose files for running the API without lis-dev. They contain Postgres,
the Liquibase migration and LocalStack (plus a Redis the API does not use), and they are not part of the lis-dev stack.

| File | Purpose |
|---|---|
| `development-compose.yml` | LocalStack, Redis, Postgres (host port 5433), Liquibase (applies `./changelog`) and the API built from the `Dockerfile` (host port 8085). Run with `docker compose -f development-compose.yml up --build`. |
| `compose.override.yml` | The same services on different ports so they can run beside the lis-dev stack: LocalStack on 4567, Redis on 6380, Postgres on 5432 and the API on 3001. Run with `docker compose -f compose.override.yml up --build`. |
| `compose.yml` | The CDP service template (floci, Redis, MongoDB and a `your-backend` service). It is not used by this API. Do not run it. |

Both working files point KRDS and CADS at `host.docker.internal:3000`, so start a fake service
there (the `lis-fake-service` image) or the upstream calls will fail.

To run just the API from the command line with the stack from `development-compose.yml`:

```bash
docker compose -f development-compose.yml up -d localstack postgres liquibase
export ConnectionStrings__ReadWritePostgresConnection="User ID=lis_api_cattle_ddl;Password=postgres;Host=localhost;Port=5433;Database=lis_cattle;"
export ConnectionStrings__ReadOnlyPostgresConnection="$ConnectionStrings__ReadWritePostgresConnection"
dotnet run --project src/Api --launch-profile http
```

`appsettings.Development.json` points at port 5432 and database `lis_api_cattle`, so the connection
strings above are needed to reach the Postgres in `development-compose.yml`. The `http` profile listens on <http://localhost:8091>. The API serves Scalar for the OpenAPI
documents.

### Running locally against CDP dev

To test the API from a developer machine against the operational KRDS and CADS services in CDP dev, call them through
the `ephemeral-protected` gateway. Every gateway call needs a
[CDP developer API key](https://eaflood.atlassian.net/wiki/spaces/LDD/pages/6449987795/CDP+developer+API+key)
(from the CDP portal) as `x-api-key`, as well as the usual KRDS or CADS Basic credentials. Set `GatewayApiKey` and the
service sends the header on every upstream call. Leave it unset in CDP, where services call each other directly, and
against lis-fake-service.

Export the settings in your shell, or keep them in an untracked file you `source`. Never commit them. Run without a
launch profile: the `http` profile sets the fake-service URLs and credentials, and they override exported variables.
Postgres and LocalStack must be running, as for any local run (for example the
`development-compose.yml` services above).

```bash
export ASPNETCORE_ENVIRONMENT=Development
export ConnectionStrings__ReadWritePostgresConnection="User ID=lis_api_cattle_ddl;Password=postgres;Host=localhost;Port=5433;Database=lis_cattle;"
export ConnectionStrings__ReadOnlyPostgresConnection="$ConnectionStrings__ReadWritePostgresConnection"
export ApiKeyAuthentication__Keys__0=local-dev-cattle-api-key
export KrdsApi__BaseUrl=https://ephemeral-protected.api.dev.cdp-int.defra.cloud/ls-keeper-data-api/
export KrdsApi__ClientId=<KRDS ACL client id>
export KrdsApi__ClientSecret=<KRDS ACL client secret>
export KrdsApi__GatewayApiKey=<CDP developer API key>
export CadsApi__BaseUrl=https://ephemeral-protected.api.dev.cdp-int.defra.cloud/cads-data-service/
export CadsApi__ClientId=<CADS client id>
export CadsApi__ClientSecret=<CADS client secret>
export CadsApi__GatewayApiKey=<CDP developer API key>
dotnet run --project src/Api --no-launch-profile --urls http://localhost:5019
```

Each base URL keeps its trailing slash, because the services append API-relative paths. Port 5019 is the one
the BE4FE's development settings call (`CattleApi__BaseUrl`). Do not commit responses: they contain real keeper
data.

### Configuration

Defaults are in `src/Api/appsettings.json`. CDP sets non-secret values from
[cdp/app-config](https://github.com/DEFRA/cdp-app-config) (`services/lis-api-cattle`). Values marked
secret must be set as secrets in the CDP portal for every deployed environment.

| Variable | Description | Default |
|---|---|---|
| `ASPNETCORE_ENVIRONMENT` | `Development` loads `appsettings.Development.json` | `Production` |
| `ASPNETCORE_URLS` | Address to bind | `http://+:${PORT}` in the Docker image; compose sets `http://+:8085` |
| `PostgresConfiguration__UseIamAuthentication` | Use IAM authentication to Aurora | `true` |
| `PostgresConfiguration__ReadWriteHost` | Read-write database host | set in CDP |
| `PostgresConfiguration__ReadOnlyHost` | Read-only database host | set in CDP |
| `PostgresConfiguration__Port` | Database port | `5432` |
| `PostgresConfiguration__Name` | Database name | set in CDP |
| `PostgresConfiguration__User` | Database user | set in CDP |
| `ConnectionStrings__ReadWritePostgresConnection` | Local only. Read-write connection string, used when IAM authentication is off | none |
| `ConnectionStrings__ReadOnlyPostgresConnection` | Local only. Read-only connection string | none |
| `AWS__Region` | AWS region | `eu-west-2` |
| `AWS__UseLocalStack` | Use `AWS__ServiceUrl` instead of AWS | `false` |
| `AWS__ServiceUrl` | LocalStack endpoint | none |
| `AWS__EnableBackgroundConsumer` | Run the bundle queue consumers | `true` |
| `AWS__MaxNumberOfMessages` | Messages read per poll; for the bundle queues, the most handled at once | `10` |
| `AWS__WaitTimeSeconds` | SQS long-poll wait | `5` |
| `AWS__Queues__{Name}__QueueUrl` | SQS queue for one kind of bundle. `{Name}` is `Registration` or `Move`. Each must be its own queue | none (set in CDP) |
| `AWS__Queues__{Name}__DeadLetterQueueUrl` | The queue's dead-letter queue. Only read by `GET /health/detailed`, which reports the queue as `Degraded` while it holds messages | none (set in CDP) |
| `AWS__Queues__{Name}__EnableConsumer` | Read that queue and store or apply its bundles | `true` |
| `AWS__Queues__{Name}__VisibilityTimeoutSeconds` | How long a received bundle is hidden from other instances. The bus extends it while the bundle is handled; at least 6 | `300` |
| `AWS__CattleEventsTopicArn` | SNS topic the births, deaths and moves LIS records are published to. Empty: nothing is published | none (set in CDP) |
| `CadsNotifications__QueueUrl` | SQS queue of cattle events to post to CADS, subscribed to the cattle events topic. Empty: CADS is not notified | none (set in CDP) |
| `CadsNotifications__DeadLetterQueueUrl` | That queue's dead-letter queue. Only read by `GET /health/detailed`, which reports `queue:cads-notifications` as `Degraded` while it holds messages | none (set in CDP) |
| `CadsNotifications__EnableConsumer` | Read that queue and post to CADS | `true` |
| `CadsNotifications__VisibilityTimeoutSeconds` | How long a received notification is hidden from other instances; at least 6 | `60` |
| `SubmissionValidation__MinDamAgeInMonths` | Birth rules: minimum dam age (the birth rules are not yet run) | `15` |
| `SubmissionValidation__MaxDamAgeInYears` | Birth rules: maximum dam age | `20` |
| `SubmissionValidation__MinCalvingIntervalDays` | Birth rules: minimum days between calvings | `240` |
| `SubmissionValidation__MaxApplicationLateDays` | Birth rules: latest days after birth to apply | `27` |
| `CtsQueue__QueueUrl` | The CTS queue: what to send to CTS, and the delayed results fetches. Unset, nothing is sent to CTS | — |
| `CtsQueue__DeadLetterQueueUrl` | The CTS queue's dead-letter queue, reported by `GET /health/detailed` | — |
| `CtsQueue__EnableConsumer` | Read the CTS queue | `true` |
| `CtsQueue__ResultsPollDelaySeconds` | Seconds before CTS is asked for a request's results, and between asks (at most 900) | `60` |
| `CtsQueue__UnknownReceiptMaxAgeHours` | Hours after sending that a request whose receipt CTS does not recognise fails | `24` |
| `CtsWeb__Url` | CTS Web Services `DefraDataTransferPublicNWSE.asmx` URL | `http://lis-fake-service/cts_ws/DefraDataTransferPublicNWSE.asmx` |
| `CtsWeb__ServiceName` | CTS service name in the `TransferDataHex` envelope | set in CDP |
| `CtsWeb__DthUsername` | Secret. `TransferDataHex` user name | empty |
| `CtsWeb__DthPassword` | Secret. `TransferDataHex` password (sent MD5-hashed) | empty |
| `CtsWeb__CtsOnlineUsername` | Secret. CTS Online system account user name | empty |
| `CtsWeb__CtsOnlinePassword` | Secret. CTS Online system account password | empty |
| `CtsWeb__TimeoutMilliseconds` | Timeout for one CTS call | `30000` |
| `CtsWeb__MaxAttempts` | Attempts when CTS is unavailable, before the message is left for SQS to retry | `3` |
| `CtsWeb__RetryDelayMilliseconds` | Delay before the second attempt, doubling after each | `1000` |
| `KrdsApi__BaseUrl` | KRDS base URL, with trailing slash | `http://lis-fake-service/krds/` |
| `KrdsApi__ClientId` | KRDS Basic client ID | empty |
| `KrdsApi__ClientSecret` | Secret. KRDS Basic client secret | empty |
| `KrdsApi__GatewayApiKey` | Secret. CDP developer API key, for the dev gateway only | none |
| `KrdsApi__GetHoldingDetailsTimeout` | Timeout in ms for get holding details | `60000` |
| `KrdsApi__SearchHoldingsTimeout` | Timeout in ms for search holdings | `60000` |
| `KrdsApi__GetUserAccountTimeout` | Timeout in ms for get user account | `60000` |
| `KrdsApi__EnsureUserAccountTimeout` | Timeout in ms for ensure user account | `60000` |
| `KrdsApi__CircuitBreakerConsecutiveFailureThreshold` | Consecutive failure threshold for KRDS circuit breaker | `5` |
| `KrdsApi__CircuitBreakerFailureRatio` | Failure ratio threshold for KRDS circuit breaker | `0.5` |
| `KrdsApi__CircuitBreakerSamplingDuration` | Sampling duration in ms for KRDS circuit breaker | `30000` |
| `KrdsApi__CircuitBreakerDurationOfBreak` | Duration of break in ms for KRDS circuit breaker | `30000` |
| `KrdsApi__CircuitBreakerMinimumThroughput` | Minimum throughput for KRDS circuit breaker | `10` |
| `CadsApi__BaseUrl` | CADS base URL, with trailing slash | `http://lis-fake-service/cads/` |
| `CadsApi__ClientId` | CADS Basic client ID | empty |
| `CadsApi__ClientSecret` | Secret. CADS Basic client secret | empty |
| `CadsApi__GatewayApiKey` | Secret. CDP developer API key, for the dev gateway only | none |
| `CadsApi__BirthsResource`, `CadsApi__MovesResource`, `CadsApi__DeathsResource` | CADS resources the notifications are posted to (placeholders until the CADS contract is agreed) | `api/v1/births`, `api/v1/moves`, `api/v1/deaths` |
| `CadsApi__NotifyTimeout` | Timeout in ms for posting one notification | `30000` |
| `CadsApi__CircuitBreakerConsecutiveFailureThreshold` | Consecutive failure threshold for CADS circuit breaker | `5` |
| `CadsApi__CircuitBreakerFailureRatio` | Failure ratio threshold for CADS circuit breaker | `0.5` |
| `CadsApi__CircuitBreakerSamplingDuration` | Sampling duration in ms for CADS circuit breaker | `30000` |
| `CadsApi__CircuitBreakerDurationOfBreak` | Duration of break in ms for CADS circuit breaker | `30000` |
| `CadsApi__CircuitBreakerMinimumThroughput` | Minimum throughput for CADS circuit breaker | `10` |
| `ApiKeyAuthentication__Keys__0` | Secret. Accepted inbound API key | none |
| `ApiKeyAuthentication__Keys__1` | Secret. Optional second key for rotation | none |
| `Serilog__MinimumLevel__Default` | Log level | `Information` |

## Running tests

```bash
dotnet test api-cattle.slnx          # all tests, with coverage
dotnet format --verify-no-changes api-cattle.slnx    # formatting
```

The solution has one test project, `tests/Api.Tests` (xUnit). Most tests are unit tests. The
tests in `tests/Api.Tests/Integration` start a Postgres container with Testcontainers and apply
the Liquibase schema, so they need Docker running. StyleCop analysers run during the build, and warnings are
reported by the build and by Sonar.

End-to-end journeys are covered by [lis-journey-tests](https://github.com/DEFRA/lis-journey-tests).

## Monitoring

- Health check: `GET /health` is the platform's liveness probe and only confirms the service is running, so a database or queue outage does not get every instance restarted. `GET /health/detailed` checks the database and the queues (each queue's dead-letter queue included), and returns `503` when any of them is unhealthy or degraded. Both are anonymous.
- Logs: OpenSearch dashboard per environment, linked from the [CDP portal service page](https://portal.cdp-int.defra.cloud/services/lis-api-cattle) under Logs
- Metrics: Grafana dashboard per environment, linked from the [CDP portal service page](https://portal.cdp-int.defra.cloud/services/lis-api-cattle) under Metrics

Logs are ECS JSON written with Serilog and carry the `CorrelationId`.

## Pipelines

Build, versioning and publishing run in GitHub Actions (`.github/workflows`) using the shared composite actions in
[lis-github-actions](https://github.com/DEFRA/lis-github-actions), pinned to a release by commit SHA:

- **Pull request to `main`**: calculate the version, build and test (`build-test-dotnet`: Liquibase changelog,
  build, tests, OpenAPI documents, container image and smoke test), Sonar analysis
- **Push to a `feature/` or `hotfix/` branch**: the same, then a prerelease tag once the Sonar quality gate passes
- **Merge to `main`**: the same on the merge commit, then the release tag
- **Tag push**: publish the tested container image to ECR (and Docker Hub for stable versions) and the database
  migrations to S3 for CDP

Versions come from git tags (SemVer).

## Branching policy

The repo uses mainline development. Branch from `main` and name the branch:

- `feature/LREG-<ticket>-<short-kebab-description>`
- `hotfix/LREG-<ticket>-<short-kebab-description>`

`LREG` must be uppercase, because the GitHub ruleset rejects other branch names. Rebase onto `main`
rather than merging `main` in. Incomplete work goes behind a feature flag.

## Contributing to this project

- Follow the [Defra software development standards](https://github.com/DEFRA/software-development-standards).
- Follow the conventions in the code: minimal API endpoints in `Endpoints/`, domain-driven design, StyleCop.
- Add a Liquibase changeset under [changelog/](changelog) for any schema change.
- Run `dotnet format api-cattle.slnx` and `dotnet test api-cattle.slnx` before you push.
- Open a pull request against `main` using the PR template. CI must pass and the Sonar quality gate must be green before merge.

## Licence

THIS INFORMATION IS LICENSED UNDER THE CONDITIONS OF THE OPEN GOVERNMENT LICENCE found at:

<http://www.nationalarchives.gov.uk/doc/open-government-licence/version/3>

The following attribution statement MUST be cited in your products and applications when using this information.

> Contains public sector information licensed under the Open Government licence v3

### About the licence

The Open Government Licence (OGL) was developed by the Controller of His Majesty's Stationery Office (HMSO) to enable information providers in the public sector to license the use and re-use of their information under a common open licence.

It is designed to encourage use and re-use of information freely and flexibly, with only a few conditions.
