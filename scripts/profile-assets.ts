import { resolve } from 'node:path'

const root = resolve(import.meta.dir, '..')
const manifest: any[] = []
const paths = [...new Bun.Glob('{competitor,publisher}-*.json').scanSync(`${root}/artifacts/profile-research`)]
const selected = process.argv.slice(2)
const queue = paths.filter(p => !selected.length || selected.some(id => p === `competitor-${id}.json` || p === `publisher-${id}.json`))
const folder = `${root}/src/SignalDesk.Api/wwwroot/media/brands`
const special: Record<string, string> = { 'aurora': 'historical', 'kleos': 'historical' }
const vettedLogos = new Set(['airbus','blacksky','ghgsat','leolabs','spire','umbra','vyoma','rocket-lab','intelligence-community-news','streetinsider','via-satellite','spacenews','stock-titan','payload','breaking-defense','satnow','spacewatch-global','loft-orbital','tfx-capital','nordic-defence-sector','kuwait-times','la-tribune','project-geospatial','china-daily','ua-news','era','l-essentiel-de-l-eco','european-spaceflight','grosswald','synmax','interesting-engineering','naval-news','techcrunch','nxtbook','opexnews','c4isrnet','defensescoop','news-am','gomspace','defense-news','arab-times','trophees-des-futures-licornes'])

async function image(url: string, name: string) {
  if (!url?.startsWith('https:')) return null
  try {
    const r = await fetch(url, { signal: AbortSignal.timeout(12000) })
    if (!r.ok) return null
    const bytes = new Uint8Array(await r.arrayBuffer())
    if (bytes.length > 2_000_000 || bytes.length < 50) return null
    const type = r.headers.get('content-type') ?? ''
    const svg = type.includes('svg') || new TextDecoder().decode(bytes.slice(0,300)).includes('<svg')
    if (!svg && !type.startsWith('image/') && !/\.ico(?:\?|$)/i.test(url)) return null
    if (svg && /<script|<!ENTITY|<!DOCTYPE|<foreignObject|(?:href|url)\s*[=(]\s*["']?(?:https?:|\/\/|file:)/i.test(new TextDecoder().decode(bytes))) return null
    const hash = new Bun.CryptoHasher('sha256').update(bytes).digest('hex').slice(0,16)
    const extension = svg ? 'svg' : bytes[0] === 0 && bytes[1] === 0 && bytes[2] === 1 ? 'ico' : bytes[0] === 137 ? 'png' : bytes[0] === 255 ? 'jpg' : 'webp'
    const input = `${root}/artifacts/profile-research/${name}-${hash}.${extension}`
    await Bun.write(input, bytes)
    const target = `${folder}/${name}-${hash}.png`
    const command = svg ? ['rsvg-convert','--keep-aspect-ratio','--width','256','--height','256','--output',target,input]
      : ['magick','-limit','memory','128MiB','-limit','map','128MiB',`${input}[0]`,'-thumbnail','256x256>','-strip',target]
    const p = Bun.spawn(command, { stdout:'ignore', stderr:'pipe' })
    if (await p.exited !== 0) return null
    return { path: `/media/brands/${name}-${hash}.png`, sourceUrl: r.url, sha256: new Bun.CryptoHasher('sha256').update(await Bun.file(target).arrayBuffer()).digest('hex') }
  } catch { return null }
}
async function processProfile(path: string) {
  const d = await Bun.file(`${root}/artifacts/profile-research/${path}`).json()
  const key = `${d.entity}-${d.id}`
  let icon = null; let logo = null
  const approvedAssets: Record<string, string> = {
    bae: 'https://baesystems.com/.resources/bae-systems/themes/bae-systems-theme/libs/img/logo-red.svg',
    'bae-systems': 'https://baesystems.com/.resources/bae-systems/themes/bae-systems-theme/libs/img/logo-red.svg',
    iridium: 'https://iridium.com/sites/default/files/2025-12/IMG_Iridium_Corporate_Logo_2025.png',
    'business-wire': 'https://d1syadtv5cx0g6.cloudfront.net/website/3355166918_business-wire.svg',
    'philippine-news-agency': 'https://nib.gov.ph/wp-content/uploads/2023/03/pna_logo.jpg',
    'u-s-space-systems-command': 'https://upload.wikimedia.org/wikipedia/commons/1/17/Space_Systems_Command_emblem.png',
    leonardo: 'https://upload.wikimedia.org/wikipedia/commons/4/4e/Logo_Leonardo.svg',
  }
  if (approvedAssets[d.id]) logo = await image(approvedAssets[d.id], `${key}-logo`)
  if (!(d.entity === 'competitor' && special[d.id])) {
    const icons = [...(d.icons ?? [{url:new URL('/favicon.ico', d.requestedUrl).href,rel:'conventional favicon'}])].sort((a,b) => Number(/180|192|apple/.test(b.sizes + b.rel)) - Number(/180|192|apple/.test(a.sizes + a.rel)))
    for (const c of icons.slice(0,5)) { icon = await image(c.url, `${key}-icon`); if (icon) break }
    const names = [d.id.replaceAll('-',''), d.name?.toLowerCase().replaceAll(/[^a-z0-9]/g,'')].filter(Boolean)
    const logos = (d.logos ?? []).filter((x:any) => names.some(n => (x.url + x.alt).toLowerCase().replaceAll(/[^a-z0-9]/g,'').includes(n)))
    if (vettedLogos.has(d.id)) for (const c of logos.slice(0,2)) { logo = await image(c.url, `${key}-logo`); if (logo) break }
  }
  // Visual audit: these favicons identify the publishing platform, not the named source.
  if (['isr-university','wqow-market-minute'].includes(d.id)) { icon = null; logo = null }
  manifest.push({ entity:d.entity,id:d.id,checkedUtc:new Date().toISOString(),icon,logo:logo ?? icon,logoKind:logo || icon ? 'official' : 'sample' })
  console.log(`${key}: ${logo ? 'logo + ' : ''}${icon ? 'icon' : 'no verified icon'}`)
}
await Bun.$`mkdir -p ${folder}`.quiet()
await Promise.allSettled(Array.from({length:5},async()=>{while(queue.length)await processProfile(queue.shift()!)}))
const output = `${root}/artifacts/profile-assets.json`
const old = selected.length && await Bun.file(output).exists() ? await Bun.file(output).json() : []
await Bun.write(output,JSON.stringify([...old.filter((x:any)=>!manifest.some(m=>m.entity===x.entity&&m.id===x.id)),...manifest],null,2))
