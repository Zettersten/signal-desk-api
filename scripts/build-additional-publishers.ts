import { resolve } from 'node:path'

const root=resolve(import.meta.dir,'..')
const notes=await Bun.file(`${root}/data/research/new-publisher-notes.json`).json()
const rows=[];const now=new Date().toISOString()
for(const n of notes){
  const d=await Bun.file(`${root}/artifacts/profile-research/evidence-${n.id}.json`).json()
  const mark=n.name.split(' ').map((s:string)=>s[0]).join('').slice(0,3).toUpperCase()
  rows.push({id:n.id,name:n.name,mark,tone:'blue',website:n.website,overview:n.overview,kind:n.kind,topics:n.topics,collectionNotes:n.collectionNotes,
    research:{batchId:'public-source-expansion-2026-12-01',asOfUtc:now,status:d.paragraphs?.length?'website-reviewed':'qualified-with-access-limitations',operatingStatus:'Public source verified',relationship:n.kind,analystAssessment:n.collectionNotes,limitations:['First-party or platform claims require dated evidence and publication support checks.'],sources:[{id:n.id+'-public-page',url:n.sourceUrl,title:d.title||n.name,retrievedUtc:d.checkedUtc,kind:'primary-source',access:d.access,contentSha256:d.contentSha256??null,excerpts:[d.description,...(d.paragraphs??[])].filter(Boolean).slice(0,3).map((s:string)=>s.slice(0,1000))}],logoSourceUrl:null,iconSourceUrl:null,brandAssetStatus:'Text initials pending brand-asset verification.'}})
}
await Bun.write(`${root}/data/seeds/additional-publishers.json`,JSON.stringify(rows,null,2)+'\n')
console.log({publishers:rows.length})
