import { resolve } from 'node:path'

const root=resolve(import.meta.dir,'..')
const batch=await Bun.file(`${root}/data/research/profile-enrichment.json`).json()
const assets=await Bun.file(`${root}/data/research/brand-assets.json`).json()
const profiles=[...batch.competitors,...batch.publishers]
const references=new Set<string>()
for(const p of profiles){
  if(!p.research.sources.length)throw Error(`No evidence: ${p.id}`)
  if(p.capabilities?.some((c:any)=>!p.research.sources.some((s:any)=>s.url===c.sourceUrl)))throw Error(`Uncited capability: ${p.id}`)
  for(const asset of [p.logo,p.icon,p.image?.src].filter(Boolean)){
    references.add(asset)
    const file=Bun.file(`${root}/src/SignalDesk.Api/wwwroot${asset}`)
    if(!await file.exists())throw Error('Missing '+asset)
    if(asset.endsWith('.png')){
      const bytes=new Uint8Array(await file.arrayBuffer())
      if(bytes[0]!==137||bytes[1]!==80||bytes[2]!==78||bytes[3]!==71)throw Error('Invalid image '+asset)
      const recorded=assets.flatMap((x:any)=>[x.logo,x.icon]).find((x:any)=>x?.path===asset)
      if(!recorded||new Bun.CryptoHasher('sha256').update(bytes).digest('hex')!==recorded.sha256)throw Error('Image hash mismatch '+asset)
    }
  }
}
const base=process.env.SIGNAL_DESK_API_URL
if(base){
  const r=await fetch(new URL('/v1/catalog',base));if(!r.ok)throw Error('Catalog '+r.status)
  const catalog=await r.json()
  for(const entity of ['competitors','publishers'])for(const expected of batch[entity]){
    const actual=catalog[entity].find((x:any)=>x.id===expected.id)
    if(actual?.research?.batchId!==batch.id||actual.logo!==expected.logo||actual.icon!==expected.icon)throw Error('Profile mismatch '+expected.id)
  }
  const queue=[...references];const failures:string[]=[]
  await Promise.allSettled(Array.from({length:6},async()=>{while(queue.length){const path=queue.shift()!;const r=await fetch(new URL(path,base));if(!r.ok||!r.headers.get('content-type')?.startsWith('image/'))failures.push(path)}}))
  if(failures.length)throw Error('Unavailable media '+failures.join(','))
  console.log(JSON.stringify({remote:base,profiles:profiles.length,media:references.size,verified:true}))
}
console.log(JSON.stringify({batch:batch.id,profiles:profiles.length,capabilities:batch.competitors.reduce((n:number,x:any)=>n+x.capabilities.length,0),media:references.size,verified:true}))
