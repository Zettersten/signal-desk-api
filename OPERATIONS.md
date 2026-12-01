# Signal Desk operations

## Deployment

The API runs in Azure App Service `he-ai-poc-test`, resource group `rg-mbm-dev`, subscription `16d94bd4-fce2-47b4-a63f-5c4d943b72c9` (West US 3). Fly Managed Postgres cluster `zp2wjrem315odn4q` stores the live dataset in `fly-db` (`iad`).

Push verified changes to `main`. GitHub Actions restores locked packages, verifies formatting, builds, runs the SQLite and PostgreSQL suites, publishes, deploys, and checks readiness/catalog responses with bounded retries. Deployment jobs are serialized. Keep one App Service instance.

Set the Azure startup command to `sh /home/site/wwwroot/start.sh`. The packaged [startup script](infra/azure/start.sh) runs the one-off migration/seed command before starting the API. Initialization uses `SIGNAL_DESK_MIGRATION_CONNECTION` (`fly-user`, schema admin); normal requests and jobs use `SIGNAL_DESK_CONNECTION` (`signal-desk-api`, writer). EF migration locking and a PostgreSQL seed lock serialize initialization. Initialization failure stops startup.

Non-secret runtime values are recorded in [infra/azure/appsettings.json](infra/azure/appsettings.json). Keep both database connection secrets, provider keys, and the Application Insights connection string in Azure app settings. `Desk__DatabaseHost` routes through the public proxy; `Desk__DatabaseTlsServerName` verifies the managed database certificate.

### Rollback

Retain the last successful `.net-app` GitHub Actions artifact. Redeploy that artifact through the existing App Service deployment workflow or Deployment Center. Check `/health/ready`, `/v1/catalog`, and a stored run after deployment. The current migrations add tables/columns, so older builds can continue reading their original columns. For a future destructive migration, prepare a forward fix or database restore plan before release; application rollback does not undo schema/data changes.

### Stop and resume collection

Set `Desk__EnableCollectors=false` in Azure Environment variables, apply, and let the app restart. Live briefs may remain available with `Desk__EnableLiveAi=true`. Set both flags false to stop paid work. Resume collectors only after readiness succeeds. A running job interrupted by restart remains persisted and becomes claimable after its ten-minute lease. Handler execution is bounded to five minutes.

### Scheduled mission analysis

Live collection also enables `AnalysisScheduler`. Every minute it rechecks up to four recent held relevance/association documents, enqueues the current six-hour UTC analysis slot if absent, and claims one due analysis run. `AnalysisRuns` persists inputs, drafts, state, attempts, due time, a five-minute lease and the final result. Database advisory locks deduplicate slots and claims across instances. Calls are bounded to two minutes; an expired lease is recoverable after restart. Completed scheduled model calls are cached in the AI ledger, and saved drafts are reused after support-check deferral.

Read `/v1/intelligence/analysis-runs` for `queued`, `running`, `retry`, `deferred`, `published`, `skipped`, `failed` or `needs-review`. Failed/review analysis runs and stale claims contribute to existing operational alerts. No client POST is needed to trigger this worker. Each six-hour slot uses a 30-day evidence window; unchanged evidence causes a skipped run. `/v1/intelligence/analyses` returns only published analyses, their explicit window and their frozen cited signal summaries. `/v1/intelligence/sectors` returns original source paragraphs for sector signals. Neither represents a guarantee of exhaustive coverage.

Run `bun scripts/verify-scheduled-intelligence.ts` after a scheduled cycle to check sector identities, published-run provenance, citations resolving to the saved evidence, company/sector mix and Tauri CORS. This verifier makes only GET requests and cannot trigger ingestion or analysis. Deployment smoke checks wait for the analysis-runs endpoint as well as the catalog, avoiding false success from the previous ready instance during package restart.

## Verification

### Record hero images

The capture worker considers NewsArticle/Article JSON-LD images first, then Open Graph article images, then figures and featured images in the story. It skips logo, tracking, navigation, and related-card candidates. On a successful bounded download it decodes a JPEG, PNG, or WebP, resizes it to at most 1280 pixels and stores a JPEG, source URL and display metadata in `ArticleImages` in the database. The `/media/articles/{documentId}.jpg` route serves stored bytes for published signals. The URL is absolute, using `Desk__PublicOrigin` or Azure's `WEBSITE_HOSTNAME`. Set the public HTTPS origin explicitly when running outside App Service. Missing/unusable images remain null.

After schema migration, run `dotnet SignalDesk.Api.dll --backfill-article-images` with the live database connection, database TLS configuration and `Desk__PublicOrigin` set to the deployed API origin. This operator command downloads public source pages/images only for published documents with article capture still approved. It makes no model calls. It skips existing images, takes the publication lock for the metadata/payload update, and leaves original evidence and review decisions intact. Repeating the command can pick up formerly unavailable images; already attached images are not replaced.

Append `--refresh-image-text` to revisit already attached images and fill missing captions or fallback alt text from the matching publisher figure. This mode does not fetch or replace image bytes.

### Proving automatic background execution

Run the real hosted schedulers against an isolated PostgreSQL database with offline providers:

```sh
SIGNAL_DESK_TEST_POSTGRES='Host=127.0.0.1;Port=15432;Database=signal_desk_tests;Username=postgres;Password=signal-desk-test;SSL Mode=Disable' \
  dotnet test SignalDesk.slnx --filter FullyQualifiedName~BackgroundSchedulerTests --logger 'console;verbosity=normal'
```

These tests boot the Production-configured host and advance the `TimeProvider` backing the actual `PeriodicTimer` loops. They do not call enqueue APIs or queue methods. They verify due-source dispatch through the FastEndpoints worker, publication, recurring analysis, exclusion of future/disabled sources, unchanged-input skipping, recovery of a persisted collection job and an expired analysis lease, saved-draft reuse, and isolation/backoff of a failing source. Only the clock and external providers are replaced; persistence, scheduler loops and job dispatch are real. CI supplies the PostgreSQL connection and runs these tests in the full suite.

Evaluate live scheduling without changing any production state or spending on provider calls:

```sh
bun scripts/verify-background-jobs.ts
```

The read-only command checks server time, missing current six-hour analysis slots, overdue sources lacking active runs, stale collection/analysis work, and collection starts aligned with prior success plus the configured interval. It exits nonzero for detected failures. `skipped` with unchanged evidence and `deferred` until the budget reset are distinct from a worker failure. Collection rows currently lack an explicit trigger field, so timing alignment is evidence consistent with automatic dispatch, not independent proof of who enqueued each run. Hosted tests establish the automatic path; analysis rows explicitly record `trigger: scheduled`.

### Audited profile enrichment

The local research tools fetch public pages with bounded concurrency, retain raw captures under Git-ignored `artifacts/profile-research/`, and produce reviewed manifests under `data/research/`. Brand images are decoded/rasterized locally and stored with source URLs and SHA-256 hashes. Captcha/access-denied pages are recorded as restrictions rather than evidence. Manually reviewed overrides in `scripts/profile-assets.ts` exclude sponsor logos and article illustrations.

Deploy the code, additive `ProfileResearch` migrations, and static media before importing. With the authenticated Fly CLI and a local Debug build:

```sh
bun scripts/verify-profile-enrichment.ts
bun scripts/apply-profile-enrichment.ts
bun scripts/apply-profile-enrichment.ts --apply
SIGNAL_DESK_API_URL=https://he-ai-poc-test-dhgdawetauctbffa.westus3-01.azurewebsites.net bun scripts/verify-profile-enrichment.ts
```

The first import command is a dry run. `--apply` updates the exact production identity set in one transaction under the publication advisory lock. Each changed profile gets a `ProfileRevisions` before/after record and manifest hash. Repeating an identical batch is a no-op; changing an applied batch ID's content or overwriting newer research fails. Existing reviewed facts, current financial values and activities are retained. Collection approvals, schedules and source host permissions stay under the source configuration workflow.

Use a new batch ID for later research updates. Review source dates and current ownership before publishing; do not populate unknown financials or legal incorporation dates with estimates. Evidence-based analysis is timestamped and does not claim independent product-performance validation. For a data rollback, inspect `ProfileRevisions.BeforeJson` and create a separately audited correction rather than reverting unrelated signals or collection state.

Base URL: `https://he-ai-poc-test-dhgdawetauctbffa.westus3-01.azurewebsites.net`.

```sh
curl --fail https://he-ai-poc-test-dhgdawetauctbffa.westus3-01.azurewebsites.net/health/ready
curl --fail https://he-ai-poc-test-dhgdawetauctbffa.westus3-01.azurewebsites.net/v1/ai/services
curl --fail https://he-ai-poc-test-dhgdawetauctbffa.westus3-01.azurewebsites.net/v1/ai/executions
```

Readiness checks database connectivity, migration state, and the `live` dataset marker. Azure Health Check uses `/health/ready`. Liveness is `/health/live` and does not depend on PostgreSQL.

The application emits Azure Monitor OpenTelemetry when `APPLICATIONINSIGHTS_CONNECTION_STRING` is set. Application Insights `he-ai-poc-test` is linked to workspace `signal-desk-logs`. All operational alerts route to action group `signal-desk-operations` (owner email, common alert schema).

The [Bicep deployment](infra/azure/README.md) creates/reconciles the workspace, Application Insights, action group, readiness and HTTP-5xx metric alerts, and failed-job, stale-job, provider-error, budget, and missing-monitor log alerts. It also includes optional App Service and runtime-settings modules for reproducing the entire Azure environment. The `runtimeSecrets` parameter is secure and existing app settings are merged by default.

| Alert | Condition / first response |
| --- | --- |
| Readiness | Average health status below 100 for the five-minute window; check database connectivity and migration state. |
| HTTP 5xx | At least one server error in five minutes; correlate failed request traces before retrying paid work. |
| Failed jobs | Unrecovered failed run in the last day; inspect the run and any unresolved AI execution. A newer successful source run clears it. |
| Stale jobs | Incomplete job over 15 minutes overdue and over five minutes past its lease, or an old active run without a job; inspect scheduler/worker health. Future retries and budget deferrals are excluded. |
| Provider errors | Provider HTTP failure in 15 minutes or an unresolved execution beyond its timeout; inspect dependencies and reconcile ledger records. |
| Budget | USD reservations, search queries, or documents at 80% of a UTC daily limit; work defers at the cap. |
| Monitor missing | No healthy durable-state snapshot in ten minutes; inspect application, database, and telemetry availability. |

`OperationsMonitor` emits `SignalDeskOperations` every minute, reading current database state. `customDimensions.SnapshotJson` contains only aggregate counts/limits, plus schema version and timestamp. The alerts use the latest snapshot so reconciliation and the UTC reset clear their conditions. All rules auto-resolve; the state-based alerts avoid issuing a new notification for every failed poll.

**Notification setup:** Azure marks the owner email as **Verified**, and the Log alert V2 action-group test returned **Success** (notification `21000675978576`). Use the action-group Test operation when changing a notification receiver, and complete the new recipient's verification link before testing delivery. All ten synthetic threshold scenarios in `infra/azure/queries/verify-alert-boundaries.kql` passed in Azure Logs.

Useful Application Insights queries:

```kusto
requests
| where timestamp > ago(1h)
| summarize requests=count(), failures=countif(success == false), p95=percentile(duration, 95) by name
```

```kusto
dependencies
| where timestamp > ago(1h)
| project timestamp, target, name, resultCode, success, duration
| order by timestamp desc
```

Provider payloads/keys are not logged. EF command logging is reduced to Warning. AI execution records retain provider request IDs, reservations, token counts, and reconciliation notes.

## AI budgets and reconciliation

Operating application limits: **$25/day**, **100 search queries**, **60 transformed documents**. Reservations: $0.02/query, $0.05/TypeSafe call, $0.25/OpenAI call. The three OpenAI roles use `gpt-4.1-mini`; decisions use `jev-1.14.0`. These reservations are estimates, and provider billing controls are managed in each provider account. Source batches are bounded and schedules rotate by next-due time.

Review `/v1/ai/executions`. `reserved`, `dispatched`, and `failed-or-unknown` block repeat requests. Use provider request IDs and Application Insights dependency status to establish the outcome. After the five-minute execution window, explicitly authorize a repeat through `/v1/ai/executions/{id}/allow-retry`, recording what was checked and whether another charge is acceptable. Earlier reservations remain charged.

Budget/provider rate limits defer jobs to the next UTC day. Other job failures retry at bounded intervals, up to three attempts. Workflow exceptions now propagate to the job system rather than reporting false success.

## Sources and review

Recurring source configuration is in `data/collection-sources.json`. Apply it with `bun scripts/collect.ts` and an actual `SIGNAL_DESK_SOURCE_ACKNOWLEDGEMENT`. It prioritizes competitor announcements, RF/GNSS technology, satellite/defense procurement and agency developments. Direct publisher feeds are used where verified; search remains domain-scoped. The Space Systems Command source is discovery-only because direct access returned 403; no access bypass is attempted.

Spire uses source-scoped search: its public feed contains malformed XML in extension fields. Publisher-owned subdomains (including investor relations) are accepted, with the same HTTPS, DNS and redirect checks. Syndicated reporting remains attributed to its publisher.

### Discovery resilience and November 30 reconciliation

The December 1 public-source expansion is recorded in `data/research/source-expansion-2026-12-01.json`. It reviewed 317 distinct URLs visible in the authorised channel's link index, followed public destinations, and added 12 publishers in `data/seeds/additional-publishers.json`. Slack/private-message content is not ingested. `PublisherRegistry` inserts missing publisher/source identities during live database initialization with approval off; it never replaces existing profiles or changes schedules. Apply approved recurring routes with `scripts/collect.ts` after deployment. The five existing-source activations are GomSpace, SNC, SkAI Data Services, Windward and Xona.

Kymeta `/about/news-insights` and SNC `/news-archive` are supported article-index paths. GRVTY and TEKEVER use verified newsrooms. GomSpace uses source-scoped search because the production fetcher's local TLS check failed; SMX uses search because its feed returned 500. Static research/product sites are discovery-only. The original 115-profile enrichment manifest remains historical; future whole-registry enrichment batches must include the expanded identity set. `scripts/verify-profile-enrichment.ts` still verifies the original profile/media subset.

GRVTY article pages required rendering beyond the current static extractor, so its newsroom is discovery-only. Kymeta's main story container is preferred over related-story cards. Explicit English month-name dates in JSON-LD retain day precision; leading `City, day Month year –` datelines on news pages are also supported. Unknown dates remain held for review.

Routine search now uses two bounded deterministic queries (publisher/topic and rotating mission focus); OpenAI is reserved for evidence transformation and analysis rather than discovery planning. `newsroom` sources extract same-publisher article links from an approved index; `rss` and `newsroom` fall back to bounded domain-scoped search on fetch/parser failure. Valid empty RSS feeds are successful empty results. If discovery still fails, stored candidates are processed before the source run fails or defers. Inspect `discoveryMethod`/`discoveryError` as well as article failure counts.

The 98-publisher route audit is recorded in `data/research/publisher-discovery-audit.json` and can be repeated with `bun scripts/audit-publisher-discovery.ts`. Homepage discovery produces candidates, not an assurance of valid feeds. The actual SafeFetcher/ParseFeed/NewsroomDiscovery pipeline verified the selected routes locally. The curated set now includes 17 sources: ICEYE newsroom; Breaking Defense, SpaceNews and DefenseScoop feeds; and additional Payload, European Spaceflight and Intelligence Community News feeds. Restricted sources retain search/discovery-only coverage rather than access bypass.

Two historical planner executions were reconciled using Azure logs:
- ICEYE `3ef46da4e6db4c0f9de62fbf43c03903`: HTTP 200 at `2026-11-30T03:23:20.328Z`; response `chatcmpl-EpmH3PjMycUvDkU1z3cbEYOe2oqEm` failed local validation at `03:23:22.283Z`.
- Breaking Defense `4012d3d4a976456691d6bf09ff31f065`: HTTP 200 at `2026-11-30T09:33:14.129Z`; response `chatcmpl-Eps30EvTQj4KDncnwrM4PaLkLrMhu` failed local validation at `09:33:15.494Z`.

Both $0.25 reservations remain counted. Raw answers were not retained, so the exact historical validation clause cannot be reconstructed. Their reconciliation notes record this limitation. New rejected responses retain `errorCode`, `requestId`, token usage and `responseSha256` as `response-rejected`; they do not masquerade as transport uncertainty. Identical rejected inputs are blocked with 422 until corrected; unknown outcomes still return 409 and require explicit reconciliation. Neither status is retried three times as a transient source error.

Press-release capture also recognises a leading `Place – Month day, year –` dateline when explicit date metadata is absent, restricted to press-release paths and the first three paragraphs. It retains day precision and rejects invalid dates; event dates in prose and search-result dates do not substitute for publication evidence.

BAE Systems is also discovery-only after its site rejected direct retrieval; BAE signals can still come from accessible government and industry reporting. The 2026-11-29 rollout enabled 14 recurring sources and a 17-company watchlist. The full corrected source sweep completed, including bounded article quarantine; verified live reporting includes Spire GNSS interference, Unseenlabs RF payloads, Airbus military space systems, BlackSky acquisitions, ICEYE Gen5 and Vyoma/LeoLabs space-domain developments. Inspect current endpoint counts rather than treating this rollout snapshot as current coverage.

Set `WEBSITE_RUN_FROM_PACKAGE=1` so deployments mount a complete read-only application package. Live verification identified transient `BadImageFormatException: Bad IL range` errors while in-place deployment replaced loaded assemblies. Package deployment avoids mixed application binaries during rollout; runtime data remains in PostgreSQL.

GOV.UK text contains public sector information licensed under the [Open Government Licence v3.0](https://www.nationalarchives.gov.uk/doc/open-government-licence/version/3/). Source URL, explicit publication date/precision, immutable paragraphs, and the source approval rationale are stored. Primary-company announcements remain attributed company claims.

Inspect `/v1/intelligence/coverage`, `/v1/ingestion/runs`, and `/v1/discoveries` to distinguish published evidence from collection backlog, source outages, partial article failures and quarantined destinations. `intervalMinutes`, `lookbackDays` and `maxDocumentsPerRun` can be changed with the source endpoint. Search defaults to six hours and feeds to one hour when no interval is set. Disabled sources do not receive new scheduled jobs.

All discoveries persist before analysis. Individual retrieval failures back off 30/60 minutes and then quarantine after three attempts; permanent access/size failures quarantine immediately. Successful, reviewed and irrelevant documents are not reprocessed just because a discovery is repeated. Source-level failures use exponential backoff capped at 24 hours. Published news can proceed independently of proposed permanent profile facts, which remain review-only.

`GET /v1/review/items` returns held evidence and proposals. Acceptance can include `correctedDraft` (title, summary, competitorId, paragraphIds, facts). Corrections undergo the same exact-citation validation and TypeSafe support check. The original proposal and accepted correction are retained separately; publication and the review decision commit together. A duplicate decision returns 409.

## Backup and restore

The Fly Developer plan has daily full backups retained for one day and supports backup-based restores. It has 20 shared client connections; the API pool is capped at five. Plan capacity and retention should be reassessed before increasing collection volume.

```sh
fly mpg backup create zp2wjrem315odn4q
fly mpg backup list zp2wjrem315odn4q --json
fly mpg restore zp2wjrem315odn4q --backup-id <completed-backup-id> --name signal-desk-recovery
fly mpg status <restored-cluster-id>
```

The 2026-11-29 restore drill used backup `20261129-183145F`, restored into separate cluster `d1zj5omepy9ryqkv`, and verified an authenticated `SELECT 1` over TLS. That temporary cluster was deleted after verification. Restores incur their own cluster charges while present.

For recovery, pause collection, restore into a separate cluster, verify schema history/dataset/evidence/ledger counts, update proxy backend and TLS server-name configuration for the restored cluster, then update runtime/migration connection settings and verify readiness before resuming. Preserve uncertain execution states to avoid rebilling after restore. With daily-only backups, the baseline recovery point can be up to 24 hours old; target recovery time for this initial deployment is one hour, to be remeasured with a populated backup.

Evidence, published records, and review/AI audit rows are retained without automatic deletion in this initial deployment so saved highlights and replay guards remain valid. No cleanup job deletes uncertain AI executions. Review storage growth monthly and establish a longer archive/export policy before outgrowing the Developer plan.

## Client

The working Signal Desk checkout at `/Users/zettersten/he-ca` already includes Azure transport selection and the exact API/media CSP origin. Run with `VITE_SIGNAL_DESK_API_URL=azure bun run dev` or build with that setting. Workspace, tray (`?tray=1`), and reader (`?record=<id>`) were verified against the live Azure API. That checkout contains pre-existing uncommitted frontend work on `qa/native-acceptance`; this API deployment does not merge that unrelated branch into frontend `main`.
