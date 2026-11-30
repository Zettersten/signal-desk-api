// Read-only scheduler evaluation. No POST, due-date mutation, or paid provider calls.
const base = process.env.SIGNAL_DESK_API_URL ?? 'https://he-ai-poc-test-dhgdawetauctbffa.westus3-01.azurewebsites.net'
const read = async (path: string) => {
  const response = await fetch(new URL(path, base), { signal: AbortSignal.timeout(30000) })
  if (!response.ok) throw Error(`${path}: HTTP ${response.status}`)
  return { data: await response.json(), date: response.headers.get('date') }
}
const [health, sources, runs, analysis] = await Promise.all([
  read('/health/ready'), read('/v1/sources'), read('/v1/ingestion/runs?limit=100'), read('/v1/intelligence/analysis-runs?limit=100'),
])
if (health.data.status !== 'ready' || health.data.mode !== 'live') throw Error('Live database is not ready.')
const now = Date.parse(health.date ?? '')
if (!Number.isFinite(now)) throw Error('Missing server Date header.')
const approved = sources.data.filter((s: any) => s.approved)
const overdue = approved.filter((s: any) => Date.parse(s.nextDueUtc) < now - 5 * 60000 &&
  !runs.data.some((r: any) => r.sourceId === s.id && ['queued','running','retry','deferred'].includes(r.state)))
const staleCollection = runs.data.filter((r: any) => ['queued','running'].includes(r.state) && Date.parse(r.createdUtc) < now - 20 * 60000)
const staleAnalysis = analysis.data.filter((r: any) => ['queued','retry','running'].includes(r.state) &&
  Date.parse(r.nextAttemptUtc) < now - 15 * 60000 && (!r.leaseUntilUtc || Date.parse(r.leaseUntilUtc) < now - 5 * 60000))
const slot = new Date(now)
slot.setUTCHours(Math.floor(slot.getUTCHours() / 6) * 6, 0, 0, 0)
const slotId = `mission-v2-${slot.toISOString().replace(/[-:]/g,'').slice(0,11).replace('T','')}`
const current = analysis.data.find((r: any) => r.id === slotId)
const recurring = approved.flatMap((source: any) => {
  const history = runs.data.filter((r: any) => r.sourceId === source.id && r.state === 'succeeded' && r.finishedUtc)
    .sort((a: any,b: any) => Date.parse(b.createdUtc) - Date.parse(a.createdUtc))
  return history.slice(0,1).flatMap((latest: any) => {
    const previous = history[1]
    if (!previous) return []
    const due = Date.parse(previous.finishedUtc) + (source.intervalMinutes || (source.kind === 'rss' ? 60 : 360)) * 60000
    const lag = (Date.parse(latest.createdUtc) - due) / 1000
    return lag >= 0 && lag <= 300 ? [{ sourceId: source.id, runId: latest.id, expectedDueUtc: new Date(due).toISOString(),
      queuedUtc: latest.createdUtc, finishedUtc: latest.finishedUtc, lagSeconds: Math.round(lag), discovered: latest.discovered,
      published: latest.published, jobTrackingId: latest.jobTrackingId }] : []
  })
})
const failures = [
  ...approved.filter((s:any)=>s.consecutiveFailures>0||['failed','degraded','partial'].includes(s.status)).map((s:any)=>`Source requires attention: ${s.id} (${s.status}): ${s.lastError??'partial collection'}`),
  ...overdue.map((s: any) => `Unclaimed overdue source: ${s.id}`),
  ...staleCollection.map((r: any) => `Stale collection run: ${r.id}`),
  ...staleAnalysis.map((r: any) => `Stale analysis run: ${r.id}`),
  ...(!current && now - slot.getTime() > 10 * 60000 ? [`Missing scheduled analysis slot: ${slotId}`] : []),
  ...(current && ['failed','needs-review'].includes(current.state) ? [`Current analysis requires attention: ${current.state}`] : []),
]
console.log(JSON.stringify({observedUtc:new Date(now).toISOString(),ready:health.data,approvedSources:approved.length,
  recurringCollectionEvidence:recurring,collectionProvenance:'Collection rows do not record trigger origin; these runs match due times. Hosted integration tests establish automatic dispatch.',
  currentAnalysis:current??null,budgetDeferredSources:approved.filter((s:any)=>s.status==='deferred').map((s:any)=>s.id),
  overdueSources:overdue.length,staleCollection:staleCollection.length,staleAnalysis:staleAnalysis.length,
  failures,healthy:failures.length===0},null,2))
if(failures.length)process.exitCode=1
