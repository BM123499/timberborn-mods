// Badwater with its own density: density = 1 + K x contamination. The game's water and contamination rules (2 substeps
// of 0.3 s, one column per tile, pressure / 8, Manning friction as the mod), and three ways to add the density.
//   game    the game: level differences only
//   push    each side's head x its density (the "just multiply the pressure" idea): the dense side ends up lower
//   column  real depth-averaged push: level difference + half the depth x density difference: also lower
//   under   the levels and flows stay the game's; badwater slides under clean water and clean water comes back over
//           it, the same volume both ways (a layer c x depth thick at the bottom, its exchange flow kept per face).
//           Where the current is fast the layers mix: fades out as g K depth / speed^2 falls from 4 to 1 (RI=4,1; FADE=0: off):
//           past that the current outruns the layer's own waves and c stands in a zigzag from tile to tile
//   layers  under + water leaving over a wall comes from the top of the column, through a low opening from the bottom
//   simple  layers with instantaneous bounded exchange instead of stored face momentum
// node tools/badwater-mixing/density.js [scene]      K=0.1,0.2 DIFF=0 (no game spreading)
const DT=0.3,F=0.675,KEEP=0.999,BAL=0.8,SPILL=0.1,P=8,G=9.81,N=+(process.env.N||0.025),DIFF=+(process.env.DIFF||0.45),SKY=99;
const fric=(q,h,s)=>{const H=Math.max(0.05,h),a=F*s*N*N/H**(10/3);return 2*q/(1+Math.sqrt(1+4*a*q));};
function make(o){const W=o.W,H=o.H||1,n=W*H,s={W,H,n,o,fl:new Float64Array(n),ce:new Float64Array(n),d:new Float64Array(n),ov:new Float64Array(n),c:new Float64Array(n),
  out:new Float64Array(4*n),ex:null,t:0,clip:0};
  for(let k=0;k<n;k++){const x=k%W,y=(k-x)/W;s.fl[k]=o.floor?o.floor(x,y):0;s.ce[k]=o.ceil?o.ceil(x,y):SKY;s.d[k]=Math.max(0,Math.min(s.ce[k],o.level(x,y))-s.fl[k]);s.c[k]=s.d[k]>0?o.bad(x,y):0;
   if(s.ce[k]<SKY)s.ov[k]=Math.max(0,o.level(x,y)-s.ce[k])/P;}return s;}
const nb=(s,k,m)=>{const x=k%s.W;return m===0?(x>0?k-1:-1):m===1?(x<s.W-1?k+1:-1):m===2?(k>=s.W?k-s.W:-1):(k+s.W<s.n?k+s.W:-1);};
const head=(s,k)=>s.fl[k]+s.d[k]+P*s.ov[k];
function step(s,mode,K){const {n,fl,ce,d,ov,c,out}=s,q=new Float64Array(4*n);
 for(let k=0;k<n;k++){const tot=d[k]+ov[k];if(!(tot>0))continue;let sum=0;
  for(let m=0;m<4;m++){const j=nb(s,k,m);if(j<0||ce[j]<=fl[k]||fl[j]>=fl[k]+d[k])continue;
   let D=head(s,k)-head(s,j);const base=Math.max(fl[k],fl[j]);
   if(mode==='push')D=(1+K*c[k])*(head(s,k)-base)-(1+K*c[j])*(head(s,j)-base);
   if(mode==='column'&&d[j]>0)D+=K*(c[k]-c[j])*0.5*Math.max(0,Math.min(fl[k]+d[k],fl[j]+d[j])-base)+K*(c[k]-c[j])*P*0.5*(ov[k]+ov[j]);
   const up=D>0,a=Math.abs(D),pr=P*(up?ov[k]:ov[j]),room=up?ce[j]-fl[j]-d[j]:ce[k]-fl[k]-d[k],pp=Math.max(Math.min(a,pr),a-room,0);
   const eff=a-pp+pp/P,sh=a>0?eff/a:1;let E=up?eff:-eff;
   if(d[j]+ov[j]===0&&fl[j]===fl[k])E-=SPILL;
   let f=out[4*k+m]*KEEP+F*E;if(f>0){if(N>0)f=fric(f,fl[k]+d[k]-base,sh);q[4*k+m]=f;sum+=f;}}
  if(sum*DT>tot){const r=tot/(sum*DT);for(let m=0;m<4;m++)q[4*k+m]*=r;}}
 const back=[1,0,3,2];
 for(let k=0;k<n;k++){let net=0;for(let m=0;m<4;m++){const j=nb(s,k,m),inn=j<0?0:q[4*j+back[m]];net+=inn-q[4*k+m];out[4*k+m]=Math.max(0,q[4*k+m]-BAL*inn);}
  let v=Math.max(0,d[k]+ov[k]+net*DT),room=ce[k]-fl[k];d[k]=Math.min(v,room);ov[k]=v-d[k];}
 contam(s);if(mode==='simple'){s.st=layered(s,K);draw(s);simple(s,K);}
 else if(mode==='under'||mode==='layers'){s.ex??=new Float64Array(2*s.n);s.st=layered(s,K);if(mode==='layers')draw(s);under(s,K);}
 if(s.o.bound)s.o.bound(s);s.t+=DT;}
function contam(s){const {n,fl,d,ov,c,out}=s,back=[1,0,3,2],b=new Float64Array(n),cnt=new Uint8Array(n),can=new Uint8Array(4*n);
 for(let k=0;k<n;k++){if(!(d[k]>0)){b[k]=0;continue;}let rec=0,ch=0;
  for(let m=0;m<4;m++){const j=nb(s,k,m);if(j<0)continue;const net=out[4*j+back[m]]-out[4*k+m];if(net>0){rec+=net*DT;ch+=net*DT*c[j];}
   if((net!==0||s.o.still)&&Math.abs(net)<0.125&&d[j]>0&&Math.abs(head(s,j)-head(s,k))<=0.1){can[4*k+m]=1;cnt[k]++;}}
  const V=d[k]+P*ov[k];b[k]=rec>0?Math.min(1,Math.max(0,(c[k]*(V-rec)+ch)/V)):c[k];}
 for(let k=0;k<n;k++){let x=0;for(let m=0;m<4;m++)if(can[4*k+m]){const j=nb(s,k,m),dd=b[j]-b[k];x+=d[j]/(d[k]+d[j])*(dd>0?Math.min(dd,b[j]/Math.max(1,cnt[j])):Math.max(dd,-b[k]/cnt[k]))*DIFF;}
  c[k]=d[k]>0?Math.min(1,Math.max(0,b[k]+x*DT)):0;}}
const FADE=process.env.FADE!=='0',[FHI,FLO]=(process.env.RI||'4,1').split(',').map(Number),back4=[1,0,3,2];
function layered(s,K){const r=new Float64Array(s.n).fill(1);if(!FADE)return r;for(let k=0;k<s.n;k++){if(!(s.d[k]>0.05)){r[k]=0;continue;}
  const f=[0,1,2,3].map(m=>{const j=nb(s,k,m);return s.out[4*k+m]-(j<0?0:s.out[4*j+back4[m]]);});const u=(f[1]-f[0])/2/s.d[k],v=(f[3]-f[2])/2/s.d[k],w=u*u+v*v;
  r[k]=w>0?Math.max(0,Math.min(1,(G*K*s.d[k]/w-FLO)/(FHI-FLO))):1;}return r;}
// The game moved each flow at the column's mean contamination: move the difference, taken from one side, given to the other.
function draw(s){const {n,fl,ce,d,c,out}=s,dm=new Float64Array(n);
 for(let k=0;k<n;k++)for(let m=0;m<4;m++){const j=nb(s,k,m);if(j<0||!(d[k]>0.05)||!(d[j]>0))continue;const net=out[4*k+m]-out[4*j+back4[m]];if(!(net>0))continue;
  const lo=Math.max(fl[k],fl[j]),hi=Math.min(fl[k]+d[k],ce[j]);if(hi-lo<0.01||(lo===fl[k]&&hi===fl[k]+d[k]))continue;
  const z=fl[k]+c[k]*d[k],cf=Math.max(0,Math.min(1,(z-lo)/(hi-lo)));let M=net*DT*(cf-c[k])*s.st[k];
  M=M>0?Math.min(M,0.9*c[k]*d[k],0.9*(1-c[j])*d[j]):Math.max(M,-0.9*c[j]*d[j],-0.9*(1-c[k])*d[k]);dm[k]-=M;dm[j]+=M;}
 for(let k=0;k<n;k++)if(d[k]>0)c[k]=Math.min(1,Math.max(0,c[k]+dm[k]/d[k]));}
// Simplified Layers. Transfer a fraction of the interface height difference across each
// unit-width face. Limit the relaxation to 20% per neighbor (four neighbors maximum).
// Both sides use the same transfer, bounded by accessible water above the sill.
function simple(s,K){
 const {n,fl,d,c,st}=s,dm=new Float64Array(n);
 for(let k=0;k<n;k++){
  if(d[k]<=0.05||!st[k])continue;
  for(let m=1;m<=3;m+=2){
   const j=nb(s,k,m);
   if(j<0||d[j]<=0.05||!st[j]||(!c[k]&&!c[j]))continue;
   const sill=Math.max(fl[k],fl[j]),top=Math.min(fl[k]+d[k],fl[j]+d[j]),h=top-sill;
   if(h<0.1)continue;
   const a=Math.min(top,Math.max(sill,fl[k]+c[k]*d[k]));
   const b=Math.min(top,Math.max(sill,fl[j]+c[j]*d[j]));
   if(a===b)continue;
   const rate=Math.min(0.2,0.25*DT*Math.sqrt(G*K*Math.min(st[k],st[j])*h));
   const amount=rate*(a-b);
   dm[k]-=amount;dm[j]+=amount;
  }
 }
 for(let k=0;k<n;k++)if(d[k]>0)c[k]=Math.min(1,Math.max(0,c[k]+dm[k]/d[k]));
}
// The exchange: volume X of badwater goes one way along the bottom, X of clean water the other way on top.
function under(s,K){const {n,fl,d,c,ex}=s,dm=new Float64Array(n);
 for(let ax=0;ax<2;ax++)for(let k=0;k<n;k++){const j=nb(s,k,ax?3:1),e=2*k+ax;if(j<0||!(d[k]>0.05&&d[j]>0.05)){ex[e]=0;continue;}
  const sill=Math.max(fl[k],fl[j]),zk=Math.max(sill,fl[k]+c[k]*d[k]),zj=Math.max(sill,fl[j]+c[j]*d[j]),top=Math.min(fl[k]+d[k],fl[j]+d[j]);
  if(top-sill<0.1||(c[k]===0&&c[j]===0)){ex[e]=0;continue;}
  const D=zk-zj,h=top-sill;const gr=G*K*Math.min(s.st[k],s.st[j]);if(!(gr>0)){ex[e]=0;continue;}let X=ex[e];const dir=X!==0?X>0:D>0,B=dir?zk-sill:zj-sill,A=Math.max(0,top-(dir?zj:zk)),t=A+B>0?A*B/(A+B):0;
  X+=DT*gr*t*D;if(t>1e-4)X/=1+DT*0.01*Math.abs(X)/(t*t);else X=0;
  const from=X>0?k:j,to=X>0?j:k;
  let cap=Math.min(0.25*h*Math.sqrt(gr*h),0.2*c[from]*d[from]/DT,0.2*(1-c[to])*d[to]/DT,0.2*Math.min(d[k],d[j])/DT);
  if(X*(X>0?zk-sill:zj-sill)===0)cap=0;
  if(Math.abs(X)>cap){X=Math.sign(X)*cap;s.clip++;}ex[e]=X;dm[k]-=X*DT;dm[j]+=X*DT;}
 for(let k=0;k<n;k++)if(d[k]>0)c[k]=Math.min(1,Math.max(0,c[k]+dm[k]/d[k]));}
const run=(o,mode,K,sec,watch)=>{const s=make(o);while(s.t<sec-1e-6){step(s,mode,K);if(watch)watch(s);}return s;};
const badv=s=>{let t=0;for(let k=0;k<s.n;k++)t+=s.c[k]*(s.d[k]+s.ov[k]);return t;},vol=s=>{let t=0;for(let k=0;k<s.n;k++)t+=s.d[k]+s.ov[k];return t;};
const MODES=(process.env.MODES||'game,push,column,under,layers,simple').split(','),Ks=(process.env.K||'0.1,0.2').split(',').map(Number),f2=x=>x.toFixed(2);
const each=fn=>{for(const m of MODES)for(const K of m==='game'?[0]:Ks)fn(m,K,(m+(K?' '+K:'')).padEnd(11));};
const S={
 lake(){for(const h of [1,3]){console.log(`Lake ${h} m deep, 60 tiles, left half badwater. Level right - left (cm) at 5 s, 30 s, 2 min, 10 min; worst; front reach past the middle (c > 5%) at the same times; badwater kept`);
  each((m,K,l)=>{let worst=0;const a=[],b=[];const o={W:60,level:()=>h,bad:x=>x<30?1:0,still:1},s0=badv(make(o));const T=[5,30,120,600];let i=0;
   const s=run(o,m,K,600.1,s=>{let L=0,R=0,fr=0;for(let x=0;x<10;x++){L+=head(s,20+x)/10;R+=head(s,30+x)/10;}for(let x=30;x<60;x++)if(s.c[x]>0.05)fr=x-29;
    let mx=0,mn=99;for(let x=0;x<60;x++){mx=Math.max(mx,head(s,x));mn=Math.min(mn,head(s,x));}worst=Math.max(worst,mx-mn);if(i<4&&s.t>=T[i]){a.push(f2(100*(R-L)));b.push(fr);i++;}});
   console.log(' ',l,a.join(' ').padEnd(26),'worst',f2(100*worst).padEnd(6),'reach',b.join(' ').padEnd(12),'kept',(100*badv(s)/s0).toFixed(1)+'%');});}},
 tanks(){console.log('Two 3 m tanks joined by a full 1 m high tunnel, left one badwater: level right - left (cm) at 1, 5, 20 min; c left / right after 20 min');
  each((m,K,l)=>{const a=[],T=[60,300,1200];let i=0;const s=run({W:30,ceil:x=>x>=10&&x<20?1:SKY,level:()=>3,bad:x=>x<15?1:0,still:1},m,K,1200.1,s=>{if(i<3&&s.t>=T[i]){a.push(f2(100*(head(s,25)-head(s,5))));i++;}});
   console.log(' ',l,a.join(' ').padEnd(22),f2(s.c[5]),f2(s.c[25]));});},
 river(){for(const q of [0.2,0.5,1.5]){console.log(`Clean river, ${q} m3/s per m, 160 tiles; badwater ${q/4} joins at tile 80: depth at 70 / 90, c at 60 70 79 | 90 120`);
  each((m,K,l)=>{const s=run({W:160,floor:x=>x===159?0:3,level:x=>x===159?0.3:3.6,bad:()=>0,bound:s=>{s.d[0]+=q*DT;const v=q/4*DT;s.c[80]=(s.c[80]*s.d[80]+v)/(s.d[80]+v);s.d[80]+=v;s.d[159]=0.3;}},m,K,3000);
   console.log(' ',l,f2(s.d[70]),f2(s.d[90]),'speed',f2(q/s.d[70]),'|',[60,70,79].map(x=>f2(s.c[x])).join(' '),'|',[90,120].map(x=>f2(s.c[x])).join(' '));});}},
 zigzag(){console.log('The same rivers: c at tile 120 (must be 0.20), swing over the last 500 s, worst jump between neighbours at tiles 82-150 minus the trend');
  for(const q of [0.2,0.5,1.5,3])each((m,K,l)=>{let lo=9,hi=0;const s=run({W:160,floor:x=>x===159?0:3,level:x=>x===159?0.3:3.6,bad:()=>0,bound:s=>{s.d[0]+=q*DT;const v=q/4*DT;s.c[80]=(s.c[80]*s.d[80]+v)/(s.d[80]+v);s.d[80]+=v;s.d[159]=0.3;}},m,K,3000,s=>{if(s.t>2500){const c=s.c[120];lo=Math.min(lo,c);hi=Math.max(hi,c);}});
   let z=0;for(let x=82;x<=150;x++)z=Math.max(z,Math.abs(s.c[x]-(s.c[x-1]+s.c[x+1])/2));console.log(' ',String(q).padEnd(3),l,f2(s.c[120]),(hi-lo).toFixed(3),z.toFixed(3));});},
 dam(){const bound=s=>{const v=0.5*DT;s.c[0]=(s.c[0]*s.d[0]+0.2*v)/(s.d[0]+v);s.d[0]+=v;s.d[s.W-1]=Math.min(0.3,s.d[s.W-1]);s.c[s.W-1]=s.c[s.W-2];};
  for(const [name,floor,ceil] of [['over a 2 m wall',x=>x===50?2:0,()=>SKY]]){
   console.log('Reservoir 50 tiles, 2.5 m, clean at first; 0.5 m3/s per m with 20% badwater comes in and leaves '+name+': c leaving at 2, 5, 10, 20, 40 min | c at tile 5 / 45 at the end, depth, depth');
   each((m,K,l)=>{const a=[],T=[120,300,600,1200,2400];let i=0;const s=run({W:60,floor,ceil,level:x=>x<50?2.5:0.3,bad:()=>0,bound},m,K,2400.1,s=>{if(i<5&&s.t>=T[i]){a.push(f2(s.c[52]));i++;}});console.log(' ',l,a.join(' '),'|',f2(s.c[5]),f2(s.c[45]),f2(s.d[45]));});}},
 all_bad(){console.log('The same river all clean, then all badwater (1 m3/s per m, 100 tiles): depth at the start. Real: the same');
  each((m,K,l)=>{const g=b=>run({W:100,level:()=>0.6,bad:()=>b,bound:s=>{s.c[0]=b;s.d[0]+=DT;s.d[99]=0.4;}},m,K,3000).d[2];console.log(' ',l,f2(g(0)),f2(g(1)));});},
 hole(){console.log('Lake 1 m deep with a 2 m deeper hole (tiles 25-34), 60 tiles, 15% badwater everywhere: c in the hole / on the shelf after 5 and 30 min, spread of the level (cm)');
  each((m,K,l)=>{const a=[],T=[300,1800];let i=0;const s=run({W:60,floor:x=>x>=25&&x<35?0:2,level:()=>3,bad:()=>0.15,still:1},m,K,1800.1,s=>{if(i<2&&s.t>=T[i]){a.push(f2(s.c[30])+' / '+f2(s.c[5]));i++;}});
   let mx=0,mn=99;for(let x=0;x<60;x++){mx=Math.max(mx,head(s,x));mn=Math.min(mn,head(s,x));}console.log(' ',l,a.join('   '),'  level',f2(100*(mx-mn)),' kept',(100*badv(s)/(0.15*80)).toFixed(1)+'%','hole row',[25,26,27,28,29,30,32,34].map(x=>f2(s.c[x])).join(' '));});},
 map2d(){console.log('2D lake 60 x 40, 12 x 12 patch of badwater: level spread (cm) after 10 s / 2 min / 10 min, tiles with c > 5%, checkerboard (mean |c - mean of 4 neighbours|), volumes kept');
  for(const h of [1,3,8])each((m,K,l)=>{const a=[],T=[10,120,600];let i=0;const o={W:60,H:40,level:()=>h,bad:(x,y)=>x>=24&&x<36&&y>=14&&y<26?1:0,still:1},z=make(o),b0=badv(z),v0=vol(z);
   const s=run(o,m,K,600.1,s=>{if(i<3&&s.t>=T[i]){let mx=0,mn=99,t=0;for(let k=0;k<s.n;k++){const H=head(s,k);mx=Math.max(mx,H);mn=Math.min(mn,H);if(s.c[k]>0.05)t++;}a.push(f2(100*(mx-mn))+' cm '+t);i++;}});
   let e=0,cnt=0;for(let k=0;k<s.n;k++){let t=0,p=0;for(let j=0;j<4;j++){const u=nb(s,k,j);if(u>=0){t+=s.c[u];p++;}}if(p===4){e+=Math.abs(s.c[k]-t/4);cnt++;}}
   console.log(`  ${h} m`,l,a.join(' | ').padEnd(44),'cb',(e/cnt).toFixed(4),'bad',(100*badv(s)/b0).toFixed(1)+'%','water',(100*vol(s)/v0).toFixed(1)+'%');});}};
module.exports={make,step,run,head,badv};
if(require.main===module){const p=process.argv[2];for(const k of Object.keys(S))if(!p||p===k){S[k]();console.log();}}
