const canvas=document.querySelector('canvas'),ctx=canvas.getContext('2d')
let cursor
function color(c,f=1){
 return 'rgb('+[36+216*c,202-113*c,226-177*c].map(v=>Math.round(v*f)).join(',')+')'
}
function paint(s){
 const w=canvas.clientWidth,h=canvas.clientHeight,r=Math.min(2,devicePixelRatio)
 canvas.width=w*r;canvas.height=h*r;ctx.scale(r,r)
 let seed=1234
 function rand(){seed=(1664525*seed+1013904223)>>>0;return seed/4294967296}
 function rect(x,y,w,h,c){ctx.fillStyle=c;ctx.fillRect(x,y,w,h)}
 function poly(c,...p){ctx.fillStyle=c;ctx.beginPath();for(let i=0;i<p.length;i+=2)ctx.lineTo(p[i],p[i+1]);ctx.closePath();ctx.fill()}
 function grad(y,z,c,d){const f=ctx.createLinearGradient(0,y,0,z);f.addColorStop(0,c);f.addColorStop(1,d);return f}
 function text(t,x,y,align='center'){ctx.fillStyle='#c9dee7';ctx.font='13px Segoe UI, sans-serif';ctx.textAlign=align;ctx.fillText(t,x,y)}
 const tip=$('tip');tip.hidden=true
 function probe(i,x,y,ww,hh){
 ctx.strokeStyle='#fff';ctx.lineWidth=1.5;ctx.strokeRect(x,y,ww,hh)
 tip.textContent='Tile '+(i%s.W)+(s.H>1?', '+Math.floor(i/s.W):'')+'  ·  '+pct(s.c[i])+' badwater  ·  '+s.d[i].toFixed(2)+' m deep'
 tip.hidden=false
 }
 if(s.H>1){
 const u=Math.min((w-20)/60,(h-16)/40),x=w/2-u*30,y=h/2-u*20
 for(let i=0;i<s.n;i++){
 const xx=x+i%60*u,yy=y+Math.floor(i/60)*u
 rect(xx,yy,u+.5,u+.5,color(s.c[i],.93+rand()*.06))
 if(s.c[i]>.05)rect(xx,yy,u,u,'#ff52251c')
 }
 if(cursor){
 let a=Math.floor((cursor[0]-x)/u),b=Math.floor((cursor[1]-y)/u)
 if(a>=0&&a<60&&b>=0&&b<40)probe(b*60+a,x+a*u,y+b*u,u,u)
 }
 return
 }
 const scale=Math.min(w/900,h/360),ox=(w-900*scale)/2,oy=(h-360*scale)/2
 ctx.translate(ox,oy);ctx.scale(scale,scale)
 const left=profile?55:96,right=profile?865:750,dx=(right-left)/s.W
 const shift=profile?0:78,rise=profile?0:84,base=profile?291:278
 const max=id==='lake'?s.o.level()*1.22:id==='all_bad'?2:id==='river'||id==='zigzag'?6:3.6
 const unit=(profile?222:132)/max,Y=z=>base-z*unit
 ctx.shadowBlur=22;ctx.shadowColor='#050e18';rect(left-20,base+8,right-left+48,28,'#0c1721');ctx.shadowBlur=0
 function tree(x,y,size){
 ctx.save();ctx.translate(x,y);ctx.scale(size,size)
 poly('#18362977',-9,0,3,5,28,-3,13,-9)
 rect(-3,-22,6,24,'#583b2c')
 for(let i=0;i<3;i++){
 const b=-9-i*15,t=b-34,u=20-i*4
 poly(['#205645','#26705a','#338263'][i],0,t,-u,b-4,0,b+4,u,b-5)
 poly(['#428454','#57a459','#83b959'][i],0,t,-u,b-4,0,b+4)
 poly('#11393755',0,t,u,b-5,7,b)
 }
 ctx.restore()
 }
 function bank(x,width){
 const y=Y(max*.86)
 rect(x,y,width,base+38-y,'#755040')
 for(let l=0;l<8;l++)rect(x,y+l*20,width,18,['#936349','#9e6e4c','#885b43','#805542'][l%4])
 for(let i=0;i<85;i++)rect(x+rand()*(width-9),y+rand()*(base+26-y),3+rand()*6,2+rand()*4,rand()>.5?'#452d2738':'#e6a06142')
 rect(x,y,width,11,'#609340')
 poly('#593e35',x+width,y,x+width+shift,y-rise,x+width+shift,base+38-rise,x+width,base+38)
 poly('#95bb52',x,y,x+shift,y-rise,x+width+shift,y-rise,x+width,y)
 for(let i=0;i<105;i++){const f=rand();rect(x+shift*f+rand()*(width-6),y-rise*f,6,3,rand()>.5?'#bfd764':'#769d40')}
 for(const [f,z,sz] of [[.82,.32,.8],[.62,.7,1.18],[.4,.24,.93],[.21,.77,.6]])tree(x+shift*f+width*z,y-rise*f,sz)
 }
 if(!profile)bank(23,73)
 else for(let j=0;j<=4;j++){const z=max*j/4;rect(left,Y(z),right-left,1,'#ffffff30');text(+z.toFixed(2)+' m',left-7,Y(z)+5,'right')}
 rect(left,base,right-left,38,'#624638')
 for(let i=0;i<290;i++)rect(left+rand()*(right-left-15),base+rand()*34,rand()*14+2,rand()*5,'#be875235')
 rect(left,base,right-left,6,'#aa7950')
 const layeredMode=['under','layers'].includes(mode.value)
 for(let i=0;i<s.W;i++){
 const x=left+i*dx,c=s.c[i],bottom=Y(s.fl[i]),top=Y(s.fl[i]+s.d[i]),z=bottom-c*(bottom-top)
 const layer=layeredMode?(s.st?.[i]??1):0,upper=c===1?1:c*(1-layer),lower=c+(1-c)*layer
 if(s.fl[i]>0){
 rect(x,bottom,dx+.65,base-bottom+3,'#836048')
 rect(x,bottom,dx+.65,5,'#c79863')
 }
 if(!profile){
 poly(color(c,.94+rand()*.1),x,top,x+shift,top-rise,x+shift+dx+.7,top-rise,x+dx+.7,top)
 for(let n=0;n<6;n++){
 const f=rand()
 rect(x+shift*f,top-rise*f,dx*rand()+1,rand()*2+1,rand()>.4?'#ffffff42':'#092c4920')
 }
 }
 if(s.d[i]>0){
 rect(x,top,dx+.55,bottom-top,grad(top,bottom,color(upper,.96),color(upper,.46)))
 if(c>0&&layer>0)rect(x,z,dx+.55,bottom-z,grad(z,bottom,color(lower,1.05),color(lower,.55)))
 rect(x,top,dx+.6,2,'#ffffff9e')
 if(c>0&&c<1&&layer>.3)rect(x,z,dx+.55,1.5,'#ffc581bb')
 if(profile)rect(x,top,.7,bottom-top,'#09192855')
 for(let j=0;j<4;j++)rect(x+rand()*dx,top+rand()*(bottom-top),1+rand()*2,1.5,'#ffffff38')
 }
 if(s.ce[i]<SKY){
 const roof=Y(s.ce[i])
 rect(x,Y(3.2),dx+.6,roof-Y(3.2),'#755141')
 rect(x,Y(3.2),dx+.6,7,'#92b954')
 poly('#aec65d',x,Y(3.2),x+shift,Y(3.2)-rise,x+shift+dx+.7,Y(3.2)-rise,x+dx+.7,Y(3.2))
 }
 }
 if(!profile)bank(right,55)
 if(id==='lake'||id==='river'||id==='zigzag'){
 const x=left+(right-left)/2
 ctx.setLineDash([4,4]);ctx.strokeStyle='#ffffff88';ctx.beginPath();ctx.moveTo(x,base-140);ctx.lineTo(x,base+9);ctx.stroke();ctx.setLineDash([])
 rect(x-57,base+7,114,25,'#11212ae8');text(id==='lake'?'Midpoint':'Inlet · 80',x,base+25)
 }
 if(cursor){
 const mx=(cursor[0]-ox)/scale,my=(cursor[1]-oy)/scale
 const i=Math.floor((mx-left)/dx)
 if(i>=0&&i<s.W&&my<=base+5&&my>=0)probe(i,left+i*dx,Y(s.fl[i]+s.d[i]),dx,s.d[i]*unit)
 }
}
canvas.onpointermove=e=>{cursor=[e.offsetX,e.offsetY];paint(a)}
canvas.onpointerleave=()=>{cursor=null;paint(a)}
window.onresize=()=>paint(a)
selectScene()
toggle(!matchMedia('(prefers-reduced-motion: reduce)').matches)
requestAnimationFrame(loop)

