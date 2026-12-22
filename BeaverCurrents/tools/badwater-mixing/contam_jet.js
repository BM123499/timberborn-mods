const {makeSim,step,cellVel,DT,WALL}=require('./simcore.js');const {contamStep,ours}=require('./contam_proto.js');
const jet={W:120,H:60,level:1,floor:(i,j)=>i<20?(Math.abs(j-30)<=2?0:WALL):(j===0||j===59?WALL:0),
  bound:s=>{for(let j=28;j<=32;j++){const k=j*s.W;const add=DT*2.5;s.c[k]=(s.c[k]*s.h[k]+add*(s.t>=300?1:0))/(s.h[k]+add);s.h[k]+=add;}for(let j=0;j<s.H;j++){const k=j*s.W+s.W-1;if(s.fl[k]<WALL){s.h[k]=1;s.c[k]=0;}}}};
for(const mode of [0,1]){const s=makeSim(jet,true);s.c=new Float64Array(s.W*s.H);
  for(let t=0;t<360/DT;t++){step(s);cellVel(s);contamStep(s,mode?ours:null);}
  // 300 s of clean jet, then 60 s of badwater: the plume's width
  console.log(mode?'with ours':'game only',[5,15,25].map(x=>{const i=20+x;const col=[];for(let j=1;j<59;j++)col.push(s.c[j*s.W+i]);const m=Math.max(...col);let w=0;for(const v of col)if(v>=m/2)w++;let tot=0;for(const v of col)tot+=v;return `${x}: max ${m.toFixed(2)} width>half ${w} sum ${tot.toFixed(2)}`;}).join(' | '));}
