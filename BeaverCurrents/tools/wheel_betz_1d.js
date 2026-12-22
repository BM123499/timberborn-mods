const {run}=require('./game_water_1d.js');
const W0=49,W1=51; // wheel tiles x 199-201
for(const a of [0,0.083,0.2,1/3,0.45]){
 const loss=(i,j,s)=>{const lo=Math.min(i,j),hi=Math.max(i,j);if(a<=0||hi<W0||lo>W1)return 0;
   const v=s.flow?Math.max(0,s.flow[50][1])/Math.max(0.05,s.d[50]):0;return (4*a/(1-a)*v*v/19.6)/4*Math.sign(j-i);};
 const s=run({source:1.0,headLoss:loss},1800);
 const v=s.flow[50][1]/s.d[50];
 const drop=(s.d[W0-1]-s.d[W1+1]), base=(s.d[W0-5]-s.d[W0-1])*(4/4);
 console.log('a',a.toFixed(3),'up',s.d[W0-1].toFixed(3),'down',s.d[W1+1].toFixed(3),'extra',(drop-base).toFixed(3),'pred',(4*a/(1-a)*v*v/19.6).toFixed(3),'v',v.toFixed(2),'q',s.flow[50][1].toFixed(3),'src end',s.d[0].toFixed(2));
}
