// Read-only production acceptance: no POST, enqueue, or provider calls.
const base = process.env.SIGNAL_DESK_API_URL ?? 'https://he-ai-poc-test-dhgdawetauctbffa.westus3-01.azurewebsites.net'
async function get(path: string) {
  const r = await fetch(new URL(path, base), { signal: AbortSignal.timeout(30000) })
  if (!r.ok) throw Error(`${path}: ${r.status}`)
  return await r.json()
}
const [ready, sectors, analyses, runs, coverage] = await Promise.all([
  get('/health/ready'), get('/v1/intelligence/sectors?limit=100'), get('/v1/intelligence/analyses'),
  get('/v1/intelligence/analysis-runs'), get('/v1/intelligence/coverage'),
])
if (ready.status !== 'ready' || !sectors.length || !analyses.length) throw Error('Expected live sector signals and a published scheduled analysis.')
for (const sector of sectors) {
  if (sector.scope !== 'sector' || sector.competitorId !== '' || !sector.paragraphs.length || !sector.url) throw Error('Invalid sector evidence contract.')
}
const latest = analyses[0]
for (const item of latest.evidence) {
  const stored = await get(`/v1/signals/${item.id}`)
  if (stored.id !== item.id || !stored.paragraphs.length || stored.scope !== item.scope) throw Error('Citation detail unavailable '+item.id)
}
const run = runs.find((r: any) => r.id === latest.id)
if (run?.state !== 'published' || run.trigger !== 'scheduled') throw Error('No matching published scheduled run.')
const citations = [...latest.text.matchAll(/\[([^\]\r\n]+)\]/g)].map((m: any) => m[1])
if (!citations.length || citations.some((id: string) => !latest.evidence.some((e: any) => e.id === id))) throw Error('Unresolved analysis citation.')
if (!latest.evidence.some((e: any) => e.scope === 'sector') || !latest.evidence.some((e: any) => e.scope === 'company')) throw Error('Expected both company and sector context.')
const cors = await fetch(new URL('/v1/intelligence/analyses', base), { headers: { Origin: 'tauri://localhost' } })
if (cors.headers.get('access-control-allow-origin') !== 'tauri://localhost') throw Error('Tauri CORS unavailable.')
console.log(JSON.stringify({ ready, coverage, run, analysis: { id: latest.id, title: latest.title,
  createdUtc: latest.createdUtc, windowStartUtc: latest.windowStartUtc, windowEndUtc: latest.windowEndUtc,
  citations: [...new Set(citations)], evidence: latest.evidence.map((e: any) => ({ id: e.id, scope: e.scope, title: e.title, url: e.url })) },
  sectors: sectors.map((s: any) => ({ id: s.id, title: s.title, publishedAt: s.publishedAt })), verified: true }, null, 2))
