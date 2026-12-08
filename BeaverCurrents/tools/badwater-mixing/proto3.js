// Badwater across a current: the game as it really runs (tiny sideways flows count, so its still-water rule spreads
// across every edge of a river), the current mod (that + turbulence), and option 3 (turbulence only where the water
// moves faster than V0; the game's rule in still water).
const {makeSim,step,cellVel,DT,WALL}=require('./simcore.js');
const G=9.81,N=0.025,MC=0.4,SC=0.7,CAP=0.125;
const NB=new Int32Array(4),INF=new Float64Array(4);
function around(s,k){const {W,H,qx,qy}=s,R=W+1,i=k%W,j=(k-i)/W;
  NB[0]=i>0?k-1:-1;INF[0]=qx[j*R+i];NB[1]=i<W-1?k+1:-1;INF[1]=-qx[j*R+i+1];
  NB[2]=j>0?k-W:-1;INF[2]=qy[j*W+i];NB[3]=j<H-1?k+W:-1;INF[3]=-qy[(j+1)*W+i];}
const speed=(s,k)=>Math.hypot(s.uc[k],s.vc[k]);
// mode: 'game' | 'mod' | 'opt3'; V0: option 3's "moving water" speed.
function contam(s,mode,V0){
  const {W,H,h,fl,uc,vc}=s,c=s.c,buf=new Float64Array(W*H),cnt=new Uint8Array(W*H),nc=new Float64Array(W*H);
  const can=(k,n,inf)=>{if(!(Math.abs(inf)<0.125&&h[n]>0&&Math.abs(fl[n]+h[n]-fl[k]-h[k])<=0.1))return false;
    if(mode==='opt3'&&(speed(s,k)+speed(s,n))/2>V0)return false;return true;};
  for(let k=0;k<W*H;k++){if(!(h[k]>0)){buf[k]=0;continue;}let rec=0,dis=0,ch=0;around(s,k);
    for(let m=0;m<4;m++){const n=NB[m],inf=INF[m];if(n<0||fl[n]>=WALL)continue;const v=inf*DT;if(v>0){rec+=v;ch+=v*c[n];}else dis+=v;
      if(can(k,n,inf))cnt[k]++;}   // the game: any edge with a small flow, zero included (in the game it never is exactly 0)
    if(rec>0){const tot=h[k],rem=tot-(dis+rec);buf[k]=Math.min(1,Math.max(0,(c[k]*(rem+dis)+ch)/tot));}else buf[k]=c[k];}
  for(let k=0;k<W*H;k++){if(!(h[k]>0)){nc[k]=0;continue;}let d=0;around(s,k);
    if(cnt[k]>0){const fr=1/cnt[k];for(let m=0;m<4;m++){const n=NB[m],inf=INF[m];if(n<0||fl[n]>=WALL||!(h[n]>0)||!can(k,n,inf))continue;
      const dd=buf[n]-buf[k];const mm=dd>0?Math.min(dd,buf[n]/Math.max(1,cnt[n])):Math.max(dd,-fr*buf[k]);d+=h[n]/(h[k]+h[n])*mm*0.45;}}
    let x=buf[k]+d*DT;
    if(mode!=='game'){for(let m=0;m<4;m++){const n=NB[m];if(n<0||fl[n]>=WALL||fl[n]!==fl[k])continue;const hf=Math.min(h[k],h[n]);if(!(hf>=0.1))continue;
      const du=m<2?Math.abs(vc[n]-vc[k]):Math.abs(uc[n]-uc[k]);
      const V=(speed(s,k)+speed(s,n))/2,us=Math.sqrt(G)*N*V/Math.pow(hf,1/6);
      const D=MC*MC*du/SC+0.6*us*hf;x+=Math.min(CAP,D*DT)*hf/h[k]*(buf[n]-buf[k]);}}
    nc[k]=Math.min(1,Math.max(0,x));}
  s.c=nc;
}
const SCENES={
 merge:{W:100,H:5,level:1,floor:(i,j)=>(j===0||j===4||(j===2&&i<12))?WALL:0,
  bound:s=>{for(const j of [1,3])s.h[j*s.W]=+(process.env.IN||1.06);for(let j=1;j<4;j++)s.h[j*s.W+s.W-1]=1.0;},
  source:(s,c)=>{c[1*s.W]=1;c[3*s.W]=0;},T:400,
  report:s=>[0,5,10,20,40,80].map(d=>{const i=12+d;return `${String(d).padStart(2)}: `+[1,2,3].map(j=>s.c[j*s.W+i].toFixed(2)).join(' ');}).join(' | '),
  speed:s=>speed(s,2*s.W+50)},
 river:{W:200,H:12,level:0.5,floor:(i,j)=>(j===0||j===11)?WALL:0,
  bound:s=>{for(let j=1;j<11;j++){s.h[j*s.W]=0.56;s.h[j*s.W+s.W-1]=0.5;}},
  source:(s,c)=>{for(let j=1;j<11;j++)c[j*s.W]=j===1?1:0;},T:800,
  report:s=>[20,60,120,180].map(x=>`${x}: `+Array.from({length:10},(_,j)=>s.c[(j+1)*s.W+x].toFixed(2)).join(' ')).join('\n      '),
  speed:s=>speed(s,5*s.W+100)},
 lake:{W:120,H:60,level:1,floor:(i,j)=>i<20?(Math.abs(j-30)<=2?0:WALL):(j===0||j===59?WALL:0),
  bound:s=>{for(let j=28;j<=32;j++)s.h[j*s.W]+=DT*2.5;for(let j=0;j<s.H;j++){const k=j*s.W+s.W-1;if(s.fl[k]<WALL)s.h[k]=1;}},
  source:(s,c)=>{for(let j=28;j<=32;j++)c[j*s.W]=1;for(let j=0;j<s.H;j++)c[j*s.W+s.W-1]=0;},T:120,
  report:s=>{const row=j=>[14,18,20,22,26,35,50].map(i=>s.c[j*s.W+i].toFixed(2)).join(' ');
    const w=x=>{let n=0;for(let j=1;j<59;j++)if(s.c[j*s.W+20+x]>=0.1)n++;return n;};
    return `axis x=14..50: ${row(30)} | edge row 32: ${row(32)} | width>10% at 5/15/30 tiles in: ${w(5)}/${w(15)}/${w(30)}`;},
  speed:s=>speed(s,30*s.W+10)}};
const pick=process.argv[2],modes=(process.argv[3]||'game,mod,opt3').split(','),V0=+(process.argv[4]||0.2);
for(const [name,sc] of Object.entries(SCENES)){if(pick&&pick!==name)continue;
  const base=makeSim(sc,true);base.c=new Float64Array(base.W*base.H);for(let t=0;t<480/DT;t++)step(base);cellVel(base);
  console.log(`${name}: speed ${sc.speed(base).toFixed(2)} m/s`);
  for(const mode of modes){const s=makeSim(sc,true);for(const k of Object.keys(base))if(base[k]instanceof Float64Array)s[k]=Float64Array.from(base[k]);s.t=base.t;
    s.c=new Float64Array(s.W*s.H);for(let t=0;t<sc.T/DT;t++){step(s);cellVel(s);sc.source(s,s.c);contam(s,mode,V0);}
    console.log(`  ${mode.padEnd(4)} ${sc.report(s)}`);
    if(process.env.DUMP)require('fs').writeFileSync(`field_${name}_${mode}.json`,JSON.stringify({W:s.W,H:s.H,c:Array.from(s.c),wall:Array.from(s.fl).map(f=>f>=WALL?1:0)}));}}


