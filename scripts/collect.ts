import { resolve } from 'node:path'

const base = new URL(process.env.SIGNAL_DESK_API_URL ?? 'https://he-ai-poc-test-dhgdawetauctbffa.westus3-01.azurewebsites.net')
const acknowledgement = process.env.SIGNAL_DESK_SOURCE_ACKNOWLEDGEMENT
if (!acknowledgement || acknowledgement.length < 20) throw new Error('Set SIGNAL_DESK_SOURCE_ACKNOWLEDGEMENT to the actual collection authorization.')
if (base.protocol !== 'https:' || base.username || base.password) throw new Error('Use an HTTPS API origin.')
const sources = await Bun.file(resolve(import.meta.dir, '../data/collection-sources.json')).json()
const selected = process.argv.slice(2)
const results = []
for (const source of sources.filter((source: { id: string }) => !selected.length || selected.includes(source.id))) {
  const { id, ...settings } = source
  const approval = await fetch(new URL(`/v1/sources/${id}`, base), {
    method: 'PATCH', headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ ...settings, approved: true, rightsAcknowledgement: acknowledgement }),
    signal: AbortSignal.timeout(60_000),
  })
  if (!approval.ok) throw new Error(`${id} configuration: ${approval.status} ${await approval.text()}`)
  const response = await fetch(new URL('/v1/ingestion/runs', base), {
    method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ sourceId: id }),
    signal: AbortSignal.timeout(60_000),
  })
  if (!response.ok) throw new Error(`${id} enqueue: ${response.status} ${await response.text()}`)
  const run = await response.json()
  results.push({ sourceId: id, runId: run.id, state: run.state })
}
console.log(JSON.stringify(results, null, 2))
