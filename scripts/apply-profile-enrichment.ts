// Uses the authenticated Fly CLI without printing credentials. Default is a transactionally safe dry run.
import { resolve } from 'node:path'

const root = resolve(import.meta.dir, '..')
const apply = process.argv.includes('--apply')
const metadata = Bun.spawn(['fly','mpg','status','zp2wjrem315odn4q','--json'],{stdout:'pipe',stderr:'pipe'})
const output = await new Response(metadata.stdout).text()
if(await metadata.exited !== 0)throw Error('Unable to retrieve authenticated database metadata.')
const credentials = JSON.parse(output).credentials
const quote = (x:string) => '"'+x.replaceAll('"','""')+'"'
const connection = `Host=signal-desk-db-proxy.fly.dev;Port=5432;Database=${quote(credentials.dbname)};Username=${quote(credentials.user)};Password=${quote(credentials.password)};SSL Mode=VerifyFull;Timeout=30;Command Timeout=60`
const manifest = resolve(root,'data/research/profile-enrichment.json')
const dotnet = process.env.DOTNET ?? `${process.env.HOME}/.dotnet/dotnet`
const processImport = Bun.spawn([dotnet,resolve(root,'src/SignalDesk.Api/bin/Debug/net11.0/SignalDesk.Api.dll'),'--enrich-profiles',manifest,...(apply?['--apply']:[])],{
  cwd:resolve(root,'src/SignalDesk.Api'),stdout:'inherit',stderr:'inherit',env:{...process.env,
    ASPNETCORE_ENVIRONMENT:'Production',SIGNAL_DESK_CONNECTION:connection,Desk__DatabaseProvider:'Postgres',
    Desk__DatabaseHost:'signal-desk-db-proxy.fly.dev',Desk__DatabaseTlsServerName:'direct.zp2wjrem315odn4q.flympg.net',
    Desk__Mode:'live',Desk__EnableCollectors:'false',Desk__EnableLiveAi:'false',Desk__InitializeDatabase:'false',
    APPLICATIONINSIGHTS_CONNECTION_STRING:'',Logging__LogLevel__Default:'Warning'}
})
if(await processImport.exited !== 0)throw Error('Profile import failed; inspect the validation result above.')
