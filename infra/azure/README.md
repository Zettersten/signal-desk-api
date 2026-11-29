# Reproducible Azure infrastructure

`main.bicep` provisions the Log Analytics workspace, Application Insights, owner-email action group, two App Service metric alerts, and five log-query alerts. It can also provision the Linux App Service plan/web app and merge runtime settings for a new environment.

## Existing production environment

The default parameters target `he-ai-poc-test`, `signal-desk-logs`, and `signal-desk-operations` in `rg-mbm-dev`. The app/workspace are in West US 3; the existing action group is regional in East US (`actionGroupLocation`). Existing-hosting mode leaves web app settings/secrets intact and reconciles monitoring resources and alerts.

```sh
az account set --subscription 16d94bd4-fce2-47b4-a63f-5c4d943b72c9
az deployment group what-if --resource-group rg-mbm-dev --template-file infra/azure/main.bicep
az deployment group create --resource-group rg-mbm-dev --name signal-desk-monitoring --template-file infra/azure/main.bicep
```

The same compiled ARM template can be deployed through Azure Portal **Deploy a custom template > Build your own template in the editor**:

```sh
az bicep build --file infra/azure/main.bicep --outfile artifacts/azure-monitoring.json
```

## New environment

Create/select a resource group, then set `provisionHosting=true` and `configureRuntime=true`. Pass unique app/plan/workspace/Insights/action-group names and `preserveExistingSettings=false` for a new app. `runtimeSecrets` is a secure object containing `SIGNAL_DESK_CONNECTION`, `SIGNAL_DESK_MIGRATION_CONNECTION`, `OPENAI_API_KEY`, `PERPLEXITY_API_KEY`, and `TYPESAFE_API_KEY`. Supply it using a protected parameter file or secret-store reference; do not commit it. Provider models, budget, and database routing values come from `appsettings.json` and can be overridden through the secure object for the target environment.

The hosting module configures one P0v3 Linux instance, .NET 11, Always On, HTTPS Only, `/health/ready`, and `sh /home/site/wwwroot/start.sh`. Deploy the API artifact after resource provisioning. Runtime settings merge with existing settings by default; the template never outputs secret values.

## Alert contract

All rules route to `signal-desk-operations` using the common alert schema and `erik.zettersten@highspring.com` by default.

| Rule | Condition | Evaluation |
| --- | --- | --- |
| `signal-desk-readiness` | Average HealthCheckStatus < 100 | Every minute over 5 minutes |
| `signal-desk-http-5xx` | Total Http5xx >= 1 | Every minute over 5 minutes |
| `signal-desk-failed-jobs` | Recent unsuperseded failed/enqueue-failed runs >= 1 | Every 5 minutes |
| `signal-desk-stale-jobs` | Overdue jobs with expired leases, or orphaned active runs >= 1 | Every 5 minutes, collectors enabled |
| `signal-desk-provider-errors` | Failed provider dependency in 15m or unresolved ledger execution >= 1 | Every 5 minutes |
| `signal-desk-budget` | Maximum USD/search/document UTC limit usage >= 80% | Every 5 minutes |
| `signal-desk-monitor-missing` | No healthy durable-state snapshot for 10 minutes | Every 5 minutes |

The API emits one structured `SignalDeskOperations` trace per minute when Application Insights is configured. The JSON is in `customDimensions.SnapshotJson`; it contains counts and limits only. No evidence, credentials, or provider response bodies are included. Log queries use the latest snapshot, so resolution/reconciliation and the UTC budget reset clear the condition without waiting for historical snapshots to expire. Provider transport failures are also detected directly from dependency telemetry.

Stale jobs must be more than 15 minutes overdue and more than 5 minutes past the dequeue lease. Future scheduled retries and next-day budget deferrals are excluded. Failed runs remain actionable for 24 hours unless a newer successful run for the same source supersedes them. Unresolved provider executions remain actionable until explicit reconciliation.

## Validation

CI compiles Bicep and runs PostgreSQL-backed operational-signal tests. In Application Insights Logs, run each compiled query from the template and verify its `value`, then inspect alert rules for enabled status, scope, threshold, and action group. Use the action group's **Test** operation to verify the notification route; the portal reports each receiver's delivery result.

For a query-only drill, replace the `traces`/`dependencies` source with a KQL `datatable` containing synthetic states. Do not mutate the production ledger, consume budget, or generate live provider failures to exercise an alert.

[`verify-alert-boundaries.kql`](queries/verify-alert-boundaries.kql) exercises healthy, failing, paused-collector, unresolved-call, 80% threshold, and UTC-reset conditions without changing production data.

The deployed seven-rule configuration and all ten synthetic threshold scenarios were verified on 2026-11-29. The owner email is verified; Azure's Log alert V2 notification test reported Success, notification ID `21000675978576`. Current procedures are in [OPERATIONS.md](../../OPERATIONS.md).
