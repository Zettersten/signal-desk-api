// Local, bounded public-web audit. Outputs evidence and logo candidates; it never writes the database.
import { resolve } from 'node:path'

const root = resolve(import.meta.dir, '..')
const catalog = await Bun.file(`${root}/artifacts/production-catalog-before-enrichment.json`).json()
const overrides: Record<string, string> = {
  unseenlabs: 'https://unseenlabs.com', aurora: 'https://www.he360.com',
  'ast-spacemobile': 'https://ast-science.com', vyoma: 'https://www.vyoma.space',
}
const entries = [
  ...catalog.competitors.map((x: any) => ({ ...x, entity: 'competitor', website: overrides[x.id] ?? x.website })),
  ...catalog.publishers.map((x: any) => ({ ...x, entity: 'publisher' })),
]
const chosen = process.argv.slice(2)
const queue = chosen[0] === '--pages'
  ? await Bun.file(chosen[1]).json()
  : entries.filter((x: any) => !chosen.length || chosen.includes(x.id))
function absolute(value: string | null, base: string) {
  try { const u = new URL(value ?? '', base); return u.protocol === 'https:' ? u.href : null } catch { return null }
}
async function inspect(entry: any) {
  const started = new Date().toISOString()
  const out: any = { entity: entry.entity, id: entry.id, name: entry.name, requestedUrl: entry.website, checkedUtc: started }
  try {
    const response = await fetch(entry.website, { signal: AbortSignal.timeout(25000), headers: { 'User-Agent': 'SignalDesk-Research/1.0' } })
    out.httpStatus = response.status; out.url = response.url
    const text = await response.text()
    if (text.length > 5_000_000) throw Error('Page exceeds 5MB research bound')
    await Bun.write(`${root}/artifacts/profile-research/${entry.entity}-${entry.id}.html`, text)
    const data: any = { title: '', description: '', headings: [], paragraphs: [], links: [], icons: [], logos: [] }
    const titles: string[] = []; const paragraphs: string[] = []; let paragraph = ''
    const rewriter = new HTMLRewriter()
      .on('title', { text(t) { titles.push(t.text) } })
      .on('meta', { element(e) { if (['description', 'og:description'].includes(e.getAttribute('name') ?? e.getAttribute('property') ?? '')) data.description ||= e.getAttribute('content') } })
      .on('link', { element(e) { const rel = e.getAttribute('rel') ?? ''; if (rel.includes('icon')) data.icons.push({ url: absolute(e.getAttribute('href'), response.url), rel, sizes: e.getAttribute('sizes') }) } })
      .on('img', { element(e) { const alt = e.getAttribute('alt') ?? ''; const src = e.getAttribute('src') ?? ''; if (/logo|brand/i.test(alt + src)) data.logos.push({ url: absolute(src, response.url), alt }) } })
      .on('h1,h2,h3', { text(t) { if (t.text.trim()) data.headings.push(t.text.trim()) } })
      .on('p', { element(e) { paragraph = ''; e.onEndTag(() => { if (paragraph.trim().length > 40) paragraphs.push(paragraph.trim()) }) }, text(t) { paragraph += t.text } })
      .on('a', { element(e) { const href = e.getAttribute('href'); if (href && /about|company|capabilit|solution|product|technology|mission|press|newsroom|contact|imprint/i.test(href)) data.links.push(absolute(href, response.url)) } })
    await rewriter.transform(new Response(text)).text()
    data.title = titles.join('').trim(); data.paragraphs = [...new Set(paragraphs)].slice(0,160)
    data.headings = [...new Set(data.headings)].slice(0,50)
    data.links = [...new Set(data.links.filter(Boolean))].slice(0,45)
    data.icons.push({ url: new URL('/favicon.ico', response.url).href, rel: 'conventional favicon' })
    Object.assign(out, data)
    out.contentSha256 = new Bun.CryptoHasher('sha256').update(text).digest('hex')
    out.access = response.ok && !/just a moment|access denied|robot|verify you are human|captcha|attention required/i.test(data.title) ? 'retrieved' : 'restricted'
  } catch (error: any) { out.access = 'unavailable'; out.error = error.name + ': ' + error.message }
  await Bun.write(`${root}/artifacts/profile-research/${entry.entity}-${entry.id}.json`, JSON.stringify(out, null, 2))
  console.log(`${entry.entity}/${entry.id} ${out.httpStatus ?? '-'} ${out.access} ${out.title ?? ''}`)
}
await Promise.allSettled(Array.from({ length: 6 }, async () => { while (queue.length) await inspect(queue.shift()) }))
