# Operational monitoring verification — 2026-11-29

## Application and infrastructure

- Commit `bfc1767` deployed through [GitHub Actions run 46301697563](https://github.com/Zettersten/signal-desk-api/actions/runs/46301697563): locked restore, Bicep compilation, formatting, build, **61 tests**, publish, deployment, and hosted smoke checks all passed.
- Azure Portal template deployment **`CustomDeployment-20261129144033`** completed successfully in `rg-mbm-dev`. Correlation ID: `14cebb54-6727-443b-a810-a2c6c5c2e934`.
- The deployment reconciled Application Insights, Log Analytics, the existing regional East US action group, and all seven alert rules. The first validation identified the existing action-group region; the template now explicitly uses `actionGroupLocation=eastus`.
- Azure query validation identified mixed integer/long types in the provider union; both operands now cast `value` to `double`. The provider rule was accepted on the successful deployment.

## Signals and conditions

Live Application Insights traces confirmed one `SignalDeskOperations` snapshot per minute. At 19:43 UTC:

| Field | Value |
| --- | --- |
| Database available | true |
| Failed jobs | 0 |
| Stale jobs | 0 |
| Provider errors | 0 |
| Unresolved executions | 0 |
| Maximum daily-limit usage | 30% |

The alert-rule JSON confirms `signal-desk-budget` is enabled, scoped to Application Insights `he-ai-poc-test`, evaluates every five minutes, uses Maximum of `value`, and triggers at `>= 80`. Its action-group ID points to `signal-desk-operations`.

The [synthetic boundary query](queries/verify-alert-boundaries.kql) ran in Azure Logs and returned `passed=true` for all **10 scenarios**: healthy, failed run, stale lease, intentionally paused collectors, provider failure, unresolved outcome, 79.99%, 80%, 100%, and UTC reset. PostgreSQL tests independently verify durable-state classification, superseded failures, future deferrals, leased work, reservation accounting, and UTC boundaries.

## Notification routing

All alert rules reference the same enabled `signal-desk-operations` action group. The resource JSON confirms:

```json
{
  "enabled": true,
  "emailReceivers": [
    {
      "name": "Owner email",
      "emailAddress": "erik.zettersten@highspring.com",
      "status": "Enabled",
      "useCommonAlertSchema": true
    }
  ]
}
```

The recipient completed Azure's verification link on **2026-11-29**. The portal reports **Email verification: Verified** for `erik.zettersten@highspring.com`.

The **Log alert V2** action-group test completed with the following Azure results:

| Field | Observed result |
| --- | --- |
| Overall result | **Test completed successfully** |
| Receiver | Owner email (`erik.zettersten@highspring.com`) |
| Notification status | **Success** |
| Notification ID | `21000675978576` |
| Start / end, as displayed by the portal | 2026-11-29 15:43:10 / 15:43:11 |

This verifies Azure's notification-send result through the shared action group used by all seven alert rules. It does not independently establish inbox placement or whether the message was read.
