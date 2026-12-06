// A straight river nx x ny of Timberborn 1.1.2 water (OutflowsUpdateTask + WaterParametersUpdateTask + sources),
// banks on both sides, sources along x = 0, the map margin past x = nx - 1 (floor 0, drains).
// Optional wheel: tiles (x, y) in `wheel`, Betz head loss on the x faces into, through and out of it.
const DT=0.3,FF=2.25*DT,KEEP=0.999,BAL=0.8,SPILL=0.1,G=9.8;
function sim({nx=106,ny=3,source=1.0,wheel=null,a=0,seconds=2400}){
  const N=nx*ny,idx=(x,y)=>y*nx+x,SINK=-1;
  let d=new Array(N).fill(0.4);const out=Array.from({length:N},()=>[0,0,0,0]);let flow=out.map(()=>[0,0,0,0]);
  const isW=new Set((wheel||[]).map(([x,y])=>idx(x,y)));
  const dirs=[[-1,0],[1,0],[0,-1],[0,1]];const opp=[1,0,3,2];
  const nb=(x,y,k)=>{const X=x+dirs[k][0],Y=y+dirs[k][1];if(Y<0||Y>=ny||X<0)return null;if(X>=nx)return SINK;return idx(X,Y);};
  const mids=(wheel||[]).filter(([x])=>x===Math.round((wheel||[]).reduce((s,[x])=>s+x,0)/wheel.length)).map(([x,y])=>idx(x,y));
  const vWheel=()=>{if(!mids.length)return 0;let s=0;for(const i of mids)s+=Math.max(0,flow[i][1])/Math.max(0.05,d[i]);return s/mids.length;};
  for(let step=0;step<seconds/DT;step++){
    const dh=a>0?4*a/(1-a)*vWheel()**2/(2*G)/4:0,nf=new Array(N);
    for(let y=0;y<ny;y++)for(let x=0;x<nx;x++){
      const i=idx(x,y),f=[0,0,0,0];
      if(d[i]>0){let sum=0;
        for(let k=0;k<4;k++){const j=nb(x,y,k);if(j===null)continue;
          const fj=j===SINK?0:1,dj=j===SINK?0:d[j];
          if(fj>=1+d[i])continue;
          let head=1+d[i]-fj-dj;
          if(dj===0&&fj===1)head-=SPILL;
          if(dh>0&&k<2&&(isW.has(i)||(j!==SINK&&isW.has(j))))head-=dh*(k===1?1:-1);
          const q=out[i][k]*KEEP+FF*head;if(q>0){f[k]=q;sum+=q;}}
        if(sum>0){const r=d[i]/(sum*DT);if(r<1)for(let k=0;k<4;k++)f[k]*=r;}}
      nf[i]=f;}
    const nd=d.slice();
    for(let y=0;y<ny;y++)for(let x=0;x<nx;x++){const i=idx(x,y);let net=0;
      for(let k=0;k<4;k++){const j=nb(x,y,k);const inflow=(j===null||j===SINK)?0:nf[j][opp[k]];
        net+=inflow-nf[i][k];out[i][k]=Math.max(0,nf[i][k]-inflow*BAL);}
      nd[i]=Math.max(0,d[i]+(net-(d[i]<0.02?0.001:0.0001))*DT);}
    for(let y=0;y<ny;y++)nd[idx(0,y)]+=DT*source;
    d=nd;flow=nf;}
  return {d,flow,idx,vWheel:vWheel()};
}
module.exports={sim,G};
if(require.main===module){
  const wheel=[];for(let x=49;x<=51;x++)for(const y of [0,1])wheel.push([x,y]);
  const row=(r,y)=>[30,40,46,48,50,52,54,60,80].map(x=>r.d[r.idx(x,y)].toFixed(3)).join(' ');
  for(const [name,ny,a] of [['3-wide, no wheel',3,0],['3-wide, idle wheel',3,0.0833],['3-wide, full load',3,1/3],['2-wide, idle wheel',2,0.0833],['2-wide, full load',2,1/3]]){
    const w=ny===3?wheel:wheel;const r=sim({ny,a,wheel:a>0?w:null});
    const fx=(x,y)=>r.flow[r.idx(x,y)][1];
    const through=fx(50,0)+fx(50,1),bypass=ny===3?fx(50,2):0;
    const up=(r.d[r.idx(46,0)]),down=r.d[r.idx(54,0)];
    const v=r.vWheel,U=v/(1-a),cp=4*a*(1-a)**2;
    console.log(name.padEnd(20),'through',through.toFixed(2),'bypass',bypass.toFixed(2),'| depth x46',up.toFixed(3),'x54',down.toFixed(3),'| v',v.toFixed(2),'U',U.toFixed(2),'power~U3Cp',(U**3*cp).toFixed(2));
    if(ny===3&&a>0){console.log('   wheel rows y0:',row(r,0));console.log('   free row  y2:',row(r,2));}
  }
}
