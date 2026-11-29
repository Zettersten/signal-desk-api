# Azure readiness checklist

Updated **2026-11-29** after implementation, Azure configuration, deployment, and live end-to-end verification.

## Architecture

```text
Signal Desk workspace / tray / reader
  -> Azure App Service: he-ai-poc-test (West US 3)
     -> signal-desk-db-proxy.fly.dev:5432 (168.220.88.209)
        -> Fly Managed Postgres: he-ai-poc-test / fly-db (iad)
```

Azure hosts the API and collection worker. Fly hosts PostgreSQL and the public TCP proxy. The API is anonymous, including Scalar/OpenAPI. [Operations and recovery](OPERATIONS.md) documents deployment, secrets, source review, budgets, backup/restore, and rollback.

## 1. Hosting and configuration

- [x] Confirm Azure subscription `AI-POCs` (`16d94bd4-fce2-47b4-a63f-5c4d943b72c9`), resource group `rg-mbm-dev`, and app `he-ai-poc-test`.
- [x] Verify Linux / .NET 11 / Code deployment on `ASP-rgmbmdev-8095`, PremiumV3 P0v3, one manually scaled instance.
- [x] Verify Always On and HTTPS Only; public access is enabled and no VNet/private endpoint is configured.
- [x] Confirm Fly cluster `zp2wjrem315odn4q`, Developer plan, region `iad`, database `fly-db`.
- [x] Deploy the [public proxy](infra/fly-postgres-proxy/README.md), verify TLS 1.3/certificate hostname, authenticated Npgsql queries, query cancellation, and rejection of non-TLS login packets.
- [x] Validate Azure-to-Fly reads/writes through live API requests and collection. Observed database command timings in Azure telemetry were about 68–69 ms before reducing command logging.
- [x] Store the [non-secret runtime settings](infra/azure/appsettings.json) in the repository. Azure holds provider keys and database credentials.

## 2. Hosted persistence

- [x] Add Npgsql EF Core 11 and update package locks.
- [x] Read `SIGNAL_DESK_CONNECTION` as an Npgsql string or PostgreSQL URI, with a separate public routing hostname and TLS server name.
- [x] Enforce `SSL Mode=VerifyFull` in Production; cap the API pool at five connections, with 40-second connect timeout, 600-second lifetime, and 300-second idle lifetime.
- [x] Maintain separate SQLite and PostgreSQL contexts/migrations. Verify both model snapshots match their migrations.
- [x] Use PostgreSQL UTC timestamps, decimal precision, bounded hash indexes for long URL/label keys, unique active source runs, and unique signal/document publication.
- [x] Apply PostgreSQL migrations and initialize the `live` dataset: 12 competitors, 98 publishers/sources, initially no fictional signals or financial facts.
- [x] Make seed/import repeatable and serialize it with a PostgreSQL advisory lock; retain the sample/live mode guard.
- [x] Provide `--initialize-database`, using `SIGNAL_DESK_MIGRATION_CONNECTION` when set. Runtime role `signal-desk-api` has writer permissions; `fly-user` is retained for migrations.
- [x] Replace hosted 503 blocking with configured PostgreSQL, startup migration/mode checks, and database-backed readiness.
- [x] Add transactional retries around complete database operations; keep paid provider calls outside automatic database retries.

## 3. Collection, review, and AI

- [x] Enable hosted FastEndpoints jobs and the scheduler after startup configuration validation.
- [x] Persist each run and its job atomically; serialize competing schedulers and enforce one active run per source.
- [x] Serialize job claims with database locks and verify expired-lease recovery.
- [x] Enforce cross-instance budget reservations and uncertain-call replay protection.
- [x] Serialize publication/review decisions; preserve original proposals and audited corrections.
- [x] Fix workflow error propagation: executor failures now reach the job system instead of producing false-success runs.
- [x] Use strict OpenAI structured output, preserve structurally valid proposals for review, and support GOV.UK's explicit publication timestamp.
- [x] Validate OpenAI planner/transformer/briefs, Perplexity Search, and TypeSafe Jev with real calls from Azure.
- [x] Configure `gpt-4.1-mini` for all OpenAI roles and `jev-1.14.0` for decisions.
- [x] Set initial application limits: $5/day, 10 search queries/day, 10 documents/day; reservations $0.02/search query, $0.05/decision call, $0.25/OpenAI call.
- [x] Configure a narrow GOV.UK RSS source with OGL v3 attribution and permitted text capture. Verify ICEYE discovery-only search, then disable that one-time source.
- [x] Reconcile the initial OpenAI HTTP-200/local-validation failure through telemetry and the explicit retry endpoint, preserving its reservation. No unresolved AI executions remained after verification.

## 4. Deployment, client, and monitoring

- [x] Run 61 offline tests, including real PostgreSQL migrations, hosted HTTP/restart behavior, concurrent ledgers, job claims, atomic publication, audited corrections, workflow errors, operational-signal classification, and all existing contracts.
- [x] Pass Release build, formatting, locked restore, and EF pending-model checks.
- [x] Add PostgreSQL 18 to CI, serialize deployments, and add bounded hosted-readiness/catalog smoke checks.
- [x] Deploy from `main`; [run 46300327620](https://github.com/Zettersten/signal-desk-api/actions/runs/46300327620) passed build, tests, deployment, and hosted smoke checks for `cfd4395`.
- [x] Package [start.sh](infra/azure/start.sh) for migration-before-start with the separate migration credential.
- [x] Set and re-read Azure's startup command `sh /home/site/wwwroot/start.sh`; verify readiness and the published record after the configuration restart.
- [x] Configure App Service Health Check at `/health/ready`.
- [x] Create/link Application Insights `he-ai-poc-test` and Log Analytics workspace `signal-desk-logs`; verify ingested requests, dependencies, and traces.
- [x] Enable `signal-desk-readiness` metric alert and `signal-desk-operations` action group with owner-email notification.
- [x] Deploy HTTP-5xx, failed-job, stale-job, provider-error, 80%-budget, and missing-monitor alerts through the Bicep template. Verify live snapshots and all 10 synthetic threshold scenarios in Azure Logs.
- [x] Complete the owner's Azure email-verification link. The portal reports **Verified** for the owner email.
- [x] Verify the shared action-group notification test: Azure reported **Test completed successfully** and **Owner email — Success** for Log alert V2, notification `21000675978576`. See [verification evidence](infra/azure/VERIFICATION.md).
- [x] Verify HTTPS catalog/resources, ETag/304, profile media, and Tauri-origin CORS preflight.
- [x] Verify the working frontend's workspace, tray, and reader against the live Azure API using `VITE_SIGNAL_DESK_API_URL=azure`; frontend TypeScript validation passes.
- [x] Inspect the existing frontend production CSP: it permits the exact Azure API/media origin. Pre-existing frontend changes in `/Users/zettersten/he-ca` remain on their existing branch; they are not part of this API repository's commits.
- [x] Document rollback, source operation, credential rotation, uncertain-call reconciliation, and initial retention/recovery policy in [OPERATIONS.md](OPERATIONS.md).

## 5. Live acceptance evidence

Base URL: <https://he-ai-poc-test-dhgdawetauctbffa.westus3-01.azurewebsites.net>.

| Check | Observed result |
| --- | --- |
| `/health/ready` | `200`, `{"status":"ready","mode":"live"}` |
| `/v1/catalog` | `200`, 12 competitors, 98 publishers, published live evidence |
| Conditional catalog read | `304` |
| Profile placeholder | `200` |
| Tauri preflight | `204`, allowed origin `tauri://localhost` |
| GOV.UK collection | `005e4701-94c1-481c-99e1-6aca945d6b72`: succeeded, one item held for review |
| ICEYE discovery | `759b69c8-b183-4ba6-a173-ce8778e38bdd`: succeeded; planner and Perplexity executions complete |
| Corrected review acceptance | `204`; source quotation retained, no unsupported profile facts |
| Duplicate review acceptance | `409` |
| `/v1/briefs` | `200`, cited live Spire Global payload-test summary |
| AI ledger | All verification calls complete or explicitly reconciled; $1.26 reserved at the end of the first full workflow |
| Browser clients | Workspace, tray, and reader display the live Spire record |

Published record: `live-doc-d376709ee71570cbaf5cff11557252226ccc6afb9f21348a2d98ec11776240a4`.

The original proposal incorrectly mixed company capabilities and shortened quotations. It was held, corrected to the stored source sentence, checked for support, and accepted atomically. The original proposal and correction remain available in the database audit record.

## 6. Backup and recovery

- [x] Create and verify a completed full backup (`20261129-183145F`).
- [x] Create a post-verification full backup containing the live schema/evidence/ledger (`20261129-192053F`).
- [x] Restore backup `20261129-183145F` to separate cluster `d1zj5omepy9ryqkv`, wait for ready, and run an authenticated TLS `SELECT 1`.
- [x] Remove the temporary restore cluster after verification.
- [x] Document Developer-plan constraints: 20 connections, daily backup/one-day retention, no point-in-time restore, and auto-pause wake-up latency.
- [x] Verify data and ledger persistence through multiple deployments and configuration restarts.

## Follow-up operating decisions

These do not block the verified single-instance service:

- [ ] Review provider-account billing limits in the provider dashboards; the application cap is not an exact billing guarantee.
- [ ] Expand source coverage and the initial conservative collection budget after reviewing relevance/latency/cost.
- [ ] Select longer backup/archive retention before increasing data volume; the current policy retains evidence and audit rows without automatic deletion.
- [x] Implement durable failed/stale-job, provider-error, and UTC budget monitoring signals with PostgreSQL-backed tests; codify alert thresholds/routing in Bicep alongside HTTP-5xx and missing-monitor alerts.
- [x] Add reproducible Azure App Service, workspace, Application Insights, action group, runtime-settings, and alert provisioning; compile Bicep in CI.
- [ ] Validate multiple active API processes and a distributed brief-concurrency limit before enabling scale-out.
- [ ] Release the pre-existing frontend branch separately when its unrelated desktop changes are ready.
