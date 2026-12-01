// Review externally shared URLs supplied in a local JSON file; never reads Slack credentials or APIs.
import { resolve } from 'node:path'

const root=resolve(import.meta.dir,'..')
const input=process.argv[2];if(!input)throw Error('Supply a local JSON array of public HTTPS URLs.')
const urls:string[]=await Bun.file(input).json()
const known=await(await fetch('https://he-ai-poc-test-dhgdawetauctbffa.westus3-01.azurewebsites.net/v1/publishers')).json()
const host=(u:string)=>new URL(u).hostname.toLowerCase().replace(/^www\./,'')
const candidates=urls.filter(u=>!/(^|\.)(slack-gov.com|slack.com|atlassian.net)$/.test(host(u)))
const queue=[...new Set(candidates.filter(u=>host(u)==='lnkd.in'||!known.some((p:any)=>host(u)===host(p.website)||host(u).endsWith('.'+host(p.website)))))]
const results:any[]=[]
await Promise.allSettled(Array.from({length:5},async()=>{while(queue.length){const original=queue.shift()!;try{
  const r=await fetch(original,{signal:AbortSignal.timeout(15000),headers:{'User-Agent':'SignalDesk-Research/1.0'}})
  const text=(await r.text()).slice(0,4_000_000);const title=(text.match(/<title[^>]*>([\s\S]*?)<\/title>/i)||[])[1]??''
  const external:string[]=[]
  await new HTMLRewriter().on('a[href]',{element(e){try{const u=new URL(e.getAttribute('href')!,r.url);if(u.protocol==='https:'&&u.hostname!==new URL(r.url).hostname)external.push(u.href)}catch{}}}).transform(new Response(text)).text()
  results.push({original,url:r.url,status:r.status,title,external:[...new Set(external)].filter(u=>!/linkedin.com|licdn.com|facebook.com|twitter.com|x.com|google.com|youtube.com/.test(host(u))).slice(0,10)})
}catch(error:any){results.push({original,error:error.name})}}}))
await Bun.write(resolve(root,'artifacts/shared-link-review.json'),JSON.stringify(results,null,2))
console.log(JSON.stringify({reviewed:results.length,newDestinations:results.filter(x=>x.url&&!/linkedin.com|lnkd.in|youtu.be|youtube.com/.test(host(x.url))&&!known.some((p:any)=>host(x.url)===host(p.website)||host(x.url).endsWith('.'+host(p.website)))),externalCandidates:[...new Set(results.flatMap(x=>x.external??[]))].filter(u=>!known.some((p:any)=>host(u)===host(p.website)||host(u).endsWith('.'+host(p.website))))},null,2))
