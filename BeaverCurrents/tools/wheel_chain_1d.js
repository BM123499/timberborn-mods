// A row of 3 water wheels in a channel 1 tile wide (each wheel fills it), the game's water rule (as
// tools/game_water_2d.js, ny = 1), the mod's Betz head loss per wheel x its load share, and Manning bed friction.
// Power of a wheel = rho g q dh (the energy the water loses at it = what the wheel takes, by the mod's design).
const DT=0.3,FF=2.25*DT,KEEP=0.999,BAL=0.8,G=9.8,RHO=1000;
const A=1/3,PADDLES=1.0,N_BED=0.025;
function sim({nx=60,wheels=[20,30,40],shares=[1,1,1],inflow=null,level=null,n=N_BED,seconds=6000}){
  let d=new Array(nx).fill(0.4);const out=Array.from({length:nx},()=>[0,0]);let flow=out.map(()=>[0,0]);
  const dh=wheels.map(()=>0);
  const wheelOf=x=>{for(let w=0;w<wheels.length;w++)if(x>=wheels[w]-1&&x<=wheels[w]+3)return w;return -1;};
  // faces x|x+1 that carry wheel w's loss: into, through (2), out of its tiles wheels[w]..wheels[w]+2
  const faceWheel=x=>{for(let w=0;w<wheels.length;w++)if(x>=wheels[w]-1&&x<=wheels[w]+2)return w;return -1;};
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
          const face=k?x:X,w=faceWheel(face);
          if(w>=0&&!sink)head-=(dh[w]/4)*(k?1:-1);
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
  return {d,q,dh,kw,total:kw.reduce((s,v)=>s+v,0),
    v:wheels.map(x=>flow[x+1][1]/d[x+1]),depth:wheels.map(x=>d[x+1]),up:d[1]};
}
const f=x=>x.toFixed(2);
const configs=[[[1,1,1],'all full load'],[[1,1,0.5],'3rd at 50%'],[[1,0.7,0.4],'graded 100/70/40'],
  [[1,0.5,0.5],'2nd+3rd at 50%'],[[0.5,0.5,0.5],'all at 50%'],[[1,1,0],'3rd idle'],[[0,0,0],'no load (water only)']];
for(const [name,bc] of [['A: fixed inflow 1.0 m3/s, high walls',{inflow:1.0}],
                        ['B: fixed upstream level 1.5 m (lake / overflow)',{level:1.5}]]){
  console.log('\n'+name);
  console.log('config'.padEnd(22),'q    '.padEnd(6),'upstream','| depth at wheels   | speed at wheels  | kW per wheel (per m width) | total');
  for(const [s,label] of configs){const r=sim({shares:s,...bc});
    console.log(label.padEnd(22),f(r.q).padEnd(6),f(r.up).padEnd(8),'|',r.depth.map(f).join(' '),' |',r.v.map(f).join(' '),' |',r.kw.map(f).join(' ').padEnd(26),'|',f(r.total));}
}
