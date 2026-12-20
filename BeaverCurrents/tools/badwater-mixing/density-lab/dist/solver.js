const process={env:{}};// Badwater with its own density: density = 1 + K x contamination. The game's water and contamination rules (2 substeps
// of 0.3 s, one column per tile, pressure / 8, Manning friction as the mod), and three ways to add the density.
//   game    the game: level differences only
//   push    each side's head x its density (the "just multiply the pressure" idea): the dense side ends up lower
//   column  real depth-averaged push: level difference + half the depth x density difference: also lower
//   under   the levels and flows stay the game's; badwater slides under clean water and clean water comes back over
//           it, the same volume both ways (a layer c x depth thick at the bottom, its exchange flow kept per face).
//           Where the current is fast the layers mix: fades out as g K depth / speed^2 falls from 4 to 1 (RI=4,1; FADE=0: off):
//           past that the current outruns the layer's own waves and c stands in a zigzag from tile to tile
//   layers  under + water leaving over a wall comes from the top of the column, through a low opening from the bottom
// node tools/badwater-mixing/density.js [scene]      K=0.1,0.2 DIFF=0 (no game spreading)
const DT=0.3,F=0.675,KEEP=0.999,BAL=0.8,SPILL=0.1,P=8,G=9.81,N=+(process.env.N||0.025),DIFF=+(process.env.DIFF||0.45),SKY=99;
const fric=(q,h,s)=>{const H=Math.max(0.05,h),a=F*s*N*N/H**(10/3);return 2*q/(1+Math.sqrt(1+4*a*q));};
function make(o){const W=o.W,H=o.H||1,n=W*H,s={W,H,n,o,fl:new Float64Array(n),ce:new Float64Array(n),d:new Float64Array(n),ov:new Float64Array(n),c:new Float64Array(n),
  out:new Float64Array(4*n),ex:new Float64Array(2*n),t:0,clip:0};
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
 contam(s);if(mode==='under'||mode==='layers'){s.st=layered(s,K);if(mode==='layers')draw(s);under(s,K);}
 if(s.o.bound)s.o.bound(s);s.t+=DT;}
function contam(s){const {n,fl,d,ov,c,out}=s,back=[1,0,3,2],b=new Float64Array(n),cnt=new Uint8Array(n),can=new Uint8Array(4*n);
 for(let k=0;k<n;k++){if(!(d[k]>0)){b[k]=0;continue;}let rec=0,ch=0;
  for(let m=0;m<4;m++){const j=nb(s,k,m);if(j<0)continue;const net=out[4*j+back[m]]-out[4*k+m];if(net>0){rec+=net*DT;ch+=net*DT*c[j];}
   if((net!==0||s.o.still)&&Math.abs(net)<0.125&&d[j]>0&&Math.abs(head(s,j)-head(s,k))<=0.1){can[4*k+m]=1;cnt[k]++;}}
  const V=d[k]+P*ov[k];b[k]=rec>0?Math.min(1,Math.max(0,(c[k]*(V-rec)+ch)/V)):c[k];}
 for(let k=0;k<n;k++){let x=0;for(let m=0;m<4;m++)if(can[4*k+m]){const j=nb(s,k,m),dd=b[j]-b[k];x+=d[j]/(d[k]+d[j])*(dd>0?Math.min(dd,b[j]/Math.max(1,cnt[j])):Math.max(dd,-b[k]/cnt[k]))*DIFF;}
  c[k]=d[k]>0?Math.min(1,Math.max(0,b[k]+x*DT)):0;}}
let FADE=process.env.FADE!=='0',[FHI,FLO]=(process.env.RI||'4,1').split(',').map(Number),back4=[1,0,3,2];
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

