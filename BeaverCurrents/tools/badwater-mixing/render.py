import json,sys
from PIL import Image
R=[(0.98,0.93,0.55),(0.85,0.62,0.18),(0.55,0.32,0.10),(0.30,0.10,0.22)]
def col(v):
    if v<0.01: return (52,98,118)
    b=min(9,int(v*10)); t=b/9*3; i=min(2,int(t)); f=t-i; a,e=R[i],R[i+1]
    return tuple(int(255*(a[k]+(e[k]-a[k])*f)) for k in range(3))
scene=sys.argv[1]; imgs=[]
for m in ['game','mod','opt3']:
    d=json.load(open(f'field_{scene}_{m}.json')); W,H=d['W'],d['H']
    im=Image.new('RGB',(W,H))
    im.putdata([(63,69,53) if d['wall'][k] else col(d['c'][k]) for k in range(W*H)])
    s=max(1,int(900/W)); imgs.append(im.resize((W*s,H*s),Image.NEAREST))
out=Image.new('RGB',(imgs[0].width,sum(i.height for i in imgs)+20*len(imgs)),(255,255,255))
y=0
for i in imgs: out.paste(i,(0,y)); y+=i.height+20
out.save(f'field_{scene}.png')
