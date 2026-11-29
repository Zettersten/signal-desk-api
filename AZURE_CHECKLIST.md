# Azure readiness checklist

Reviewed **2026-11-29** against `main` at [`c0721ab`](https://github.com/Zettersten/signal-desk-api/commit/c0721abbbe7f269682028bb6eae059731ac81733).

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

**Main blocker:** [`Program.cs`](src/SignalDesk.Api/Program.cs) registers SQLite only, rejects hosted live flags, blocks every hosted `/v1` request, returns an unconditional hosted readiness failure, and starts initialization/job processing only locally. Azure application settings alone cannot enable the service.

Azure CLI is installed but not signed in. Subscription/resource group, App Service OS/SKU/runtime, scaling, identity, networking, database resources, and runtime settings have not been inspected. Open items below include both implementation work and Azure configuration to verify.

## Recommended initial target

Use the existing **App Service + Azure SQL Database**, with an App Service managed identity for SQL access. Run **one active application process** initially, on a plan with **Always On**. AI requests use the existing Perplexity, TypeSafe, and OpenAI APIs.

This is a proposed target; hosted database selection is still open in the repository. The API contract currently has anonymous endpoints and publicly available Scalar/OpenAPI.

## 1. Confirm the Azure target

- [ ] Sign in with `az login` and identify the subscription, resource group, region, App Service plan, and resource owner for `he-ai-poc-test`.
- [ ] Confirm Azure SQL as the hosted database and select its region, compute tier, storage, and operating budget alongside the App Service plan.
- [ ] Inspect the existing OS, architecture, runtime, and startup command. Match the published `net11.0` application and the SDK pinned in [`global.json`](global.json); the current publish is framework-dependent.
- [ ] Enable Always On and HTTPS Only, and record the configured API ingress/network access. Confirm a single instance and a single active app/worker process for the initial release.

**Done when:** hosting and database targets are recorded, and their runtime, capacity, and connectivity requirements are known.

## 2. Implement hosted persistence — first code milestone

Primary files: [`Program.cs`](src/SignalDesk.Api/Program.cs), [`DeskOptions.cs`](src/SignalDesk.Api/Configuration/DeskOptions.cs), [`DeskDb.cs`](src/SignalDesk.Api/Data/DeskDb.cs), [`DesignDbFactory.cs`](src/SignalDesk.Api/Data/DesignDbFactory.cs), [`SeedData.cs`](src/SignalDesk.Api/Data/SeedData.cs), and [`SignalDesk.Api.csproj`](src/SignalDesk.Api/SignalDesk.Api.csproj).

- [ ] Add the hosted EF Core provider, aligned with the project's EF Core version, and update package lock files. For Azure SQL, use `Microsoft.EntityFrameworkCore.SqlServer`.
- [ ] Add explicit provider selection and a hosted connection string. Proposed settings: `Desk__DatabaseProvider=SqlServer` and `ConnectionStrings__DeskDb`. Require valid hosted configuration in Production; keep SQLite file setup and locks local to the SQLite path.
- [ ] Create a SQL Server migration set and provider-aware design-time tooling. Existing [`Data/Migrations`](src/SignalDesk.Api/Data/Migrations) contain SQLite column types and annotations and cannot be reused as the Azure SQL migration set.
- [ ] Make schema mappings work on SQL Server: define decimal precision, UTC timestamp handling, JSON/text storage, collation/ID behavior, and the importance check constraint. Size indexed strings or use suitable hash keys, especially the unique source URL, document URL/content-hash pair, and composite fact index.
- [ ] Split schema migration and seed/import responsibilities. Apply `PRAGMA journal_mode=WAL` only to SQLite. Make hosted initialization repeatable and preserve the dataset-mode marker.
- [ ] Define the initial dataset: a separate sample database can serve the 14-record demo; a fresh live database starts with 12 competitor identities, 98 unapproved publishers/sources, unknown profile facts, and no signals. If local live data is needed, provide an explicit import that preserves evidence IDs, review decisions, runs, and the AI execution ledger.
- [ ] Implement a one-off migration/initialization command or bundle, executed once per release before serving traffic. Give the migration identity schema privileges and the runtime identity the required data permissions.
- [ ] Add SQL transient-failure handling around complete explicit database transactions in `CatalogStore`, `PublicationService`, and `JobStorage`. Keep paid provider calls outside any automatically replayed transaction delegate.
- [ ] Replace the hosted startup prohibition, blanket `/v1` block, and unconditional readiness failure with checks of configured persistence. Verify connectivity, migration state, and dataset initialization/mode before reporting ready.
- [ ] Update Production tests to cover both configured hosted persistence and missing/invalid configuration, including prevention of a local SQLite fallback.

**Done when:** the API runs in `Production` against the selected provider, serves the catalog, and retains data across restarts without using a local database file.

## 3. Provision and connect the database

- [ ] Provision the Azure SQL server/database and enable the App Service managed identity. Create the database principal and grant runtime data access.
- [ ] Configure the SQL network path: App Service connectivity, database firewall/private endpoint and DNS as applicable, plus connectivity for the migration runner.
- [ ] Set the hosted connection string with managed-identity authentication and encrypted transport, using the configuration contract implemented in section 2.
- [ ] Run migrations and the chosen dataset initialization; verify schema history, dataset marker, and expected catalog/source counts.
- [ ] Set database backup retention and perform a restore into a separate database. Record the recovery procedure and recovery-time/data-loss targets.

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

- [ ] Configure the following runtime settings under App Service **Environment variables**. Supply provider keys through encrypted App Service settings or Key Vault references; with Key Vault, grant the app identity secret-read access and verify reference resolution.

  | Setting | Target value/purpose |
  | --- | --- |
  | `ASPNETCORE_ENVIRONMENT` | `Production` |
  | `Desk__DatabaseProvider` | Proposed: `SqlServer`; requires section 2 implementation |
  | `ConnectionStrings__DeskDb` | Proposed: hosted managed-identity connection string; requires section 2 implementation |
  | `Desk__Mode` | `live` for the intelligence service; use a separate database for sample mode |
  | `Desk__EnableLiveAi` | Initially `false`; enable for the first configured live test |
  | `Desk__EnableCollectors` | Initially `false`; enable when the hosted worker is ready |
  | `PERPLEXITY_API_KEY` | Perplexity Search credential |
  | `OPENAI_API_KEY` | Standard OpenAI API credential |
  | `TYPESAFE_API_KEY` | TypeSafe credential |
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
- [ ] Test browser preflight, ETag/304 behavior, relative profile media, catalog relationships, run polling, and the 60-second synchronous brief flow from the desktop client. Include tray and reader windows.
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

- [ ] Enable Application Insights/OpenTelemetry or supported App Service instrumentation. Correlate requests, runs, jobs, and provider request IDs while preserving the existing payload/key redaction.
- [ ] Once readiness works, configure App Service Health Check against `/health/ready`. Add alerts for readiness/5xx failures, failed or stale jobs, provider errors, and near-exhausted budgets.
- [ ] Define retention for cached provider responses, captured evidence, completed jobs, and audit records, and include secret rotation and uncertain-call reconciliation in the runbook.
- [ ] Before enabling overlapping deployments or multiple processes, move budget reservation and active-source-run deduplication into database-enforced transactions/constraints, verify atomic worker leases, and test concurrent review/publication. The brief concurrency limit is also currently per process.
- [ ] Make the Azure resource/settings configuration reproducible in infrastructure-as-code and record environment-specific values. A later staging slot needs isolated database/settings and collection behavior.

## Suggested implementation order

1. **Hosted catalog:** provider/configuration, schema/migrations, initialization, real readiness, Azure SQL connectivity.
2. **Live workflow:** hosted job processing, single-process restart/recovery, runtime credentials/models/budgets, first source and brief.
3. **Repeatable release:** hosted-provider tests, migration/deploy smoke checks, desktop connectivity, monitoring and restore drill.
4. **Scale-out:** distributed budget/enqueue/claim guarantees before adding concurrent processes.

## References

- [App Service managed identity with Azure SQL](https://learn.microsoft.com/en-us/azure/app-service/tutorial-connect-msi-sql-database)
- [App Service settings and Always On](https://learn.microsoft.com/en-us/azure/app-service/configure-common)
- [App Service Key Vault references](https://learn.microsoft.com/en-us/azure/app-service/app-service-key-vault-references)
- [EF Core migrations with multiple providers](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/providers)
