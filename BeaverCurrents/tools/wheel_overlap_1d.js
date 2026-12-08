// Wheels close together along the water: the mod's old drag map (a tile keeps the last wheel's loss per face, a face
// takes the larger of its two tiles: 'tile', build order 'up' / 'down' first) against each wheel adding its loss to
// its own 4 faces ('sum', the mod after 1.1.1). Otherwise tools/wheel_chain_1d.js: a channel 1 tile wide, the game's
// water rule, Betz head loss x load share, Manning bed. "kW total" = what the wheels claim (rho g q x their own head
// loss), "kW the water lost" = rho g q x the losses actually applied; they agree only with 'sum'.
//   node tools/wheel_overlap_1d.js
const DT=0.3,FF=2.25*DT,KEEP=0.999,BAL=0.8,G=9.8,RHO=1000;
const A=1/3,PADDLES=1.0,N_BED=0.025;
function sim({mode='sum',order='up',nx=60,wheels=[20,30,40],shares=[1,1,1],inflow=null,level=null,n=N_BED,seconds=6000}){
  let d=new Array(nx).fill(0.4);const out=Array.from({length:nx},()=>[0,0]);let flow=out.map(()=>[0,0]);
  const dh=wheels.map(()=>0);
  const wheelOf=x=>{for(let w=0;w<wheels.length;w++)if(x>=wheels[w]-1&&x<=wheels[w]+3)return w;return -1;};
  // faces x|x+1 that carry wheel w's loss: into, through (2), out of its tiles wheels[w]..wheels[w]+2
  const faceWheel=x=>{for(let w=0;w<wheels.length;w++)if(x>=wheels[w]-1&&x<=wheels[w]+2)return w;return -1;};
  const faceLoss=face=>{
    if(mode==='sum'){let L=0;for(let w=0;w<wheels.length;w++)if(face>=wheels[w]-1&&face<=wheels[w]+2)L+=dh[w]/4;return L;}
    const tile=t=>{let L=0;const ids=wheels.map((_,i)=>i);if(order==='down')ids.reverse();
      for(const w of ids)if(t>=wheels[w]&&t<=wheels[w]+2)L=dh[w]/4;return L;};
    return Math.max(tile(face),tile(face+1));};
  for(let step=0;step<seconds/DT;step++){
    for(let w=0;w<wheels.length;w++){const m=wheels[w]+1;const v=Math.max(0,flow[m][1])/Math.max(0.05,d[m]);
      const wet=Math.min(d[m],PADDLES),share=d[m]>0?wet/d[m]:0;
      const target=4*A/(1-A)*v*v/(2*G)*share*shares[w];dh[w]+=0.02*(target-dh[w]);}
    const nf=new Array(nx);
    for(let x=0;x<nx;x++){const f=[0,0];
      if(d[x]>0){let sum=0;
        for(let k=0;k<2;k++){const X=x+(k?1:-1);if(X<0)continue;
          const sink=X>=nx,fj=sink?0:1,dj=sink?0:d[X];
          let head=1+d[x]-fj-dj;
          const face=k?x:X,L=faceLoss(face);
          if(!sink)head-=L*(k?1:-1);
          let q=out[x][k]*KEEP+FF*head;
          if(q>0&&!sink&&n>0){const h=Math.max(0.05,(d[x]+dj)/2),a=FF*n*n/(h**3*Math.cbrt(h));q=2*q/(1+Math.sqrt(1+4*a*q));}
          if(q>0){f[k]=q;sum+=q;}}
        if(sum>0){const r=d[x]/(sum*DT);if(r<1){f[0]*=r;f[1]*=r;}}}
      nf[x]=f;}
    const nd=d.slice();
    for(let x=0;x<nx;x++){let net=0;
      for(let k=0;k<2;k++){const X=x+(k?1:-1);const inflowQ=(X<0||X>=nx)?0:nf[X][1-k];
        net+=inflowQ-nf[x][k];out[x][k]=Math.max(0,nf[x][k]-inflowQ*BAL);}
      nd[x]=Math.max(0,d[x]+net*DT);}
    if(inflow!=null)nd[0]+=DT*inflow;
    if(level!=null)nd[0]=level;
    d=nd;flow=nf;}
  const q=flow[wheels[0]+1][1];
  const kw=dh.map((h,w)=>RHO*G*flow[wheels[w]+1][1]*h/1000);
  let applied=0;for(let x=0;x<nx-1;x++)applied+=faceLoss(x);
  return {d,q,dh,kw,lost:RHO*G*q*applied/1000,total:kw.reduce((s,v)=>s+v,0),
    v:wheels.map(x=>flow[x+1][1]/d[x+1]),depth:wheels.map(x=>d[x+1]),up:d[1]};
}
const f=x=>x.toFixed(2);
for(const [name,bc] of [['Fixed inflow 1.0 m3/s',{inflow:1.0}],['Lake level 1.5 m',{level:1.5}]]){
  console.log("-- "+name);
  console.log('layout'.padEnd(30),'mode'.padEnd(14),'upstream','  q   ','| kW per wheel    | kW total | kW the water lost');
  const lone=sim({wheels:[20],shares:[1],...bc});
  console.log('one wheel'.padEnd(30),'-'.padEnd(14),f(lone.up).padEnd(8),f(lone.q),' |',lone.kw.map(f).join(' ').padEnd(16),'|',f(lone.total).padEnd(8),'|',f(lone.lost));
  for(const [wheels,label,shares] of [[[20,21],'2 adjacent'],[[20,21],'2 adjacent, 1st at 50%',[0.5,1]],[[20,21],'2 adjacent, 2nd at 50%',[1,0.5]],[[20,22],'2, 1 empty tile between'],[[20,23],'2, 2 empty tiles between'],[[20,24],'2, 3 empty tiles between'],[[20,21,22],'3 adjacent'],[[20,21,22,23,24],'5 adjacent']]){
    for(const [mode,order,ml] of [['tile','up','old, up first'],['tile','down','old, down first'],['sum','up','sum (current)']]){
      const r=sim({wheels,shares:shares||wheels.map(()=>1),mode,order,...bc});
      console.log(label.padEnd(30),ml.padEnd(14),f(r.up).padEnd(8),f(r.q),' |',r.kw.map(f).join(' ').padEnd(16),'|',f(r.total).padEnd(8),'|',f(r.lost));}}}
