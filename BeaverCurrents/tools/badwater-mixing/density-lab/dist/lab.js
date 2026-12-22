const $=id=>document.getElementById(id)
const experiments={
 lake:['Split lake',600,[1,3],'A still lake starts half contaminated. Reach counts tiles past the midpoint above 5% badwater. The level gap compares the ten tiles on each side of center, right minus left.'],
 tanks:['Tunnel tanks',1200,[],'Two 3 m tanks share a 1 m tunnel. Compare the levels and contamination at tiles 5 and 25. A persistent level gap can stop ordinary spreading.'],
 river:['River inflow',3000,[.2,.5,1.5],'Badwater joins at tile 80 at a quarter of the clean inflow. Watch for upstream contamination at tile 70. Downstream, a fully mixed river should reach 20%.'],
 zigzag:['River stability',3000,[.2,.5,1.5,3],'Switch off mixing in fast currents and look for alternating tiles downstream. Jump measures the largest deviation from the two-neighbor average at tiles 82–150. Swing tracks tile 120 over the final 500 seconds.'],
 dam:['Overflow dam',2400,[],'A 20% contaminated inflow fills a clean reservoir. The 2 m wall draws from the top in Layers mode. Compare the outlet at tile 52 after 5 and 40 minutes to see whether the protection lasts.'],
 hole:['Deep pool',1800,[],'The lake starts at 15% everywhere. Compare the 3 m pool at tile 30 with the 1 m shelf at tile 5 to see where badwater collects.'],
 all_bad:['Pure river',3000,[1,0],'Run the same river with pure badwater and clean water. Equal depth at tile 2 is the consistency check. Density alone should not speed up a uniform river.'],
 map2d:['2D lake',600,[1,3,8],'A 12 × 12 patch spreads across a 60 × 40 lake. Compare the area above 5% contamination with the surface height range and total badwater remaining.']
}
const variants={
 layers:['Layers','Badwater slides beneath clean water. High outlets draw from the top and low outlets draw from the bottom.'],
 under:['Underflow','Equal volumes trade places above and below. Outlets still draw the column average.'],
 push:['Density × pressure','Heavier columns push harder, so the badwater side can drop below the clean side.'],
 column:['Depth-averaged pressure','The extra push depends on the shared depth and density difference. Watch for a smaller level gap.'],
 game:['Game baseline','Only level differences drive flow. Contamination travels with the current and spreads between eligible neighbors.']
}
function scenario(id,h){
 const W=60,still=1
 switch(id){
 case 'lake':return {W,still,level:()=>h,bad:x=>+(x<30)}
 case 'hole':return {W,still,level:()=>3,floor:x=>x>=25&&x<35?0:2,bad:()=>.15}
 case 'map2d':return {W,H:40,still,level:()=>h,bad:(x,y)=>+(x>=24&&x<36&&y>=14&&y<26)}
 case 'tanks':return {W:30,still,ceil:x=>x>=10&&x<20?1:SKY,level:()=>3,bad:x=>+(x<15)}
 case 'dam':return {W,floor:x=>x===50?2:0,level:x=>x<50?2.5:.3,bad:()=>0,bound:s=>{const v=.5*DT;s.c[0]=(s.c[0]*s.d[0]+.2*v)/(s.d[0]+v);s.d[0]+=v;s.d[59]=Math.min(.3,s.d[59]);s.c[59]=s.c[58]}}
 case 'all_bad':return {W:100,level:()=>.6,bad:()=>h,bound:s=>{s.c[0]=h;s.d[0]+=DT;s.d[99]=.4}}
 default:return {W:160,floor:x=>x===159?0:3,level:x=>x===159?.3:3.6,bad:()=>0,bound:s=>{s.d[0]+=h*DT;const v=h/4*DT;s.c[80]=(s.c[80]*s.d[80]+v)/(s.d[80]+v);s.d[80]+=v;s.d[159]=.3}}
 }
}
const pct=x=>(100*x).toFixed(1)+'%',cm=x=>(Math.abs(x)<.00005?0:100*x).toFixed(2)+' cm',met=x=>x.toFixed(3)+' m'
function readings(s,id){
 const {c,d}=s,spread=()=>cm(Math.max(...d.map((_,i)=>head(s,i)))-Math.min(...d.map((_,i)=>head(s,i))))
 switch(id){
 case 'lake':{
 let gap=0,reach=0
 for(let i=30;i<60;i++){if(i<40)gap+=(head(s,i)-head(s,i-10))/10;if(c[i]>.05)reach=i-29}
 return {'Front reach':reach+' tiles','Level gap':cm(gap),'Badwater kept':pct(badv(s)/(30*s.o.level()))}}
 case 'tanks':return {'Left tank':pct(c[5]),'Right tank':pct(c[25]),'Level gap':cm(head(s,25)-head(s,5))}
 case 'dam':return {'Near inlet':pct(c[5]),'Before wall':pct(c[45]),'Outlet':pct(c[52])}
 case 'hole':return {'Deep pool':pct(c[30]),Shelf:pct(c[5]),'Level range':spread()}
 case 'map2d':return {'Above 5%':c.filter(v=>v>.05).length+' tiles','Level range':spread(),'Badwater kept':pct(badv(s)/(144*s.o.level()))}
 case 'river':return {'Upstream · 70':pct(c[70]),'Downstream · 120':pct(c[120]),'Depth · 70':met(d[70])}
 case 'zigzag':{
 let z=0;for(let i=82;i<=150;i++)z=Math.max(z,Math.abs(c[i]-(c[i-1]+c[i+1])/2))
 return {'Tile 120':pct(c[120]),'Jump':pct(z),'Swing':s.t>2500?pct(s.high-s.low):'After 41m 40s'}}
 case 'all_bad':return {'Depth · 2':met(d[2]),'Depth · 50':met(d[50]),'Tile 2':pct(c[2])}
 }
}
function options(el,items){el.replaceChildren(...items.map(([value,label])=>new Option(label,value)))}
const scene=$('scene'),mode=$('mode'),choice=$('choice'),speed=$('speed'),seek=$('seek'),play=$('play'),k=$('k')
options(scene,Object.entries(experiments).map(([id,[label]])=>[id,label]))
options(mode,Object.entries(variants).map(([id,[label]])=>[id,label]))
options(speed,[1,2,5,10,30,60,120].map(n=>[n,n+'×']))
$('models').innerHTML=Object.values(variants).map(([a,b])=>'<p><b style="float:none">'+a+'</b> '+b+'</p>').join('')
$('help').onclick=()=>document.querySelector('dialog').showModal()
$('close').onclick=()=>document.querySelector('dialog').close()
let id,a,g,frame,target,playing=false,profile=false,acc=0,last=0
const stamp=t=>[Math.floor(Math.round(t)/60),Math.round(t)%60].map(n=>String(n).padStart(2,'0')).join(':')
function restart(){
 const o=scenario(id,+choice.value)
 a=make(o);g=make(o);frame=0;acc=0
 FADE=$('fade').checked
 $('note').textContent=variants[mode.value][1]
 k.disabled=mode.value==='game'
 $('kval').textContent=k.disabled?'Off':'K = '+(+k.value/100).toFixed(2)
 $('fade').disabled=!['layers','under'].includes(mode.value)
 render()
}
function selectScene(){
 id=scene.value
 const [label,duration,values,why]=experiments[id],river=['river','zigzag'].includes(id)
 $('title').textContent=label
 $('why').textContent=why
 const times=duration===600?[5,30,120,600]:duration===1200?[60,300,1200]:duration===1800?[300,1800]:duration===2400?[120,300,600,1200,2400]:[60,300,1500,3000]
 $('jumps').replaceChildren(...times.map(t=>{
 const btn=document.createElement('button')
 btn.textContent=t<60?t+' s':t/60+' min'
 btn.onclick=()=>{toggle(false);target=Math.ceil(t/DT);if(target<frame)restart()}
 return btn
 }))
 $('views').hidden=id==='map2d'
 $('extra').hidden=!values.length
 $('param').textContent=river?'Clean inflow per metre':id==='all_bad'?'River contents':'Lake depth'
 options(choice,values.map(x=>[x,river?x+' m³/s':id==='all_bad'?x?'Badwater':'Clean water':x+' m']))
 speed.value=duration>600?30:1
 seek.max=Math.ceil(duration/DT);target=0
 $('end').textContent=stamp(duration)
 restart()
}
function toggle(on){
 playing=on
 if(on&&frame===+seek.max){target=0;restart()}
 play.innerHTML=on?'<svg width="14" height="16" fill="currentColor"><path d="M1 0h4v16H1zm8 0h4v16H9z"/></svg>':'▶'
 play.setAttribute('aria-label',on?'Pause':'Play')
}
play.onclick=()=>toggle(!playing)
$('reset').onclick=()=>{toggle(false);target=0;restart()}
scene.onchange=selectScene
mode.onchange=choice.onchange=$('fade').onchange=k.oninput=restart
seek.oninput=()=>{toggle(false);target=+seek.value;if(target<frame)restart()}
for(const name of ['flat','land'])$(name).onclick=()=>{
 profile=name==='flat'
 $('flat').setAttribute('aria-pressed',profile);$('land').setAttribute('aria-pressed',!profile);render()
}
function render(){
 $('now').textContent=$('clock').textContent=stamp(a.t)
 seek.value=target
 $('size').textContent=(a.H>1?'60 × 40':a.W)+' tiles'+(frame<target?' · Calculating…':'')
 const baseline=readings(g,id)
 $('metrics').innerHTML=Object.entries(readings(a,id)).map(([n,v])=>'<div>'+n+'<strong>'+v+'</strong><span>Game &nbsp;'+baseline[n]+'</span></div>').join('')
 paint(a)
}
function loop(t){
 if(playing){
 acc+=Math.min(100,t-last)*speed.value/300
 target=Math.min(+seek.max,target+Math.floor(acc));acc%=1
 }
 last=t
 if(frame<target){
 const start=performance.now()
 do{
 step(a,mode.value,k.value/100);step(g,'game',0);frame++
 if(id==='zigzag'&&a.t>2500)for(const s of [a,g]){s.low=Math.min(s.low??1,s.c[120]);s.high=Math.max(s.high??0,s.c[120])}
 }while(frame<target&&performance.now()-start<12)
 if(frame===+seek.max)toggle(false)
 render()
 }
 requestAnimationFrame(loop)
}


