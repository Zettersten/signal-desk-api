import { resolve } from 'node:path'

const root = resolve(import.meta.dir, '..')
const catalog = await Bun.file(`${root}/artifacts/production-catalog-before-enrichment.json`).json()
const companies = await Bun.file(`${root}/data/research/competitor-notes.json`).json()
const publishers = await Bun.file(`${root}/data/research/publisher-notes.json`).json()
const assets = await Bun.file(`${root}/artifacts/profile-assets.json`).json()
const batchId = 'profile-research-2026-11-29-v1'
const asOfUtc = new Date().toISOString()
const evidence = new Map<string, any>()
const unescape = (s: string) => s.replace(/&#x([a-f0-9]+);/gi, (_,n)=>String.fromCodePoint(parseInt(n,16))).replace(/&#(\d+);/g,(_,n)=>String.fromCodePoint(+n)).replaceAll('&amp;','&').replaceAll('&nbsp;',' ').replaceAll('&quot;','"').replaceAll('&#039;',"'").replaceAll('&lt;','<').replaceAll('&gt;','>')
for (const path of new Bun.Glob('{competitor,publisher,evidence}-*.json').scanSync(`${root}/artifacts/profile-research`)) {
  const d = await Bun.file(`${root}/artifacts/profile-research/${path}`).json()
  const key = `${d.entity}-${d.id}`
  evidence.set(key,{id:key,url:d.url?.startsWith('https:') ? d.url : d.requestedUrl,title:unescape(d.title || d.name || d.id),retrievedUtc:d.checkedUtc,
    kind:d.entity === 'publisher' ? 'website-audit' : ['kleos-bankruptcy','aerospacelab-rebrand'].includes(d.id)?'independent-reporting':'primary-source',access:/verify you are human|robot/i.test(d.title??'')?'restricted':d.access,
    contentSha256:d.contentSha256??null,excerpts:(d.description?[d.description,...(d.paragraphs??[])]:d.paragraphs??[]).filter((x:string)=>x.length>35).slice(0,d.entity==='publisher'?3:20).map((x:string)=>unescape(x.slice(0,1600)))})
}
const browser = await Bun.file(`${root}/artifacts/profile-research/anduril-browser.json`).json()
const parsed = JSON.parse(browser.data.result)
evidence.set('evidence-anduril-space',{...evidence.get('evidence-anduril-space'),kind:'primary-source-rendered',excerpts:[parsed.text.slice(0,12000)]})
const ssn = JSON.parse((await Bun.file(`${root}/artifacts/profile-research/anduril-ssn-browser.json`).json()).data.result)
evidence.set('evidence-anduril-ssn',{...evidence.get('evidence-anduril-ssn'),kind:'primary-source-rendered',excerpts:[ssn.text.slice(0,10000)]})
evidence.set('search-bae-space',{id:'search-bae-space',url:'https://www.baesystems.com/en/product/azalea-radio-frequency-mapping-capability',title:'BAE Systems Azalea RF mapping — indexed official product description',retrievedUtc:asOfUtc,kind:'indexed-primary-source',access:'search-excerpt-only',contentSha256:null,excerpts:[
  'Azalea will use its range of sensors to collect radar and radio frequency (RF) data, which will be analysed by on-board machine learning on edge processors.',
  'Official Space Solutions 2026 brochure describes Azalea as a programme to launch a multi-sensor, multi-role satellite system with powerful RF capabilities into low Earth orbit.',
  'Official space material describes waveforms, electronics, antenna, digital signal processing and analytics for space applications.'
]})
const gnss=catalog.records.find((r:any)=>r.url?.includes('introducing-spires-gnss'))
evidence.set('live-spire-gnss',{id:'live-spire-gnss',url:gnss.url,title:gnss.title,retrievedUtc:asOfUtc,kind:'stored-primary-source',access:'retrieved',contentSha256:new Bun.CryptoHasher('sha256').update(JSON.stringify(gnss.paragraphs)).digest('hex'),excerpts:gnss.paragraphs.slice(0,22).map((p:any)=>p.text)})
function sources(keys:string[]) { return keys.map(k=>{if(!evidence.has(k))throw Error('Missing source '+k);return evidence.get(k)}) }
function media(entity:string, profile:any) {
  const a=assets.find((x:any)=>x.entity===entity&&x.id===profile.id)
  const fallback=`/media/brands/${entity}-${profile.id}-placeholder.svg`
  return {logo:a?.logo?.path??fallback,icon:a?.icon?.path??a?.logo?.path??fallback,logoKind:a?.logo?'official':'sample',logoSourceUrl:a?.logo?.sourceUrl??null,iconSourceUrl:a?.icon?.sourceUrl??a?.logo?.sourceUrl??null,
    brandAssetStatus:a?.logo?'Verified brand asset with recorded source provenance; rasterized locally for display.':'No verified current logo available. Generated initials are illustrative, not an official brand mark.'}
}
const output:any={id:batchId,asOfUtc,competitors:[],publishers:[]}
for(const current of catalog.competitors) {
  const n=companies.find((x:any)=>x.id===current.id);if(!n)throw Error('Missing company '+current.id)
  const m=media('competitor',current)
  const research={batchId,asOfUtc,status:n.id==='bae'?'qualified-with-access-limitations':'evidence-reviewed',operatingStatus:n.operatingStatus,relationship:n.relationship,analystAssessment:n.implications,limitations:n.gaps,sources:sources(n.sources),logoSourceUrl:m.logoSourceUrl,iconSourceUrl:m.iconSourceUrl,brandAssetStatus:m.brandAssetStatus}
  const financials=['Market value','Earnings','Revenue','Funding'].map(label=>{
    const f=n.financials?.find((f:any)=>f[0]===label)
    return f?{label,value:f[1],period:f[2],detail:`${f[3]} Source: ${evidence.get(f[4]).url}; reviewed ${asOfUtc.slice(0,10)}.`}:{label,detail:label==='Market value'?'No timestamped market quote or private valuation verified.':label==='Funding'?'No reconciled current financing total verified; contract ceilings and conditional loans are not equity funding.':'No current period-specific figure verified in this research package.'}
  })
  output.competitors.push({...current,website:n.website,overview:n.overview,capabilities:n.capabilities.map((c:any)=>({name:c[0],category:c[1],status:c[2],description:c[3],sourceUrl:evidence.get(c[4]).url,verifiedUtc:asOfUtc})),financials,
    foundedYear:null,incorporated:null,activity:[],logo:m.logo,icon:m.icon,logoKind:m.logoKind,
    image:{src:m.logo,alt:`${current.name} ${m.logoKind==='official'?'brand mark':'illustrative initials'}`,caption:m.logoKind==='official'?'Source-hosted brand mark for identification; not product imagery or an endorsement.':'Illustrative initials; official current logo not verified.'},research})
}
for(const current of catalog.publishers) {
  const n=publishers[current.id];if(!n)throw Error('Missing publisher '+current.id)
  const d=evidence.get(`publisher-${current.id}`);const m=media('publisher',current)
  output.publishers.push({...current,logo:m.logo,icon:m.icon,logoKind:m.logoKind,overview:n[1],kind:n[0],topics:n[2].split(';').map((x:string)=>x.trim()),collectionNotes:n[3],
    research:{batchId,asOfUtc,status:d.access==='retrieved'?'website-reviewed':'qualified-with-access-limitations',operatingStatus:d.access==='retrieved'?'Public website retrieved':`Website access: ${d.access}`,relationship:n[0],analystAssessment:n[3],limitations:[n[3],'Profile classification is not an endorsement of every article or a quantitative credibility score.'],sources:sources([`publisher-${current.id}`,...(current.id==='aerospacelab'?['evidence-aerospacelab-rebrand']:[])]),logoSourceUrl:m.logoSourceUrl,iconSourceUrl:m.iconSourceUrl,brandAssetStatus:m.brandAssetStatus}})
}
const all=[...output.competitors.map((x:any)=>({entity:'competitor',...x})),...output.publishers.map((x:any)=>({entity:'publisher',...x}))]
for(const p of all) if(p.logoKind==='sample') {
  const text=p.mark.replaceAll(/[^a-z0-9]/gi,'').slice(0,3)||'?'
  await Bun.write(`${root}/src/SignalDesk.Api/wwwroot${p.logo}`,`<svg xmlns="http://www.w3.org/2000/svg" width="256" height="256" viewBox="0 0 256 256"><title>Illustrative initials; not an official logo</title><rect width="256" height="256" rx="32" fill="#263746"/><text x="128" y="148" text-anchor="middle" font-family="sans-serif" font-size="72" fill="#ffffff">${text}</text></svg>`)
}
for(const p of all)for(const path of [p.logo,p.icon])if(!await Bun.file(`${root}/src/SignalDesk.Api/wwwroot${path}`).exists())throw Error('Missing asset '+path)
await Bun.write(`${root}/data/research/profile-enrichment.json`,JSON.stringify(output,null,2))
await Bun.write(`${root}/data/research/brand-assets.json`,JSON.stringify(assets.filter((a:any)=>a.logo),null,2))
console.log(JSON.stringify({batchId,asOfUtc,competitors:output.competitors.length,publishers:output.publishers.length,capabilities:output.competitors.reduce((n:number,x:any)=>n+x.capabilities.length,0),officialBrands:all.filter(x=>x.logoKind==='official').length,placeholders:all.filter(x=>x.logoKind==='sample').map(x=>x.entity+'/'+x.id)},null,2))
