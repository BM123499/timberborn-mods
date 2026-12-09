// Waterfall momentum prototype: the 2D sim of the mod's water (tools/badwater-mixing/simcore.js rules: the game's
// level push, momentum scaled by the gravity share, sideways mixing, bed friction) with the mod's rule that faces
// between different floors keep the game's flow, plus the candidate: at the face leaving the foot of a fall, the
// carried flow takes the falling water's momentum.
//   node waterfall_proto.js [channel|pool] [drop m] [inflow m3/s per tile]
// Modes: game (no momentum), mod (momentum, falls left to the game), fall (momentum + falls). S=3: momentum 300%.
const F=0.675,DT=0.3,DECAY=0.999,WALL=1e9,G=9.81,MC=0.4,N=0.025,VMAX=4;
const fric=(q,h)=>{if(!(q>0))return q;const H=Math.max(0.05,h),a=F*N*N/(H**(10/3));return 2*q/(1+Math.sqrt(1+4*a*q));};
const share=hf=>Math.min(1,F/(G*Math.max(0.05,hf)*DT));
const cl=x=>Math.max(-VMAX,Math.min(VMAX,x));
const mix=(u,hf,qn,hn)=>{if(!(hn>=0.1))return 0;const du=cl(qn/hn)-u;return Math.min(0.2,MC*MC*Math.abs(du)*DT)*Math.min(hf,hn)*du;};

// The candidate (Core): the flow that carries the fall's momentum flux q v at the face depth h, v the speed the
// water hits the pool with (its speed at the brink plus the drop to the pool's surface).
// lip: the higher tile's floor above the pool's surface; at or below 0 the ledge is drowned (nothing falls), and the
// carried flow fades in over the first FADE m of it (env FADE, default 0.05 as in Core; FADE=0: the hard cut).
function fallCarried(qFall,hBrink,dropToSurface,hFace,lip){
  if(!(qFall>0)||!(dropToSurface>0)||!(lip>0))return 0;
  const vb=qFall/Math.max(0.05,hBrink),v=Math.min(+(process.env.VFALL||8),Math.sqrt(vb*vb+2*G*dropToSurface));
  const fade=+(process.env.FADE??0.05),k=fade>0?Math.min(1,lip/fade):1;
  return k*Math.min(VMAX*hFace,Math.sqrt(qFall*v*Math.max(0.05,hFace)));
}

function makeSim(sc,mode){
  const W=sc.W,H=sc.H,fl=new Float64Array(W*H),h=new Float64Array(W*H);
  for(let j=0;j<H;j++)for(let i=0;i<W;i++){const k=j*W+i;fl[k]=sc.floor(i,j);h[k]=fl[k]>=WALL?0:Math.max(0,sc.level(i)-fl[k]);}
  return {sc,mode,W,H,fl,h,t:0,qx:new Float64Array((W+1)*H),qy:new Float64Array(W*(H+1)),ax:new Float64Array((W+1)*H),ay:new Float64Array(W*(H+1)),uc:new Float64Array(W*H),vc:new Float64Array(W*H),kk:new Float64Array(W*H)};
}
function cellVel(s){const {W,H,h,qx,qy,uc,vc}=s;for(let j=0;j<H;j++)for(let i=0;i<W;i++){const k=j*W+i,d=h[k];if(d>0.05){uc[k]=(qx[j*(W+1)+i]+qx[j*(W+1)+i+1])/2/d;vc[k]=(qy[j*W+i]+qy[(j+1)*W+i])/2/d;}else{uc[k]=0;vc[k]=0;}}}
function sampleQx(s,x,y){const W=s.W,H=s.H;y-=0.5;x=Math.max(0,Math.min(W,x));y=Math.max(0,Math.min(H-1,y));const i0=Math.min(W-1,Math.floor(x)),j0=Math.min(H-2,Math.floor(y)),fx=x-i0,fy=y-j0,q=s.qx,R=W+1;
  return (q[j0*R+i0]*(1-fx)+q[j0*R+i0+1]*fx)*(1-fy)+(q[(j0+1)*R+i0]*(1-fx)+q[(j0+1)*R+i0+1]*fx)*fy;}
function sampleQy(s,x,y){const W=s.W,H=s.H;x-=0.5;x=Math.max(0,Math.min(W-1,x));y=Math.max(0,Math.min(H,y));const i0=Math.min(W-2,Math.floor(x)),j0=Math.min(H-1,Math.floor(y)),fx=x-i0,fy=y-j0,q=s.qy;
  return (q[j0*W+i0]*(1-fx)+q[j0*W+i0+1]*fx)*(1-fy)+(q[(j0+1)*W+i0]*(1-fx)+q[(j0+1)*W+i0+1]*fx)*fy;}
function step(s){
  const {W,H,fl,h,qx,qy,ax,ay,kk,mode}=s,R=W+1,mom=mode!=='game';
  cellVel(s);
  const hx=(i,j)=>{if(j<0||j>=H||i<1||i>=W)return 0;const a=j*W+i-1;return fl[a]<WALL&&fl[a+1]<WALL&&fl[a]===fl[a+1]?Math.max(h[a],h[a+1]):0;};
  for(let j=0;j<H;j++)for(let i=1;i<W;i++){const f=j*R+i,a=j*W+i-1,b=a+1,q0=qx[f];let q=q0;
    if(mom&&fl[a]<WALL&&fl[b]<WALL&&fl[a]===fl[b]){const hf=Math.max(h[a],h[b]);if(hf>0.1&&h[a]>=0.05&&h[b]>=0.05){const u=cl(q0/hf),v=(s.vc[a]+s.vc[b])/2;let c=sampleQx(s,i-u*DT,j+0.5-v*DT);c=c*q0>=0?c:0;
      // The fall: the tile upstream of the origin, along +x, is higher and pours into it.
      if(mode==='fall'&&q0>0&&i>=2){const up=a-1,qf=qx[f-1];if(fl[up]<WALL&&fl[up]>fl[a]&&qf>0)c=Math.max(c,fallCarried(qf,h[up],fl[up]+h[up]-fl[a]-h[a],process.env.FOOT?h[a]:hf,fl[up]-fl[a]-h[a]));}
      q=q0+Math.min(1,(+process.env.S||1)*share(hf))*(c-q0);
      if(j>0)q+=mix(u,hf,qx[f-R],hx(i,j-1));if(j<H-1)q+=mix(u,hf,qx[f+R],hx(i,j+1));}}
    ax[f]=q;}
  for(let j=1;j<H;j++)for(let i=0;i<W;i++){const f=j*W+i,a=(j-1)*W+i,b=f,q0=qy[f];let q=q0;
    if(mom&&fl[a]<WALL&&fl[b]<WALL&&fl[a]===fl[b]){const hf=Math.max(h[a],h[b]);if(hf>0.1&&h[a]>=0.05&&h[b]>=0.05){const v=cl(q0/hf),u=(s.uc[a]+s.uc[b])/2;let c=sampleQy(s,i+0.5-u*DT,j-v*DT);c=c*q0>=0?c:0;q=q0+Math.min(1,(+process.env.S||1)*share(hf))*(c-q0);}}
    ay[f]=q;}
  const face=(q,a,b)=>{if(fl[a]>=WALL||fl[b]>=WALL)return 0;const la=fl[a]+h[a],lb=fl[b]+h[b];let qn=DECAY*q+F*(la-lb);
    if(qn>0&&h[a]<=0)qn=0;if(qn<0&&h[b]<=0)qn=0;if(qn>0&&fl[b]>=la)qn=0;if(qn<0&&fl[a]>=lb)qn=0;const top=Math.max(fl[a],fl[b]);
    if(qn>0)qn=fric(qn,la-top);else if(qn<0)qn=-fric(-qn,lb-top);return qn;};
  for(let j=0;j<H;j++)for(let i=1;i<W;i++)qx[j*R+i]=face(ax[j*R+i],j*W+i-1,j*W+i);
  for(let j=1;j<H;j++)for(let i=0;i<W;i++)qy[j*W+i]=face(ay[j*W+i],(j-1)*W+i,j*W+i);
  for(let j=0;j<H;j++)for(let i=0;i<W;i++){const k=j*W+i,o=Math.max(0,qx[j*R+i+1])+Math.max(0,-qx[j*R+i])+Math.max(0,qy[(j+1)*W+i])+Math.max(0,-qy[j*W+i]);kk[k]=o*DT>h[k]?h[k]/(o*DT):1;}
  for(let j=0;j<H;j++)for(let i=1;i<W;i++){const f=j*R+i;qx[f]*=qx[f]>0?kk[j*W+i-1]:kk[j*W+i];}
  for(let j=1;j<H;j++)for(let i=0;i<W;i++){const f=j*W+i;qy[f]*=qy[f]>0?kk[(j-1)*W+i]:kk[f];}
  for(let j=0;j<H;j++)for(let i=0;i<W;i++){const k=j*W+i;if(fl[k]>=WALL)continue;h[k]=Math.max(0,h[k]+DT*(qx[j*R+i]-qx[j*R+i+1]+qy[j*W+i]-qy[(j+1)*W+i]));}
  s.sc.bound(s);s.t+=DT;
}

const scene=process.argv[2]||'channel',drop=+(process.argv[3]||1),inflow=+(process.argv[4]||1),FALL=30;
const scenes={
  // A 3-wide channel: 30 tiles up high, a drop, 90 tiles below draining at the end.
  channel:{W:120,H:5,floor:(i,j)=>(j===0||j===4)?WALL:(i<FALL?drop:0),level:i=>(i<FALL?drop:0)+0.4,
    bound:s=>{for(let j=1;j<4;j++){s.h[j*s.W]+=DT*inflow;const k=j*s.W+s.W-1;s.h[k]=Math.min(s.h[k],0.4);}}},
  // The channel falls into a 40-wide pool 1 m deep that drains on its far side.
  pool:{W:120,H:41,floor:(i,j)=>i<FALL?(Math.abs(j-20)<=1?drop:WALL):(j===0||j===40?WALL:0),level:i=>(i<FALL?drop+0.4:1),
    bound:s=>{for(let j=19;j<=21;j++)s.h[j*s.W]+=DT*inflow;for(let j=1;j<40;j++){const k=j*s.W+s.W-1;s.h[k]=1;}}},
};
const sc=scenes[scene];
const out={};
for(const mode of (process.env.MODES||'game,mod,fall').split(',')){
  const s=makeSim(sc,mode);const steps=Math.round((+process.env.SECONDS||1200)/DT);
  for(let n=0;n<steps;n++)step(s);
  const j=Math.floor(s.H/2),R=s.W+1,row=[];
  for(let i=FALL-3;i<s.W-1;i++){const k=j*s.W+i,d=s.h[k];row.push({x:i-FALL,level:+(s.fl[k]+d).toFixed(3),depth:+d.toFixed(3),u:+(d>0.02?(s.qx[j*R+i]+s.qx[j*R+i+1])/2/d:0).toFixed(2)});}
  out[mode]=row;
  // Jet reach in the pool: the furthest tile on the axis still faster than 0.5 m/s.
  let reach=-1;for(const r of row)if(r.x>=0&&r.u>0.5)reach=r.x;
  const up=row.find(r=>r.x===-3);
  console.log(`${mode.padEnd(5)} upstream level ${up.level}  reach>0.5m/s ${reach}  ` +
    [0,1,2,3,5,8,12,20,30].map(x=>{const r=row.find(r=>r.x===x);return r?`x${x}:${r.u}m/s,${r.depth}m`:''}).join(' '));
}
if(process.env.JSON)require('fs').writeFileSync(process.env.JSON,JSON.stringify(out));
