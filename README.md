# Signal Desk

An evidence-backed competitive intelligence API for HawkEye 360 business and strategy teams. It monitors RF intelligence, spectrum/GNSS interference, maritime analytics, space domain awareness, satellite technology, and defense-market developments.

**Live API:** <https://he-ai-poc-test-dhgdawetauctbffa.westus3-01.azurewebsites.net>

- [Interactive API reference](https://he-ai-poc-test-dhgdawetauctbffa.westus3-01.azurewebsites.net/scalar/v1)
- [OpenAPI](https://he-ai-poc-test-dhgdawetauctbffa.westus3-01.azurewebsites.net/openapi/v1.json)
- [Operations, deployment and recovery](OPERATIONS.md)
- [Azure infrastructure](infra/azure/README.md) · [Fly database connection](infra/fly-postgres-proxy/README.md)

## What clients can use

| Route | Purpose |
| --- | --- |
| `GET /v1/catalog` | Published signals, competitor profiles and publishers; supports ETag/304 |
| `GET /v1/signals` | Filter by competitor, publisher, category, importance, date or text; cursor pagination |
| `GET /v1/signals/{id}` | Immutable source paragraphs and the published signal |
| `GET /v1/competitors` | Evidence-backed profiles and activity |
| `GET /v1/intelligence/coverage` | Topic/company coverage, collection freshness and review backlog |
| `GET /v1/intelligence/sectors` | Supported sector-wide developments without a fabricated company link |
| `GET /v1/intelligence/analyses` | Automatically generated, cited six-hour mission watches and evidence snapshots |
| `GET /v1/intelligence/analysis-runs` | Durable analysis progress, deferrals, failures and review outcomes |
| `GET /v1/discoveries` | Source links/excerpts and capture/retry/quarantine outcomes; not verified signals |
| `GET /v1/ingestion/runs` | Recent collection outcomes, including partial article failures |
| `GET /v1/ingestion/runs/{id}/status` | Durable job progress |
| `GET /v1/sources` | Collection schedules, freshness, failures and source configuration |
| `GET /v1/review/items` | Held evidence and proposals |
| `POST /v1/briefs` | Grounded analysis of 1–20 stored signals for an analyst objective |

Signal categories are stable: RF Analytics, Spectrum & GNSS, Earth Observation, Maritime Analytics, Space Domain Awareness, Space Infrastructure, and Market & Policy. Importance is a versioned prioritization heuristic, not a truth probability. Date-only publications carry `datePrecision: "day"`; no precise publication time is invented.

The live watchlist includes 17 companies, including adjacent space-domain-awareness and defense-platform providers LeoLabs, Anduril, Vyoma, Viasat and AST SpaceMobile. New entries start with evidence-pending profiles; reviewed reporting supplies their activity. Government-wide developments without a supported company association remain available as discoveries and review evidence.

## Profile research

The original 17 competitor and 98 publisher profiles have a dated qualification package in `data/research/profile-enrichment.json`. Twelve additional public-source profiles are in `data/seeds/additional-publishers.json`, bringing the publisher registry to 110. Competitor capabilities cite source URLs and review dates. `research` records operating status, competitive relationship, analyst assessment, evidence excerpts/hashes, access limitations and brand provenance. Publisher profiles include `kind`, `overview`, `topics` and `collectionNotes`. Logos and icons are served locally under `/media/brands/`; `logoKind: "sample"` explicitly identifies an illustrative fallback.

The research corrects historical ownership and operating status, including Aurora Insight's transfer to HawkEye 360, Kleos's bankruptcy, and Spire's maritime divestiture. Financial values are period-specific where verified; unknown values remain empty.

Local tools: `scripts/research-profiles.ts`, `scripts/profile-assets.ts`, `scripts/build-profile-enrichment.ts`, and `scripts/verify-profile-enrichment.ts`. Follow the audited import procedure in [OPERATIONS.md](OPERATIONS.md). Research is a dated snapshot; source claims and analyst interpretation remain distinguishable.

## Collection

The scheduler checks approved sources every minute. Each source has `intervalMinutes`, `lookbackDays`, and `maxDocumentsPerRun`. [The initial source set](data/collection-sources.json) combines direct competitor news feeds, source-scoped search, government space/defense news, and agency reporting.

A second worker checks the durable analysis queue every minute when live collection is enabled. It schedules one mission watch per six-hour UTC window, combining up to eight recent company and sector signals. Each run persists its exact input and generated draft before validation; published analyses retain the cited evidence snapshot. Unchanged evidence is skipped. Budget exhaustion defers work until the next UTC day; uncertain provider executions require reconciliation. Citation and support failures remain visible as `needs-review`.

Sector signals require the same high relevance/domain thresholds, explicit publication dates, valid paragraph citations and support checks as company news. They use `scope: "sector"` and an empty `competitorId`, and are available through `/v1/intelligence/sectors`. The company catalog retains its linked-company contract. Both kinds can be submitted to `/v1/briefs` using stored IDs. The worker rechecks a bounded batch of recent pending relevance/association reviews to recover supported sector reporting.

1. Verified feeds, approved newsroom links or Perplexity Search discover candidates. Search uses bounded, rotating source/topic and mission queries defined in code; routine collection makes no OpenAI planning calls. A failed feed/newsroom fetch falls back to domain-scoped search.
2. All discoveries are persisted before article processing. Tracking parameters are removed from canonical URLs.
3. HTTPS capture checks publisher host, public DNS, redirects, time and size bounds. Dates come from explicit metadata/JSON-LD or the publisher's feed publication field.
4. TypeSafe judges mission relevance, market domain, commercial significance and company association.
5. OpenAI proposes a concise news signal with paragraph citations; TypeSafe checks support and contradiction.
6. Supported news is published. Uncertain evidence goes to review. Company-profile facts are reviewed separately so they do not block useful news.

Article failures are isolated, retried with backoff, and quarantined after bounded attempts. Source failures back off independently. Future retries and budget deferrals remain durable across restarts. Paid calls with uncertain outcomes are never automatically replayed.

Discovery failures do not strand already persisted candidates: the collector processes its stored backlog before recording a discovery failure for retry. Run history exposes `discoveryMethod` and `discoveryError`, including successful search fallback. Known OpenAI responses rejected by local validation are `response-rejected`, with request ID, validation code, usage and response hash retained. They keep their reservations and block identical paid replays, separately from truly uncertain transport outcomes.

The November 30 discovery audit covers all 98 publishers in `data/research/publisher-discovery-audit.json`: 30 feed candidates, 32 sites with newsroom candidates and 13 restricted/unavailable sites at audit time. Candidates need production-parser verification before activation. Social platforms, aggregators and release distributors retain original-issuer attribution; blocked publishers can be covered through accessible government, company and independent reporting.

The December 1 expansion adds 12 publicly verified publishers and activates five existing sources identified through an operator-authorized channel link review. Its public-route decisions are recorded in `data/research/source-expansion-2026-12-01.json`; the curated schedule now contains 34 sources. Registry seeding adds new identities idempotently and preserves existing research and operator settings. Static company/data-platform sites use daily discovery-only monitoring, while verified newsrooms and feeds capture dated evidence. Search accepts English, French, German, Portuguese and Polish coverage.

Configure a source through `PATCH /v1/sources/{id}`, then enqueue it with `POST /v1/ingestion/runs` (`{"sourceId":"iceye"}`). To apply the curated set and queue one run per source:

```sh
SIGNAL_DESK_SOURCE_ACKNOWLEDGEMENT="Actual authorization and permitted-use rationale" bun scripts/collect.ts
```

Use `bun scripts/collect.ts iceye unseenlabs` to select sources. Discovery-only sources retain attributed search metadata; they do not fabricate article text. Review decisions may include `correctedDraft`; originals and accepted corrections are audited separately. Publication and acceptance commit atomically.

## Run locally

Install the stable .NET SDK pinned in `global.json` (`~/.dotnet/dotnet` on the development Mac):

```sh
dotnet restore SignalDesk.slnx --locked-mode
dotnet run --project src/SignalDesk.Api --launch-profile http
```

Local base URL: `http://localhost:5188`. Default sample mode uses fictional fixtures and makes no provider calls. Local SQLite databases are Git-ignored under `data/runtime/`; sample and live datasets cannot be mixed. Hosted Production requires PostgreSQL.

## Configuration

Environment variables override `appsettings*.json`; use `__` for nested keys. Development also reads Git-ignored `appsettings.Local.json`. [Azure's non-secret configuration](infra/azure/appsettings.json) is versioned.

| Setting | Use |
| --- | --- |
| `Desk__Mode` | `sample` or `live` |
| `Desk__EnableLiveAi`, `Desk__EnableCollectors` | Enable configured paid analysis and recurring jobs |
| `Desk__DailyBudgetUsd`, `Desk__DailySearchQueries`, `Desk__DailyDocuments` | UTC limits; current operating values are recorded in the operations guide |
| `SIGNAL_DESK_CONNECTION` | Runtime PostgreSQL URI or Npgsql string |
| `SIGNAL_DESK_MIGRATION_CONNECTION` | Schema-admin credential for migration-before-start |
| `Desk__DatabaseHost`, `Desk__DatabaseTlsServerName` | Public TCP routing and verified database TLS hostname |
| `OPENAI_API_KEY`, `PERPLEXITY_API_KEY`, `TYPESAFE_API_KEY` | Server-side provider credentials |
| `AiServices__PlannerModel`, `AiServices__TransformerModel`, `AiServices__BriefModel` | OpenAI roles |
| `AiServices__TypeSafeModel` | Pinned decision model |
| `AiServices__SearchQueryReserveUsd`, `AiServices__DecisionReserveUsd`, `AiServices__OpenAiReserveUsd` | Conservative reservations retained even after uncertain failures |
| `Desk__AllowedOrigins__0`, etc. | Browser/Tauri CORS origins |

The API and documentation currently use anonymous access. Provider keys stay on the server. Reservations are application controls, not exact provider bills. All incoming evidence is untrusted, and automated relevance/support checks are not independent factual verification.

## Client connection

The existing Signal Desk frontend supports `VITE_SIGNAL_DESK_API_URL=azure` or an explicit API origin. Its workspace, tray, and reader share the same data source. Set the variable at build time and permit the exact HTTPS API/media origin in the Tauri CSP. Notes, bookmarks, highlights, folders and exports remain client-local.

## Verification and deployment

```sh
dotnet build SignalDesk.slnx
dotnet test SignalDesk.slnx
dotnet format SignalDesk.slnx --verify-no-changes --no-restore
az bicep build --file infra/azure/main.bicep --outfile artifacts/azure-monitoring.json
```

Set `SIGNAL_DESK_TEST_POSTGRES` to an isolated PostgreSQL test server to include the hosted suite. CI supplies PostgreSQL 18 and fake providers; it makes no paid API calls. Tests cover transaction/concurrency behavior, migrations, readiness, provider failures, capture/date parsing, partial collection recovery and client contracts.

Push verified changes to `main`. GitHub Actions builds, tests, publishes and deploys to Azure, then checks readiness and catalog shape. `start.sh` runs migrations with the migration credential before starting the API with its writer credential. App Service is Always On; PostgreSQL is managed by Fly. Operational signals and alert rules are provisioned from Bicep.
