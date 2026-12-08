const {makeSim,step,cellVel,DT,WALL}=require('./simcore.js');
const G=9.81,N=0.025,MC=0.4,SC=0.7,CAP=0.125;
// The game's contamination step (base level, 2D): upwind by net face flow, diffusion where nearly still.
function contamStep(s,ours){
  const {W,H,h,fl,qx,qy}=s,R=W+1,c=s.c,nc=new Float64Array(W*H),cnt=new Uint8Array(W*H),buf=new Float64Array(W*H);
  const faces=k=>{const i=k%W,j=(k-i)/W,o=[];if(i>0)o.push([k-1,qx[j*R+i]]);if(i<W-1)o.push([k+1,-qx[j*R+i+1]]);if(j>0)o.push([k-W,qy[j*W+i]]);if(j<H-1)o.push([k+W,-qy[(j+1)*W+i]]);return o;}; // net inflow from n
  for(let k=0;k<W*H;k++){if(!(h[k]>0)){buf[k]=0;continue;}let rec=0,dis=0,ch=0;
    for(const [n,inf] of faces(k)){if(fl[n]>=WALL)continue;if(inf===0)continue;const v=inf*DT;if(v>0){rec+=v;ch+=v*c[n];}else dis+=v;
      if(Math.abs(inf)<0.125&&h[n]>0&&Math.abs(fl[n]+h[n]-fl[k]-h[k])<=0.1)cnt[k]++;}
    if(rec>0){const tot=h[k],rem=tot-(dis+rec);const x=(c[k]*(rem+dis)+ch)/tot;buf[k]=Math.min(1,Math.max(0,x));}else buf[k]=c[k];}
  for(let k=0;k<W*H;k++){if(!(h[k]>0)){nc[k]=0;continue;}let d=0;
    if(cnt[k]>0){const fr=1/cnt[k];for(const [n,inf] of faces(k)){if(fl[n]>=WALL||!(h[n]>0))continue;if(!(Math.abs(inf)<0.125&&Math.abs(fl[n]+h[n]-fl[k]-h[k])<=0.1))continue;
      const dd=buf[n]-buf[k];const m=dd>0?Math.min(dd,buf[n]/cnt[n]):Math.max(dd,-fr*buf[k]);d+=h[n]/(h[k]+h[n])*m*0.45;}}
    let x=buf[k]+d*DT;
    if(ours)x+=ours(s,k,buf);
    nc[k]=Math.min(1,Math.max(0,x));}
  s.c=nc;
}
// Ours: turbulent mixing across each face, D = C²|Δ tangential speed|/Sc + 0.6 u* h, D dt capped at 0.125.
function ours(s,k,buf){
  const {W,H,h,fl,uc,vc}=s;const i=k%W,j=(k-i)/W;let d=0;
  for(const [n,tan] of [[i>0?k-1:-1,'v'],[i<W-1?k+1:-1,'v'],[j>0?k-W:-1,'u'],[j<H-1?k+W:-1,'u']]){
    if(n<0||fl[n]>=WALL||fl[n]!==fl[k])continue;const hf=Math.min(h[k],h[n]);if(!(hf>=0.1))continue;
    const dt=tan==='u'?Math.abs(uc[n]-uc[k]):Math.abs(vc[n]-vc[k]);
    const V=(Math.hypot(uc[k],vc[k])+Math.hypot(uc[n],vc[n]))/2,ustar=Math.sqrt(G)*N*V/Math.pow(hf,1/6);
    const D=MC*MC*dt/SC+0.6*ustar*hf;const k2=Math.min(CAP,D*DT);
    d+=k2*hf/h[k]*(buf[n]-buf[k]);}
  return d;}
module.exports={contamStep,ours};
if(require.main===module){
 const jet={W:120,H:60,level:1,floor:(i,j)=>i<20?(Math.abs(j-30)<=2?0:WALL):(j===0||j===59?WALL:0),
   bound:s=>{for(let j=28;j<=32;j++){const k=j*s.W;const add=DT*2.5;s.c[k]=(s.c[k]*s.h[k]+add*1)/(s.h[k]+add);s.h[k]+=add;}for(let j=0;j<s.H;j++){const k=j*s.W+s.W-1;if(s.fl[k]<WALL){s.h[k]=1;s.c[k]=0;}}}};
 const river={W:160,H:12,level:0.5,floor:(i,j)=>(j===0||j===11)?WALL:0,
   bound:s=>{for(let j=1;j<11;j++){const k=j*s.W;s.h[k]=0.56;s.c[k]=j===1?1:0;const e=k+s.W-1;s.h[e]=0.5;s.c[e]=0;}}};
 for(const [name,sc,sec,rep] of [['jet',jet,900,s=>[10,30,50].map(x=>{const i=20+x;const col=[];for(let j=1;j<59;j++)col.push(s.c[j*s.W+i]);const m=col[29];let w=0;for(let d=0;d<28;d++){if(col[29+d]>=m/2)w=d+0.5;}return `${x}: axis ${m.toFixed(2)} half-width ${w}`;}).join(' | ')],
   ['river (badwater along the left bank, 10 wide, 0.5 m)',river,900,s=>[20,60,120].map(x=>{const r=[];for(let j=1;j<11;j++)r.push(s.c[j*s.W+x].toFixed(2));return x+': '+r.join(' ');}).join('\n   ')]]){
  for(const mode of [0,1]){const s=makeSim(sc,true);s.c=new Float64Array(s.W*s.H);for(let t=0;t<sec/DT;t++){step(s);cellVel(s);contamStep(s,mode?ours:null);}
   console.log(name, mode?'WITH ours':'game only'); console.log('   '+rep(s));}}
}
