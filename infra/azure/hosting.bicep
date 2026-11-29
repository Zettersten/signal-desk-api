param location string
param appName string
param planName string
param planSku string = 'P0v3'
param linuxFxVersion string = 'DOTNETCORE|11.0'

resource plan 'Microsoft.Web/serverfarms@2024-11-01' = {
  name: planName
  location: location
  kind: 'linux'
  sku: {
    name: planSku
    tier: 'PremiumV3'
    capacity: 1
  }
  properties: {
    reserved: true
    perSiteScaling: false
  }
}

resource app 'Microsoft.Web/sites@2024-11-01' = {
  name: appName
  location: location
  kind: 'app,linux'
  properties: {
    serverFarmId: plan.id
    reserved: true
    httpsOnly: true
    clientAffinityEnabled: false
    publicNetworkAccess: 'Enabled'
    siteConfig: {
      linuxFxVersion: linuxFxVersion
      alwaysOn: true
      appCommandLine: 'sh /home/site/wwwroot/start.sh'
      healthCheckPath: '/health/ready'
      minTlsVersion: '1.2'
      ftpsState: 'FtpsOnly'
    }
  }
}

output appId string = app.id
