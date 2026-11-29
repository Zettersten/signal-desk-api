targetScope = 'resourceGroup'

param location string = 'westus3'
param appName string = 'he-ai-poc-test'
param planName string = 'ASP-rgmbmdev-8095'
param workspaceName string = 'signal-desk-logs'
param insightsName string = appName
param actionGroupName string = 'signal-desk-operations'
param actionGroupLocation string = 'eastus'
param notificationEmail string = 'erik.zettersten@highspring.com'

@description('Enable for a new environment or when deliberately reconciling the App Service plan and web app configuration.')
param provisionHosting bool = false
@description('Merge the committed runtime values and secure settings into the app. Requires the app to exist or provisionHosting=true.')
param configureRuntime bool = false
param preserveExistingSettings bool = true
@secure()
param runtimeSecrets object = {}

@minValue(1)
param serverErrorsThreshold int = 1
@minValue(1)
@maxValue(100)
param budgetWarningPercent int = 80

module hosting 'hosting.bicep' = if (provisionHosting) {
  name: 'signal-desk-hosting'
  params: {
    location: location
    appName: appName
    planName: planName
  }
}

resource workspace 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: workspaceName
  location: location
  properties: {
    sku: { name: 'PerGB2018' }
    retentionInDays: 30
    features: { enableLogAccessUsingOnlyResourcePermissions: true }
  }
}

resource insights 'Microsoft.Insights/components@2020-02-02' = {
  name: insightsName
  location: location
  kind: 'web'
  properties: {
    Application_Type: 'web'
    WorkspaceResourceId: workspace.id
    IngestionMode: 'LogAnalytics'
    publicNetworkAccessForIngestion: 'Enabled'
    publicNetworkAccessForQuery: 'Enabled'
  }
}

module runtime 'runtime.bicep' = if (configureRuntime) {
  name: 'signal-desk-runtime'
  params: {
    appName: appName
    insightsName: insights.name
    preserveExistingSettings: preserveExistingSettings
    runtimeSecrets: runtimeSecrets
  }
  dependsOn: [hosting]
}

resource actionGroup 'Microsoft.Insights/actionGroups@2023-01-01' = {
  name: actionGroupName
  location: actionGroupLocation
  properties: {
    groupShortName: 'SignalDesk'
    enabled: true
    emailReceivers: [
      {
        name: 'Owner email'
        emailAddress: notificationEmail
        useCommonAlertSchema: true
      }
    ]
  }
}

var appId = resourceId('Microsoft.Web/sites', appName)
var metricRules = [
  { name: 'readiness', metric: 'HealthCheckStatus', aggregation: 'Average', operator: 'LessThan', threshold: 100 }
  { name: 'http-5xx', metric: 'Http5xx', aggregation: 'Total', operator: 'GreaterThanOrEqual', threshold: serverErrorsThreshold }
]

resource metrics 'Microsoft.Insights/metricAlerts@2018-03-01' = [for rule in metricRules: {
  name: 'signal-desk-${rule.name}'
  location: 'global'
  properties: {
    description: 'Signal Desk ${rule.name}: investigate App Service and Application Insights. See OPERATIONS.md.'
    severity: 2
    enabled: true
    scopes: [appId]
    targetResourceType: 'Microsoft.Web/sites'
    targetResourceRegion: location
    evaluationFrequency: 'PT1M'
    windowSize: 'PT5M'
    autoMitigate: true
    criteria: {
      'odata.type': 'Microsoft.Azure.Monitor.SingleResourceMultipleMetricCriteria'
      allOf: [
        {
          name: rule.name
          criterionType: 'StaticThresholdCriterion'
          metricNamespace: 'Microsoft.Web/sites'
          metricName: rule.metric
          timeAggregation: rule.aggregation
          operator: rule.operator
          threshold: rule.threshold
          skipMetricValidation: false
        }
      ]
    }
    actions: [{ actionGroupId: actionGroup.id }]
  }
  dependsOn: [hosting]
}]

var snapshotQuery = loadTextContent('queries/operations.kql')
var logRules = [
  {
    name: 'failed-jobs'
    query: '${snapshotQuery}\n| where tobool(snapshot.databaseAvailable)\n| project timestamp, value = toint(snapshot.failedRuns)'
    threshold: 1
    severity: 2
    description: 'A failed/enqueue-failed run in the last 24h has no later successful run for that source.'
  }
  {
    name: 'stale-jobs'
    query: '${snapshotQuery}\n| where tobool(snapshot.databaseAvailable) and tobool(snapshot.collectionEnabled)\n| project timestamp, value = toint(snapshot.staleJobs)'
    threshold: 1
    severity: 2
    description: 'An incomplete job is over 15 minutes overdue and its claim lease expired over 5 minutes ago, or an old active run has no job.'
  }
  {
    name: 'provider-errors'
    query: loadTextContent('queries/provider-errors.kql')
    threshold: 1
    severity: 2
    description: 'An AI provider dependency failed within 15m, or an execution remains unresolved beyond its timeout.'
  }
  {
    name: 'budget'
    query: '${snapshotQuery}\n| where tobool(snapshot.databaseAvailable)\n| project timestamp, value = todouble(snapshot.maximumLimitPercent)'
    threshold: budgetWarningPercent
    severity: 2
    description: 'Daily reserved USD, search queries, or transformed documents reached ${budgetWarningPercent}% of the configured UTC limit.'
  }
  {
    name: 'monitor-missing'
    query: loadTextContent('queries/monitor-missing.kql')
    threshold: 1
    severity: 2
    description: 'No successful durable-state monitoring snapshot was received for 10 minutes.'
  }
]

resource logs 'Microsoft.Insights/scheduledQueryRules@2023-12-01' = [for rule in logRules: {
  name: 'signal-desk-${rule.name}'
  location: location
  kind: 'LogAlert'
  properties: {
    displayName: 'Signal Desk ${rule.name}'
    description: rule.description
    enabled: true
    severity: rule.severity
    scopes: [insights.id]
    evaluationFrequency: 'PT5M'
    windowSize: 'PT15M'
    autoMitigate: true
    skipQueryValidation: false
    criteria: {
      allOf: [
        {
          query: rule.query
          timeAggregation: 'Maximum'
          metricMeasureColumn: 'value'
          operator: 'GreaterThanOrEqual'
          threshold: rule.threshold
          failingPeriods: { numberOfEvaluationPeriods: 1, minFailingPeriodsToAlert: 1 }
        }
      ]
    }
    actions: {
      actionGroups: [actionGroup.id]
      customProperties: { service: 'signal-desk-api', runbook: 'OPERATIONS.md' }
    }
  }
}]

output applicationId string = appId
output applicationInsightsId string = insights.id
output actionGroupId string = actionGroup.id
output metricAlertIds array = [for (rule, i) in metricRules: metrics[i].id]
output logAlertIds array = [for (rule, i) in logRules: logs[i].id]
