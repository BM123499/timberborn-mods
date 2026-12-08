const F=0.675,DT=0.3,DECAY=0.999,WALL=1e9,G=9.81,MC=0.4,N=0.025;
const fric=(q,h)=>{if(!(q>0))return q;const H=Math.max(0.05,h),a=F*N*N/(H**(10/3));return 2*q/(1+Math.sqrt(1+4*a*q));};
const share=hf=>Math.min(1,F/(G*Math.max(0.05,hf)*DT));
const cl=x=>Math.max(-4,Math.min(4,x));
const mix=(u,hf,qn,hn)=>{if(!(hn>=0.1))return 0;const du=cl(qn/hn)-u;return Math.min(0.2,MC*MC*Math.abs(du)*DT)*Math.min(hf,hn)*du;};
function makeSim(sc,mixOn){
  const W=sc.W,H=sc.H,fl=new Float64Array(W*H),h=new Float64Array(W*H);
  for(let j=0;j<H;j++)for(let i=0;i<W;i++){const k=j*W+i;fl[k]=sc.floor(i,j);h[k]=fl[k]>=WALL?0:Math.max(0,sc.level-fl[k]);}
  return {sc,mixOn,W,H,fl,h,t:0,qx:new Float64Array((W+1)*H),qy:new Float64Array(W*(H+1)),ax:new Float64Array((W+1)*H),ay:new Float64Array(W*(H+1)),uc:new Float64Array(W*H),vc:new Float64Array(W*H),kk:new Float64Array(W*H)};
}
function cellVel(s){const {W,H,h,qx,qy,uc,vc}=s;for(let j=0;j<H;j++)for(let i=0;i<W;i++){const k=j*W+i,d=h[k];if(d>0.05){uc[k]=(qx[j*(W+1)+i]+qx[j*(W+1)+i+1])/2/d;vc[k]=(qy[j*W+i]+qy[(j+1)*W+i])/2/d;}else{uc[k]=0;vc[k]=0;}}}
function sampleQx(s,x,y){const W=s.W,H=s.H;y-=0.5;x=Math.max(0,Math.min(W,x));y=Math.max(0,Math.min(H-1,y));const i0=Math.min(W-1,Math.floor(x)),j0=Math.min(H-2,Math.floor(y)),fx=x-i0,fy=y-j0,q=s.qx,R=W+1;
  return (q[j0*R+i0]*(1-fx)+q[j0*R+i0+1]*fx)*(1-fy)+(q[(j0+1)*R+i0]*(1-fx)+q[(j0+1)*R+i0+1]*fx)*fy;}
function sampleQy(s,x,y){const W=s.W,H=s.H;x-=0.5;x=Math.max(0,Math.min(W-1,x));y=Math.max(0,Math.min(H,y));const i0=Math.min(W-2,Math.floor(x)),j0=Math.min(H-1,Math.floor(y)),fx=x-i0,fy=y-j0,q=s.qy;
  return (q[j0*W+i0]*(1-fx)+q[j0*W+i0+1]*fx)*(1-fy)+(q[(j0+1)*W+i0]*(1-fx)+q[(j0+1)*W+i0+1]*fx)*fy;}
function step(s){
  const {W,H,fl,h,qx,qy,ax,ay,kk}=s,R=W+1;
  cellVel(s);
  const hx=(i,j)=>{if(j<0||j>=H||i<1||i>=W)return 0;const a=j*W+i-1;return fl[a]<WALL&&fl[a+1]<WALL?Math.max(h[a],h[a+1]):0;};
  const hy=(i,j)=>{if(i<0||i>=W||j<1||j>=H)return 0;const a=(j-1)*W+i;return fl[a]<WALL&&fl[a+W]<WALL?Math.max(h[a],h[a+W]):0;};
  for(let j=0;j<H;j++)for(let i=1;i<W;i++){const f=j*R+i,a=j*W+i-1,b=a+1,q0=qx[f];let q=q0;
    if(fl[a]<WALL&&fl[b]<WALL){const hf=Math.max(h[a],h[b]);if(hf>0.1&&h[a]>=0.05&&h[b]>=0.05){const u=cl(q0/hf),v=(s.vc[a]+s.vc[b])/2,qa=sampleQx(s,i-u*DT,j+0.5-v*DT),c=qa*q0>=0?qa:0;
      q=q0+share(hf)*(c-q0);
      if(s.mixOn){if(j>0)q+=mix(u,hf,qx[f-R],hx(i,j-1));if(j<H-1)q+=mix(u,hf,qx[f+R],hx(i,j+1));}}}
    ax[f]=q;}
  for(let j=1;j<H;j++)for(let i=0;i<W;i++){const f=j*W+i,a=(j-1)*W+i,b=f,q0=qy[f];let q=q0;
    if(fl[a]<WALL&&fl[b]<WALL){const hf=Math.max(h[a],h[b]);if(hf>0.1&&h[a]>=0.05&&h[b]>=0.05){const v=cl(q0/hf),u=(s.uc[a]+s.uc[b])/2,qa=sampleQy(s,i+0.5-u*DT,j-v*DT),c=qa*q0>=0?qa:0;
      q=q0+share(hf)*(c-q0);
      if(s.mixOn){if(i>0)q+=mix(v,hf,qy[f-1],hy(i-1,j));if(i<W-1)q+=mix(v,hf,qy[f+1],hy(i+1,j));}}}
    ay[f]=q;}
  const face=(q,a,b)=>{if(fl[a]>=WALL||fl[b]>=WALL)return 0;const la=fl[a]+h[a],lb=fl[b]+h[b];let qn=DECAY*q+F*(la-lb);
    if(qn>0&&h[a]<=0)qn=0;if(qn<0&&h[b]<=0)qn=0;const top=Math.max(fl[a],fl[b]);
    if(qn>0)qn=fric(qn,la-top);else if(qn<0)qn=-fric(-qn,lb-top);return qn;};
  for(let j=0;j<H;j++)for(let i=1;i<W;i++)qx[j*R+i]=face(ax[j*R+i],j*W+i-1,j*W+i);
  for(let j=1;j<H;j++)for(let i=0;i<W;i++)qy[j*W+i]=face(ay[j*W+i],(j-1)*W+i,j*W+i);
  for(let j=0;j<H;j++)for(let i=0;i<W;i++){const k=j*W+i,o=Math.max(0,qx[j*R+i+1])+Math.max(0,-qx[j*R+i])+Math.max(0,qy[(j+1)*W+i])+Math.max(0,-qy[j*W+i]);kk[k]=o*DT>h[k]?h[k]/(o*DT):1;}
  for(let j=0;j<H;j++)for(let i=1;i<W;i++){const f=j*R+i;qx[f]*=qx[f]>0?kk[j*W+i-1]:kk[j*W+i];}
  for(let j=1;j<H;j++)for(let i=0;i<W;i++){const f=j*W+i;qy[f]*=qy[f]>0?kk[(j-1)*W+i]:kk[f];}
  for(let j=0;j<H;j++)for(let i=0;i<W;i++){const k=j*W+i;if(fl[k]>=WALL)continue;h[k]=Math.max(0,h[k]+DT*(qx[j*R+i]-qx[j*R+i+1]+qy[j*W+i]-qy[(j+1)*W+i]));}
  s.sc.bound(s);s.t+=DT;
}
module.exports={makeSim,step,cellVel,DT,WALL,F};
