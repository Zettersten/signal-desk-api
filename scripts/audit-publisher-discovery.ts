// Bounded public route audit for every production publisher. No provider calls or database writes.
import { resolve } from 'node:path'

const root = resolve(import.meta.dir, '..')
const base = process.env.SIGNAL_DESK_API_URL ?? 'https://he-ai-poc-test-dhgdawetauctbffa.westus3-01.azurewebsites.net'
const get = async (path:string) => {const r=await fetch(new URL(path,base));if(!r.ok)throw Error(`${path}: ${r.status}`);return r.json()}
const [publishers,sources] = await Promise.all([get('/v1/publishers'),get('/v1/sources')])
const selected=process.argv.slice(2)
const queue=publishers.filter((p:any)=>!selected.length||selected.includes(p.id))
const results:any[]=[]
async function page(url:string) {
  try {
    const r=await fetch(url,{headers:{'User-Agent':'SignalDesk-Research/1.0'},signal:AbortSignal.timeout(15000)})
    if(!r.ok)return {url,status:r.status,error:`HTTP ${r.status}`}
    const reader=r.body!.getReader();let size=0;const chunks:Uint8Array[]=[]
    while(true){const {done,value}=await reader.read();if(done)break;size+=value.length;if(size>4_000_000){await reader.cancel();return {url,status:r.status,error:'size-limit'}}chunks.push(value)}
    const text=await new Blob(chunks).text()
    return {url:r.url,status:r.status,text}
  }catch(error:any){return {url,error:error.name}}
}
function allowed(url:string,website:string) {try{const u=new URL(url),p=new URL(website);const h=(s:string)=>s.toLowerCase().replace(/^www\./,'');return u.protocol==='https:'&&!u.username&&!u.password&&u.port===''&&(h(u.hostname)===h(p.hostname)||h(u.hostname).endsWith('.'+h(p.hostname)))}catch{return false}}
async function audit(p:any){
  const source=sources.find((x:any)=>x.publisherId===p.id)
  const home=await page(p.website)
  const feeds:string[]=[];const newsrooms:string[]=[];let title=''
  if(home.text){await new HTMLRewriter().on('title',{text(t){title+=t.text}}).on('link',{element(e){if(/rss|atom/.test(e.getAttribute('type')??'')){try{feeds.push(new URL(e.getAttribute('href')!,home.url).href)}catch{}}}}).on('a',{element(e){const h=e.getAttribute('href');if(h&&/newsroom|press-releases|press-release|\/news\/?$|\/updates\/?$|\/feed\/?$/.test(h)){try{const u=new URL(h,home.url).href;if(/\/feed\/?$/.test(u))feeds.push(u);else newsrooms.push(u)}catch{}}}}).transform(new Response(home.text)).text()}
  const restricted=!!home.error||/access denied|robot|verify you are human|captcha|just a moment|pardon our interruption/i.test(title)
  const feedChecks=[]
  if(!restricted){
    const candidates=[...new Set(feeds)].filter(u=>allowed(u,p.website)).slice(0,2)
    for(const url of candidates){const r=await page(url);feedChecks.push({url,status:r.status,error:r.error,feedRoot:!!r.text&&/<(?:rss|feed)(?:\s|>)/.test(r.text),items:r.text?(r.text.match(/<(?:item|entry)(?:\s|>)/g)||[]).length:0})}
  }
  const kind=p.kind??'unclassified'
  const platform=['aggregator','social-platform','video-platform','publishing-platform','financial-platform','press-release-distributor'].includes(kind)
  const routes=newsrooms.filter(u=>allowed(u,p.website))
  const recommendation=platform?'discovery-only; attribute the original issuer/publisher':restricted?'domain-scoped search; use accessible official or independently attributed reporting':feedChecks.some(f=>f.feedRoot&&f.items)?'verify XML and prefer publisher feed; bounded search fallback':routes.length?'approved newsroom link discovery plus domain-scoped search':'domain-scoped search; retain attribution and evidence checks'
  const row={id:p.id,name:p.name,kind,website:p.website,observedUrl:home.url,checkedUtc:new Date().toISOString(),approved:source?.approved??false,sourceStatus:source?.status,sourceError:source?.lastError,access:restricted?'restricted-or-unavailable':'retrieved',httpStatus:home.status,error:home.error,title,feeds:feedChecks,newsrooms:[...new Set(routes)].slice(0,8),recommendation}
  results.push(row);console.log(`${p.id}: ${row.access}; ${recommendation}`)
}
await Promise.allSettled(Array.from({length:5},async()=>{while(queue.length)await audit(queue.shift())}))
const path=`${root}/data/research/publisher-discovery-audit.json`
const old=selected.length&&await Bun.file(path).exists()?await Bun.file(path).json():[]
await Bun.write(path,JSON.stringify([...old.filter((x:any)=>!results.some(r=>r.id===x.id)),...results].sort((a,b)=>a.id.localeCompare(b.id)),null,2))
console.log(JSON.stringify({reviewed:results.length,restricted:results.filter(x=>x.access!=='retrieved').length,feedCandidates:results.filter(x=>x.feeds.some((f:any)=>f.feedRoot&&f.items)).length,newsroomCandidates:results.filter(x=>x.newsrooms.length).length}))
