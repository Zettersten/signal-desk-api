param appName string
param insightsName string
param preserveExistingSettings bool = true

@secure()
param runtimeSecrets object

resource app 'Microsoft.Web/sites@2024-11-01' existing = {
  name: appName
}

resource insights 'Microsoft.Insights/components@2020-02-02' existing = {
  name: insightsName
}

var defaults = toObject(loadJsonContent('appsettings.json'), setting => setting.name, setting => setting.value)
var current = preserveExistingSettings ? app.listApplicationSettings().properties : {}

resource settings 'Microsoft.Web/sites/config@2024-11-01' = {
  parent: app
  name: 'appsettings'
  properties: union(current, defaults, runtimeSecrets, {
    APPLICATIONINSIGHTS_CONNECTION_STRING: insights.properties.ConnectionString
  })
}

resource slots 'Microsoft.Web/sites/config@2024-11-01' = {
  parent: app
  name: 'slotConfigNames'
  properties: {
    appSettingNames: union(map(loadJsonContent('appsettings.json'), setting => setting.name), [
      'SIGNAL_DESK_CONNECTION'
      'SIGNAL_DESK_MIGRATION_CONNECTION'
      'OPENAI_API_KEY'
      'PERPLEXITY_API_KEY'
      'TYPESAFE_API_KEY'
      'APPLICATIONINSIGHTS_CONNECTION_STRING'
    ])
  }
}
