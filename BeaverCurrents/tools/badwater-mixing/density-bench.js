const {make,step}=require('./density.js')
const modes=['game','layers','simple']
const lake={W:60,H:40,level:()=>1,bad:(x,y)=>+(x>=24&&x<36&&y>=14&&y<26),still:1}
const river={W:160,floor:x=>x===159?0:3,level:x=>x===159?.3:3.6,bad:()=>0,bound:s=>{s.d[0]+=.15;const v=.0375;s.c[80]=(s.c[80]*s.d[80]+v)/(s.d[80]+v);s.d[80]+=v;s.d[159]=.3}}
const dam={W:60,floor:x=>x===50?2:0,level:x=>x<50?2.5:.3,bad:()=>0,bound:s=>{const v=.15;s.c[0]=(s.c[0]*s.d[0]+.2*v)/(s.d[0]+v);s.d[0]+=v;s.d[59]=Math.min(.3,s.d[59]);s.c[59]=s.c[58]}}
function bench(o,n,m){
 const s=make(o)
 for(let i=0;i<50;i++)step(s,m,.2)
 let start=performance.now()
 for(let i=0;i<n;i++)step(s,m,.2)
 return (performance.now()-start)*1000/n
}
for(const m of modes)bench(lake,60,m)
for(const [o,n] of [[lake,180],[river,2200],[dam,4000]]){
 let data=modes.map(()=>[])
 for(let r=0;r<10;r++)for(let j=0;j<3;j++){const i=(r+j*(r%2?1:2))%3;data[i].push(bench(o,n,modes[i]))}
 const med=data.map(v=>{v.sort((a,b)=>a-b);return(v[4]+v[5])/2})
 console.log(o===lake?'lake':o===river?'river':'dam',Object.fromEntries(modes.map((m,i)=>[m,+med[i].toFixed(2)])),'us/step; simple saves', (100*(1-med[2]/med[1])).toFixed(1)+'% vs layers')
}
