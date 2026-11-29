# Azure readiness checklist

Application baseline reviewed **2026-11-29** at [`c0721ab`](https://github.com/Zettersten/signal-desk-api/commit/c0721abbbe7f269682028bb6eae059731ac81733). Fly Managed Postgres, its public proxy, and the Azure App Service portal configuration were inspected the same day.

Goal: run the catalog, collection/review workflow, and evidence-grounded briefs on Azure with persistent data and recoverable background work.

## Current checkpoint

- [x] Pull latest `main`: already up to date at the reviewed commit.
- [x] Existing GitHub Actions workflow restores locked dependencies, checks formatting, builds, runs offline tests, publishes the API, and deploys to `he-ai-poc-test`. The [latest run](https://github.com/Zettersten/signal-desk-api/actions/runs/46017522153) passed both jobs on 2026-11-27.
- [x] Verify the deployed service with read-only requests:

  | Route | Observed response |
  | --- | --- |
  | `/health/live` | `200`, `{"status":"alive"}` |
  | `/openapi/v1.json` | `200`, Signal Desk API document |
  | `/health/ready` | `503`, hosted persistence not configured |
  | `/v1/catalog` | `503`, hosted database configuration deferred |

Base URL: <https://he-ai-poc-test-dhgdawetauctbffa.westus3-01.azurewebsites.net>.

- [x] Identify the existing Fly Managed Postgres cluster: `he-ai-poc-test`, ID `zp2wjrem315odn4q`, region `iad`, Developer plan, database `fly-db`.
- [x] Deploy [`infra/fly-postgres-proxy`](infra/fly-postgres-proxy/README.md) and allocate dedicated IPv4 `168.220.88.209`. Public endpoint: `signal-desk-db-proxy.fly.dev:5432`.
- [x] Authenticate through the public endpoint using Npgsql 11 and run `SELECT 1` with full database certificate validation. Azure-origin connectivity still needs verification.

**Main blocker:** [`Program.cs`](src/SignalDesk.Api/Program.cs) registers SQLite only, rejects hosted live flags, blocks every hosted `/v1` request, returns an unconditional hosted readiness failure, and starts initialization/job processing only locally. Azure application settings alone cannot enable the service.

### Azure configuration verified in the portal

| Setting | Observed value |
| --- | --- |
| Web app / slot | `he-ai-poc-test` / Production; running |
| Subscription | `AI-POCs` (`16d94bd4-fce2-47b4-a63f-5c4d943b72c9`) |
| Resource group | `rg-mbm-dev` |
| Azure region | West US 3 |
| OS / publishing model | Linux / Code |
| Runtime | .NET 11 (STS), platform release channel `Latest` |
| Startup command | Empty; platform default startup |
| App Service plan | `ASP-rgmbmdev-8095`, PremiumV3 `P0v3` |
| Instances | `1`, manual scaling |
| Always On / HTTPS Only | Both enabled (`httpsOnly: true` in Resource JSON) |
| Network | Public access open to all; no private endpoints or VNet integration |
| Health Check | Not configured |
| Application Insights / Log Analytics | Neither configured |
| Platform CORS | No allowed origins configured; the API has its own CORS middleware |
| Deployed revision | `c0721ab`, successful GitHub deployment from `main` |

The App settings tab contains `OPENAI_API_KEY`, `PERPLEXITY_API_KEY`, `TYPESAFE_API_KEY`, and `SIGNAL_DESK_CONNECTION`. Their values were masked; presence is verified, credential validity and the connection destination/format are still unverified. The separate Connection strings tab is empty. No `Desk__*` or `AiServices__*` overrides were listed, so the checked-in defaults still specify sample mode, disabled live features, empty OpenAI model names, and zero budget/reservations.

Azure CLI sign-in is still needed for later scripted Azure operations; the portal review establishes the configuration above. Fly CLI is authenticated.

## Confirmed hosting architecture

```text
Desktop / browser
  -> Azure App Service: he-ai-poc-test (West US 3)
     -> Fly TCP proxy: signal-desk-db-proxy.fly.dev:5432
        -> Fly Managed Postgres: he-ai-poc-test / fly-db (iad)
```

**Azure hosts the API and its background collection worker. Fly.io hosts the managed database and its public TCP proxy.** Use the existing `SIGNAL_DESK_CONNECTION` app setting for PostgreSQL credentials. The API still needs code to read that setting and configure Npgsql with full TLS verification. The initial deployment uses one active API process with Always On. AI requests use the existing Perplexity, TypeSafe, and OpenAI APIs.

The API contract currently has anonymous endpoints and publicly available Scalar/OpenAPI.

## 1. Confirm the Azure target

- [x] Identify the Azure subscription, resource group, region, and App Service plan through the portal.
- [x] Verify Linux, .NET 11, Code deployment, default startup, and one manually scaled instance.
- [x] Verify Always On, HTTPS Only, and current public network access.
- [x] Select the existing Fly Managed Postgres cluster as the database target.
- [ ] Sign in with `az login` and select subscription `16d94bd4-fce2-47b4-a63f-5c4d943b72c9` for scripted deployment/configuration work.
- [ ] Confirm the Developer plan's capacity and backup retention fit the workload; measure West US 3-to-`iad` latency and include the proxy Machine, dedicated IPv4, and cross-cloud traffic in the operating budget.
- [ ] Verify the running process architecture and a single active API/worker process during the Azure smoke test. The configured instance count does not establish process count during a recycle or deployment.

**Done when:** hosting and database targets are recorded, and their runtime, capacity, and connectivity requirements are known.

## 2. Implement hosted persistence — first code milestone

Primary files: [`Program.cs`](src/SignalDesk.Api/Program.cs), [`DeskOptions.cs`](src/SignalDesk.Api/Configuration/DeskOptions.cs), [`DeskDb.cs`](src/SignalDesk.Api/Data/DeskDb.cs), [`DesignDbFactory.cs`](src/SignalDesk.Api/Data/DesignDbFactory.cs), [`SeedData.cs`](src/SignalDesk.Api/Data/SeedData.cs), and [`SignalDesk.Api.csproj`](src/SignalDesk.Api/SignalDesk.Api.csproj).

- [ ] Add `Npgsql.EntityFrameworkCore.PostgreSQL`, aligned with the project's EF Core version, and update package lock files.
- [ ] Add explicit provider selection and read the existing `SIGNAL_DESK_CONNECTION` app setting. Validate its format and normalize a PostgreSQL URI if that is how the value is stored. Proposed additional settings: `Desk__DatabaseProvider=Postgres` and `Desk__DatabaseTlsServerName`. Require valid hosted configuration in Production; keep SQLite file setup and locks local to the SQLite path.
- [ ] Configure Npgsql `SSL Mode=VerifyFull` and the TLS target hostname `direct.zp2wjrem315odn4q.flympg.net` when connecting through `signal-desk-db-proxy.fly.dev`. Use the verified data-source callback in the [proxy connection guide](infra/fly-postgres-proxy/README.md).
- [ ] Create a PostgreSQL migration set and provider-aware design-time tooling. Existing [`Data/Migrations`](src/SignalDesk.Api/Data/Migrations) contain SQLite column types and annotations and cannot be reused as the PostgreSQL migration set.
- [ ] Make schema mappings work on PostgreSQL: define decimal precision, UTC `timestamp with time zone` handling, JSON/text storage, collation/ID behavior, and the importance check constraint. Check index sizes for long source/document URLs and composite fact keys.
- [ ] Bound Npgsql pools across all processes within the Developer plan's 20-connection limit. Start with five API connections, at least a 30-second connection timeout, a 600-second connection lifetime, and 300-second idle lifetime; exercise database wake-up and reconnect behavior.
- [ ] Split schema migration and seed/import responsibilities. Apply `PRAGMA journal_mode=WAL` only to SQLite. Make hosted initialization repeatable and preserve the dataset-mode marker.
- [ ] Define the initial dataset: a separate sample database can serve the 14-record demo; a fresh live database starts with 12 competitor identities, 98 unapproved publishers/sources, unknown profile facts, and no signals. If local live data is needed, provide an explicit import that preserves evidence IDs, review decisions, runs, and the AI execution ledger.
- [ ] Implement a one-off migration/initialization command or bundle, executed once per release before serving traffic. Give the migration identity schema privileges and the runtime identity the required data permissions.
- [ ] Add PostgreSQL transient-failure handling around complete explicit database transactions in `CatalogStore`, `PublicationService`, and `JobStorage`. Keep paid provider calls outside any automatically replayed transaction delegate.
- [ ] Replace the hosted startup prohibition, blanket `/v1` block, and unconditional readiness failure with checks of configured persistence. Verify connectivity, migration state, and dataset initialization/mode before reporting ready.
- [ ] Update Production tests to cover both configured hosted persistence and missing/invalid configuration, including prevention of a local SQLite fallback.

**Done when:** the API runs in `Production` against the selected provider, serves the catalog, and retains data across restarts without using a local database file.

## 3. Connect the deployed API to the database

- [x] Verify the existing database and public proxy path from an external Npgsql client.
- [x] Confirm `SIGNAL_DESK_CONNECTION` exists in Azure App settings; its value has not been validated and the current API does not consume it.
- [ ] Set up the runtime PostgreSQL role and migration role with their required data/schema permissions.
- [ ] Verify App Service and migration-runner DNS/TCP connectivity to `signal-desk-db-proxy.fly.dev:5432`, then authenticate and run a read-only SQL check from Azure.
- [ ] Validate/update `SIGNAL_DESK_CONNECTION` to use `signal-desk-db-proxy.fly.dev:5432`, database `fly-db`, the runtime credentials, full TLS verification, and bounded connection pooling. Set the TLS server name to `direct.zp2wjrem315odn4q.flympg.net` using the contract implemented in section 2.
- [ ] Run migrations and the chosen dataset initialization; verify schema history, dataset marker, and expected catalog/source counts.
- [ ] Verify backups and perform a restore into a separate database. The Developer plan keeps daily backups for one day and restores from backups; document any additional export retention and the required recovery-time/data-loss targets.

**Done when:** the deployed app can read/write its database, and the migration and restore paths have been exercised.

## 4. Enable reliable hosted collection

Primary files: [`Program.cs`](src/SignalDesk.Api/Program.cs), [`CollectionScheduler.cs`](src/SignalDesk.Api/Ingestion/CollectionScheduler.cs), [`RunQueue.cs`](src/SignalDesk.Api/Ingestion/RunQueue.cs), [`JobStorage.cs`](src/SignalDesk.Api/Ingestion/JobStorage.cs), and [`AiLedger.cs`](src/SignalDesk.Api/AI/AiLedger.cs).

- [ ] Start FastEndpoints job processing in configured hosted live mode. The existing `local && desk.EnableCollectors` condition currently prevents it from starting on Azure.
- [ ] Validate configuration before starting collection: live dataset, enabled live AI, usable provider keys/models, and positive budget/reservation values.
- [ ] Keep one active process for the initial release and define a stop/drain/deploy/start sequence. Autoscaling, overlapping recycle, or a deployment slot sharing the live database can bypass the process-local budget and enqueue locks even when each app has only one instance.
- [ ] Validate atomic job claims and lease recovery on the hosted provider. `DistributedJobProcessingEnabled = true` currently accompanies a select-then-update transaction; verify its isolation/locking instead of assuming it prevents competing consumers.
- [ ] Exercise restart during queued and running work, enqueue failure, timeout, bounded retries, next-day budget deferral, and expired jobs. Check persisted run/status records and recovery after the current five-minute execution limit and ten-minute dequeue lease.
- [ ] Verify interrupted provider executions retain their reservations and block automatic replay until reconciled through the existing execution-retry workflow.

**Done when:** one hosted worker completes a run and recovers interrupted work without duplicate publication or automatic replay of an uncertain paid request.

## 5. Configure live AI and collection

- [x] Confirm the three provider-key app settings exist in Azure: `OPENAI_API_KEY`, `PERPLEXITY_API_KEY`, and `TYPESAFE_API_KEY`.
- [ ] Validate those credentials during the controlled live test and configure the missing mode/model/budget settings below under App Service **Environment variables > App settings**. If using Key Vault references, grant the app identity secret-read access and verify reference resolution.

  | Setting | Target value/purpose |
  | --- | --- |
  | `ASPNETCORE_ENVIRONMENT` | `Production` |
  | `Desk__DatabaseProvider` | Proposed: `Postgres`; requires section 2 implementation |
  | `SIGNAL_DESK_CONNECTION` | Already present, masked value unverified. Wire it into Npgsql for `signal-desk-db-proxy.fly.dev:5432`, database `fly-db`; requires section 2 implementation |
  | `Desk__DatabaseTlsServerName` | Proposed: `direct.zp2wjrem315odn4q.flympg.net`; requires section 2 implementation |
  | `Desk__Mode` | `live` for the intelligence service; use a separate database for sample mode |
  | `Desk__EnableLiveAi` | Initially `false`; enable for the first configured live test |
  | `Desk__EnableCollectors` | Initially `false`; enable when the hosted worker is ready |
  | `PERPLEXITY_API_KEY` | Present; validate Perplexity Search access |
  | `OPENAI_API_KEY` | Present; validate standard OpenAI API access |
  | `TYPESAFE_API_KEY` | Present; validate TypeSafe access |
  | `AiServices__PlannerModel` | Account-accessible model for query planning |
  | `AiServices__TransformerModel` | Account-accessible model for structured evidence transformation |
  | `AiServices__BriefModel` | Account-accessible model for briefs |
  | `AiServices__TypeSafeModel` | Verify access to the pinned `jev-1.14.0` |
  | `AiServices__SearchQueryReserveUsd` | Positive conservative reservation per search query |
  | `AiServices__DecisionReserveUsd` | Positive conservative reservation per decision call |
  | `AiServices__OpenAiReserveUsd` | Positive conservative reservation per OpenAI call |
  | `Desk__DailyBudgetUsd` | Chosen positive daily spend cap for live calls |
  | `Desk__DailySearchQueries` / `Desk__DailyDocuments` | Chosen daily limits; both currently default to `50` |
  | `Desk__AllowedOrigins__0`, `__1`, etc. | Actual browser/desktop origins; verify the effective list |

- [ ] Verify outbound HTTPS/DNS access to `api.perplexity.ai`, `api.typesafe.ai`, `api.openai.com`, and the selected publishers, including after any VNet routing changes.
- [ ] Set provider-account spending limits and check that reservations fit the selected models' actual prices and bounded request sizes.
- [ ] Configure the existing source access/capture fields for a small first source set through `PATCH /v1/sources/{id}`. All live sources initially import as unapproved.
- [ ] For a first run that should produce signals, use a source with permitted article capture and usable article text/timestamps. `allowArticleCapture=false` stores discovery metadata only and does not create new signals; a successful indexed-only run cannot supply a new brief.
- [ ] Enable live AI and collection, run one controlled source through discovery, evaluation, publication/review, and inspect `/v1/ai/executions` for usage and unresolved outcomes.

**Done when:** real evidence reaches a published signal or an actionable review item, and a brief over published live evidence returns successfully.

## 6. Complete deployment and client verification

- [ ] Add hosted-provider integration tests alongside the existing SQLite tests: fresh migrations, repeat initialization, dataset mismatch, unique constraints, review/publication transactions, job claims, and concurrent budget/run operations.
- [ ] Extend [the deployment workflow](.github/workflows/main_he-ai-poc-test.yml) with the migration/initialization step and bounded post-deploy checks of readiness and catalog shape. A successful ZIP deployment currently does not verify these.
- [ ] Validate the initial stop/start deployment procedure and retain the previous build artifact. Document application rollback compatibility with schema changes.
- [ ] In the frontend checkout, set `VITE_SIGNAL_DESK_API_URL` to the HTTPS Azure base URL and include the exact API/media origins in the packaged Tauri production CSP.
- [ ] Test browser preflight, ETag/304 behavior, relative profile media, catalog relationships, run polling, and the 60-second synchronous brief flow from the desktop client. Include tray and reader windows. Verify the app's `Desk__AllowedOrigins` policy through Azure; the portal's platform CORS list is currently empty.
- [ ] Update [`README.md`](README.md), [`llm.txt`](llm.txt), and OpenAPI descriptions as hosted functionality lands, replacing the current local-only/deferred instructions.

### End-to-end acceptance

- [ ] `/health/live` and `/health/ready` return `200`; readiness reports the intended dataset mode.
- [ ] `/v1/catalog`, resource routes, `/scalar/v1`, `/openapi/v1.json`, and profile media work over HTTPS; conditional catalog reads return `304`.
- [ ] A valid source run returns `202`, can be followed through `/v1/ingestion/runs/{id}/status`, and produces the expected discoveries and evidence outcome.
- [ ] A review decision persists atomically with publication/facts, and a second decision returns `409`.
- [ ] `/v1/briefs` returns a grounded `{title,text}` result from stored live records; provider usage is recorded.
- [ ] Restart/redeploy preserves catalog, evidence, review history, jobs, and the cost ledger. A disconnected/unmigrated database produces an actionable readiness failure.
- [ ] Existing build/test/format checks and the new hosted-provider suite pass without paid provider calls in CI.

## 7. Operate the service and prepare for scaling

- [ ] Configure monitoring: the portal currently reports no Application Insights or Log Analytics integration. Enable Application Insights/OpenTelemetry or supported App Service instrumentation and correlate requests, runs, jobs, and provider request IDs while preserving the existing payload/key redaction.
- [ ] Configure App Service Health Check against `/health/ready` once hosted readiness works; Health Check is currently unset. Add alerts for readiness/5xx failures, failed or stale jobs, provider errors, and near-exhausted budgets.
- [ ] Define retention for cached provider responses, captured evidence, completed jobs, and audit records, and include secret rotation and uncertain-call reconciliation in the runbook.
- [ ] Before enabling overlapping deployments or multiple processes, move budget reservation and active-source-run deduplication into database-enforced transactions/constraints, verify atomic worker leases, and test concurrent review/publication. The brief concurrency limit is also currently per process.
- [ ] Make the Azure resource/settings configuration reproducible in infrastructure-as-code and record environment-specific values. A later staging slot needs isolated database/settings and collection behavior.

## Suggested implementation order

1. **Hosted catalog:** Npgsql provider/configuration, PostgreSQL migrations, initialization, real readiness, Azure-to-Fly connectivity.
2. **Live workflow:** hosted job processing, single-process restart/recovery, runtime credentials/models/budgets, first source and brief.
3. **Repeatable release:** hosted-provider tests, migration/deploy smoke checks, desktop connectivity, monitoring and restore drill.
4. **Scale-out:** distributed budget/enqueue/claim guarantees before adding concurrent processes.

## References

- [Azure App Service portal](https://portal.azure.com/#view/WebsitesExtension/LumenFrameBlade.ReactView/id/%2Fsubscriptions%2F16d94bd4-fce2-47b4-a63f-5c4d943b72c9%2FresourceGroups%2Frg-mbm-dev%2Fproviders%2FMicrosoft.Web%2Fsites%2Fhe-ai-poc-test/inputs~/%7B%7D)
- [Fly database proxy and tested client configuration](infra/fly-postgres-proxy/README.md)
- [Fly Managed Postgres connections](https://docs.fly.io/postgres/create-and-connect.md)
- [Fly Developer plan limits](https://docs.fly.io/postgres/developer-plan.md)
- [App Service settings and Always On](https://learn.microsoft.com/en-us/azure/app-service/configure-common)
- [App Service Key Vault references](https://learn.microsoft.com/en-us/azure/app-service/app-service-key-vault-references)
- [EF Core migrations with multiple providers](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/providers)
