// One row of Timberborn 1.1.2 water (OutflowsUpdateTask + WaterParametersUpdateTask + sources), x = 150..255, sink = margin (floor 0).
function make(opts){
 const n=106, sink=n; const floor=new Array(n).fill(1).concat([0]);
 return {n,floor,d:new Array(n+1).fill(0.4).map((v,i)=>i===sink?0:v),out:new Array(n+1).fill(0).map(()=>[0,0]),opts};
}
const DT=0.3,FF=2.25*DT,KEEP=0.999,BAL=0.8,SPILL=0.1;
function substep(s){
 const {n,floor,d,out,opts}=s; const flows=[]; // flows[i]=[left,right]
 for(let i=0;i<n;i++){
  const tot=d[i]; const f=[0,0];
  if(tot>0){
   let sum=0;
   for(const [k,j] of [[0,i-1],[1,i+1]]){
     if(j<0) continue;
     if(floor[j]>=floor[i]+d[i]) continue; // reference.Floor >= origin water level: break
     const h0=floor[i]+d[i],h1=floor[j]+d[j];
     let head=h0-h1;
     if(d[j]===0&&floor[i]===floor[j]) head-=SPILL;
     if(opts.headLoss) head-=opts.headLoss(i,j,s);
     let q=out[i][k]*KEEP+FF*head;
     if(q>0){f[k]=q;sum+=q;}
   }
   if(sum>0){const r=tot/(sum*DT); if(r<1){f[0]*=r;f[1]*=r;}}
  }
  flows[i]=f;
 }
 flows[n]=[0,0];
 const nd=d.slice();
 for(let i=0;i<n;i++){
  const inL=i>0?flows[i-1][1]:0, inR=flows[i+1][0];
  const net=inL-flows[i][0]+inR-flows[i][1];
  out[i][0]=Math.max(0,flows[i][0]-inL*BAL); out[i][1]=Math.max(0,flows[i][1]-inR*BAL);
  const ev=d[i]<0.02?0.001:0.0001;
  nd[i]=Math.max(0,d[i]+(net-ev)*DT);
 }
 nd[n]=0; s.d=nd;
 s.d[0]+=DT*opts.source; s.flow=flows;
}
function run(opts,seconds){const s=make(opts);for(let t=0;t<seconds/DT;t++)substep(s);return s;}
module.exports={run,DT};
if(require.main===module){
 for(const sec of [60,120,600,3600]){const s=run({source:1.0},sec);
  console.log(sec+'s',[0,8,16,24,32,40,48,56,64,72,80,88,96,104].map(i=>s.d[i].toFixed(2)).join(' '),' flow@50',s.flow[50][1].toFixed(3));}
}
